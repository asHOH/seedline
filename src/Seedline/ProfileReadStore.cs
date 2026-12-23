using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;

namespace Seedline;

// Native migration can recover older saves and fall back to .backup. Looking at
// a different profile must not create directories, rename saves or write repairs.
internal sealed class ProfileReadStore(ISaveStore store) : ISaveStore
{
    private static readonly ConditionalWeakTable<ISaveStore, ProfileReadStore> readers = new();
    internal static ProfileReadStore? For(SaveManager saves) =>
        AccessTools.Field(typeof(SaveManager), "_saveStore")?.GetValue(saves) is ISaveStore store
            ? readers.GetValue(store, s => new(s)) : null;

    private MigrationManager? migrations;
    internal MigrationManager Migrations => migrations ??= new(this);

    private ICloudSaveStore? SyncedCloud => store is CloudSaveStore cloud && cloud.HasUserEnabledCloudSync()
        ? cloud.CloudStore : null;
    internal bool CloudSyncEnabled => SyncedCloud != null;
    internal bool CloudFileExists(string path) => SyncedCloud?.FileExists(path) == true;

    public bool FileExists(string path) => store.FileExists(path);
    public bool DirectoryExists(string path) => store.DirectoryExists(path);
    public string[] GetFilesInDirectory(string directoryPath) => store.GetFilesInDirectory(directoryPath);
    public string? ReadFile(string path) => store.ReadFile(path);
    public void WriteFile(string path, string content)
    {
        if (!path.EndsWith(".pre-repair", StringComparison.Ordinal)) throw new NotSupportedException();
    }

    public Task<string?> ReadFileAsync(string path) => throw new NotSupportedException();
    public void WriteFile(string path, byte[] content) => throw new NotSupportedException();
    public Task WriteFileAsync(string path, string content) => throw new NotSupportedException();
    public Task WriteFileAsync(string path, byte[] content) => throw new NotSupportedException();
    public void DeleteFile(string path) => throw new NotSupportedException();
    public void RenameFile(string sourcePath, string destinationPath) => throw new NotSupportedException();
    public string[] GetDirectoriesInDirectory(string directoryPath) => throw new NotSupportedException();
    public void CreateDirectory(string directoryPath) => throw new NotSupportedException();
    public void DeleteDirectory(string directoryPath) => throw new NotSupportedException();
    public void DeleteTemporaryFiles(string directoryPath) => throw new NotSupportedException();
    public DateTimeOffset GetLastModifiedTime(string path) => throw new NotSupportedException();
    public int GetFileSize(string path) => throw new NotSupportedException();
    public void SetLastModifiedTime(string path, DateTimeOffset time) => throw new NotSupportedException();
    public string GetFullPath(string filename) => throw new NotSupportedException();
}
