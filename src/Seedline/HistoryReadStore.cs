using MegaCrit.Sts2.Core.Saves;

namespace Seedline;

// Native migration can recover older histories and fall back to .backup. Keep any
// repair side effects out of profiles the player has only opened for comparison.
internal sealed class HistoryReadStore(ISaveStore store) : ISaveStore
{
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
