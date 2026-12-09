using System.Net;
using System.Text;
using Ysak.Materials;
using Ysak.Workspaces;
using static Ysak.Web.WebText;

namespace Ysak.Web;

internal static class MaterialPages
{
    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    public static string Render(WorkspaceSnapshot snapshot, ProjectInfo project, IEnumerable<MaterialFolder> candidates,
        MaterialFolder? source, IReadOnlyList<MaterialPair> pairs, int index, bool hasOverlay, bool native,
        IReadOnlyList<string> issues, string? rootError, string rootValue, string? previewError)
    {
        var title = T("Project materials", "Материалы проекта");
        var page = new StringBuilder(WebShell.Begin(title, snapshot.File));
        page.Append($"""
            <link rel="stylesheet" href="/ui/shell/materials.css"><script defer src="/ui/shell/materials.js"></script>
            <main class="material-page"><header class="page-header"><h1>{title} · {E(Path.GetFileNameWithoutExtension(project.File))}</h1>
            <span>{E(project.Task)}</span><a href="/projects">{T("Projects", "Проекты")}</a></header>
            <div class="material-layout"><section class="panel material-list"><h2>{T("Source folders", "Исходные папки")}</h2>
            <form method="post" action="{MaterialEndpoints.Route}" class="material-roots">
            <input type="hidden" name="solutionFile" value="{E(snapshot.File)}"><input type="hidden" name="project" value="{E(project.File)}">
            <label for="folder">{T("Material root", "Корень материалов")}</label>
            <input type="text" id="folder" name="folder" required aria-invalid="{(rootError == null ? "false" : "true")}" value="{E(rootValue)}">
            """);
        if (native) page.Append($"<a class='picker' href='/pick/folder'>{T("Browse…", "Обзор…")}</a>");
        if (source != null)
        {
            page.Append($"<input type='hidden' name='source' value='{E(source.Folder)}'>");
            if (pairs.Count > 0) page.Append($"<input type='hidden' name='stem' value='{E(pairs[index].RelativeStem)}'>");
        }
        page.Append($"<button>{T("Add root", "Добавить корень")}</button><div class='material-root-status'>");
        if (rootError != null)
        {
            string label = T("Root registration error", "Ошибка подключения корня");
            page.Append($"<details><summary title='{label}' aria-label='{label}'>{WebShell.Icon("info-circle")}</summary><span>{E(rootError)}</span></details>");
        }
        page.Append("</div></form>");
        if (snapshot.Roots.Length > 0)
        {
            page.Append($"<details class='material-details'><summary>{T("Registered roots", "Подключённые корни")} ({snapshot.Roots.Length})</summary><ul>");
            foreach (var root in snapshot.Roots) page.Append($"<li>{E(root)}</li>");
            page.Append("</ul></details>");
        }
        if (issues.Count > 0)
        {
            page.Append($"<details class='material-error'><summary>{T("Source discovery errors", "Ошибки поиска материалов")} ({issues.Count})</summary><ul>");
            foreach (var issue in issues) page.Append($"<li>{E(issue)}</li>");
            page.Append("</ul></details>");
        }
        var ordered = candidates.ToArray();
        if (ordered.Length == 0)
            page.Append($"<p class='empty'>{T("No folders with a matching annotation type. Register a root containing material.ysak.json.", "Папок с подходящей разметкой не найдено. Подключите корень, содержащий material.ysak.json.")}</p>");
        else
        {
            page.Append($"<div class='table-scroll'><table><thead><tr><th>{T("Folder", "Папка")}</th><th>{T("Description", "Описание")}</th></tr></thead><tbody>");
            foreach (var item in ordered)
            {
                var link = MaterialEndpoints.Route + MaterialEndpoints.Parameters(project.File, item.Folder);
                var current = item.Folder == source?.Folder ? " aria-current='true'" : "";
                page.Append($"<tr><td><a href='{E(link)}' title='{E(item.Folder)}'{current}>{E(Path.GetFileName(item.Folder))}</a></td><td title='{E(item.Description.Comment)}'>{E(item.Description.Comment)}</td></tr>");
            }
            page.Append("</tbody></table></div>");
        }
        page.Append("</section><section class='panel material-preview'>");
        if (previewError != null)
            page.Append($"<details class='material-error'><summary>{T("Could not open the sample", "Не удалось открыть пример")}</summary>{E(previewError)}</details>");
        else if (source == null)
            page.Append($"<p class='empty'>{T("Select a folder to inspect its annotations.", "Выберите папку для просмотра разметки.")}</p>");
        else
        {
            page.Append($"<h2 title='{E(source.Folder)}'>{E(Path.GetFileName(source.Folder))}</h2><p class='material-comment'>{E(source.Description.Comment)}</p>");
            if (source.Description.Attributes is { Count: > 0 } attributes)
            {
                page.Append("<dl class='material-attributes'>");
                foreach (var (key, value) in attributes.OrderBy(p => p.Key, StringComparer.Ordinal))
                    page.Append($"<dt>{E(key)}</dt><dd>{E(value)}</dd>");
                page.Append("</dl>");
            }
            page.Append($"<div class='table-scroll'><table><thead><tr><th class='material-id'>ID</th><th>{T("Annotated class", "Размеченный класс")}</th></tr></thead><tbody>");
            foreach (var (id, name) in source.Description.Classes.OrderBy(p => p.Key))
                page.Append($"<tr><td class='material-id'>{id}</td><td>{E(name)}</td></tr>");
            page.Append("</tbody></table></div>");
            if (!hasOverlay)
                page.Append($"<p class='empty'>{T("No annotation preview provider for", "Нет модуля просмотра разметки для")} {E(project.Task)}.</p>");
            else if (pairs.Count == 0)
                page.Append($"<p class='empty'>{T("No image and label pairs available.", "Нет доступных пар изображения и разметки.")}</p>");
            else
                AppendSample(page, project, source, pairs, index);
        }
        return page.Append("</section></div></main></body></html>").ToString();
    }

    private static void AppendSample(StringBuilder page, ProjectInfo project, MaterialFolder source, IReadOnlyList<MaterialPair> pairs, int index)
    {
        var stem = pairs[index].RelativeStem;
        var query = MaterialEndpoints.Parameters(project.File, source.Folder, stem);
        string image = MaterialEndpoints.Route + "/preview" + query;
        page.Append($"<nav id='sample' class='material-navigation' aria-label='{T("Samples", "Примеры")}'>");
        void Step(int next, string label)
        {
            if (next < 0 || next >= pairs.Count) page.Append($"<span aria-disabled='true'>{label}</span>");
            else
            {
                var href = MaterialEndpoints.Route + MaterialEndpoints.Parameters(project.File, source.Folder, pairs[next].RelativeStem) + "#sample";
                page.Append($"<a href='{E(href)}'>{label}</a>");
            }
        }
        Step(index - 1, T("Previous", "Предыдущий"));
        page.Append($"<span>{index + 1} / {pairs.Count}</span>");
        Step(index + 1, T("Next", "Следующий"));
        page.Append($"""
            <code title="{E(stem)}">{E(stem)}</code></nav>
            <figure class="material-frame"><canvas id="material-image" data-src="{E(image)}" role="img" aria-label="{T("Source image with annotations", "Исходное изображение с разметкой")}"></canvas>
            <noscript><img src="{E(image)}" alt="{T("Source sample", "Исходный кадр")}"></noscript></figure>
            <div class="material-action"><a id="use-material" class="picker" hidden href="{E("/projects/domain" + query)}">{T("Configure from this material", "Настроить по этому материалу")}</a>
            <span id="material-negative" hidden>{T("No annotations in this frame.", "На этом кадре нет разметки.")}</span>
            <span id="material-image-error" hidden>{T("Could not read this sample.", "Не удалось прочитать пример.")} <a href="{E(image)}">{T("Details", "Подробнее")}</a></span></div>
            """);
    }
}
