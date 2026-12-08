using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Jobs;
using Ysak.Workspaces;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class AugmentationTools(IWorkspaceService workspaces, IParameterProfiles profiles)
{
    [McpServerTool, Description("Save an immutable version of a project's named augmentation profile. Supply module parameter names and values.")]
    public ParameterProfile SaveAugmentation(string solutionFile, string projectFile, string name,
        Dictionary<string,string> parameters)
        => profiles.Save(workspaces.InspectProject(solutionFile, projectFile).File, name, parameters);

    [McpServerTool, Description("List saved augmentation profile versions, including the exact parameters used for training.")]
    public ParameterProfile[] ListAugmentations(string solutionFile, string projectFile)
        => profiles.List(workspaces.InspectProject(solutionFile, projectFile).File).ToArray();
}
