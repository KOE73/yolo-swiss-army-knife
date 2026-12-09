using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Jobs;

namespace Ysak.Reporting;

public sealed class ModelHistory(IJobQueue queue)
{
    private sealed record Node(string Key, string Label, string Detail, string? Parent, JobInfo? Job);

    public string Render(string solutionFile, bool webNavigation = false)
    {
        string navigation = webNavigation ? $"<nav><a href='/jobs'>{T("Queue", "Очередь")}</a> · <a href='/history'>{T("Model history", "История моделей")}</a></nav>" : "";
        return $"""
            <!doctype html><html lang="{Language}" data-theme="cream"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
            <title>YSAK · {T("Model history", "История моделей")}</title><style>{ReportStyles.Palette}{ReportStyles.Graph}</style>
            <body class="report">{navigation}{RenderContent(solutionFile)}</body></html>
            """;
    }

    public string RenderContent(string solutionFile)
    {
        var folder = JobPaths.QueueFolder(solutionFile);
        var jobs = queue.List(folder).Where(j => j.Status == "completed" && j.Result != null)
            .OrderBy(j => j.FinishedAt).ToArray();
        var nodes = new Dictionary<string, Node>();
        var producers = new Dictionary<string, List<string>>();
        foreach (var job in jobs)
        {
            string parent = job.Request.ParentJobId
                ?? (producers.TryGetValue(job.WeightsSha256, out var previous) && previous.Count == 1
                    ? previous[0] : "source-" + job.WeightsSha256);
            if (!nodes.ContainsKey(parent))
                nodes[parent] = new(parent, Path.GetFileName(job.Request.Weights), T("Initial weights", "Исходные веса"), null, null);
            string operation = job.Request.Operation switch
            {
                "train" => T("Training", "Обучение"), "export" => T("Export", "Экспорт"), _ => job.Request.Operation
            };
            nodes[job.Id] = new(job.Id, Path.GetFileName(job.Result!.Artifact), operation, parent, job);
            if (job.ArtifactSha256 is { } hash)
            {
                if (!producers.TryGetValue(hash, out var ids)) producers[hash] = ids = [];
                ids.Add(job.Id);
            }
        }
        var children = nodes.Values.ToLookup(n => n.Parent);
        var locations = new Dictionary<string,(int X, int Y)>();
        int row = 0;
        int Place(Node node, int depth)
        {
            var ys = children[node.Key].Select(child => Place(child, depth + 1)).ToArray();
            int y = ys.Length == 0 ? row++ * 112 + 24 : (ys[0] + ys[^1]) / 2;
            locations[node.Key] = (24 + depth * 320, y);
            return y;
        }
        foreach (var root in children[null]) Place(root, 0);
        var html = new StringBuilder($"<main class='model-history'><h1>{T("Model history", "История моделей")}</h1>");
        if (nodes.Count == 0) html.Append($"<p>{T("This solution has no completed runs with results yet.", "В очереди решения пока нет завершённых запусков с результатом.")}</p>");
        else
        {
            int width = locations.Values.Max(point => point.X) + 270;
            html.Append($"<section><svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{112 * row + 16}' role='img' aria-label='{T("Model lineage", "Происхождение моделей")}'><defs><marker id='arrow' markerWidth='8' markerHeight='8' refX='7' refY='4' orient='auto'><path d='M0 0 L8 4 L0 8Z'/></marker></defs>");
            foreach (var node in nodes.Values.Where(n => n.Parent != null))
            {
                var (x, y) = locations[node.Key]; var (px, py) = locations[node.Parent!];
                html.Append($"<path class='edge' marker-end='url(#arrow)' d='M{px + 248} {py + 39} C{px + 285} {py + 39} {x - 40} {y + 39} {x - 2} {y + 39}'/>");
            }
            foreach (var node in nodes.Values)
            {
                var (x, y) = locations[node.Key];
                if (node.Job != null) html.Append($"<a href='#job-{E(node.Key)}'>");
                string metric = node.Job?.Result?.Metrics.FirstOrDefault(m => m.Key.Contains("mAP50", StringComparison.OrdinalIgnoreCase)) is { Key: not null } m
                    ? $"{m.Key} {m.Value.ToString("G4", CultureInfo.InvariantCulture)}" : "";
                html.Append($"<g transform='translate({x},{y})'><title>{E(node.Label + " " + node.Detail + " " + metric)}</title><rect width='248' height='78' rx='4'/><text x='10' y='22'>{Short(node.Label)}</text><text class='small' x='10' y='43'>{Short(node.Detail)} {E(node.Job?.Id[..8])}</text><text class='small' x='10' y='64'>{Short(metric)}</text></g>");
                if (node.Job != null) html.Append("</a>");
            }
            html.Append("</svg></section>");
        }
        foreach (var job in jobs)
        {
            html.Append($"<article id='job-{E(job.Id)}'><h2>{E(Path.GetFileName(job.Result!.Artifact))}</h2><dl>");
            foreach (var (name,value) in new[] { (T("Project", "Проект"), job.Request.ProjectFile), (T("Run", "Запуск"),job.Id),
                (T("Dataset", "Набор"),job.Request.DatasetManifest), (T("Initial weights", "Исходные веса"),job.Request.Weights), (T("Result", "Результат"),job.Result.Artifact) })
                html.Append($"<dt>{name}</dt><dd>{E(value)}</dd>");
            foreach (var (name,value) in job.Result.Metrics)
                html.Append($"<dt>{E(name)}</dt><dd>{value.ToString("G6", CultureInfo.InvariantCulture)}</dd>");
            html.Append("</dl></article>");
        }
        return html.Append("</main>").ToString();
    }

    public string WriteReport(string solutionFile)
    {
        string html = Render(solutionFile);
        string folder = JobPaths.QueueFolder(solutionFile);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "model-history.html");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, html); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
        return path;
    }

    private static string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
    private static string T(string english, string russian) => Language == "ru" ? russian : english;
    private static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
    private static string Short(string value) => E(value.Length <= 31 ? value : value[..30] + "…");
}
