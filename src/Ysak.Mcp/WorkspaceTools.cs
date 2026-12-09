using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Workspaces;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class WorkspaceTools(IWorkspaceService workspaces)
{
    [McpServerTool, Description("Create a solution at a new absolute .yaskx file.")]
    public WorkspaceSnapshot CreateSolution(string file) => workspaces.CreateSolution(file);

    [McpServerTool, Description("List material roots, recursively discovered domains, projects and nested solution boundaries.")]
    public WorkspaceSnapshot InspectSolution(string file) => workspaces.InspectSolution(file);

    [McpServerTool, Description("Register a material search root for the solution.")]
    public WorkspaceSnapshot AddMaterialRoot(string file, string root) => workspaces.AddRoot(file, root);

    [McpServerTool, Description("Create a domain folder with its own semantic class dictionary.")]
    public WorkspaceSnapshot CreateDomain(string file, string folder, string name, Dictionary<int,string> classes)
        => workspaces.CreateDomain(file, folder, name, classes);

    [McpServerTool, Description("Create a named single-task project. Assign a domain after reviewing its annotated materials.")]
    public WorkspaceSnapshot CreateProject(string file, string name, string task, string module)
        => workspaces.CreateUnconfiguredProject(file, name, task, module);

    [McpServerTool, Description("Assign a reviewed domain and class IDs to an existing project without moving its files. A subset produces a warning.")]
    public WorkspaceSnapshot BindProject(string file, string projectFile, string domainFolder, int[] classIds)
        => workspaces.BindProject(file, projectFile, domainFolder, classIds);

    [McpServerTool, Description("Create and assign a domain based on a reviewed material dictionary. The IDs select which classes the project uses.")]
    public WorkspaceSnapshot CreateProjectDomain(string file, string projectFile, string name,
        Dictionary<int, string> classes, int[] classIds)
        => workspaces.CreateProjectDomain(file, projectFile, name, classes, classIds);

    [McpServerTool, Description("Inspect a project and its domain warnings.")]
    public ProjectInfo InspectProject(string file, string projectFile) => workspaces.InspectProject(file, projectFile);
}
