using System.ComponentModel;
using System.Diagnostics;
using Ysak.Worker;
using ModelContextProtocol.Server;
using Ysak.Jobs;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class WorkerTools
{
    [McpServerTool, Description("Start an independent background worker to drain this solution's queue. It continues after this MCP client exits. Poll list_jobs for results.")]
    public int StartWorker(string solutionFile)
    {
        _ = JobPaths.QueueFolder(solutionFile);
        var assembly = typeof(WorkerAssembly).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(assembly);

        start.ArgumentList.Add(Path.GetFullPath(solutionFile));
        start.ArgumentList.Add("--quiet");
        using var process = Process.Start(start) ?? throw new IOException("Could not start the queue worker.");
        return process.Id;
    }
}
