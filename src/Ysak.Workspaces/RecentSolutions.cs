namespace Ysak.Workspaces;

public sealed record RecentSolution(string File, DateTimeOffset Opened);

public interface IRecentSolutions
{
    RecentSolution[] List();
    void Record(string file);
}

public sealed class RecentSolutions(string storageFile) : IRecentSolutions
{
    public RecentSolution[] List() => File.Exists(storageFile)
        ? WorkspaceFiles.Read<RecentSolution[]>(storageFile) : [];

    public void Record(string file)
    {
        string path = Path.GetFullPath(file);
        WorkspaceFiles.WithLock(storageFile, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(storageFile)!);
            var entries = List().Where(item => !WorkspaceFiles.Paths.Equals(item.File, path))
                .Prepend(new RecentSolution(path, DateTimeOffset.UtcNow)).Take(100).ToArray();
            WorkspaceFiles.Write(storageFile, entries, replace: true);
            return true;
        });
    }
}
