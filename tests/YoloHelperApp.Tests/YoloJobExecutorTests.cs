using System.Security.Cryptography;
using System.Text.Json;
using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Yolo;

namespace YoloHelperApp.Tests;

public sealed class YoloJobExecutorTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ysak-yolo jobs ").FullName;

    [Fact]
    public async Task TrainUsesPublishedDataAndSnapshotsWeightsAugmentationAndFinalEpochMetrics()
    {
        var (request, catalog, run) = Fixture("train");
        var runner = new FakeRunner((arguments, folder) =>
        {
            Assert.Equal(new[] { "obb", "train" }, arguments.Take(2));
            Assert.Contains("data=" + catalog.Version.DataFile, arguments);
            Assert.Contains("mosaic=0.25", arguments);
            Assert.Contains("project=" + run, arguments);
            var weights = Directory.CreateDirectory(Path.Combine(folder, "train", "weights"));
            File.WriteAllText(Path.Combine(weights.FullName, "best.pt"), "trained");
            File.WriteAllText(Path.Combine(folder, "train", "results.csv"), "epoch,metrics/mAP50(B),train/box_loss\n1,0.25,0.8\n2,0.75,0.2\n");
        });
        var result = await new YoloJobExecutor(runner, catalog).ExecuteAsync(request, run, default);
        Assert.Equal("trained", File.ReadAllText(result.Artifact));
        Assert.Equal(0.75, result.Metrics["finalEpoch.metrics/mAP50(B)"]);
        using var inputs = JsonDocument.Parse(File.ReadAllText(Path.Combine(run, "inputs.json")));
        Assert.Equal("parent", inputs.RootElement.GetProperty("parentJobId").GetString());
        Assert.Equal("0.25", inputs.RootElement.GetProperty("parameters").GetProperty("mosaic").GetString());
        Assert.Equal(File.ReadAllBytes(request.DatasetManifest), File.ReadAllBytes(Path.Combine(run, "manifest.json")));
        Assert.Equal("checkpoint", File.ReadAllText(Path.Combine(run, "source.pt")));
    }

    [Theory]
    [InlineData("16", false)]
    [InlineData("8", true)]
    public async Task ExportKeepsOriginalFolderUntouchedAndSuppliesCalibrationOnlyForInt8(string precision, bool calibration)
    {
        var (request, catalog, run) = Fixture("export");
        request = request with { DatasetManifest = calibration ? request.DatasetManifest : "",
            Parameters = new() { ["quantize"] = precision, ["dynamic"] = "true" } };
        var runner = new FakeRunner((arguments, folder) =>
        {
            Assert.Contains("format=onnx", arguments);
            Assert.Contains("dynamic=true", arguments);
            Assert.Contains("quantize=" + precision, arguments);
            Assert.Contains("model=" + Path.Combine(folder, "source.pt"), arguments);
            Assert.Equal(calibration, arguments.Contains("data=" + catalog.Version.DataFile));
            File.WriteAllText(Path.Combine(folder, "source.onnx"), "exported");
        });
        var result = await new YoloJobExecutor(runner, catalog).ExecuteAsync(request, run, default);
        Assert.Equal("exported", File.ReadAllText(result.Artifact));
        Assert.False(File.Exists(Path.ChangeExtension(request.Weights, ".onnx")));
        Assert.Equal("checkpoint", File.ReadAllText(request.Weights));
    }

    [Fact]
    public async Task InvalidOptionCannotRedirectOutputAndMissingCalibratorCannotStartAnInt8Export()
    {
        var (request, catalog, run) = Fixture("export");
        var executor = new YoloJobExecutor(new FakeRunner((_, _) => throw new InvalidOperationException()), catalog);
        await Assert.ThrowsAsync<ArgumentException>(() => executor.ExecuteAsync(request with { Parameters = new() { ["project"] = root } }, run, default));
        await Assert.ThrowsAsync<ArgumentException>(() => executor.ExecuteAsync(request with
            { DatasetManifest = "", Parameters = new() { ["quantize"] = "8" } }, run, default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(run));
    }

    private (JobRequest Request, Catalog Catalog, string Run) Fixture(string operation)
    {
        var project = Path.Combine(root, "example.ysak");
        File.WriteAllText(project, "");
        var weights = Path.Combine(root, "weights source.pt");
        File.WriteAllText(weights, "checkpoint");
        var manifest = Path.Combine(root, "manifest.json");
        File.WriteAllText(manifest, """{"task":"obb","module":"yolo","valPercent":20}""");
        var id = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifest)));
        var catalog = new Catalog(new(id, root, manifest, Path.Combine(root, "data.yaml"), 5, new()));
        var run = Directory.CreateDirectory(Path.Combine(root, "run folder")).FullName;
        return (new("yolo", operation, project, manifest, weights, "parent", new() { ["mosaic"] = "0.25" }), catalog, run);
    }

    private sealed class Catalog(DatasetVersion version) : IDatasetCatalog
    {
        public DatasetVersion Version => version;
        public DatasetVersion Get(string folder, string task, string id)
        {
            Assert.Equal("obb", task);
            Assert.Equal(version.Id, id);
            return version;
        }
        public DatasetVersion[] List(string folder, string task) => throw new NotSupportedException();
    }

    private sealed class FakeRunner(Action<IReadOnlyList<string>, string> execute) : IYoloProcessRunner
    {
        public Task RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
        {
            execute(arguments, workingDirectory);
            return Task.CompletedTask;
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
