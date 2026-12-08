using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Workspaces;

namespace Ysak.Web;

internal static class ProjectPages
{
    public static string Catalog(IEnumerable<IProjectTemplate> templates, string? solutionFile = null)
    {
        string title = solutionFile == null ? "Создать проект или решение" : "Добавить проект";
        string route = solutionFile == null ? "/solutions/new" : "/projects/new";
        var page = new StringBuilder(WebShell.Begin(title, solutionFile, back: solutionFile == null));
        page.Append($"<main><div class='page-header'><h1>{title}</h1></div><section class='panel' aria-label='Шаблоны'><div class='table-scroll'><table><thead><tr><th>Шаблон</th><th>Назначение</th><th>Типы задач</th></tr></thead><tbody>");
        if (solutionFile == null)
            page.Append("<tr><td class='nowrap'><a href='/solutions/new?template=empty'>Пустое решение</a></td><td>Домены и проекты можно добавить позже.</td><td>—</td></tr>");
        foreach (var template in templates.OrderBy(t => t.Title, StringComparer.CurrentCulture))
        {
            string href = route + "?template=" + Uri.EscapeDataString(template.Module);
            page.Append($"<tr><td class='nowrap'><a href='{E(href)}'>{E(template.Title)}</a></td><td>{E(template.Description)}</td><td>{E(string.Join(", ", template.Tasks.Select(t => t.Title)))}</td></tr>");
        }
        return page.Append("</tbody></table></div></section></main></body></html>").ToString();
    }

    public static string Configure(IProjectTemplate template, bool nativeDialogs, WorkspaceSnapshot? solution = null,
        IReadOnlyDictionary<string, string>? values = null, string? error = null)
    {
        string title = $"Новый проект · {template.Title}";
        var page = new StringBuilder(WebShell.Begin(title, solution?.File, back: solution == null));
        string action = solution == null ? "/solutions/project" : "/projects/create";
        page.Append($"<main class='start'><section class='panel'><h1>{E(title)}</h1><form method='post' action='{action}'>");
        page.Append($"<input type='hidden' name='module' value='{E(template.Module)}'>");
        page.Append($"<label for='projectName'>Имя проекта</label><input id='projectName' name='projectName' required value='{Value(values, "projectName")}'>");
        page.Append("<label for='task'>Тип задачи</label><select name='task' id='task' required>");
        foreach (var task in template.Tasks)
            page.Append($"<option value='{E(task.Id)}'{Selected(values, "task", task.Id)}>{E(task.Title)}</option>");
        page.Append("</select>");
        if (solution == null)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YSAK");
            page.Append($"<label for='solutionName'>Имя решения</label><input id='solutionName' name='solutionName' placeholder='Как у проекта' value='{Value(values, "solutionName")}'>");
            page.Append($"<label for='folder'>Родительская папка</label><div class='path-field'><input id='folder' name='folder' required value='{Value(values, "folder", folder)}'>");
            if (nativeDialogs) page.Append("<a class='picker' href='/pick/folder'>Выбрать папку…</a>");
            page.Append("</div>");
            AppendDomainFields(page, values);
        }
        else
        {
            page.Append($"<input type='hidden' name='solutionFile' value='{E(solution.File)}'>");
            page.Append("<script defer src='/ui/shell/project-classes.js'></script><label for='domainFolder'>Домен</label><select id='domainFolder' name='domainFolder' required>");
            foreach (var domain in solution.Domains)
                page.Append($"<option value='{E(domain.Folder)}'{Selected(values, "domainFolder", domain.Folder)}>{E(domain.Name)}</option>");
            page.Append("</select>");
            AppendClassPicker(page, solution.Domains, values);
        }
        bool needsDomain = solution is { Domains.Length: 0 };
        page.Append("<div class='actions'>");
        if (needsDomain)
            page.Append("<a href='/projects#new-domain'>Создать домен</a>");
        else
            page.Append($"<button type='submit'>{(solution == null ? "Создать решение и проект" : "Создать проект")}</button>");
        string catalog = solution == null ? "/solutions/new" : "/projects/new";
        page.Append($"<a href='{catalog}'>Выбрать другой шаблон</a>");
        AppendError(page, error);
        return page.Append("</div></form></section></main></body></html>").ToString();
    }

    public static string List(WorkspaceSnapshot solution, string? error = null, IReadOnlyDictionary<string, string>? values = null)
    {
        var page = new StringBuilder(WebShell.Begin("Проекты", solution.File));
        page.Append("<main class='projects-page'><div class='page-header'><h1>Проекты</h1><a href='/projects/new'>Добавить проект…</a></div><section class='panel' aria-label='Проекты решения'>");
        if (solution.Projects.Length == 0) page.Append("<p class='empty'>В решении пока нет проектов.</p>");
        else
        {
            page.Append("<div class='table-scroll'><table><thead><tr><th>Проект</th><th>Домен</th><th>Модуль</th><th>Тип задачи</th><th>ID классов</th></tr></thead><tbody>");
            foreach (var project in solution.Projects)
            {
                string? domain = solution.Domains.FirstOrDefault(d => d.Folder == project.DomainFolder)?.Name;
                string classes = project.ClassIds.Length == 0 ? "—" : string.Join(", ", project.ClassIds);
                string path = E(Path.GetRelativePath(Path.GetDirectoryName(solution.File)!, project.File));
                string warning = project.Warnings.Length > 0
                    ? $" <details class='project-warning'><summary>Предупреждение</summary>{E(string.Join(" ", project.Warnings))}</details>" : "";
                page.Append($"<tr><td class='nowrap'><span data-tooltip='{E(project.File)}'>{path}</span></td><td>{E(domain ?? "—")}</td><td>{E(project.Module ?? "—")}</td><td>{E(project.Task ?? "—")}</td><td>{E(classes)}{warning}</td></tr>");
            }
            page.Append("</tbody></table></div>");
        }
        page.Append("</section><div class='page-header'><h2>Домены</h2></div>");
        if (solution.Domains.Length > 0)
        {
            page.Append("<section class='panel table-scroll' aria-label='Домены решения'><table><thead><tr><th>Домен</th><th>Классы</th><th>Папка</th></tr></thead><tbody>");
            foreach (var domain in solution.Domains)
            {
                string classes = string.Join(", ", domain.Classes.OrderBy(c => c.Key).Select(c => $"{c.Key.ToString(CultureInfo.InvariantCulture)} {c.Value}"));
                string relative = Path.GetRelativePath(Path.GetDirectoryName(solution.File)!, domain.Folder);
                page.Append($"<tr><td>{E(domain.Name)}</td><td>{E(classes)}</td><td>{E(relative)}</td></tr>");
            }
            page.Append("</tbody></table></section>");
        }
        page.Append("<div class='start'><section class='panel' id='new-domain'><h2>Новый домен</h2><form method='post' action='/projects/domain'>");
        page.Append($"<input type='hidden' name='solutionFile' value='{E(solution.File)}'>");
        AppendDomainFields(page, values);
        page.Append("<div class='actions'><button type='submit'>Создать домен</button>");
        AppendError(page, error);
        return page.Append("</div></form></section></div></main></body></html>").ToString();
    }

    private static void AppendDomainFields(StringBuilder page, IReadOnlyDictionary<string, string>? values)
    {
        page.Append($"<label for='domainName'>Имя домена</label><input id='domainName' name='domainName' required placeholder='Мешки' value='{Value(values, "domainName")}'>");
        page.Append($"<label for='classes'>Классы домена</label><textarea id='classes' name='classes' rows='3' required aria-describedby='classes-format' placeholder='0 мешок&#10;2 текст'>{Value(values, "classes")}</textarea>");
        page.Append("<span class='hint' id='classes-format'>Одна строка на класс. Укажите ID и имя через пробел.</span>");
    }

    private static void AppendClassPicker(StringBuilder page, DomainInfo[] domains, IReadOnlyDictionary<string, string>? values)
    {
        if (domains.Length == 0) return;
        var selectedDomain = domains.FirstOrDefault(domain => domain.Folder == values?.GetValueOrDefault("domainFolder")) ?? domains[0];
        string ids = values?.GetValueOrDefault("classIds") ?? "";
        bool restoreSelection = values?.GetValueOrDefault("classSelection") == "explicit" || !string.IsNullOrWhiteSpace(ids);
        var selectedIds = ids.Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        page.Append("<input type='hidden' name='classSelection' value='explicit'><span id='project-classes'>Классы проекта</span><div class='project-classes'>");
        foreach (var domain in domains)
        {
            bool active = domain.Folder == selectedDomain.Folder;
            page.Append($"<fieldset aria-labelledby='project-classes' data-domain='{E(domain.Folder)}'{(active ? "" : " hidden disabled")}>");
            foreach (var (classId, name) in domain.Classes.OrderBy(pair => pair.Key))
            {
                string id = classId.ToString(CultureInfo.InvariantCulture);
                bool check = !active || !restoreSelection || selectedIds.Contains(id);
                page.Append($"<label><input type='checkbox' name='classIds' value='{id}'{(check ? " checked" : "")}><code>{id}</code> {E(name)}</label>");
            }
            page.Append("</fieldset>");
        }
        page.Append("</div>");
    }

    private static void AppendError(StringBuilder page, string? error)
    {
        if (!string.IsNullOrWhiteSpace(error))
            page.Append($"<details class='error'><summary>Ошибка</summary>{E(error)}</details>");
    }

    private static string Value(IReadOnlyDictionary<string, string>? values, string key, string fallback = "") =>
        E(values != null && values.TryGetValue(key, out var value) ? value : fallback);

    private static string Selected(IReadOnlyDictionary<string, string>? values, string key, string option) =>
        values != null && values.TryGetValue(key, out var value) && value == option ? " selected" : "";

    private static string E(string text) => WebUtility.HtmlEncode(text);
}
