namespace Ysak.Jobs;

public sealed record JobRequest(string Module, string Operation, string ProjectFile, string DatasetManifest,
    string Weights, string? ParentJobId, Dictionary<string, string> Parameters, string? AugmentationVersion = null);

public sealed record JobResult(string Artifact, Dictionary<string, double> Metrics);

public sealed record JobInfo(string Id, JobRequest Request, string Status, DateTimeOffset QueuedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, JobResult? Result, string? Error,
    string? ManifestSha256, string WeightsSha256, string? ArtifactSha256);

public interface IJobQueue
{
    JobInfo Enqueue(string folder, JobRequest request);
    JobInfo[] List(string folder);
    Task<JobInfo[]> RunPendingAsync(string folder, CancellationToken cancellationToken);
}

public interface IJobExecutor
{
    string Module { get; }
    Task<JobResult> ExecuteAsync(JobRequest request, string runFolder, CancellationToken cancellationToken);
}
