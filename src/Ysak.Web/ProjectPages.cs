using System.Globalization;
using System.Net;
using System.Text;
using Ysak.Materials;
using Ysak.Workspaces;
using static Ysak.Web.WebText;

namespace Ysak.Web;

internal static class ProjectPages
{
    public static string Catalog(IEnumerable<IProjectTemplate> templates, string? solutionFile = null)
    {
        string title = solutionFile == null ? T("Create project or solution", "Создать проект или решение") : T("Add project", "Добавить проект");
        string route = solutionFile == null ? "/solutions/new" : "/projects/new";
        var page = new StringBuilder(WebShell.Begin(title, solutionFile, back: solutionFile == null));
        page.Append($"<main><div class='page-header'><h1>{title}</h1></div><section class='panel table-scroll'><table><thead><tr><th>{T("Template", "Шаблон")}</th><th>{T("Purpose", "Назначение")}</th><th>{T("Tasks", "Типы задач")}</th></tr></thead><tbody>");
        if (solutionFile == null)
            page.Append($"<tr><td class='nowrap'><a href='/solutions/new?template=empty'>{T("Empty solution", "Пустое решение")}</a></td><td>{T("Add projects later.", "Проекты можно добавить позже.")}</td><td>—</td></tr>");
        foreach (var template in templates.OrderBy(t => t.Title, StringComparer.CurrentCulture))
        {
            string href = route + "?template=" + Uri.EscapeDataString(template.Module);
            page.Append($"<tr><td class='nowrap'><a href='{E(href)}'>{E(template.Title)}</a></td><td>{E(template.Description)}</td><td>{E(string.Join(", ", template.Tasks.Select(t => t.Title)))}</td></tr>");
        }
        return page.Append("</tbody></table></section></main></body></html>").ToString();
    }

    public static string Configure(IProjectTemplate template, bool nativeDialogs, WorkspaceSnapshot? solution = null,
        IFormCollection? values = null, string? error = null)
    {
        string title = $"{T("New project", "Новый проект")} · {template.Title}";
        var page = new StringBuilder(WebShell.Begin(title, solution?.File, back: solution == null));
        string action = solution == null ? "/solutions/project" : "/projects/create";
        page.Append($"<main class='start'><section class='panel'><h1>{E(title)}</h1><form method='post' action='{action}'>");
        page.Append($"<input type='hidden' name='module' value='{E(template.Module)}'>");
        page.Append($"<label for='projectName'>{T("Project name", "Имя проекта")}</label><input id='projectName' name='projectName' required value='{Value(values, "projectName")}'>");
        page.Append($"<label for='task'>{T("Annotation type", "Тип разметки")}</label><select name='task' id='task' required>");
        foreach (var task in template.Tasks)
            page.Append($"<option value='{E(task.Id)}'{Selected(values, "task", task.Id)}>{E(task.Title)}</option>");
        page.Append("</select>");
        if (solution == null)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "YSAK");
            page.Append($"<label for='solutionName'>{T("Solution name", "Имя решения")}</label><input id='solutionName' name='solutionName' placeholder='{T("Same as project", "Как у проекта")}' value='{Value(values, "solutionName")}'>");
            page.Append($"<label for='folder'>{T("Parent folder", "Родительская папка")}</label><div class='path-field'><input id='folder' name='folder' required value='{Value(values, "folder", folder)}'>");
            if (nativeDialogs) page.Append($"<a class='picker' href='/pick/folder'>{T("Choose folder…", "Выбрать папку…")}</a>");
            page.Append("</div>");
        }
        else
        {
            page.Append($"<input type='hidden' name='solutionFile' value='{E(solution.File)}'>");
        }
        string catalog = solution == null ? "/solutions/new" : "/projects/new";
        page.Append($"<div class='actions'><button type='submit'>{(solution == null ? T("Create solution and project", "Создать решение и проект") : T("Create project", "Создать проект"))}</button>");
        page.Append($"<a href='{catalog}'>{T("Change template", "Выбрать другой шаблон")}</a>");
        AppendError(page, error);
        return page.Append("</div></form></section></main></body></html>").ToString();
    }

    public static string List(WorkspaceSnapshot solution, IReadOnlyDictionary<string, IProjectTemplate> templates)
    {
        string heading = T("Projects", "Проекты");
        var page = new StringBuilder(WebShell.Begin(heading, solution.File));
        page.Append($"<main class='projects-page'><div class='page-header'><h1>{heading}</h1><a href='/projects/new'>{T("Add project…", "Добавить проект…")}</a></div><section class='panel'>");
        if (solution.Projects.Length == 0) page.Append($"<p class='empty'>{T("This solution has no projects.", "В решении пока нет проектов.")}</p>");
        else
        {
            page.Append($"<div class='table-scroll'><table><thead><tr><th>{T("Project", "Проект")}</th><th>{T("Domain", "Домен")}</th><th>{T("Module", "Модуль")}</th><th>{T("Task", "Тип задачи")}</th><th>{T("Class IDs", "ID классов")}</th><th>{T("Actions", "Действия")}</th></tr></thead><tbody>");
            foreach (var project in solution.Projects)
            {
                string? domain = solution.Domains.FirstOrDefault(d => ProjectEndpoints.PathEquals(d.Folder, project.DomainFolder))?.Name;
                string classes = project.ClassIds.Length == 0 ? "—" : string.Join(", ", project.ClassIds);
                string path = E(Path.GetRelativePath(Path.GetDirectoryName(solution.File)!, project.File));
                IProjectTemplate? template = project.Module == null ? null : templates.GetValueOrDefault(project.Module);
                string task = template?.Tasks.FirstOrDefault(t => t.Id == project.Task)?.Title ?? project.Task ?? "—";
                string warningText = project.Module != null && project.ClassIds.Length > 0
                    ? T("This project uses a subset of the domain classes.", "В проекте используется часть классов домена.")
                    : T("The project configuration needs attention.", "Проверьте настройки проекта.");
                string warning = project.Warnings.Length > 0
                    ? $" <span class='project-warning' title='{E(warningText)}'>{WebShell.Icon("alert-triangle")}</span>" : "";
                string action = project.Task == null ? "—" : $"<a href='{E(MaterialEndpoints.Url(project.File))}'>{T("Materials…", "Материалы…")}</a>";
                page.Append($"<tr><td class='nowrap'><span data-tooltip='{E(project.File)}'>{path}</span></td><td>{E(domain ?? T("Unassigned", "Не назначен"))}</td><td>{E(template?.Title ?? project.Module ?? "—")}</td><td>{E(task)}</td><td>{E(classes)}{warning}</td><td class='nowrap'>{action}</td></tr>");
            }
            page.Append("</tbody></table></div>");
        }
        page.Append("</section>");
        if (solution.Domains.Length > 0)
        {
            page.Append($"<div class='page-header'><h2>{T("Domains", "Домены")}</h2></div>");
            page.Append($"<section class='panel table-scroll'><table><thead><tr><th>{T("Domain", "Домен")}</th><th>{T("Classes", "Классы")}</th><th>{T("Folder", "Папка")}</th></tr></thead><tbody>");
            foreach (var domain in solution.Domains)
            {
                string classes = string.Join(", ", domain.Classes.OrderBy(c => c.Key).Select(c => $"{c.Key.ToString(CultureInfo.InvariantCulture)} {c.Value}"));
                string relative = Path.GetRelativePath(Path.GetDirectoryName(solution.File)!, domain.Folder);
                page.Append($"<tr><td>{E(domain.Name)}</td><td>{E(classes)}</td><td>{E(relative)}</td></tr>");
            }
            page.Append("</tbody></table></section>");
        }
        return page.Append("</main></body></html>").ToString();
    }

    public static string AssignDomain(WorkspaceSnapshot solution, ProjectInfo project, MaterialFolder source, string stem,
        string sourceVersion, IFormCollection? values = null, string? error = null)
    {
        string title = T("Assign domain", "Назначить домен");
        var page = new StringBuilder(WebShell.Begin(title, solution.File));
        var known = source.Description.Classes;
        string currentDomain = values == null ? project.DomainFolder ?? "" : values["domainFolder"].ToString();
        string review = MaterialEndpoints.Route + MaterialEndpoints.Parameters(project.File, source.Folder, stem);
        var selectedIds = values?["classIds"].OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (values == null && solution.Domains.FirstOrDefault(domain => ProjectEndpoints.PathEquals(currentDomain, domain.Folder)) is { } assigned)
        {
            var previouslySelected = project.ClassIds.Select(id => assigned.Classes[id]).ToHashSet(StringComparer.Ordinal);
            var matchingIds = known.Where(pair => previouslySelected.Contains(pair.Value))
                .Select(pair => pair.Key.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
            if (matchingIds.Count > 0) selectedIds = matchingIds;
        }
        page.Append($"<main class='start'><div class='page-header'><h1>{title} · {E(Path.GetFileNameWithoutExtension(project.File))}</h1><a href='{E(review)}'>{T("Back to sample", "К просмотру кадра")}</a></div><section class='panel'><form method='post' action='/projects/domain'>");
        page.Append($"<input type='hidden' name='solutionFile' value='{E(solution.File)}'><input type='hidden' name='project' value='{E(project.File)}'><input type='hidden' name='source' value='{E(source.Folder)}'><input type='hidden' name='stem' value='{E(stem)}'><input type='hidden' name='sourceVersion' value='{E(sourceVersion)}'>");
        page.Append($"<label for='domainFolder'>{T("Domain", "Домен")}</label><select id='domainFolder' name='domainFolder'><option value=''>{T("Create from these labels", "Создать по этой разметке")}</option>");
        foreach (var domain in solution.Domains)
        {
            int count = domain.Classes.Values.Intersect(known.Values, StringComparer.Ordinal).Count();
            if (count == 0) continue;
            string selected = ProjectEndpoints.PathEquals(currentDomain, domain.Folder) ? " selected" : "";
            page.Append($"<option value='{E(domain.Folder)}'{selected}>{E(domain.Name)} ({count}/{known.Count})</option>");
        }
        page.Append($"</select><label for='domainName' data-domain-name>{T("New domain name", "Имя нового домена")}</label><input id='domainName' name='domainName' autocomplete='off' value='{Value(values, "domainName")}' data-domain-name>");
        page.Append($"<span id='project-classes'>{T("Classes from the source", "Классы из источника")}</span><div class='project-classes'><fieldset aria-labelledby='project-classes'>");
        foreach (var (classId, name) in known.OrderBy(pair => pair.Key))
        {
            string id = classId.ToString(CultureInfo.InvariantCulture);
            string check = selectedIds == null || selectedIds.Contains(id) ? " checked" : "";
            page.Append($"<label><input type='checkbox' name='classIds' value='{id}'{check}><code>{id}</code> {E(name)}</label>");
        }
        page.Append($"</fieldset></div><span class='hint'>{T("When using an existing domain, classes are matched by name.", "В существующем домене классы сопоставляются по имени.")}</span>");
        page.Append($"<div class='actions'><button type='submit'>{T("Assign to project", "Назначить проекту")}</button>");
        AppendError(page, error);
        return page.Append("</div></form></section><script defer src='/ui/shell/project-classes.js'></script></main></body></html>").ToString();
    }

    private static void AppendError(StringBuilder page, string? error)
    {
        if (error != null)
            page.Append($"<details class='error'><summary>{T("Error", "Ошибка")}</summary>{E(error)}</details>");
    }

    private static string Value(IFormCollection? values, string key, string defaultValue = "") =>
        E(values == null || !values.TryGetValue(key, out var value) ? defaultValue : value.ToString());

    private static string Selected(IFormCollection? values, string key, string option) =>
        values != null && values[key].ToString() == option ? " selected" : "";

    private static string E(string text) => WebUtility.HtmlEncode(text);
}
