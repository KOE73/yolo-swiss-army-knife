using System.ComponentModel;
using ModelContextProtocol.Server;
using Ysak.Reporting;

namespace Ysak.Mcp;

[McpServerToolType]
public sealed class HistoryTools(ModelHistory history)
{
    [McpServerTool, Description("Generate a local browser report. Curved arrows connect weights and training/export results. Select a result to inspect its dataset, metrics and artifacts.")]
    public string WriteModelHistory(string solutionFile) => history.WriteReport(solutionFile);
}
