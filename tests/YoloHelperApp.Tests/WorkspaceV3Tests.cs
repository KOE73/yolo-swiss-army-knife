using YoloHelperApp.Services;
using Ysak.Workspaces;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class WorkspaceV3Tests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ysak-workspace-").FullName;
    private readonly WorkspaceService service = new([new TestTemplate()]);
    private string Solution => Path.Combine(folder, "Alpha.yaskx");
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
        string file = Path.Combine(folder, "Documents", "YSAK", "новое решение", "Alpha.yaskx");
        Assert.Equal(new[] { "detect", "obb", "segment", "pose" }, template.Tasks.Select(t => t.Id));
        Assert.All(template.Tasks, task => Assert.False(string.IsNullOrWhiteSpace(task.Title)));
        var saved = WorkspaceProjectCreator.Create(workspaces, file, "Альфа", new() { [2] = "Beta", [0] = "Alpha" },
            "Обучение", "obb", template.Module);
        Assert.Equal(file, saved.File);
        var project = Assert.Single(saved.Projects);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(file)!, "Альфа", "Обучение", "Обучение.ysak"), project.File);
        Assert.Equal([0, 2], project.ClassIds);
        Assert.Empty(project.Warnings);
        Assert.Equal("yolo11n-obb.pt", new ProjectService().LoadProjectFile(project.File).Train.ModelName);
        Assert.Throws<IOException>(() => WorkspaceProjectCreator.Create(workspaces, file, "Other", new() { [1] = "other" },
            "Different", "pose", template.Module));
        Assert.Equal(project.File, Assert.Single(workspaces.InspectSolution(file).Projects).File);
    }

    [Fact]
    public void WizardSavesADraftAndBindsItInPlaceToAnExistingDomain()
    {
        string file = Path.Combine(folder, "New", "Alpha.yaskx");
        var snapshot = WorkspaceProjectCreator.Create(service, file, "trial", "obb", "example");
        Assert.Empty(snapshot.Domains);
        var draft = Assert.Single(snapshot.Projects);
        Assert.Equal(Path.Combine(folder, "New", "trial", "trial.ysak"), draft.File);
        Assert.Equal("obb", draft.Task);
        Assert.Equal("example", draft.Module);
        Assert.Null(draft.DomainFolder);
        Assert.Empty(draft.ClassIds);
        string yaml = File.ReadAllText(draft.File);
        var workflow = new Ysak.Application.DatasetWorkflow(service, new Ysak.Materials.MaterialService(), new Ysak.Datasets.DatasetBuilder([]));
        Assert.Throws<InvalidDataException>(() => workflow.Candidates(file, draft.File));
        var domain = Assert.Single(service.CreateDomain(file, "materials-domain", "Alpha", new() { [0] = "Alpha", [2] = "Beta" }).Domains);
        Assert.Throws<ArgumentException>(() => service.BindProject(file, draft.File, domain.Folder, [3]));
        Assert.Null(service.InspectProject(file, draft.File).DomainFolder);
        var bound = Assert.Single(service.BindProject(file, draft.File, domain.Folder, [2]).Projects);
        Assert.Equal(draft.File, bound.File);
        Assert.Equal(yaml, File.ReadAllText(bound.File));
        Assert.Equal(domain.Folder, bound.DomainFolder);
        Assert.Equal([2], bound.ClassIds);
        Assert.Contains("WARNING", Assert.Single(bound.Warnings));
        Assert.Empty(workflow.Candidates(file, draft.File));
    }

    [Fact]
    public void StandaloneProjectCanAcquireANewDomainWhenItsModuleIsUnambiguous()
    {
        service.CreateSolution(Solution);
        string file = Path.Combine(folder, "original.ysak");
        File.WriteAllText(file, "version: 2\ntrain:\n  task: obb\n");
        var ambiguous = new WorkspaceService([new TestTemplate(), new YoloProjectTemplate()]);
        Assert.Throws<InvalidDataException>(() => ambiguous.CreateProjectDomain(Solution, file, "Alpha", new() { [0] = "Alpha" }, [0]));
        Assert.Empty(service.InspectSolution(Solution).Domains);
        Assert.False(File.Exists(file + ".workspace.json"));
        var result = service.CreateProjectDomain(Solution, file, "Alpha", new() { [0] = "Alpha" }, [0]);
        var bound = Assert.Single(result.Projects);
        Assert.Equal(Assert.Single(result.Domains).Folder, bound.DomainFolder);
        Assert.Equal("example", bound.Module);
        Assert.Equal(file, bound.File);
        Assert.Equal([0], bound.ClassIds);
    }

    [Fact]
    public void FailedBindingPublicationRollsBackOnlyTheNewDomain()
    {
        service.CreateSolution(Solution);
        service.CreateDomain(Solution, "prior", "Prior", new() { [1] = "Beta" });
        string file = Path.Combine(folder, "original.ysak");
        File.WriteAllText(file, "task: obb\n");
        // A directory occupying the sidecar path causes the final rename to fail on any filesystem.
        Directory.CreateDirectory(file + ".workspace.json");
        Assert.ThrowsAny<IOException>(() => service.CreateProjectDomain(Solution, file, "Alpha", new() { [0] = "Alpha" }, [0]));
        Assert.Equal("Prior", Assert.Single(service.InspectSolution(Solution).Domains).Name);
        Assert.False(Directory.Exists(Path.Combine(folder, "Alpha")));
        Assert.True(Directory.Exists(file + ".workspace.json"));
        Assert.Equal("task: obb\n", File.ReadAllText(file));
    }

    [Fact]
    public void FailedWizardLeavesNoFolderOrStagedSolution()
    {
        string file = Path.Combine(folder, "new", "Alpha.yaskx");
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, "Alpha", new() { [0] = "Alpha" },
            "example", "unknown-task", "example"));
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, "../sibling", new() { [0] = "Alpha" },
            "example", "obb", "example"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Theory]
    [InlineData("solutions", ".git", "trial")]
    [InlineData("solutions", "Alpha", ".ysak-staging")]
    [InlineData("solutions", ".ysak-staging-partial", "trial")]
    [InlineData("solutions", "Alpha", ".ysak-jobs")]
    [InlineData("solutions", "inner/.git", "trial")]
    [InlineData(".git/inner", "Alpha", "trial")]
    [InlineData(".ysak-staging-partial/inner", "Alpha", "trial")]
    public void WizardRejectsReservedPathsBeforeCreatingDirectories(string parent, string domain, string project)
    {
        string file = Path.Combine(folder, parent, "new", "Alpha.yaskx");
        Assert.Throws<ArgumentException>(() => WorkspaceProjectCreator.Create(service, file, domain, new() { [0] = "Alpha" },
            project, "obb", "example"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public void DomainClassSelectionSurvivesDesktopSave()
    {
        service.CreateSolution(Solution);
        service.CreateDomain(Solution, "domain", "Alpha", new() { [0] = "Alpha", [2] = "Beta" });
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
        service.CreateDomain(nested, "Alpha", "Alpha", new() { [0] = "Alpha" });
        var inner = Assert.Single(service.CreateProject(nested, "Alpha", "v1", "pose", "example", [0]).Projects);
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
        service.CreateDomain(Solution, "domain", "Alpha", new() { [0] = "Alpha" });
        var project = Assert.Single(service.CreateProject(Solution, "domain", "test", "obb", "example", [0]).Projects);
        foreach (string excluded in new[] { Path.Combine(folder, ".ysak-jobs"), Path.Combine(Path.GetDirectoryName(project.File)!, "datasets") })
        {
            Directory.CreateDirectory(excluded);
            File.WriteAllText(Path.Combine(excluded, "old-copy.ysak"), "version: 2");
        }
        Assert.Equal(project.File, Assert.Single(service.InspectSolution(Solution).Projects).File);
    }
}
