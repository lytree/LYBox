namespace LYBox.Layout.Core.Services;

/// <summary>每个进程只执行一次宿主数据迁移；桌面和 CLI 共用同一顺序。</summary>
public static class HostDataBootstrap
{
    private static readonly object SyncRoot = new();
    private static bool _initialized;

    public static void EnsureMigrated(Action<string>? log = null)
    {
        lock (SyncRoot)
        {
            if (_initialized)
                return;

            ApplicationPaths.EnsureDataDirectory();
            using var migrationLock = AcquireMigrationLock();
            new ApplicationDataMigration(log: log).Migrate();
            _initialized = true;
        }
    }

    private static FileStream AcquireMigrationLock()
    {
        // 锁文件位于数据根；桌面与 CLI 共用同一 DataRoot 时串行执行文件复制和 SQLite 合并。
        var lockPath = Path.Combine(ApplicationPaths.Current.DataRoot, ".migration", "host.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal static void ResetForTests()
    {
        lock (SyncRoot)
            _initialized = false;
    }
}
