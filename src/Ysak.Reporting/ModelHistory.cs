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
                nodes[parent] = new(parent, Path.GetFileName(job.Request.Weights), "Исходные веса", null, null);
            nodes[job.Id] = new(job.Id, Path.GetFileName(job.Result!.Artifact), job.Request.Operation,
                parent, job);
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
        var html = new StringBuilder("""
            <!doctype html><html lang="ru"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
            <title>YSAK · История моделей</title>
            <style>body{font:15px system-ui;color:#202b36;margin:1.5rem}h1{font-size:1.5rem}svg{display:block}section{overflow:auto;max-height:74vh;border:1px solid #ccd6dc}rect{fill:#f7fafb;stroke:#647d8f}a:hover rect,a:focus rect{stroke:#07657b;stroke-width:3}text{fill:#203241;font:14px system-ui}.small{font-size:12px}details{margin:0.75rem 0}dd{overflow-wrap:anywhere}path.edge{stroke:#688393;fill:none;stroke-width:2}</style>
            <h1>История моделей</h1>
            """);
        if (webNavigation) html.Append("<nav><a href='/jobs'>Очередь</a> · <a href='/history' aria-current='page'>История моделей</a></nav>");
        if (nodes.Count == 0) html.Append("<p>В очереди решения пока нет завершённых запусков с результатом.</p>");
        else
        {
            int width = locations.Values.Max(point => point.X) + 270;
            html.Append($"<section><svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{112 * row + 16}' role='img' aria-label='Происхождение моделей'><defs><marker id='arrow' markerWidth='8' markerHeight='8' refX='7' refY='4' orient='auto'><path fill='#688393' d='M0 0 L8 4 L0 8Z'/></marker></defs>");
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
            foreach (var (name,value) in new[] { ("Проект", job.Request.ProjectFile), ("Запуск",job.Id),
                ("Набор",job.Request.DatasetManifest), ("Исходные веса",job.Request.Weights), ("Результат",job.Result.Artifact) })
                html.Append($"<dt>{name}</dt><dd>{E(value)}</dd>");
            foreach (var (name,value) in job.Result.Metrics)
                html.Append($"<dt>{E(name)}</dt><dd>{value.ToString("G6", CultureInfo.InvariantCulture)}</dd>");
            html.Append("</dl></article>");
        }
        return html.Append("</html>").ToString();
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

    private static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
    private static string Short(string value) => E(value.Length <= 31 ? value : value[..30] + "…");
}
