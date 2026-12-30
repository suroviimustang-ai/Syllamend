using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SyllamendStudio;

// v1: magic, version, manifest byte count, clip count, then one (rate, channels, frames)
// descriptor per clip. All integers are little-endian Int32. The UTF-8 manifest and
// interleaved little-endian float32 clips follow. The last 32 bytes are SHA-256 of
// everything preceding them. The manifest schema belongs to the session editor.
internal static class SessionFile
{
    private static ReadOnlySpan<byte> Magic => "SYLLAMEND\r\n\u001a"u8;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int Version = 1;
    private const int HeaderSize = 24;
    private const int DescriptorSize = 12;
    private const int BlockSize = 1024 * 1024;
    private const int MaxManifest = 64 * BlockSize;
    private const int MaxClips = 128;
    private const int MaxSamples = 1536 * BlockSize / sizeof(float);
    private const long MaxAudio = 6L * 1024 * BlockSize;

    public static void Write(string path, byte[] manifest, IReadOnlyList<Clip> clips, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(clips);
        int count = clips.Count;
        CheckCounts(manifest.Length, count);
        CheckEncoding(manifest);

        var header = new byte[HeaderSize + DescriptorSize * count];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), Version);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), manifest.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), count);
        var tracks = new Clip[count];
        long bytes = 0;
        for (int i = 0; i < count; i++)
        {
            var clip = clips[i];
            if (clip?.Samples == null || clip.Channels is < 1 or > 8 || clip.Samples.Length % clip.Channels != 0)
                throw new InvalidDataException("Invalid session channel layout.");
            tracks[i] = clip;
            bytes += CheckTrack(clip.Rate, clip.Channels, clip.Frames);
            var row = header.AsSpan(HeaderSize + i * DescriptorSize, DescriptorSize);
            BinaryPrimitives.WriteInt32LittleEndian(row, clip.Rate);
            BinaryPrimitives.WriteInt32LittleEndian(row[4..], clip.Channels);
            BinaryPrimitives.WriteInt32LittleEndian(row[8..], clip.Frames);
        }
        CheckSize(bytes);

        string target = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, $".syllamend-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = GC.AllocateUninitializedArray<byte>(BlockSize);
                void Emit(ReadOnlySpan<byte> data, bool pcm)
                {
                    while (!data.IsEmpty)
                    {
                        token.ThrowIfCancellationRequested();
                        var block = buffer.AsSpan(0, Math.Min(data.Length, BlockSize));
                        data[..block.Length].CopyTo(block);
                        if (pcm)
                        {
                            CheckSamples(block);
                            ConvertEndian(block);
                        }
                        hash.AppendData(block);
                        file.Write(block);
                        data = data[block.Length..];
                    }
                }
                Emit(header, false);
                Emit(manifest, false);
                foreach (var clip in tracks)
                    Emit(MemoryMarshal.AsBytes(clip.Samples.AsSpan()), true);
                file.Write(hash.GetHashAndReset());
                file.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    public static (byte[] Manifest, Clip[] Clips) Read(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[HeaderSize];
        if (file.Length < HeaderSize + SHA256.HashSizeInBytes)
            throw new InvalidDataException("Truncated session header.");
        file.ReadExactly(header);
        if (!header[..Magic.Length].SequenceEqual(Magic) || BinaryPrimitives.ReadInt32LittleEndian(header[12..]) != Version)
            throw new InvalidDataException("Unknown Syllamend session format or version.");
        int length = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(header[20..]);
        CheckCounts(length, count);
        var table = new byte[DescriptorSize * count];
        long overhead = HeaderSize + table.Length + length + SHA256.HashSizeInBytes;
        if (file.Length < overhead)
            throw new InvalidDataException("Truncated session metadata.");
        file.ReadExactly(table);
        var tracks = new (int Rate, int Channels, int Frames)[count];
        long bytes = 0;
        for (int i = 0; i < count; i++)
        {
            var row = table.AsSpan(i * DescriptorSize, DescriptorSize);
            int rate = BinaryPrimitives.ReadInt32LittleEndian(row);
            int channels = BinaryPrimitives.ReadInt32LittleEndian(row[4..]);
            int frames = BinaryPrimitives.ReadInt32LittleEndian(row[8..]);
            bytes += CheckTrack(rate, channels, frames);
            tracks[i] = (rate, channels, frames);
        }
        CheckSize(bytes);
        if (file.Length != overhead + bytes)
            throw new InvalidDataException("Wrong session length.");

        // Verify the entire stream before committing memory to potentially large arrays.
        // Keep the same handle open without write or delete sharing across both passes.
        long dataStart = file.Position;
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            hash.AppendData(header);
            hash.AppendData(table);
            var buffer = GC.AllocateUninitializedArray<byte>(BlockSize);
            for (long remaining = bytes + length; remaining > 0;)
            {
                token.ThrowIfCancellationRequested();
                var chunk = buffer.AsSpan(0, (int)Math.Min(remaining, BlockSize));
                file.ReadExactly(chunk);
                hash.AppendData(chunk);
                remaining -= chunk.Length;
            }
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            file.ReadExactly(digest);
            if (!CryptographicOperations.FixedTimeEquals(digest, hash.GetHashAndReset()))
                throw new InvalidDataException("Session checksum mismatch.");
        }
        token.ThrowIfCancellationRequested();
        long limit = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (limit > 0 && length + bytes > limit - GC.GetTotalMemory(false))
            throw new InsufficientMemoryException("Insufficient memory to load this session.");

        file.Position = dataStart;
        var manifest = GC.AllocateUninitializedArray<byte>(length);
        Load(manifest, false);
        CheckEncoding(manifest);
        var clips = new Clip[count];
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            var (rate, channels, frames) = tracks[i];
            var samples = GC.AllocateUninitializedArray<float>(checked(frames * channels));
            Load(MemoryMarshal.AsBytes(samples.AsSpan()), true);
            clips[i] = new(samples, rate, channels);
        }
        token.ThrowIfCancellationRequested();
        return (manifest, clips);

        void Load(Span<byte> data, bool pcm)
        {
            while (!data.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                var block = data[..Math.Min(data.Length, BlockSize)];
                file.ReadExactly(block);
                if (pcm)
                {
                    ConvertEndian(block);
                    CheckSamples(block);
                }
                data = data[block.Length..];
            }
        }
    }

    private static void CheckCounts(int length, int count)
    {
        if (length is < 1 or > MaxManifest || count is < 1 or > MaxClips)
            throw new InvalidDataException("Invalid session metadata length or clip count.");
    }

    private static long CheckTrack(int rate, int channels, int frames)
    {
        if (rate is < 8000 or > 384000 || channels is < 1 or > 8 || frames < 1 || frames > MaxSamples / channels)
            throw new InvalidDataException("Invalid session clip dimensions.");
        return (long)frames * channels * sizeof(float);
    }

    private static void CheckSize(long bytes)
    {
        if (bytes > MaxAudio)
            throw new InvalidDataException("The session exceeds the 6 GiB audio limit.");
    }

    private static void CheckEncoding(ReadOnlySpan<byte> manifest)
    {
        try { _ = Utf8.GetCharCount(manifest); }
        catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid UTF-8 manifest.", error); }
    }

    private static void CheckSamples(ReadOnlySpan<byte> data)
    {
        foreach (float sample in MemoryMarshal.Cast<byte, float>(data))
            if (!float.IsFinite(sample))
                throw new InvalidDataException("Non-finite sample in session audio.");
    }

    private static void ConvertEndian(Span<byte> data)
    {
        if (BitConverter.IsLittleEndian)
            return;
        var words = MemoryMarshal.Cast<byte, int>(data);
        BinaryPrimitives.ReverseEndianness(words, words);
    }
}
