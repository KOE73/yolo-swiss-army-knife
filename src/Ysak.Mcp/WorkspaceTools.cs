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

    [McpServerTool, Description("Create a named single-task project in a domain. A subset of domain classes produces a warning.")]
    public WorkspaceSnapshot CreateProject(string file, string domainFolder, string name, string task,
        string module, int[] classIds) => workspaces.CreateProject(file, domainFolder, name, task, module, classIds);

    [McpServerTool, Description("Inspect a project and its domain warnings.")]
    public ProjectInfo InspectProject(string file, string projectFile) => workspaces.InspectProject(file, projectFile);
}
