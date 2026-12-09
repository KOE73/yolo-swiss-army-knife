using static Ysak.Web.WebText;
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
            <!doctype html><html lang="{Language}" class="lu-shell" data-theme="cream" data-density="nano" data-panel-scheme="compact" data-tooltips="true">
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
        page.Append($"<nav class='page-links' aria-label='{T("Navigation", "Навигация")}'>");
        if (back) page.Append($"<a href='/solutions'>{T("Back to recent solutions", "К недавним решениям")}</a>");
        if (solution != null)
        {
            foreach (var (name, url) in new[] { (T("Solutions", "Решения"), "/solutions"), (T("Overview", "Обзор"), "/"), (T("Projects", "Проекты"), "/projects"), (T("Queue", "Очередь"), "/jobs"), (T("Model history", "История моделей"), "/history") })
                page.Append($"<a href='{url}'>{name}</a>");
        }
        page.Append("</nav><span class='shell-stats'></span>");
        page.Append($"""
            <details class="appearance"><summary aria-label="{T("Appearance", "Оформление")}">{Icon("palette")} <span id="appearance-name">{T("Cream · NANO", "Кремовая · NANO")}</span></summary>
            <div class="appearance-menu"><strong>{T("Color theme", "Цветовая схема")}</strong>
            """);
        void Option(string group, string id, string label, string icon)
        {
            var sample = group == "panelScheme" ? $"<span class='panel-scheme-sample' data-sample='{id}' aria-hidden='true'><span></span><span></span></span>" : Icon(icon);
            page.Append($"<button type='button' data-setting='{group}' data-value='{id}' aria-label='{label}'>{sample} {label} {Icon("check")}</button>");
        }
        Option("theme", "light", T("Light", "Светлая"), "sun");
        Option("theme", "cream", T("Cream", "Кремовая"), "ice-cream");
        Option("theme", "emerald", T("Emerald", "Изумрудная"), "trees");
        Option("theme", "dark", T("Dark", "Тёмная"), "moon");
        page.Append($"<strong>{T("Density", "Плотность")}</strong>");
        Option("density", "nano", T("Ultra-compact", "Ультракомпактная"), "baseline-density-small");
        Option("density", "mini", T("Compact", "Компактная"), "baseline-density-medium");
        Option("density", "norm", T("Normal", "Обычная"), "baseline-density-large");
        page.Append($"<strong>{T("Panel borders", "Границы панелей")}</strong>");
        Option("panelScheme", "compact", T("Joined", "Слитно"), "");
        Option("panelScheme", "rounded", T("Rounded", "Скруглённые"), "");
        Option("panelScheme", "square", T("Square", "Прямые"), "");
        page.Append($"<strong>{T("Tooltips", "Подсказки")}</strong><button type='button' role='switch' data-setting='tooltips'>{Icon("eye")} {T("Show tooltips", "Показывать подсказки")}</button></div></details>");
        string returnUrl = Uri.EscapeDataString(ReturnUrl);
        string next = Language == "en" ? "ru" : "en";
        string label = T("Switch to Russian", "Переключить на английский");
        page.Append($"<a class='picker' data-language='{next}' lang='{next}' hreflang='{next}' aria-label='{label}' data-tooltip='{label}' href='/language/{next}?returnUrl={returnUrl}'>{next.ToUpperInvariant()}</a></header>");
        return page.ToString();
    }
}
