using YoloHelperApp.Services;
using Ysak.Workspaces;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class WorkspaceV3Tests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ysak-workspace-").FullName;
    private readonly WorkspaceService service = new([new TestTemplate()]);
    private string Solution => Path.Combine(folder, "bags.yaskx");
    private sealed class TestTemplate : IProjectTemplate
    {
        public string Module => "example";
        public string Title => "Example";
        public string Description => "Test template";
        public IReadOnlyList<ProjectTaskInfo> Tasks { get; } = [new("obb", "OBB"), new("pose", "Pose")];
        public string CreateYaml(string name, string task) => $"version: 2\ntrain:\n  task: {task}\n";
    }

    [Fact]
    public void WizardPublishesAWholeSolutionUsingTheRequestedTemplate()
    {
        var template = new YoloProjectTemplate();
        var workspaces = new WorkspaceService([template]);
        string file = Path.Combine(folder, "Documents", "YSAK", "новое решение", "bags.yaskx");
        Assert.Equal(new[] { "detect", "obb", "segment", "pose" }, template.Tasks.Select(t => t.Id));
        Assert.All(template.Tasks, task => Assert.False(string.IsNullOrWhiteSpace(task.Title)));
        var saved = WorkspaceProjectCreator.Create(workspaces, file, "Мешки", new() { [2] = "text", [0] = "bag" },
            "Обучение", "obb", template.Module);
        Assert.Equal(file, saved.File);
        var project = Assert.Single(saved.Projects);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(file)!, "Мешки", "Обучение", "Обучение.ysak"), project.File);
        Assert.Equal([0, 2], project.ClassIds);
        Assert.Empty(project.Warnings);
        Assert.Equal("yolo11n-obb.pt", new ProjectService().LoadProjectFile(project.File).Train.ModelName);
        Assert.Throws<IOException>(() => WorkspaceProjectCreator.Create(workspaces, file, "Other", new() { [1] = "other" },
            "Different", "pose", template.Module));
        Assert.Equal(project.File, Assert.Single(workspaces.InspectSolution(file).Projects).File);
    }

    [Fact]
    public void FailedWizardLeavesNoFolderOrStagedSolution()
    {
        string file = Path.Combine(folder, "new", "bags.yaskx");
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, "bags", new() { [0] = "bag" },
            "example", "unknown-task", "example"));
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, "../sibling", new() { [0] = "bag" },
            "example", "obb", "example"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Theory]
    [InlineData("solutions", ".git", "trial")]
    [InlineData("solutions", "bags", ".ysak-staging")]
    [InlineData("solutions", ".ysak-staging-partial", "trial")]
    [InlineData("solutions", "bags", ".ysak-jobs")]
    [InlineData("solutions", "inner/.git", "trial")]
    [InlineData(".git/inner", "bags", "trial")]
    [InlineData(".ysak-staging-partial/inner", "bags", "trial")]
    public void WizardRejectsReservedPathsBeforeCreatingDirectories(string parent, string domain, string project)
    {
        string file = Path.Combine(folder, parent, "new", "bags.yaskx");
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, domain, new() { [0] = "bag" },
            project, "obb", "example"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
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
