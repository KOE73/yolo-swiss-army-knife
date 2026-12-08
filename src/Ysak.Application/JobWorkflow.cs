using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Workspaces;

namespace Ysak.Application;

public sealed class JobWorkflow(IWorkspaceService workspaces, IDatasetCatalog datasets, IJobQueue queue, IParameterProfiles profiles)
{
    public DatasetVersion[] ListVersions(string solutionFile, string projectFile)
    {
        var project = workspaces.InspectProject(solutionFile, projectFile);
        if (project.Task is null || project.Module is null)
            throw new InvalidDataException("Project needs a task and module registration.");
        return datasets.List(Path.GetDirectoryName(project.File)!, project.Task);
    }

    public JobInfo Enqueue(string solutionFile, string projectFile, string operation, string version,
        string weights, Dictionary<string,string> parameters, string? parentJobId, string? augmentationVersion = null)
    {
        var project = workspaces.InspectProject(solutionFile, projectFile);
        if (project.Task is null || project.Module is null)
            throw new InvalidDataException("Project needs a task and module registration.");
        var dataset = datasets.Get(Path.GetDirectoryName(project.File)!, project.Task, version);
        var captured = new Dictionary<string,string>(parameters, StringComparer.Ordinal);
        if (augmentationVersion is not null)
        {
            var profile = profiles.Get(project.File, augmentationVersion);
            foreach (var (name, value) in profile.Parameters)
                if (!captured.TryAdd(name, value))
                    throw new ArgumentException($"Parameter conflicts with augmentation profile: {name}.");
        }
        return queue.Enqueue(JobPaths.QueueFolder(solutionFile), new JobRequest(project.Module, operation, project.File,
            dataset.ManifestPath, weights, parentJobId, captured, augmentationVersion));
    }
}
