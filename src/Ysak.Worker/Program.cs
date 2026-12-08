using Microsoft.Extensions.DependencyInjection;
using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Yolo;

if (args is not ([_] or [_, "--quiet"]) || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: dotnet Ysak.Worker.dll <solution.yaskx> [--quiet]");
    return 2;
}

bool quiet = args.Length == 2;
string? queueFolder = null;
using var cancellation = new CancellationTokenSource();
void Cancel(object? sender, ConsoleCancelEventArgs e)
{
    e.Cancel = true;
    cancellation.Cancel();
}
Console.CancelKeyPress += Cancel;
try
{
    var solutionFile = Path.GetFullPath(args[0]);
    queueFolder = JobPaths.QueueFolder(solutionFile);
    using var services = new ServiceCollection()
        .AddSingleton<IDatasetFormat, YoloDatasetFormat>()
        .AddSingleton<IDatasetCatalog, DatasetCatalog>()
        .AddSingleton<IYoloProcessRunner, YoloProcessRunner>()
        .AddSingleton<IJobExecutor, YoloJobExecutor>()
        .AddSingleton<IJobQueue, JobQueue>()
        .BuildServiceProvider();
    var results = await services.GetRequiredService<IJobQueue>().RunPendingAsync(queueFolder, cancellation.Token);
    if (!quiet)
        foreach (var job in results) Console.WriteLine($"{job.Id} {job.Status} {job.Error}".TrimEnd());
    if (cancellation.IsCancellationRequested) return 130;
    return results.Any(job => job.Status is "failed" or "interrupted") ? 1 : 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    return 130;
}
catch (Exception ex)
{
    if (quiet && queueFolder != null)
    {
        try
        {
            Directory.CreateDirectory(queueFolder);
            var log = Path.Combine(queueFolder, $"worker-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}.log");
            await File.WriteAllTextAsync(log, ex.ToString());
            return 1;
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(logError.Message);
        }
    }
    Console.Error.WriteLine(ex);
    return 1;
}
finally
{
    Console.CancelKeyPress -= Cancel;
}
