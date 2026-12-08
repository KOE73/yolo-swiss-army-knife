using System.Net;
using System.Text;
using Ysak.Reporting;

namespace Ysak.Web;

internal static class WebShell
{
    private const string AssetPrefix = "Ysak.Shell.";
    private static readonly Dictionary<string, string> Types = new()
    {
        [".css"] = "text/css", [".js"] = "text/javascript", [".woff"] = "font/woff"
    };

    public static IResult Asset(string name)
    {
        if (name == "themes.css") return Results.Text(ReportStyles.Palette, "text/css");
        if (name == "graph.css") return Results.Text(ReportStyles.Graph, "text/css");
        if (Path.GetFileName(name) != name || !Types.TryGetValue(Path.GetExtension(name), out var type))
            return Results.NotFound();
        var stream = typeof(WebShell).Assembly.GetManifestResourceStream(AssetPrefix + name);
        return stream == null ? Results.NotFound() : Results.Stream(stream, type);
    }

    public static string Icon(string name) => $"<i class='ti ti-{name}' aria-hidden='true'></i>";

    public static string Begin(string title, string? solution = null, bool back = false, bool embedded = false)
    {
        var page = new StringBuilder($"""
            <!doctype html><html lang="ru" class="lu-shell" data-theme="cream" data-density="nano" data-panel-scheme="compact" data-tooltips="true">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(title)}</title>
            <link rel="icon" href="/favicon.ico" type="image/x-icon">
            <link rel="stylesheet" href="/ui/shell/themes.css"><link rel="stylesheet" href="/ui/shell/tabler-icons.css">
            <link rel="stylesheet" href="/ui/shell/shell.css"><link rel="stylesheet" href="/ui/shell/graph.css">
            <link rel="stylesheet" href="/ui/shell/workspace.css"><script src="/ui/shell/appearance.js"></script>
            <script defer src="/ui/shell/ui-tooltip.js"></script></head><body>
            """);
        if (embedded) return page.ToString();
        page.Append("<header class='shell-topbar'><strong class='shell-brand'><img src='/favicon.ico' width='20' height='20' alt=''> YSAK</strong>");
        if (solution != null) page.Append($"<span class='context'>{WebUtility.HtmlEncode(Path.GetFileName(solution))}</span>");
        page.Append("<nav class='page-links' aria-label='Навигация'>");
        if (back) page.Append("<a href='/solutions'>К недавним решениям</a>");
        if (solution != null)
        {
            foreach (var (name, url) in new[] { ("Решения", "/solutions"), ("Обзор", "/"), ("Проекты", "/projects"), ("Очередь", "/jobs"), ("История моделей", "/history") })
                page.Append($"<a href='{url}'>{name}</a>");
        }
        page.Append("</nav><span class='shell-stats'></span>");
        page.Append($"""
            <details class="appearance"><summary aria-label="Оформление">{Icon("palette")} <span id="appearance-name">Кремовая · NANO</span></summary>
            <div class="appearance-menu"><strong>Цветовая схема</strong>
            """);
        void Option(string group, string id, string label, string icon)
        {
            var sample = group == "panelScheme" ? $"<span class='panel-scheme-sample' data-sample='{id}' aria-hidden='true'><span></span><span></span></span>" : Icon(icon);
            page.Append($"<button type='button' data-setting='{group}' data-value='{id}' aria-label='{label}'>{sample} {label} {Icon("check")}</button>");
        }
        Option("theme", "light", "Светлая", "sun");
        Option("theme", "cream", "Кремовая", "ice-cream");
        Option("theme", "emerald", "Изумрудная", "trees");
        Option("theme", "dark", "Тёмная", "moon");
        page.Append("<strong>Плотность</strong>");
        Option("density", "nano", "Ультракомпактная", "baseline-density-small");
        Option("density", "mini", "Компактная", "baseline-density-medium");
        Option("density", "norm", "Обычная", "baseline-density-large");
        page.Append("<strong>Границы панелей</strong>");
        Option("panelScheme", "compact", "Слитно", "");
        Option("panelScheme", "rounded", "Скруглённые", "");
        Option("panelScheme", "square", "Прямые", "");
        page.Append($"<strong>Подсказки</strong><button type='button' role='switch' data-setting='tooltips'>{Icon("eye")} Показывать подсказки</button></div></details></header>");
        return page.ToString();
    }
}
