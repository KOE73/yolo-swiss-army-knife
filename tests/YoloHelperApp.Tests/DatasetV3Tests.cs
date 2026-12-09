using System.Text.Json;
using Ysak.Application;
using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Workspaces;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class DatasetV3Tests : IDisposable
{
    // Use the build volume, since the host's ramdisk TEMP may not support hard links.
    private readonly string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "ysak-dataset-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly IDatasetBuilder builder = new DatasetBuilder([new YoloDatasetFormat()]);
    private readonly IDatasetCatalog catalog = new DatasetCatalog([new YoloDatasetFormat()]);

    [Fact]
    public void FrozenVersionsKeepOldSplitsAndMapSourceClassesByMeaning()
    {
        var first = Sample("a", "capture-1");
        var second = Sample("b", "capture-2");
        var request = Request([first, second]);
        var version = builder.Build(request);
        Assert.Equal(version.Id, builder.Build(request with { Inputs = [second, first] }).Id);
        Assert.Equal(0, version.ClassMap[2]);
        var prior = Manifest(version);
        Assert.Equal(2, prior.Items.Select(x => x.Split).Distinct().Count());
        var item = prior.Items.Single(i => i.ImagePath == first.ImagePath);
        string frozenImage = Path.Combine(version.Folder, "images", item.Split, item.ImageHash + ".jpg");
        string frozenLabel = Path.Combine(version.Folder, "labels", item.Split, item.ImageHash + ".txt");
        Assert.StartsWith("0 ", Assert.Single(File.ReadAllLines(frozenLabel)));
        Assert.StartsWith("7 ", File.ReadAllText(first.LabelPath));
        Assert.True(File.GetAttributes(frozenImage).HasFlag(FileAttributes.ReadOnly));
        File.WriteAllText(first.ImagePath, "edited source");
        File.Delete(second.LabelPath);
        Assert.Equal("a", File.ReadAllText(frozenImage));
        Assert.Equal(version.Id, catalog.Get(root, "obb", version.Id).Id);

        var added = Sample("c", "capture-1");
        var next = builder.Build(request with { Inputs = [added], Count = 1, BaseVersion = version.Id, Mode = DatasetMode.Add });
        var all = Manifest(next).Items;
        Assert.Equal(3, all.Count);
        Assert.All(prior.Items, old => Assert.Contains(old, all));
        Assert.Equal(item.Split, all.Single(i => i.ImagePath == added.ImagePath).Split);
        var replacement = builder.Build(request with { Inputs = [added], Count = 1, TrainPercent = 100, ValPercent = 0 });
        Assert.Equal(added.ImagePath, Assert.Single(Manifest(replacement).Items).ImagePath);
        Assert.Equal(3, catalog.List(root, "obb").Length);
    }

    [Fact]
    public void RejectsLeakingGroupsAndConflictingCopiesBeforePublishing()
    {
        var first = Sample("a", "video-42");
        var second = Sample("b", "video-42");
        Assert.Throws<InvalidDataException>(() => builder.Build(Request([first, second])));
        File.Copy(first.ImagePath, second.ImagePath, true);
        Assert.Throws<InvalidDataException>(() => builder.Build(Request([first, second with { Group = "video-43" }])));
        Assert.Empty(catalog.List(root, "obb"));
    }

    [Fact]
    public void CatalogRejectsTamperingAndTraversal()
    {
        var version = builder.Build(Request([Sample("a", "one"), Sample("b", "two")]));
        Assert.Throws<ArgumentException>(() => catalog.Get(root, "obb", "../outside"));
        Assert.Throws<ArgumentException>(() => catalog.List(root, "../pose"));
        File.WriteAllBytes(Path.Combine(version.Folder, "labels", "train.cache"), [1, 2, 3]);
        Assert.Equal(version.Id, catalog.Get(root, "obb", version.Id).Id);
        string addedImage = Path.Combine(version.Folder, "images", "train", "unexpected.jpg");
        File.WriteAllText(addedImage, "new image");
        Assert.Throws<InvalidDataException>(() => catalog.Get(root, "obb", version.Id));
        File.Delete(addedImage);
        File.SetAttributes(version.DataFile, FileAttributes.Normal);
        File.AppendAllText(version.DataFile, "# changed");
        Assert.Throws<InvalidDataException>(() => catalog.Get(root, "obb", version.Id));
    }

    [Fact]
    public void AddRejectsChangedRetainedAnnotationsAndReplaceFreezesANewVersion()
    {
        var first = Sample("a", "capture-a");
        var second = Sample("b", "capture-b");
        var extra = Sample("c", "capture-c");
        var request = Request([first, second]);
        var version = builder.Build(request);
        var add = request with { Count = 1, Mode = DatasetMode.Add, BaseVersion = version.Id, Inputs = [first, extra] };
        Assert.Equal(3, builder.Build(add).Count);
        // The same row now means a different class, despite unchanged source bytes.
        var changedMap = new Dictionary<int, string> { [7] = "alpha", [5] = "beta" };
        File.WriteAllText(first.LabelPath, "7 .1 .1 .3 .1 .3 .3 .1 .3\n");
        var changed = builder.Build(request);
        Assert.NotEqual(version.Id, changed.Id);
        Assert.Throws<InvalidDataException>(() => builder.Build(add));
        Assert.Throws<InvalidDataException>(() => builder.Build(add with
        {
            BaseVersion = changed.Id,
            Inputs = [first with { SourceClasses = changedMap }, extra]
        }));
        Assert.Equal(version.Id, catalog.Get(root, "obb", version.Id).Id);
        Assert.Equal(changed.Id, catalog.Get(root, "obb", changed.Id).Id);
    }

    private DatasetRequest Request(DatasetInput[] items) =>
        new(root, "obb", "yolo", new() { [2] = "beta" }, items, items.Length, 41, 50, 50, 0);

    [Fact]
    public void QueueUsesCurrentModuleAndSelectedClassMeaningsWhileRetainingHistory()
    {
        var workspaces = new WorkspaceService([new YoloProjectTemplate()]);
        var solution = Path.Combine(root, "suite.yaskx");
        workspaces.CreateSolution(solution);
        var project = Assert.Single(workspaces.CreateUnconfiguredProject(solution, "experiment", "obb", "yolo").Projects);
        IDatasetFormat[] formats = [new YoloDatasetFormat(), new AlternateFormat()];
        var build = new DatasetBuilder(formats);
        var queue = new JobQueue([]);
        var jobs = new JobWorkflow(workspaces, new DatasetCatalog(formats), queue, new ParameterProfiles());
        var weights = Path.Combine(root, "seed.pt");
        File.WriteAllText(weights, "model");
        JobInfo Enqueue(string version) => jobs.Enqueue(solution, project.File, "train", version, weights, [], null);

        Assert.Throws<InvalidDataException>(() => jobs.ListVersions(solution, project.File));
        Assert.Throws<InvalidDataException>(() => Enqueue("missing"));
        var request = Request([Sample("a", "one"), Sample("b", "two")]) with { ProjectFolder = Path.GetDirectoryName(project.File)! };
        workspaces.CreateProjectDomain(solution, project.File, "First", request.Classes, [2]);
        var original = build.Build(request);
        var alternate = build.Build(request with { Module = "alternate" });
        Assert.Throws<InvalidDataException>(() => Enqueue(alternate.Id));
        Assert.Equal(original.ManifestPath, Enqueue(original.Id).Request.DatasetManifest);

        var classes = new Dictionary<int, string> { [2] = "alpha" };
        workspaces.CreateProjectDomain(solution, project.File, "Second", classes, [2]);
        Assert.Contains(jobs.ListVersions(solution, project.File), item => item.Id == original.Id);
        Assert.Throws<InvalidDataException>(() => Enqueue(original.Id));
        Assert.Single(queue.List(JobPaths.QueueFolder(solution)));
        var replacement = build.Build(request with { Classes = classes });
        Assert.Equal(replacement.ManifestPath, Enqueue(replacement.Id).Request.DatasetManifest);
    }

    private sealed class AlternateFormat : IDatasetFormat
    {
        public string ModuleId => "alternate";
        public IDatasetLayout CreateLayout(DatasetRequest request) => new YoloDatasetFormat().CreateLayout(request);
    }

    private DatasetInput Sample(string name, string group)
    {
        var image = Path.Combine(root, name + ".jpg");
        var label = Path.Combine(root, name + ".txt");
        File.WriteAllText(image, name);
        File.WriteAllText(label, "7 .1 .1 .3 .1 .3 .3 .1 .3\n5 .1 .1 .3 .1 .3 .3 .1 .3\n");
        return new(image, label, group, new() { [7] = "beta", [5] = "alpha" });
    }

    private static DatasetManifest Manifest(DatasetVersion version) =>
        JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllBytes(version.ManifestPath), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, true);
    }
}
