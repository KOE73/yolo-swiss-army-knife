using System.Security.Cryptography;
using System.Text.Json;

namespace Ysak.Jobs;

public sealed class JobQueue(IEnumerable<IJobExecutor> executors) : IJobQueue
{
    private readonly Dictionary<string, IJobExecutor> executorsByModule =
        executors.ToDictionary(executor => executor.Module, StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public JobInfo Enqueue(string folder, JobRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Module);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Operation);
        ArgumentNullException.ThrowIfNull(request.Parameters);
        string root = Directory.CreateDirectory(folder).FullName;
        string project = Path.GetFullPath(request.ProjectFile);
        if (!File.Exists(project)) throw new FileNotFoundException("Project does not exist.", project);
        string manifest = string.IsNullOrEmpty(request.DatasetManifest) ? "" : Path.GetFullPath(request.DatasetManifest);
        if (request.Operation.Equals("train", StringComparison.OrdinalIgnoreCase) && manifest.Length == 0)
            throw new ArgumentException("Training requires a dataset manifest.", nameof(request));
        string weights = request.Weights;
        JobInfo? parent = null;
        if (request.ParentJobId is not null)
        {
            if (!Guid.TryParseExact(request.ParentJobId, "N", out var parentId))
                throw new ArgumentException("Invalid parent job ID.", nameof(request));
            parent = Read(Path.Combine(root, parentId.ToString("N") + ".job.json"));
            if (parent.Status != "completed" || parent.Result is null)
                throw new InvalidOperationException($"Parent has no completed artifact: {parent.Id}");
            if (string.IsNullOrWhiteSpace(weights)) weights = parent.Result.Artifact;
            else if (!PathEquals(weights, parent.Result.Artifact))
                throw new ArgumentException("The initial weights must match the selected parent's artifact.", nameof(request));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(weights);
        weights = Path.GetFullPath(weights);
        string weightsHash = HashFile(weights);
        if (parent is not null && parent.ArtifactSha256 != weightsHash)
            throw new InvalidDataException("The parent's artifact changed after completion.");
        string? digest = manifest.Length == 0 ? null : HashFile(manifest);
        var normalized = request with
        {
            ProjectFile = project, DatasetManifest = manifest, Weights = weights,
            Parameters = new(request.Parameters, StringComparer.Ordinal)
        };
        var job = new JobInfo(Guid.NewGuid().ToString("N"), normalized, "queued", DateTimeOffset.UtcNow,
            null, null, null, null, digest, weightsHash, null);
        Save(root, job, replace: false);
        return job;
    }

    public JobInfo[] List(string folder)
    {
        string root = Path.GetFullPath(folder);
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateFiles(root, "*.job.json").Select(Read)
            .OrderBy(job => job.QueuedAt).ThenBy(job => job.Id, StringComparer.Ordinal).ToArray();
    }

    public async Task<JobInfo[]> RunPendingAsync(string folder, CancellationToken cancellationToken)
    {
        string root = Directory.CreateDirectory(folder).FullName;
        using var ownership = new FileStream(Path.Combine(root, ".worker.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var finished = new List<JobInfo>();
        foreach (var stale in List(root).Where(job => job.Status == "running"))
        {
            var recovered = stale with
            {
                Status = "interrupted", FinishedAt = DateTimeOffset.UtcNow,
                Error = "The previous worker exited before recording a result."
            };
            Save(root, recovered, true);
            finished.Add(recovered);
        }
        while (!cancellationToken.IsCancellationRequested)
        {
            var queued = List(root).FirstOrDefault(job => job.Status == "queued");
            if (queued is null) break;
            var running = queued with { Status = "running", StartedAt = DateTimeOffset.UtcNow };
            Save(root, running, true);
            var result = await ExecuteAsync(root, running, cancellationToken).ConfigureAwait(false);
            Save(root, result, true);
            finished.Add(result);
        }
        return [.. finished];
    }

    private async Task<JobInfo> ExecuteAsync(string root, JobInfo job, CancellationToken cancellationToken)
    {
        try
        {
            if (!executorsByModule.TryGetValue(job.Request.Module, out var executor))
                throw new InvalidOperationException($"No executor registered for module '{job.Request.Module}'.");
            if (job.ManifestSha256 is not null && HashFile(job.Request.DatasetManifest) != job.ManifestSha256)
                throw new InvalidDataException("Dataset manifest changed after enqueue.");
            if (HashFile(job.Request.Weights) != job.WeightsSha256)
                throw new InvalidDataException("Initial weights changed after enqueue.");
            string runFolder = Directory.CreateDirectory(Path.Combine(root, "runs", job.Id)).FullName;
            var result = await executor.ExecuteAsync(job.Request, runFolder, cancellationToken).ConfigureAwait(false);
            if (result is null || !Path.IsPathFullyQualified(result.Artifact) || !File.Exists(result.Artifact))
                throw new InvalidDataException("Executor must return an existing artifact with an absolute path.");
            if (result.Metrics is null || result.Metrics.Any(metric => !double.IsFinite(metric.Value)))
                throw new InvalidDataException("Executor returned invalid metrics.");
            return job with
            {
                Status = "completed", FinishedAt = DateTimeOffset.UtcNow, Result = result,
                ArtifactSha256 = HashFile(result.Artifact)
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return job with { Status = "interrupted", FinishedAt = DateTimeOffset.UtcNow, Error = "Worker cancelled." };
        }
        catch (Exception ex)
        {
            return job with { Status = "failed", FinishedAt = DateTimeOffset.UtcNow, Error = ex.Message };
        }
    }

    private static bool PathEquals(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string HashFile(string file)
    {
        using var data = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(data));
    }

    private static JobInfo Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var job = JsonSerializer.Deserialize<JobInfo>(stream, Json) ?? throw new InvalidDataException($"Invalid job: {file}");
        if (!Guid.TryParseExact(job.Id, "N", out _) || Path.GetFileName(file) != job.Id + ".job.json")
            throw new InvalidDataException($"Job ID does not match the file name: {file}");
        return job;
    }

    private static void Save(string root, JobInfo job, bool replace)
    {
        string file = Path.Combine(root, job.Id + ".job.json");
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var data = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(data, job, Json);
                data.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, replace);
        }
        finally { File.Delete(temporary); }
    }
}
