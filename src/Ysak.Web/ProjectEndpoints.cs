using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ysak.Materials;
using Ysak.Preview;
using Ysak.Workspaces;
using static Ysak.Web.WebText;

namespace Ysak.Web;

internal static class ProjectEndpoints
{
    public static void Map(WebApplication app, Func<HttpContext, string?> selected,
        Action<HttpContext, string> select)
    {
        var workspaces = app.Services.GetRequiredService<IWorkspaceService>();
        var templates = app.Services.GetServices<IProjectTemplate>().ToDictionary(t => t.Module, StringComparer.OrdinalIgnoreCase);
        var materials = app.Services.GetRequiredService<IMaterialService>();
        var preview = app.Services.GetRequiredService<MaterialPreview>();

        IResult Choose(HttpContext context, WorkspaceSnapshot? solution)
        {
            string key = context.Request.Query["template"].ToString();
            if (key.Length == 0) return Page(ProjectPages.Catalog(templates.Values, solution?.File));
            bool native = SolutionWebHost.HasNativeDialogs(context.Request);
            if (solution == null && key == "empty") return Page(SolutionPage.Render(native, action: "create"));
            return templates.TryGetValue(key, out var template)
                ? Page(ProjectPages.Configure(template, native, solution)) : Results.NotFound();
        }

        app.MapGet("/solutions/new", (HttpContext context) => Choose(context, null));
        app.MapGet("/projects/new", (HttpContext context) => selected(context) is { } file
            ? Choose(context, workspaces.InspectSolution(file)) : Results.LocalRedirect("/solutions"));
        app.MapGet("/projects", (HttpContext context) => selected(context) is { } file
            ? Page(ProjectPages.List(workspaces.InspectSolution(file), templates)) : Results.LocalRedirect("/solutions"));

        Func<HttpContext, Task<IResult>> firstProject = context => CreateProject(context, true);
        Func<HttpContext, Task<IResult>> additionalProject = context => CreateProject(context, false);
        app.MapPost("/solutions/project", firstProject);
        app.MapPost("/projects/create", additionalProject);

        app.MapGet("/projects/domain", (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.LocalRedirect("/solutions");
            var query = context.Request.Query;
            return AssignDomain(file, query["project"].ToString(), query["source"].ToString(), query["stem"].ToString());
        });
        app.MapPost("/projects/domain", async (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.LocalRedirect("/solutions");
            var form = await context.Request.ReadFormAsync();
            if (!PathEquals(Value(form, "solutionFile"), file)) return ChangedSolution();
            return AssignDomain(file, Value(form, "project"), Value(form, "source"), Value(form, "stem"), form);
        });

        async Task<IResult> CreateProject(HttpContext context, bool first)
        {
            string? existing = first ? null : selected(context);
            if (!first && existing == null) return Results.LocalRedirect("/solutions");
            var form = await context.Request.ReadFormAsync();
            if (existing != null && !PathEquals(Value(form, "solutionFile"), existing)) return ChangedSolution();
            if (!templates.TryGetValue(Value(form, "module"), out var template))
                return Results.BadRequest(T("Unknown project template.", "Неизвестный шаблон проекта."));
            var solution = existing == null ? null : workspaces.InspectSolution(existing);
            bool native = SolutionWebHost.HasNativeDialogs(context.Request);
            string name = Value(form, "projectName");
            string task = Value(form, "task");
            if (!IsName(name) || !template.Tasks.Any(t => t.Id == task))
                return Page(ProjectPages.Configure(template, native, solution, form,
                    T("Enter a project name and choose an annotation type.", "Укажите имя проекта и выберите тип разметки.")), 400);
            try
            {
                WorkspaceSnapshot created;
                if (solution == null)
                {
                    string solutionName = Value(form, "solutionName");
                    string file = SolutionPage.NewFile(Value(form, "folder"), solutionName.Length == 0 ? name : solutionName);
                    created = WorkspaceProjectCreator.Create(workspaces, file, name, task, template.Module);
                    select(context, created.File);
                }
                else
                {
                    created = workspaces.CreateUnconfiguredProject(solution.File, name, task, template.Module);
                }
                string projectFile = Path.Combine(Path.GetDirectoryName(created.File)!, name, name + ".ysak");
                return Results.LocalRedirect(MaterialEndpoints.Url(projectFile));
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                app.Logger.LogWarning(ex, "Could not create a project.");
                return Page(ProjectPages.Configure(template, native, solution, form,
                    T("Could not create the project. Check the names, folder and write access.", "Не удалось создать проект. Проверьте имена, папку и права на запись.")), 400);
            }
        }

        IResult AssignDomain(string file, string projectFile, string folder, string stem, IFormCollection? form = null)
        {
            WorkspaceSnapshot solution;
            ProjectInfo project;
            MaterialFolder source;
            try
            {
                solution = workspaces.InspectSolution(file);
                project = workspaces.InspectProject(file, projectFile);
                source = MaterialEndpoints.ReadExample(materials, preview, solution, project, folder, stem);
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                app.Logger.LogWarning(ex, "Could not read a material example for domain assignment.");
                return DomainError(file, projectFile,
                    T("The annotated sample could not be read. Select a readable sample from the project's materials.", "Не удалось прочитать кадр с разметкой. Выберите другой кадр в материалах проекта."));
            }

            WebText.ReturnUrl = "/projects/domain" + MaterialEndpoints.Parameters(project.File, source.Folder, stem);
            var classes = source.Description.Classes;
            string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(classes.OrderBy(pair => pair.Key))));
            if (form == null)
                return Page(ProjectPages.AssignDomain(solution, project, source, stem, hash));

            IResult Error(string message, IFormCollection? values = null) =>
                Page(ProjectPages.AssignDomain(solution, project, source, stem, hash, values, message), 400);
            if (Value(form, "sourceVersion") != hash)
                return Error(T("The material's class list changed. Review the updated list before saving.", "Список классов материала изменился. Проверьте обновлённый список перед сохранением."));

            var selection = form["classIds"].Select(value =>
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : -1).ToArray();
            if (selection.Length == 0 || selection.Distinct().Count() != selection.Length || selection.Any(id => !classes.ContainsKey(id)))
                return Error(T("Select at least one class from this material.", "Выберите хотя бы один класс этого материала."), form);
            try
            {
                string domainFolder = Value(form, "domainFolder");
                if (domainFolder.Length == 0)
                {
                    string name = Value(form, "domainName");
                    if (!IsName(name)) return Error(T("Enter a valid name for the new domain.", "Укажите допустимое имя нового домена."), form);
                    string folderPath = Path.Combine(Path.GetDirectoryName(file)!, name);
                    if (solution.Domains.Any(domain => PathEquals(domain.Folder, folderPath)))
                        return Error(T("A domain with this name already exists. Select it above or enter a different name.", "Домен с этим именем уже существует. Выберите его в списке или укажите другое имя."), form);
                    workspaces.CreateProjectDomain(file, project.File, name, classes, selection);
                }
                else
                {
                    var domain = solution.Domains.FirstOrDefault(d => PathEquals(d.Folder, domainFolder));
                    if (domain == null) return Error(T("Choose a domain from the list.", "Выберите домен из списка."), form);
                    var dictionary = domain.Classes.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
                    if (selection.Any(id => !dictionary.ContainsKey(classes[id])))
                        return Error(T("The selected domain does not contain all the checked classes.", "В выбранном домене есть не все отмеченные классы."), form);
                    workspaces.BindProject(file, project.File, domain.Folder, selection.Select(id => dictionary[classes[id]]).ToArray());
                }
                return Results.LocalRedirect("/projects");
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                app.Logger.LogWarning(ex, "Could not assign a domain.");
                return Error(T("Could not assign the domain. Check the project, domain and write access.", "Не удалось назначить домен. Проверьте проект, домен и права на запись."), form);
            }
        }
    }

    private static IResult Page(string content, int status = 200) =>
        Results.Content(content, "text/html; charset=utf-8", statusCode: status);

    private static string Value(IFormCollection fields, string key) => fields[key].ToString().Trim();

    internal static bool IsInputError(Exception ex) => ex is IOException or InvalidDataException or ArgumentException
        or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or JsonException;

    internal static bool PathEquals(string? a, string? b) => string.Equals(a, b, OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static IResult ChangedSolution() => Page(
        WebShell.Begin(T("Solution changed", "Выбор решения изменился"), back: true) +
        $"<main><p>{T("A different solution is now selected.", "Сейчас выбрано другое решение.")}</p><a href='/projects'>{T("Open projects", "Перейти к проектам")}</a></main></body></html>", 409);

    private static IResult DomainError(string file, string project, string error) => Page(
        WebShell.Begin(T("Assign domain", "Назначить домен"), file) +
        $"<main><p>{error}</p><a href='{System.Net.WebUtility.HtmlEncode(MaterialEndpoints.Url(project))}'>{T("Back to materials", "К материалам")}</a></main></body></html>", 400);

    private static bool IsName(string name) => !string.IsNullOrWhiteSpace(name) && name is not ("." or "..")
        && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.Contains('/') && !name.Contains('\\');
}
