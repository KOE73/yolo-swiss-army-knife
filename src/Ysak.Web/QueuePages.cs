using static Ysak.Web.WebText;
using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Jobs;

namespace Ysak.Web;

internal static class QueuePages
{
    public static string Jobs(string solution, JobInfo[] jobs, bool overview)
    {
        var page = new StringBuilder(WebShell.Begin(overview ? T("Overview", "Обзор") : T("Queue", "Очередь"), solution));
        page.Append(overview ? "<main class='queue-page overview'>" : "<main class='queue-page'>");
        page.Append($"<section class='panel queue-pane' aria-label='{T("Job queue", "Очередь заданий")}'><h1>{T("Job queue", "Очередь заданий")}</h1>");
        if (jobs.Length == 0) page.Append($"<p class='empty'>{T("This solution has no jobs yet.", "В решении пока нет заданий.")}</p>");
        else
        {
            page.Append($"""
                <table><thead><tr><th class="id">{T("Job", "Задание")}</th><th>{T("Project", "Проект")}</th><th class="op">{T("Operation", "Операция")}</th>
                <th class="state">{T("Status", "Состояние")}</th><th class="date">{T("Queued, UTC", "В очереди, UTC")}</th><th class="date">{T("Started, UTC", "Старт, UTC")}</th>
                <th class="date">{T("Finished, UTC", "Конец, UTC")}</th></tr></thead><tbody>
                """);
            foreach (var job in jobs)
            {
                string stateClass = job.Status is "failed" or "interrupted" ? "error" : "";
                page.Append($"<tr><td><a href='/jobs/{E(job.Id)}'><code>{E(job.Id[..8])}</code></a></td>");
                page.Append($"<td>{E(Path.GetFileNameWithoutExtension(job.Request.ProjectFile))}</td><td>{E(Op(job.Request.Operation))}</td>");
                page.Append($"<td class='{stateClass}'>{E(State(job.Status))}</td>");
                foreach (var stamp in new[] { job.QueuedAt, job.StartedAt, job.FinishedAt })
                    page.Append($"<td class='date'>{Time(stamp)}</td>");
                page.Append("</tr>");
            }
            page.Append("</tbody></table>");
        }
        page.Append("</section>");
        if (overview) page.Append($"<iframe class='workspace-pane' src='/history/graph' title='{T("Model history", "История моделей")}'></iframe>");
        return page.Append("</main></body></html>").ToString();
    }

    public static string Detail(string solution, JobInfo job)
    {
        var page = new StringBuilder(WebShell.Begin(T("Job", "Задание"), solution));
        page.Append($"<main><section class='panel detail'><h1>{T("Job", "Задание")}</h1><dl>");
        var fields = new (string Name, string? Value)[]
        {
            ("ID", job.Id), (T("Status", "Состояние"), State(job.Status)), (T("Operation", "Операция"), Op(job.Request.Operation)),
            (T("Module", "Модуль"), job.Request.Module), (T("Project", "Проект"), job.Request.ProjectFile), (T("Weights", "Веса"), job.Request.Weights),
            (T("Weights SHA256", "SHA256 весов"), job.WeightsSha256), (T("Dataset manifest", "Манифест набора"), job.Request.DatasetManifest),
            (T("Manifest SHA256", "SHA256 манифеста"), job.ManifestSha256), (T("Augmentation version", "Версия аугментации"), job.Request.AugmentationVersion),
            (T("Result", "Результат"), job.Result?.Artifact), (T("Diagnostics", "Диагностика"), job.Error)
        };
        foreach (var (name, value) in fields.Where(field => !string.IsNullOrEmpty(field.Value)))
            page.Append($"<dt>{name}</dt><dd>{E(value)}</dd>");
        if (job.Request.ParentJobId is { } parent)
            page.Append($"<dt>{T("Parent job", "Родительское задание")}</dt><dd><a href='/jobs/{E(parent)}'>{E(parent)}</a></dd>");
        if (job.Result is not null)
            page.Append($"<dt>{T("Model history", "История модели")}</dt><dd><a href='/history#job-{E(job.Id)}'>{T("View result", "Показать результат")}</a></dd>");
        return page.Append("</dl></section></main></body></html>").ToString();
    }

    private static string State(string value) => value switch
    {
        "queued" => T("Queued", "В очереди"), "running" => T("Running", "Выполняется"), "completed" => T("Completed", "Завершено"),
        "interrupted" => T("Interrupted", "Прервано"), "failed" => T("Error", "Ошибка"), _ => value
    };

    private static string Op(string value) => value switch
    {
        "train" => T("Training", "Обучение"), "export" => T("Export", "Экспорт"), _ => value
    };

    private static string Time(DateTimeOffset? value) => value is null ? "—"
        : $"<time datetime='{value.Value.UtcDateTime:O}'>{value.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}</time>";

    private static string E(string? value) => WebUtility.HtmlEncode(value) ?? "";
}
