using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Application;
using Ysak.Datasets;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class DatasetTools(DatasetWorkflow workflow)
{
    [McpServerTool, Description("Select a fresh dataset of count examples and create a new immutable version. Pass absolute material folders and split percentages totalling 100.")]
    public DatasetBuildReport ReplaceDataset(string solutionFile, string projectFile, string[] folders,
        int count, int seed, int trainPercent, int valPercent, int testPercent = 0, int[]? keypointShape = null,
        CancellationToken cancellationToken = default)
        => workflow.Build(solutionFile, projectFile, folders, count, seed, trainPercent, valPercent, testPercent,
            DatasetMode.Replace, null, keypointShape, cancellationToken);

    [McpServerTool, Description("Preserve the base dataset and its split assignments. Select count additional examples into a new immutable version.")]
    public DatasetBuildReport AddToDataset(string solutionFile, string projectFile, string baseVersion,
        string[] folders, int count, int seed, int trainPercent, int valPercent, int testPercent = 0,
        int[]? keypointShape = null, CancellationToken cancellationToken = default)
        => workflow.Build(solutionFile, projectFile, folders, count, seed, trainPercent, valPercent, testPercent,
            DatasetMode.Add, baseVersion, keypointShape, cancellationToken);
}
