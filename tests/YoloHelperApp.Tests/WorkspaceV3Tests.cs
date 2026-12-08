using YoloHelperApp.Services;
using Ysak.Workspaces;

namespace YoloHelperApp.Tests;

public sealed class WorkspaceV3Tests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ysak-workspace-").FullName;
    private readonly WorkspaceService service = new([new TestTemplate()]);
    private string Solution => Path.Combine(folder, "bags.yaskx");
    private sealed class TestTemplate : IProjectTemplate
    {
        public string Module => "example";
        public string CreateYaml(string name, string task) => $"version: 2\ntrain:\n  task: {task}\n";
    }

    [Fact]
    public void DomainClassSelectionSurvivesDesktopSave()
    {
        service.CreateSolution(Solution);
        service.CreateDomain(Solution, "domain", "Bags", new() { [0] = "bag", [2] = "text" });
        var project = Assert.Single(service.CreateProject(Solution, "domain", "trial", "obb", "example", [2]).Projects);
        Assert.Contains("WARNING", Assert.Single(project.Warnings));
        var desktop = new ProjectService();
        Assert.Equal("obb", desktop.LoadProjectFile(project.File).Train.Task);
        desktop.Save();
        var reloaded = service.InspectProject(Solution, project.File);
        Assert.Equal("example", reloaded.Module);
        Assert.Equal([2], reloaded.ClassIds);
        Assert.Throws<ArgumentException>(() => service.CreateProject(Solution, "domain", "other", "obb", "example", [3]));
        Assert.Throws<ArgumentException>(() => service.CreateProject(Solution, "domain", "../escape", "obb", "example", [0]));
        Assert.Throws<ArgumentException>(() => service.CreateProject(Solution, "domain", "other", "obb", "unregistered", [0]));
        Assert.Throws<IOException>(() => service.CreateProject(Solution, "domain", "trial", "obb", "example", [0, 2]));
    }

    [Fact]
    public void DiscoveryHonorsNestedWorkspaceBoundaryAndIncludesStandaloneProjects()
    {
        service.CreateSolution(Solution);
        string nested = Path.Combine(folder, "child", "anatomy.yaskx");
        service.CreateSolution(nested);
        service.CreateDomain(nested, "bags", "Bags", new() { [0] = "bag" });
        var inner = Assert.Single(service.CreateProject(nested, "bags", "v1", "pose", "example", [0]).Projects);
        Assert.Empty(inner.Warnings);
        string old = Path.Combine(folder, "old.ysak");
        File.WriteAllText(old, "task: detect\n");
        var view = service.InspectSolution(Solution);
        Assert.Equal(nested, Assert.Single(view.NestedSolutions));
        Assert.Equal(old, Assert.Single(view.Projects).File);
        Assert.Throws<IOException>(() => service.InspectProject(Solution, inner.File));
    }

    [Fact]
    public async Task ConcurrentRegistryUpdatesRetainAllRoots()
    {
        service.CreateSolution(Solution);
        string[] roots = Enumerable.Range(0, 8).Select(i => Directory.CreateDirectory(Path.Combine(folder, $"materials-{i}")).FullName).ToArray();
        await Task.WhenAll(roots.Select(root => Task.Run(() => new WorkspaceService().AddRoot(Solution, root))));
        Assert.Equal(roots.Order(), service.AddRoot(Solution, roots[0]).Roots.Order());
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void DiscoverySkipsGeneratedDatasetsAndWorkerArtifacts()
    {
        service.CreateSolution(Solution);
        service.CreateDomain(Solution, "domain", "Bags", new() { [0] = "bag" });
        var project = Assert.Single(service.CreateProject(Solution, "domain", "test", "obb", "example", [0]).Projects);
        foreach (string excluded in new[] { Path.Combine(folder, ".ysak-jobs"), Path.Combine(Path.GetDirectoryName(project.File)!, "datasets") })
        {
            Directory.CreateDirectory(excluded);
            File.WriteAllText(Path.Combine(excluded, "old-copy.ysak"), "version: 2");
        }
        Assert.Equal(project.File, Assert.Single(service.InspectSolution(Solution).Projects).File);
    }
}
