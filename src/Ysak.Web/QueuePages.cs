using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Jobs;

namespace Ysak.Web;

internal static class QueuePages
{
    public static string Jobs(string solution, JobInfo[] jobs, bool overview)
    {
        var page = new StringBuilder(WebShell.Begin(overview ? "Обзор" : "Очередь", solution));
        page.Append(overview ? "<main class='queue-page overview'>" : "<main class='queue-page'>");
        page.Append("<section class='panel queue-pane' aria-label='Очередь заданий'><h1>Очередь заданий</h1>");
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
        if (overview) page.Append("<iframe class='workspace-pane' src='/history/graph' title='История моделей'></iframe>");
        return page.Append("</main></body></html>").ToString();
    }

    public static string Detail(string solution, JobInfo job)
    {
        var page = new StringBuilder(WebShell.Begin("Задание", solution));
        page.Append("<main><section class='panel detail'><h1>Задание</h1><dl>");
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

    private static string State(string value) => value switch
    {
        "queued" => "В очереди", "running" => "Выполняется", "completed" => "Завершено",
        "interrupted" => "Прервано", "failed" => "Ошибка", _ => value
    };

    private static string Time(DateTimeOffset? value) => value is null ? "—"
        : $"<time datetime='{value.Value.UtcDateTime:O}'>{value.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}</time>";

    private static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
}
