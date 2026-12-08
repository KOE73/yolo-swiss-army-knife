using Ysak.Materials;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class MaterialsV3Tests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ysak-material-").FullName;
    private readonly IMaterialService service = new MaterialService();
    private readonly Dictionary<int, string> classes = new() { [0] = "bag", [2] = "text" };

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
        var subset = service.CheckCompatibility(source, "obb", new Dictionary<int, string> { [5] = "text" });
        Assert.True(subset.Compatible);
        Assert.NotEmpty(subset.Warnings);
        Assert.Equal(5, subset.SourceToProject[2]);
        Assert.False(subset.SourceToProject.ContainsKey(0));
        Assert.False(service.CheckCompatibility(source, "pose", classes).Compatible);
        Assert.False(service.CheckCompatibility(source, "obb", new Dictionary<int, string> { [2] = "brand" }).Compatible);
    }

    [Fact]
    public void PairDiscoveryUsesExplicitPathsAndGroupingAndRejectsMissingLabels()
    {
        var images = Directory.CreateDirectory(Path.Combine(root, "Images")).FullName;
        var labels = Directory.CreateDirectory(Path.Combine(root, "labels")).FullName;
        service.WriteDescription(root, new("obb", classes, "Both views of each bag share an ID.", "Images", "labels", GroupByStemRegex: @"^(?<group>bag\d+)_"));
        foreach (var stem in new[] { "bag07_left", "bag07_top" })
        {
            File.WriteAllBytes(Path.Combine(images, stem + ".jpg"), []);
            File.WriteAllText(Path.Combine(labels, stem + ".txt"), "");
        }
        var pairs = service.ReadPairs(root);
        Assert.Equal(2, pairs.Count);
        Assert.All(pairs, p => Assert.Equal("bag07", p.Group));
        File.Delete(pairs[0].LabelPath);
        Assert.Throws<FileNotFoundException>(() => service.ReadPairs(root));
    }

    [Fact]
    public void EscapeFromMaterialDirectoryIsRejectedBeforeWriting()
    {
        Assert.Throws<InvalidDataException>(() => service.WriteDescription(root, new("obb", classes, "Bag", Images: "..")));
        Assert.False(File.Exists(Path.Combine(root, MaterialService.DescriptorFileName)));
    }

    [Fact]
    public void DescriptorRejectsConflictingDeclarationsForOneClassId()
    {
        File.WriteAllText(Path.Combine(root, MaterialService.DescriptorFileName),
            """{"task":"obb","classes":{"2":"bag","2":"text"},"comment":"Source"}""");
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
        Assert.Equal("text", polygon.ClassName);
        Assert.Equal(4, polygon.Points.Count);
        Assert.Equal(new AnnotationPoint(x, y), polygon.Points[0]);
        File.WriteAllText(label, row.Replace("0.", "NaN."));
        Assert.Throws<InvalidDataException>(() => provider.Read(image, label, classes));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
