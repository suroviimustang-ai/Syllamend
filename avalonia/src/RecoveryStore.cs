using System.Text;

namespace SyllamendStudio;

internal sealed record RecoveryCandidate(string FilePath, DateTime ModifiedUtc, long Bytes, string DisplayName)
{
    // Detect stale picker entries even if an update kept the same length and timestamp.
    internal string Stamp { get; init; } = "";
}

// One private directory per editor. An exclusive handle distinguishes a live window
// from a crash even when Windows has recycled the previous process ID.
internal sealed class RecoveryStore : IDisposable
{
    private const string Prefix = "autosave-";
    private const string CopyName = "recovery.syllamend";
    private const string Marker = "Syllamend Recovery 1\n";
    private readonly DirectoryInfo slot;
    private string displayName;
    private FileStream? lease;
    private bool disposed;
    private bool hasCopy;

    public string FilePath => Path.Combine(slot.FullName, CopyName);
    private string LockPath => Path.Combine(slot.FullName, "owner.lock");

    public RecoveryStore(string directory, string? displayName = null)
    {
        slot = new DirectoryInfo(Path.Combine(directory, Prefix + Guid.NewGuid().ToString("N")));
        this.displayName = Label(displayName);
    }

    private static string Label(string? value) =>
        new((Path.GetFileName(value) ?? "").Where(c => !char.IsControl(c)).Take(240).ToArray());

    private static bool IsOwnedName(string name, string prefix, string suffix = "") =>
        name.Length == prefix.Length + 32 + suffix.Length &&
        name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(suffix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan(prefix.Length, 32), "N", out _);

    private static void RejectLink(FileSystemInfo file)
    {
        if (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Recovery links are not supported.");
    }

    private FileStream OpenLock(FileMode mode)
    {
        RejectLink(slot);
        RejectLink(new FileInfo(LockPath));
        return new FileStream(LockPath, mode, FileAccess.ReadWrite, FileShare.None);
    }

    // Acquire before inspecting or cleaning anything. A crashed write leaves only
    // the SessionFile staging file here, alongside the last fully committed copy.
    private RecoveryStore(DirectoryInfo slot)
    {
        if (!IsOwnedName(slot.Name, Prefix))
            throw new IOException("Invalid recovery slot.");
        this.slot = slot;
        var handle = OpenLock(FileMode.Open);
        try
        {
            if (handle.Length > 1024)
                throw new IOException("Invalid recovery marker.");
            var bytes = new byte[(int)handle.Length];
            handle.ReadExactly(bytes);
            string marker = Encoding.UTF8.GetString(bytes);
            if (!marker.StartsWith(Marker, StringComparison.Ordinal))
                throw new IOException("Unrecognized recovery marker.");
            displayName = Label(marker[Marker.Length..]);
            lease = handle;
            hasCopy = true;
            RemoveStaging();
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public void Write(byte[] manifest, IReadOnlyList<Clip> clips, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (lease == null)
        {
            slot.Create();
            lease = OpenLock(FileMode.CreateNew);
            try
            {
                lease.Write(Encoding.UTF8.GetBytes(Marker + displayName));
                lease.Flush(flushToDisk: true);
            }
            catch
            {
                Release();
                throw;
            }
        }
        SessionFile.Write(FilePath, manifest, clips, token);
        hasCopy = true;
    }

    private RecoveryCandidate? Inspect()
    {
        var info = new FileInfo(FilePath);
        RejectLink(info);
        try
        {
            // Only the footer is needed here. SessionFile.Read verifies the full
            // contents when the user actually opens the selected session.
            using var stream = info.OpenRead();
            stream.Position = Math.Max(0, stream.Length - 32);
            Span<byte> footer = stackalloc byte[(int)(stream.Length - stream.Position)];
            stream.ReadExactly(footer);
            return new(FilePath, info.LastWriteTimeUtc, stream.Length, displayName)
            {
                Stamp = Convert.ToHexString(footer)
            };
        }
        catch (FileNotFoundException)
        {
            hasCopy = false;
            return null;
        }
    }

    public static RecoveryCandidate[] Find(string directory)
    {
        var root = new DirectoryInfo(directory);
        if (!root.Exists) return [];
        var found = new List<RecoveryCandidate>();
        foreach (var folder in root.EnumerateDirectories(Prefix + "*"))
        {
            if (!IsOwnedName(folder.Name, Prefix)) continue;
            try
            {
                using var candidate = new RecoveryStore(folder);
                if (candidate.Inspect() is { } item)
                    found.Add(item);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use, inaccessible, or removed by another window.
            }
        }
        return found.OrderByDescending(c => c.ModifiedUtc).ToArray();
    }

    public static RecoveryStore Claim(RecoveryCandidate item)
    {
        if (Path.GetFileName(item.FilePath) != CopyName || Path.GetDirectoryName(item.FilePath) is not { Length: > 0 } folder)
            throw new IOException("Invalid recovery location.");
        var store = new RecoveryStore(new DirectoryInfo(folder));
        try
        {
            if (store.Inspect() != item)
                throw new IOException("The recovery copy has changed. Refresh the list.");
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    public static void Discard(RecoveryCandidate item)
    {
        using var store = Claim(item);
        store.Clear();
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (lease == null || !hasCopy) return;
        RejectLink(new FileInfo(FilePath));
        File.Delete(FilePath);
        hasCopy = false;
    }

    private IEnumerable<FileInfo> StagingFiles() => slot.EnumerateFiles(".syllamend-*.tmp")
        .Where(file => IsOwnedName(file.Name, ".syllamend-", ".tmp"));

    private void RemoveStaging()
    {
        foreach (var file in StagingFiles())
        {
            try
            {
                RejectLink(file);
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked temp file must not hide a valid previous recovery.
            }
        }
    }

    private void Release()
    {
        if (lease == null) return;
        lease.Dispose();
        lease = null;
        if (hasCopy) return;
        try
        {
            // Keep the ownership marker for another cleanup attempt if a scanner
            // temporarily locked a staging file after an interrupted first write.
            if (StagingFiles().Any()) return;
            File.Delete(LockPath);
            slot.Delete(); // Nonrecursive. Leave unrelated files alone.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Clear first on normal close or discard. Dispose alone leaves the copy recoverable.
    public void Dispose()
    {
        Release();
        disposed = true;
    }
}
