namespace Ysak.Workspaces;

public interface IWorkspaceService
{
    WorkspaceSnapshot CreateSolution(string file);
    WorkspaceSnapshot InspectSolution(string file);
    WorkspaceSnapshot AddRoot(string file, string root);
    WorkspaceSnapshot CreateDomain(string file, string folder, string name, Dictionary<int, string> classes);
    WorkspaceSnapshot CreateProject(string file, string domainFolder, string name, string task, string module, int[] classIds);
    WorkspaceSnapshot CreateUnconfiguredProject(string file, string name, string task, string module);
    WorkspaceSnapshot BindProject(string file, string projectFile, string domainFolder, int[] classIds);
    WorkspaceSnapshot CreateProjectDomain(string file, string projectFile, string name, Dictionary<int, string> classes, int[] classIds);
    ProjectInfo InspectProject(string file, string projectFile);
}

/// <summary>Supplies the module-specific initial configuration for a new .ysak project.</summary>
public interface IProjectTemplate
{
    string Module { get; }
    string Title { get; }
    string Description { get; }
    IReadOnlyList<ProjectTaskInfo> Tasks { get; }
    string CreateYaml(string name, string task);
}

public sealed record ProjectTaskInfo(string Id, string Title);

public sealed record WorkspaceSnapshot(string File, string[] Roots, DomainInfo[] Domains,
    ProjectInfo[] Projects, string[] NestedSolutions);

public sealed record DomainInfo(string Folder, string Name, Dictionary<int, string> Classes);

public sealed record ProjectInfo(string File, string? DomainFolder, string? Task, string? Module,
    int[] ClassIds, string[] Warnings);
