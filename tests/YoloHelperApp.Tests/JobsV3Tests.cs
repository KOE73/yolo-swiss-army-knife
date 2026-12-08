using System.Text.Json.Nodes;
using Ysak.Jobs;

namespace YoloHelperApp.Tests;

public sealed class JobsV3Tests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ysak-jobs-").FullName;
    private string QueueFolder => Path.Combine(folder, "queue");
    private JobRequest Request { get; }

    public JobsV3Tests()
    {
        Request = new("test", "train", Path.Combine(folder, "model.ysak"), Path.Combine(folder, "manifest.json"),
            Path.Combine(folder, "initial.weights"), null, new() { ["epochs"] = "1" });
        foreach (string file in new[] { Request.ProjectFile, Request.DatasetManifest, Request.Weights })
            File.WriteAllText(file, "fixture");
    }

    private sealed class Executor(Func<JobRequest, string, CancellationToken, Task<JobResult>> execute) : IJobExecutor
    {
        public string Module => "test";
        public Task<JobResult> ExecuteAsync(JobRequest request, string runFolder, CancellationToken token) =>
            execute(request, runFolder, token);
    }

    private static Task<JobResult> WriteArtifact(JobRequest request, string runFolder, CancellationToken token)
    {
        string file = Path.Combine(runFolder, "model.weights");
        File.WriteAllText(file, "trained");
        return Task.FromResult(new JobResult(file, new() { ["mAP"] = 0.75 }));
    }

    [Fact]
    public async Task FreshWorkerDrainsIndependentJobsAndPreservesParentLineage()
    {
        var registration = new JobQueue([]);
        var missing = registration.Enqueue(QueueFolder, Request with { Module = "unavailable" });
        var parent = registration.Enqueue(QueueFolder, Request);
        var worker = new JobQueue([new Executor(WriteArtifact)]);
        var done = await worker.RunPendingAsync(QueueFolder, default);
        Assert.Equal("failed", done.Single(j => j.Id == missing.Id).Status);
        var first = done.Single(j => j.Id == parent.Id);
        Assert.Equal("completed", first.Status);
        Assert.Equal(0.75, first.Result!.Metrics["mAP"]);
        var child = registration.Enqueue(QueueFolder, Request with { ParentJobId = first.Id, Weights = "" });
        Assert.Equal(first.Result.Artifact, child.Request.Weights);
        Assert.Equal(first.ArtifactSha256, child.WeightsSha256);
        Assert.Equal("completed", Assert.Single(await worker.RunPendingAsync(QueueFolder, default)).Status);
        File.AppendAllText(first.Result.Artifact, "changed");
        Assert.Throws<InvalidDataException>(() => registration.Enqueue(QueueFolder, Request with { ParentJobId = first.Id, Weights = "" }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedInputsFailBeforeExecutorRuns(bool changeWeights)
    {
        int invoked = 0;
        var queue = new JobQueue([new Executor((r, d, c) => { invoked++; return WriteArtifact(r, d, c); })]);
        queue.Enqueue(QueueFolder, Request);
        File.AppendAllText(changeWeights ? Request.Weights : Request.DatasetManifest, "changed");
        var failed = Assert.Single(await queue.RunPendingAsync(QueueFolder, default));
        Assert.Equal("failed", failed.Status);
        Assert.Equal(0, invoked);
    }

    [Fact]
    public async Task ExclusiveWorkerCanCancelCurrentJobAndLeaveLaterJobsQueued()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new JobQueue([new Executor(async (r, d, ct) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return await WriteArtifact(r, d, ct);
        })]);
        queue.Enqueue(QueueFolder, Request);
        queue.Enqueue(QueueFolder, Request);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var running = queue.RunPendingAsync(QueueFolder, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<IOException>(() => new JobQueue([]).RunPendingAsync(QueueFolder, default));
        cancel.Cancel();
        Assert.Equal("interrupted", Assert.Single(await running).Status);
        Assert.Single(queue.List(QueueFolder), j => j.Status == "queued");
    }

    [Fact]
    public async Task WorkerRecoversAbandonedRunWithoutExecutingItAgain()
    {
        var queue = new JobQueue([]);
        var job = queue.Enqueue(QueueFolder, Request);
        string record = Path.Combine(QueueFolder, job.Id + ".job.json");
        var json = JsonNode.Parse(File.ReadAllText(record))!.AsObject();
        json["status"] = "running";
        File.WriteAllText(record, json.ToJsonString());
        var recovered = Assert.Single(await queue.RunPendingAsync(QueueFolder, default));
        Assert.Equal("interrupted", recovered.Status);
        Assert.Empty(await queue.RunPendingAsync(QueueFolder, default));
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task ImmutableAugmentationVersionsBelongToOneProject()
    {
        IParameterProfiles profiles = new ParameterProfiles();
        var first = profiles.Save(Request.ProjectFile, "trial", new() { ["hsv_h"] = "0", ["scale"] = "0.5" });
        var repeat = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            profiles.Save(Request.ProjectFile, "trial", new() { ["scale"] = "0.5", ["hsv_h"] = "0" }))));
        Assert.All(repeat, profile => Assert.Equal(first.Id, profile.Id));
        var revised = profiles.Save(Request.ProjectFile, "trial", new() { ["scale"] = "0.2" });
        Assert.NotEqual(first.Id, revised.Id);
        Assert.Equal(2, profiles.List(Request.ProjectFile).Length);
        Assert.Equal("0.5", profiles.Get(Request.ProjectFile, first.Id).Parameters["scale"]);
        var differentFile = Path.Combine(folder, "second.ysak");
        File.WriteAllText(differentFile, "fixture");
        Assert.Empty(profiles.List(differentFile));
        Assert.Throws<ArgumentException>(() => profiles.Get(Request.ProjectFile, "../other"));
        var record = Directory.EnumerateFiles(folder, first.Id + ".json", SearchOption.AllDirectories).Single();
        var data = JsonNode.Parse(File.ReadAllText(record))!;
        data["parameters"]!["scale"] = "modified";
        File.WriteAllText(record, data.ToJsonString());
        Assert.Throws<InvalidDataException>(() => profiles.Get(Request.ProjectFile, first.Id));
    }
}
