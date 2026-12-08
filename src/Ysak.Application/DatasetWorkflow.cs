using Ysak.Datasets;
using Ysak.Materials;
using Ysak.Workspaces;

namespace Ysak.Application;

public sealed record MaterialCandidate(MaterialFolder Source, MaterialMatch Match);
public sealed record DatasetBuildReport(DatasetVersion Version, string[] Warnings);

public sealed class DatasetWorkflow(IWorkspaceService workspaces, IMaterialService materials, IDatasetBuilder datasets)
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private (WorkspaceSnapshot Solution, ProjectInfo Project, Dictionary<int, string> Classes)
        Resolve(string solutionFile, string projectFile)
    {
        var solution = workspaces.InspectSolution(solutionFile);
        var project = workspaces.InspectProject(solution.File, projectFile);
        var domain = solution.Domains.SingleOrDefault(domain => Paths.Equals(domain.Folder, project.DomainFolder))
            ?? throw new InvalidDataException("Project needs a domain and workspace settings.");
        if (project.Task is null || project.Module is null || project.ClassIds.Length == 0)
            throw new InvalidDataException("Project task, module and selected classes must be defined.");
        return (solution, project, project.ClassIds.ToDictionary(id => id, id => domain.Classes[id]));
    }

    public IReadOnlyList<MaterialCandidate> Candidates(string solutionFile, string projectFile)
    {
        var (solution, project, classes) = Resolve(solutionFile, projectFile);
        return materials.Discover(solution.Roots).Select(source =>
            new MaterialCandidate(source, materials.CheckCompatibility(source, project.Task!, classes))).ToArray();
    }

    public DatasetBuildReport Build(string solutionFile, string projectFile, string[] folders, int count, int seed,
        int trainPercent, int valPercent, int testPercent, DatasetMode mode, string? baseVersion,
        int[]? keypointShape, CancellationToken cancellationToken)
    {
        var (solution, project, classes) = Resolve(solutionFile, projectFile);
        if (folders.Length == 0) throw new ArgumentException("Select at least one material folder.");
        var known = materials.Discover(solution.Roots).ToDictionary(item => item.Folder, Paths);
        var inputs = new List<DatasetInput>();
        var warnings = new List<string>(project.Warnings);
        foreach (var path in folders.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Distinct(Paths))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!known.TryGetValue(path, out var source))
                throw new InvalidDataException($"Material folder outside the discovered registry: {path}");
            var match = materials.CheckCompatibility(source, project.Task!, classes);
            if (!match.Compatible)
                throw new InvalidDataException($"{path}: {string.Join(", ", match.Errors)}");
            warnings.AddRange(match.Warnings.Select(warning => $"{path}: {warning}"));
            var pairs = materials.ReadPairs(path);
            if (pairs.Any(pair => pair.Group is null))
                warnings.Add($"{path}: all samples without explicit grouping share one split group for this folder.");
            inputs.AddRange(pairs.Select(pair => new DatasetInput(pair.ImagePath, pair.LabelPath,
                pair.Group is { Length: > 0 } group ? "group:" + group : "folder:" + path, source.Description.Classes)));
        }
        var request = new DatasetRequest(Path.GetDirectoryName(project.File)!, project.Task!, project.Module!,
            classes, inputs, count, seed, trainPercent, valPercent, testPercent, mode, baseVersion, keypointShape);
        return new(datasets.Build(request, cancellationToken), warnings.Distinct().ToArray());
    }
}
