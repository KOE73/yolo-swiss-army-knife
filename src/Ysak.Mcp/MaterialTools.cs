using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Application;
using Ysak.Materials;
using Ysak.Workspaces;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class MaterialTools(IMaterialService materials, IWorkspaceService workspaces, DatasetWorkflow workflow)
{
    [McpServerTool, Description("Describe a material folder in place. One folder has one annotation task. Set overwrite explicitly to update it.")]
    public MaterialFolder DescribeMaterial(string folder, MaterialDescription description, bool overwrite = false)
        => materials.WriteDescription(folder, description, overwrite);

    [McpServerTool, Description("Discover material descriptions under the roots of a solution, including free-text comments and attributes.")]
    public IReadOnlyList<MaterialFolder> ListMaterials(string solutionFile)
        => materials.Discover(workspaces.InspectSolution(solutionFile).Roots);

    [McpServerTool, Description("Check source folders against a project's task and semantic classes, and explain mismatches.")]
    public IReadOnlyList<MaterialCandidate> MatchMaterials(string solutionFile, string projectFile)
        => workflow.Candidates(solutionFile, projectFile);

    [McpServerTool, Description("Read image/annotation pairs in a described folder. Offset and limit page the results.")]
    public IEnumerable<MaterialPair> ListMaterialPairs(string folder, int offset = 0, int limit = 50)
    {
        if (offset < 0 || limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        return materials.ReadPairs(folder).Skip(offset).Take(limit).ToArray();
    }
}
