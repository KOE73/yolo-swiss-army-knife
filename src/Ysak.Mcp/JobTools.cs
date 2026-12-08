using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Application;
using Ysak.Datasets;
using Ysak.Jobs;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class JobTools(JobWorkflow workflow, IJobQueue jobs)
{
    [McpServerTool, Description("List immutable dataset versions in a project's task folder with their manifest paths and domain-to-network class maps.")]
    public DatasetVersion[] ListDatasetVersions(string solutionFile, string projectFile)
        => workflow.ListVersions(solutionFile, projectFile);

    [McpServerTool, Description("Queue an independent train/finetune job. Supply a published dataset version ID, existing weights file and module parameters. Use parentJobId for a previous completed training result.")]
    public JobInfo EnqueueTraining(string solutionFile, string projectFile, string version, string weights,
        Dictionary<string,string> parameters, string? parentJobId = null, string? augmentationVersion = null)
        => workflow.Enqueue(solutionFile, projectFile, "train", version, weights, parameters, parentJobId, augmentationVersion);

    [McpServerTool, Description("Queue ONNX export from trained weights, retaining the source dataset and lineage in the job record.")]
    public JobInfo EnqueueExport(string solutionFile, string projectFile, string version, string weights,
        Dictionary<string,string> parameters, string? parentJobId = null)
        => workflow.Enqueue(solutionFile, projectFile, "export", version, weights, parameters, parentJobId);

    [McpServerTool, Description("List the solution's queue, status, results, metrics and parent job references.")]
    public JobInfo[] ListJobs(string solutionFile) => jobs.List(JobPaths.QueueFolder(solutionFile));
}
