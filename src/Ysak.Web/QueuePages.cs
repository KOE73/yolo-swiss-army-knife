using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Jobs;

namespace Ysak.Web;

internal static class QueuePages
{
    internal const string Style = """
        :root{color-scheme:light dark;--bg:#faf8f2;--panel:#fffefb;--ink:#252d31;--line:#d4d1c8;--link:#145e76;--warn:#8c342c}
        @media(prefers-color-scheme:dark){:root{--bg:#202428;--panel:#262d33;--ink:#e3e8e9;--line:#444f55;--link:#8cd1e7;--warn:#ffabab}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--ink);font:14px/1.3 'Segoe UI',Arial,sans-serif;height:100dvh;display:flex;flex-direction:column}
        header{display:flex;align-items:center;gap:16px;flex:none;padding:4px 9px;height:38px;border-bottom:1px solid var(--line)}
        header strong{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}nav{display:flex;gap:12px;white-space:nowrap}
        a{color:var(--link);text-underline-offset:3px}a:focus-visible{outline:2px solid currentColor;outline-offset:1px}
        [aria-current=page]{font-weight:600}main{flex:1;min-height:0;display:grid;grid-template-rows:minmax(0,1fr);padding:8px}
        main.overview{grid-template-rows:minmax(0,1fr) minmax(0,1fr);gap:8px}section,iframe{min-height:0;border:1px solid var(--line);background:var(--panel)}
        section{overflow:auto;overscroll-behavior:contain}iframe{width:100%;height:100%}h1{font-size:16px;margin:5px 7px}
        table{border-collapse:separate;border-spacing:0;width:100%;min-width:850px;table-layout:fixed;font-size:13px;font-variant-numeric:tabular-nums}
        th,td{text-align:left;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;padding:3px 7px;border-bottom:1px solid var(--line)}
        thead{position:sticky;top:0;background:var(--panel)}th{font-weight:600}time,code{font:13px/1.3 Consolas,monospace}
        .date{text-align:right;width:164px}.id{width:90px}.op{width:96px}.state{width:113px}.error{color:var(--warn)}
        .empty{margin:8px}.detail{padding:4px 8px}.detail h1{margin-left:0}dl{display:grid;grid-template-columns:max-content 1fr;column-gap:16px;row-gap:5px}
        dd{margin:0;overflow-wrap:anywhere}dt{font-weight:600}
        """;

    public static string Jobs(string solution, JobInfo[] jobs, bool overview)
    {
        var page = Header(solution, overview ? "Обзор" : "Очередь");
        page.Append(overview ? "<main class='overview'>" : "<main>");
        page.Append("<section aria-label='Очередь заданий'><h1>Очередь заданий</h1>");
        if (jobs.Length == 0) page.Append("<p class='empty'>В решении пока нет заданий.</p>");
        else
        {
            page.Append("""
                <table><thead><tr><th class="id">Задание</th><th>Проект</th><th class="op">Операция</th>
                <th class="state">Состояние</th><th class="date">В очереди, UTC</th><th class="date">Старт, UTC</th>
                <th class="date">Конец, UTC</th></tr></thead><tbody>
                """);
            foreach (var job in jobs)
            {
                string stateClass = job.Status is "failed" or "interrupted" ? "error" : "";
                page.Append($"<tr><td><a href='/jobs/{E(job.Id)}'><code>{E(job.Id[..8])}</code></a></td>");
                page.Append($"<td>{E(Path.GetFileNameWithoutExtension(job.Request.ProjectFile))}</td><td>{E(job.Request.Operation)}</td>");
                page.Append($"<td class='{stateClass}'>{E(State(job.Status))}</td>");
                foreach (var stamp in new[] { job.QueuedAt, job.StartedAt, job.FinishedAt })
                    page.Append($"<td class='date'>{Time(stamp)}</td>");
                page.Append("</tr>");
            }
            page.Append("</tbody></table>");
        }
        page.Append("</section>");
        if (overview) page.Append("<iframe src='/history/graph' title='История моделей'></iframe>");
        return page.Append("</main></body></html>").ToString();
    }

    public static string Detail(string solution, JobInfo job)
    {
        var page = Header(solution, "Задание");
        page.Append("<main><section class='detail'><h1>Задание</h1><dl>");
        var fields = new (string Name, string? Value)[]
        {
            ("ID", job.Id), ("Состояние", State(job.Status)), ("Операция", job.Request.Operation),
            ("Модуль", job.Request.Module), ("Проект", job.Request.ProjectFile), ("Веса", job.Request.Weights),
            ("SHA256 весов", job.WeightsSha256), ("Манифест набора", job.Request.DatasetManifest),
            ("SHA256 манифеста", job.ManifestSha256), ("Версия аугментации", job.Request.AugmentationVersion),
            ("Результат", job.Result?.Artifact), ("Диагностика", job.Error)
        };
        foreach (var (name, value) in fields.Where(field => !string.IsNullOrEmpty(field.Value)))
            page.Append($"<dt>{name}</dt><dd>{E(value)}</dd>");
        if (job.Request.ParentJobId is { } parent)
            page.Append($"<dt>Родительское задание</dt><dd><a href='/jobs/{E(parent)}'>{E(parent)}</a></dd>");
        if (job.Result is not null)
            page.Append($"<dt>История модели</dt><dd><a href='/history#job-{E(job.Id)}'>Показать результат</a></dd>");
        return page.Append("</dl></section></main></body></html>").ToString();
    }

    private static StringBuilder Header(string solution, string title)
    {
        var name = E(Path.GetFileName(solution));
        var page = new StringBuilder($"<!doctype html><html lang='ru'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>{title} · {name}</title><style>{Style}</style></head><body><header><strong>{name}</strong><nav aria-label='Решение'>");
        foreach (var (label, url) in new[] { ("Решения", "/solutions"), ("Обзор", "/"), ("Очередь", "/jobs"), ("История моделей", "/history") })
            page.Append($"<a href='{url}'{(label == title ? " aria-current='page'" : "")}>{label}</a>");
        return page.Append("</nav></header>");
    }

    private static string State(string value) => value switch
    {
        "queued" => "В очереди", "running" => "Выполняется", "completed" => "Завершено",
        "interrupted" => "Прервано", "failed" => "Ошибка", _ => value
    };

    private static string Time(DateTimeOffset? value) => value is null ? "—"
        : $"<time datetime='{value.Value.UtcDateTime:O}'>{value.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}</time>";

    private static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
}
