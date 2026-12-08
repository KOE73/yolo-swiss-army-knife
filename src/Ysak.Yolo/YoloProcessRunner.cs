using System.Diagnostics;

namespace Ysak.Yolo;

public interface IYoloProcessRunner
{
    Task RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken);
}

public sealed class YoloProcessRunner : IYoloProcessRunner
{
    public async Task RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo("yolo")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PYTHONUNBUFFERED"] = "1";
        start.Environment["YOLO_AUTOINSTALL"] = "False";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        await using var output = new FileStream(Path.Combine(workingDirectory, "stdout.log"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        var errorPath = Path.Combine(workingDirectory, "stderr.log");
        await using var error = new FileStream(errorPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start YOLO CLI.");
        var drain = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(output), process.StandardError.BaseStream.CopyToAsync(error));
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync();
            throw;
        }
        finally
        {
            await drain;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"YOLO CLI exited with code {process.ExitCode}. See {errorPath}.");
    }
}
