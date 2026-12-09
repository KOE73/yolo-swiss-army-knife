using Ysak.Materials;
using Ysak.Preview;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class MaterialsV3Tests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ysak-material-").FullName;
    private readonly IMaterialService service = new MaterialService();
    private readonly Dictionary<int, string> classes = new() { [0] = "class-A", [2] = "class-B" };

    [Fact]
    public void OverlappingSearchRootsYieldOneDescriptionWithBothKindsOfMetadata()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "camera")).FullName;
        var source = new MaterialDescription("obb", classes, "Direct and tilted views.", Attributes: new() { ["angle"] = "mixed" });
        service.WriteDescription(folder, source);
        var found = Assert.Single(service.Discover([root, folder]));
        Assert.Equal(folder, found.Folder);
        Assert.Equal("mixed", found.Description.Attributes!["angle"]);
        Assert.Equal(source.Comment, found.Description.Comment);
        Assert.Throws<IOException>(() => service.WriteDescription(folder, source with { Comment = "Different" }));
        Assert.Equal(source.Comment, service.ReadDescription(folder).Description.Comment);
        service.WriteDescription(folder, source with { Comment = "Reviewed" }, overwrite: true);
        Assert.Equal("Reviewed", service.ReadDescription(folder).Description.Comment);
    }

    [Fact]
    public void SelectionChecksTaskCoverageAndMapsByName()
    {
        var source = new MaterialFolder(root, new("obb", classes, "Both target classes annotated."));
        var subset = service.CheckCompatibility(source, "obb", new Dictionary<int, string> { [5] = "class-B" });
        Assert.True(subset.Compatible);
        Assert.NotEmpty(subset.Warnings);
        Assert.Equal(5, subset.SourceToProject[2]);
        Assert.False(subset.SourceToProject.ContainsKey(0));
        Assert.False(service.CheckCompatibility(source, "pose", classes).Compatible);
        Assert.False(service.CheckCompatibility(source, "obb", new Dictionary<int, string> { [2] = "class-C" }).Compatible);
    }

    [Fact]
    public void PairDiscoveryUsesExplicitPathsAndGroupingAndRejectsMissingLabels()
    {
        var images = Directory.CreateDirectory(Path.Combine(root, "Images")).FullName;
        var labels = Directory.CreateDirectory(Path.Combine(root, "labels")).FullName;
        service.WriteDescription(root, new("obb", classes, "Views from the same sequence share an ID.", "Images", "labels", GroupByStemRegex: @"^(?<group>seq\d+)_"));
        foreach (var stem in new[] { "seq07_left", "seq07_top" })
        {
            File.WriteAllBytes(Path.Combine(images, stem + ".jpg"), []);
            File.WriteAllText(Path.Combine(labels, stem + ".txt"), "");
        }
        var pairs = service.ReadPairs(root);
        Assert.Equal(2, pairs.Count);
        Assert.All(pairs, p => Assert.Equal("seq07", p.Group));
        File.Delete(pairs[0].LabelPath);
        Assert.Throws<FileNotFoundException>(() => service.ReadPairs(root));
    }

    [Fact]
    public void EscapeFromMaterialDirectoryIsRejectedBeforeWriting()
    {
        Assert.Throws<InvalidDataException>(() => service.WriteDescription(root, new("obb", classes, "Source", Images: "..")));
        Assert.False(File.Exists(Path.Combine(root, MaterialService.DescriptorFileName)));
    }

    [Fact]
    public void DescriptorRejectsConflictingDeclarationsForOneClassId()
    {
        File.WriteAllText(Path.Combine(root, MaterialService.DescriptorFileName),
            """{"task":"obb","classes":{"2":"class-A","2":"class-B"},"comment":"Source"}""");
        Assert.Throws<InvalidDataException>(() => service.ReadDescription(root));
    }

    [Theory]
    [InlineData("detect", "2 0.5 0.5 0.5 0.5", 0.25, 0.25)]
    [InlineData("obb", "2 0.3 0.2 0.8 0.3 0.7 0.8 0.2 0.7", 0.3, 0.2)]
    public void OverlayUsesDeclaredClassesAndNormalizedImageCoordinates(string task, string row, double x, double y)
    {
        IAnnotationOverlayProvider provider = task == "obb" ? new YoloObbOverlayProvider() : new YoloDetectOverlayProvider();
        var image = Path.Combine(root, "image.jpg");
        var label = Path.Combine(root, "image.txt");
        File.WriteAllBytes(image, []);
        File.WriteAllText(label, row);
        var polygon = Assert.Single(provider.Read(image, label, classes).Polygons);
        Assert.Equal("class-B", polygon.ClassName);
        Assert.Equal(4, polygon.Points.Count);
        Assert.Equal(new AnnotationPoint(x, y), polygon.Points[0]);
        File.WriteAllText(label, row.Replace("0.", "NaN."));
        Assert.Throws<InvalidDataException>(() => provider.Read(image, label, classes));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void SegmentPreservesAllPolygonVertices()
    {
        var image = Path.Combine(root, "sample.png");
        var label = Path.Combine(root, "sample.txt");
        File.WriteAllBytes(image, []);
        File.WriteAllText(label, "2 .1 .2 .3 .4 .7 .8 .5 .6 .9 .1");
        var provider = new YoloSegmentOverlayProvider();
        var polygon = Assert.Single(provider.Read(image, label, classes).Polygons);
        Assert.Equal(5, polygon.Points.Count);
        Assert.Equal(new AnnotationPoint(.9, .1), polygon.Points[^1]);
        File.WriteAllText(label, "2 .1 .2 .3 .4");
        Assert.Throws<InvalidDataException>(() => provider.Read(image, label, classes));
    }

    [Fact]
    public void RenderReportsWhetherTheRenderedFrameContainsAnnotations()
    {
        service.WriteDescription(root, new("segment", classes, "Sequence"));
        string image = Path.Combine(root, "sample.png"), label = Path.Combine(root, "sample.txt");
        using (var bitmap = new SkiaSharp.SKBitmap(24, 24))
        {
            bitmap.Erase(SkiaSharp.SKColors.White);
            using var frame = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = frame.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(image, data.ToArray());
        }
        var preview = new MaterialPreview(service, [new YoloSegmentOverlayProvider()]);
        File.WriteAllText(label, "");
        var empty = preview.Render(root, "sample", out bool annotated);
        Assert.False(annotated);
        Assert.NotEmpty(empty);
        File.WriteAllText(label, "2 .1 .1 .8 .1 .8 .8");
        var marked = preview.Render(root, "sample", out annotated);
        Assert.True(annotated);
        Assert.False(marked.SequenceEqual(empty));
    }

    [Theory]
    [InlineData("[3,2]", "0 0 .3 .4 .7 .8", null)]
    [InlineData("[2,3]", "0 0 0 .7 .8 2", 2)]
    public void PoseUsesDeclaredShapeEvenWhenFieldCountsMatch(string shape, string points, int? visibility)
    {
        var image = Path.Combine(root, "sample.png");
        var label = Path.Combine(root, "sample.txt");
        File.WriteAllBytes(image, []);
        File.WriteAllText(label, "2 .5 .5 .8 .8 " + points);
        var provider = new YoloPoseOverlayProvider();
        Assert.Throws<InvalidDataException>(() => provider.Read(image, label, classes));
        var attributes = new Dictionary<string, string> { ["kpt_shape"] = shape };
        var polygon = Assert.Single(provider.Read(image, label, classes, attributes).Polygons);
        Assert.Equal(new AnnotationPoint(.7, .8), polygon.Keypoints[^1].Point);
        Assert.Equal(visibility, polygon.Keypoints[^1].Visibility);
        File.WriteAllText(label, "2 .5 .5 .8 .8 0 0 0 .7 .8 7");
        Assert.Throws<InvalidDataException>(() => provider.Read(image, label, classes, attributes));
    }
}
