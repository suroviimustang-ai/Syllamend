using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal static class RecoveryStoreChecks
{
    internal static void Run(string emptyTempDirectory)
    {
        Directory.CreateDirectory(emptyTempDirectory);
        Require(!Directory.EnumerateFileSystemEntries(emptyTempDirectory).Any(), "Use an empty recovery test folder.");
        var root = Directory.CreateDirectory(Path.Combine(emptyTempDirectory, "Восстановление"));
        var clips = new Clip[] { new([.1f, .2f], 16000, 1) };
        byte[] first = """{"revision":1}"""u8.ToArray();
        byte[] second = """{"revision":2}"""u8.ToArray();
        RecoveryCandidate[] List() => RecoveryStore.Find(root.FullName);
        string scratch;
        string unrelated = Path.Combine(root.FullName, "personal.syllamend");
        File.WriteAllText(unrelated, "mine");

        using (var live = new RecoveryStore(root.FullName))
        {
            live.Write(first, clips, default);
            using (var interrupted = new RecoveryStore(root.FullName, @"C:\Private\Тест.wav"))
            {
                interrupted.Write(first, clips, default);
                string location = interrupted.FilePath;
                scratch = Path.Combine(Path.GetDirectoryName(location)!, $".syllamend-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(scratch, "unfinished");
                Require(List().Length == 0 && File.Exists(scratch), "Active recoveries must stay private");
                Expect<OperationCanceledException>(() => interrupted.Write(second, clips, new CancellationToken(true)));
                Expect<InvalidDataException>(() => interrupted.Write(second, [new([float.NaN], 16000, 1)], default));
                Require(SessionFile.Read(location, default).Manifest.SequenceEqual(first), "Failed autosave must preserve last copy");
            }
            var orphan = List().Single();
            Require(!File.Exists(scratch) && orphan.DisplayName == "Тест.wav" && orphan.Bytes > 0,
                "Discover inactive recovery, remove only its staging file and preserve basename");
            using (var claimed = RecoveryStore.Claim(orphan))
            {
                Require(List().Length == 0 && claimed.FilePath == orphan.FilePath, "Claim keeps the path and owns the copy");
                Expect<IOException>(() => RecoveryStore.Claim(orphan).Dispose());
                Expect<IOException>(() => RecoveryStore.Discard(orphan));
                claimed.Write(second, clips, default);
            }
            Expect<IOException>(() => RecoveryStore.Discard(orphan));
            var updated = List().Single();
            Require(SessionFile.Read(updated.FilePath, default).Manifest.SequenceEqual(second), "Stale discard lost a newer update");
            RecoveryStore.Discard(updated);
            Require(!File.Exists(updated.FilePath) && List().Length == 0, "Discard removed only the selected copy");
            live.Clear();
            Require(!File.Exists(live.FilePath), "Explicit save must remove temporary recovery");
            live.Write(second, clips, default);
            live.Clear();
            scratch = Path.Combine(Path.GetDirectoryName(live.FilePath)!, $".syllamend-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(scratch, "interrupted first write");
        }

        using (new FileStream(scratch, FileMode.Open, FileAccess.Read, FileShare.None))
            Require(List().Length == 0, "A partial session must never appear in the recovery list");
        Require(List().Length == 0 && !File.Exists(scratch), "Retry cleanup of an interrupted first write");
        Require(root.EnumerateDirectories().Count() == 0, "Empty recovery slots left after normal close");
        var other = root.CreateSubdirectory($"autosave-{Guid.NewGuid():N}");
        string fake = Path.Combine(other.FullName, "recovery.syllamend");
        string marker = Path.Combine(other.FullName, "owner.lock");
        File.WriteAllText(fake, "unrelated");
        File.WriteAllText(marker, "not a Syllamend recovery");
        Require(List().Length == 0 && File.ReadAllText(fake) == "unrelated" &&
            File.ReadAllText(unrelated) == "mine", "Ignore unrelated data and unmarked directories");
        File.Delete(fake);
        File.Delete(marker);
        other.Delete();
        File.Delete(unrelated);
        root.Delete();
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name} in recovery check.");
    }
}
