namespace XenonKiln;

/// <summary>
/// The temporary folder an SDK is unpacked into, and a lock file beside it that's held for as long as setup runs. If setup is
/// stopped or killed the lock is released but the file stays, which shows that the folder is xekiln's and nobody needs it.
/// </summary>
internal sealed class Unfinished : IDisposable
{
    const string Prefix = "sdk.partial-", LockSuffix = ".lock";
    readonly FileStream _lock;
    public string Folder { get; }

    public Unfinished(string home)
    {
        Folder = Path.Combine(home, Prefix + Guid.NewGuid().ToString("N")[..8]);
        _lock = new(Folder + LockSuffix, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
    }

    public void Dispose()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        _lock.Dispose();
        File.Delete(Folder + LockSuffix);
    }

    /// <summary>Deletes what stopped setups left behind. Folders without a lock file, or whose lock is held, are left alone.</summary>
    public static int Clear(string home)
    {
        if (!Directory.Exists(home)) return 0;
        int cleared = 0;
        foreach (string file in Directory.GetFiles(home, Prefix + "*" + LockSuffix))
            try
            {
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    string folder = file[..^LockSuffix.Length];
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                }
                File.Delete(file); // last, so an interrupted cleanup can be finished later
                cleared++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return cleared;
    }
}
