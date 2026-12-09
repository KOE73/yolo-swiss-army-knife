namespace Ysak.Workspaces;

public static class WorkspaceProjectCreator
{
    public static WorkspaceSnapshot Create(IWorkspaceService workspaces, string solutionFile, string projectName,
        string task, string module) =>
        Publish(workspaces, solutionFile, projectName, stagedFile =>
            workspaces.CreateUnconfiguredProject(stagedFile, projectName, task, module));

    public static WorkspaceSnapshot Create(IWorkspaceService workspaces, string solutionFile, string domainName,
        Dictionary<int, string> classes, string projectName, string task, string module)
    {
        ArgumentNullException.ThrowIfNull(classes);
        WorkspaceFiles.ValidateName(domainName, nameof(domainName));
        return Publish(workspaces, solutionFile, projectName, stagedFile =>
        {
            workspaces.CreateDomain(stagedFile, domainName, domainName, classes);
            workspaces.CreateProject(stagedFile, domainName, projectName, task, module, classes.Keys.Order().ToArray());
        });
    }

    private static WorkspaceSnapshot Publish(IWorkspaceService workspaces, string solutionFile, string projectName, Action<string> createProject)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionFile);
        WorkspaceFiles.ValidateName(projectName, nameof(projectName));
        string file = Path.GetFullPath(solutionFile);
        string folder = Path.GetDirectoryName(file) ?? throw new ArgumentException("Expected a solution file.", nameof(solutionFile));
        string parent = Path.GetDirectoryName(folder) ?? throw new ArgumentException("A new solution needs its own folder.", nameof(solutionFile));
        for (DirectoryInfo? directory = new(folder); directory != null; directory = directory.Parent)
            if (WorkspaceFiles.ReservedFolder(directory.Name))
                throw new ArgumentException($"Reserved workspace directory: {directory.FullName}", nameof(solutionFile));
        return WorkspaceFiles.WithLock(file, () =>
        {
            if (Path.Exists(folder)) throw new IOException($"Solution folder already exists: {folder}");
            Directory.CreateDirectory(parent);
            string staging = Path.Combine(parent, ".ysak-staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                string stagedFile = Path.Combine(staging, Path.GetFileName(file));
                workspaces.CreateSolution(stagedFile);
                createProject(stagedFile);
                Directory.Move(staging, folder);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            return workspaces.InspectSolution(file);
        });
    }
}
