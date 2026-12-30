using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal static class SessionFileChecks
{
    public static void Run(string emptyTempDirectory)
    {
        Directory.CreateDirectory(emptyTempDirectory);
        Require(!Directory.EnumerateFileSystemEntries(emptyTempDirectory).Any(), "Use an empty session test folder.");
        string path = Path.Combine(emptyTempDirectory, "Тест записи.syllamend");
        byte[] manifest = """{"name":"Тест","clips":[0,1]}"""u8.ToArray();
        var stereo = new float[262148]; // Cross the 1 MiB block boundary.
        stereo[0] = -.75f;
        stereo[1] = -0.0f;
        stereo[^1] = float.Epsilon;
        Clip[] input = [new(stereo, 48000, 2), new([0f, -1f, .125f], 16000, 1)];
        var token = CancellationToken.None;
        try
        {
            SessionFile.Write(path, "{}"u8.ToArray(), [input[1]], token);
            SessionFile.Write(path, manifest, input, token);
            var (metadata, output) = SessionFile.Read(path, token);
            Require(metadata.SequenceEqual(manifest) && output.Length == input.Length, "Session metadata");
            for (int i = 0; i < input.Length; i++)
            {
                Require(output[i].Channels == input[i].Channels && output[i].Rate == input[i].Rate &&
                    MemoryMarshal.AsBytes(output[i].Samples.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(input[i].Samples.AsSpan())),
                    "Session PCM bitwise round trip");
            }

            byte[] valid = File.ReadAllBytes(path);
            var cancelled = new CancellationToken(canceled: true);
            Expect<OperationCanceledException>(() => SessionFile.Read(path, cancelled));
            Expect<OperationCanceledException>(() => SessionFile.Write(path, manifest, input, cancelled));
            void BadClip(Clip clip) => Expect<InvalidDataException>(() => SessionFile.Write(path, manifest, [input[1], clip], token));
            BadClip(new([1f], 48000, 2));
            BadClip(new([0f], 7999, 1));
            BadClip(new([0f], 48000, 0));
            foreach (float sample in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                BadClip(new([sample], 16000, 1));
            Require(File.ReadAllBytes(path).SequenceEqual(valid), "Failed save changed previous session");
            Require(Directory.GetFileSystemEntries(emptyTempDirectory).Length == 1, "Stale temporary session file");

            void Reject(byte[] data)
            {
                File.WriteAllBytes(path, data);
                Expect<InvalidDataException>(() => SessionFile.Read(path, token));
            }
            Reject(valid[..12]);
            Reject(valid[..^1]);
            Reject([.. valid, 0]);
            // Valid changes to rate, UTF-8 metadata, finite samples and the digest must all fail.
            int pcm = 24 + 2 * 12 + manifest.Length;
            foreach (int offset in new[] { 24, 24 + 2 * 12 + 2, pcm + 2, valid.Length - 1 })
            {
                var corrupt = (byte[])valid.Clone();
                corrupt[offset] ^= 1;
                Reject(corrupt);
            }

            // Recompute the digest to exercise structural checks independently of integrity checks.
            void ReplaceInt(int offset, int value)
            {
                var malformed = (byte[])valid.Clone();
                BinaryPrimitives.WriteInt32LittleEndian(malformed.AsSpan(offset), value);
                SHA256.HashData(malformed.AsSpan(0, malformed.Length - SHA256.HashSizeInBytes))
                    .CopyTo(malformed, malformed.Length - SHA256.HashSizeInBytes);
                Reject(malformed);
            }
            ReplaceInt(0, 0);
            ReplaceInt(12, 2);
            ReplaceInt(16, int.MaxValue);
            ReplaceInt(20, 129);
            ReplaceInt(24, 384001);
            ReplaceInt(28, 9);
            ReplaceInt(32, int.MaxValue);
            ReplaceInt(32, 1);
            ReplaceInt(48, -1); // Invalid UTF-8.
            foreach (float sample in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                ReplaceInt(pcm, BitConverter.SingleToInt32Bits(sample));
        }
        finally { File.Delete(path); }
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name} in session file check.");
    }
}
