using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Workspaces;

namespace Ysak.Application;

public sealed class JobWorkflow(IWorkspaceService workspaces, IDatasetCatalog datasets, IJobQueue queue, IParameterProfiles profiles)
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public DatasetVersion[] ListVersions(string solutionFile, string projectFile)
    {
        var project = RequireBinding(solutionFile, projectFile);
        return datasets.List(Path.GetDirectoryName(project.File)!, project.Task!);
    }

    public JobInfo Enqueue(string solutionFile, string projectFile, string operation, string version,
        string weights, Dictionary<string,string> parameters, string? parentJobId, string? augmentationVersion = null)
    {
        var project = RequireBinding(solutionFile, projectFile);
        var dataset = datasets.Get(Path.GetDirectoryName(project.File)!, project.Task!, version);
        var captured = new Dictionary<string,string>(parameters, StringComparer.Ordinal);
        if (augmentationVersion is not null)
        {
            var profile = profiles.Get(project.File, augmentationVersion);
            foreach (var (name, value) in profile.Parameters)
                if (!captured.TryAdd(name, value))
                    throw new ArgumentException($"Parameter conflicts with augmentation profile: {name}.");
        }
        // Hashing the dataset can take time. Use one fresh workspace snapshot for both the project selection and the class names.
        var workspace = workspaces.InspectSolution(solutionFile);
        var current = workspace.Projects.SingleOrDefault(p => Paths.Equals(p.File, project.File));
        var domain = workspace.Domains.SingleOrDefault(d => Paths.Equals(d.Folder, current?.DomainFolder));
        if (current?.Module is null || domain is null || current.Task != project.Task || current.Module != dataset.Module ||
            !MatchesClasses(current, domain, dataset.Classes))
            throw new InvalidDataException("The dataset version does not match the current project module and classes. Build a new dataset version.");
        return queue.Enqueue(JobPaths.QueueFolder(solutionFile), new JobRequest(current.Module, operation, project.File,
            dataset.ManifestPath, weights, parentJobId, captured, augmentationVersion));
    }

    private static bool MatchesClasses(ProjectInfo project, DomainInfo domain, Dictionary<int, string>? frozen) =>
        frozen is { Count: > 0 } && project.ClassIds.Length == frozen.Count && project.ClassIds.All(id =>
            frozen.TryGetValue(id, out var name) && domain.Classes.TryGetValue(id, out var current) && name == current);

    private ProjectInfo RequireBinding(string solutionFile, string projectFile)
    {
        var project = workspaces.InspectProject(solutionFile, projectFile);
        if (project.DomainFolder is null || project.ClassIds.Length == 0 || project.Task is null || project.Module is null)
            throw new InvalidDataException("Select a domain and classes for a registered project before using dataset versions.");
        return project;
    }
}
