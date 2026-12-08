using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ysak.Datasets;
using Ysak.Jobs;

namespace Ysak.Yolo;

public sealed class YoloJobExecutor(IYoloProcessRunner runner, IDatasetCatalog datasets) : IJobExecutor
{
    private static readonly HashSet<string> TrainOptions = new(StringComparer.Ordinal)
    {
        "epochs", "time", "patience", "batch", "imgsz", "device", "workers", "optimizer", "seed",
        "deterministic", "rect", "cos_lr", "close_mosaic", "amp", "freeze", "multi_scale",
        "lr0", "lrf", "momentum", "weight_decay", "warmup_epochs", "warmup_momentum", "warmup_bias_lr",
        "box", "cls", "dfl", "pose", "kobj", "nbs", "dropout", "hsv_h", "hsv_s", "hsv_v", "degrees",
        "translate", "scale", "shear", "perspective", "flipud", "fliplr", "bgr", "mosaic", "mixup",
        "cutmix", "copy_paste", "copy_paste_mode", "auto_augment", "erasing", "mask_ratio", "overlap_mask"
    };
    private static readonly HashSet<string> ExportOptions = new(StringComparer.Ordinal)
        { "dynamic", "quantize", "imgsz", "device", "opset", "simplify", "batch", "nms", "fraction" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public string Module => "yolo";

    public async Task<JobResult> ExecuteAsync(JobRequest request, string runFolder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Module != Module || request.Operation is not ("train" or "export"))
            throw new NotSupportedException($"Unsupported YOLO job '{request.Module}/{request.Operation}'.");
        bool train = request.Operation == "train";
        ValidateOptions(request.Parameters, train);
        if (!Path.IsPathFullyQualified(request.Weights) || !File.Exists(request.Weights)
            || !string.Equals(Path.GetExtension(request.Weights), ".pt", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("YOLO jobs require the absolute path of an existing .pt checkpoint.");
        runFolder = Path.GetFullPath(runFolder);
        if (Directory.EnumerateFileSystemEntries(runFolder).Any())
            throw new IOException($"Expected an empty job directory: {runFolder}");
        var arguments = new List<string>();
        DatasetVersion? version = null;
        if (!string.IsNullOrEmpty(request.DatasetManifest))
        {
            if (!Path.IsPathFullyQualified(request.DatasetManifest) || !Path.IsPathFullyQualified(request.ProjectFile))
                throw new ArgumentException("Expected absolute project and dataset manifest paths.");
            var manifestBytes = await File.ReadAllBytesAsync(request.DatasetManifest, cancellationToken);
            using var manifest = JsonDocument.Parse(manifestBytes);
            var metadata = manifest.RootElement;
            var task = metadata.GetProperty("task").GetString();
            if (metadata.GetProperty("module").GetString() != Module || task is not ("detect" or "obb" or "pose" or "segment"))
                throw new InvalidDataException("Expected a supported YOLO dataset.");
            if (train && metadata.GetProperty("valPercent").GetInt32() <= 0)
                throw new InvalidDataException("Ultralytics training requires a validation split.");
            var id = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
            version = datasets.Get(Path.GetDirectoryName(request.ProjectFile)!, task, id);
            if (!string.Equals(Path.GetFullPath(request.DatasetManifest), Path.GetFullPath(version.ManifestPath),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidDataException("The manifest must belong to the project's published dataset version.");
            await File.WriteAllBytesAsync(Path.Combine(runFolder, "manifest.json"), manifestBytes, cancellationToken);
            arguments.Add(task);
        }
        else if (train || request.Parameters.GetValueOrDefault("quantize") == "8")
            throw new ArgumentException("Training and INT8 calibration require a published dataset manifest.");

        arguments.Add(request.Operation);
        var checkpoint = Path.Combine(runFolder, "source.pt");
        await using (var source = File.OpenRead(request.Weights))
        await using (var destination = new FileStream(checkpoint, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await source.CopyToAsync(destination, cancellationToken);
        arguments.Add("model=" + checkpoint);
        if (version != null && (train || request.Parameters.GetValueOrDefault("quantize") == "8"))
            arguments.Add("data=" + version.DataFile);
        if (train)
            arguments.AddRange(["project=" + runFolder, "name=train", "exist_ok=False"]);
        else
        {
            arguments.Add("format=onnx");
            if (!request.Parameters.ContainsKey("nms")) arguments.Add("nms=True");
        }
        foreach (var (key, value) in request.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            arguments.Add(key + "=" + value);
        string inputHash;
        using (var input = File.OpenRead(checkpoint))
            inputHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, cancellationToken));
        var snapshot = new { request.Operation, request.ProjectFile, request.ParentJobId, request.AugmentationVersion, request.Weights,
            weightsSha256 = inputHash, datasetVersion = version?.Id, request.Parameters, arguments };
        await File.WriteAllTextAsync(Path.Combine(runFolder, "inputs.json"), JsonSerializer.Serialize(snapshot, Json), cancellationToken);

        await runner.RunAsync(arguments, runFolder, cancellationToken);
        var result = train ? Path.Combine(runFolder, "train", "weights", "best.pt") : Path.ChangeExtension(checkpoint, ".onnx");
        if (!File.Exists(result) || new FileInfo(result).Length == 0)
            throw new InvalidDataException($"YOLO exited successfully but produced no model at '{result}'.");
        var metrics = train ? ReadMetrics(Path.Combine(runFolder, "train", "results.csv")) : [];
        return new(result, metrics);
    }

    private static void ValidateOptions(Dictionary<string, string> options, bool train)
    {
        var allowed = train ? TrainOptions : ExportOptions;
        foreach (var (key, value) in options)
        {
            if (!allowed.Contains(key) || string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
                throw new ArgumentException($"Invalid or unsupported YOLO option '{key}'.");
        }
        if (!train && options.TryGetValue("quantize", out var quantize) && quantize is not ("32" or "16" or "8"))
            throw new ArgumentException("ONNX quantize must be 32, 16 or 8.");
        if (!train && options.TryGetValue("dynamic", out var dynamicValue) && !bool.TryParse(dynamicValue, out _))
            throw new ArgumentException("ONNX dynamic must be true or false.");
    }

    private static Dictionary<string, double> ReadMetrics(string path)
    {
        using var reader = File.OpenText(path);
        var columns = reader.ReadLine()?.Split(',', StringSplitOptions.TrimEntries)
            ?? throw new InvalidDataException($"Empty YOLO results file: {path}");
        string? last = null;
        while (reader.ReadLine() is { } line)
            if (!string.IsNullOrWhiteSpace(line)) last = line;
        if (last == null) throw new InvalidDataException($"Missing YOLO epoch results: {path}");
        var fields = last.Split(',', StringSplitOptions.TrimEntries);
        if (fields.Length != columns.Length) throw new InvalidDataException($"Incomplete YOLO results: {path}");
        var metrics = new Dictionary<string, double>();
        for (int i = 0; i < columns.Length; i++)
        {
            if (columns[i] == "epoch" || columns[i].StartsWith("metrics/", StringComparison.Ordinal))
            {
                if (double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
                    metrics.Add("finalEpoch." + columns[i], value);
            }
        }
        return metrics;
    }
}
