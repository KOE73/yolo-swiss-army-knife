using System.Globalization;
using Ysak.Workspaces;

namespace Ysak.Web;

internal static class ProjectEndpoints
{
    public static void Map(WebApplication app, Func<HttpContext, string?> selected,
        Action<HttpContext, string> select)
    {
        var workspaces = app.Services.GetRequiredService<IWorkspaceService>();
        var templates = app.Services.GetServices<IProjectTemplate>().ToDictionary(t => t.Module, StringComparer.OrdinalIgnoreCase);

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
            ? Page(ProjectPages.List(workspaces.InspectSolution(file))) : Results.LocalRedirect("/solutions"));

        Func<HttpContext, Task<IResult>> firstProject = context => CreateProject(context, true);
        Func<HttpContext, Task<IResult>> additionalProject = context => CreateProject(context, false);
        app.MapPost("/solutions/project", firstProject);
        app.MapPost("/projects/create", additionalProject);
        app.MapPost("/projects/domain", async (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.LocalRedirect("/solutions");
            var fields = await ReadFields(context);
            if (!PathEquals(Value(fields, "solutionFile"), file)) return ChangedSolution();
            try
            {
                string name = DomainName(Value(fields, "domainName"));
                workspaces.CreateDomain(file, name, name, Classes(Value(fields, "classes")));
                return Results.LocalRedirect("/projects");
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                return Page(ProjectPages.List(workspaces.InspectSolution(file), ex.Message, fields), 400);
            }
        });

        async Task<IResult> CreateProject(HttpContext context, bool first)
        {
            string? existing = first ? null : selected(context);
            if (!first && existing == null) return Results.LocalRedirect("/solutions");
            var fields = await ReadFields(context);
            if (existing != null && !PathEquals(Value(fields, "solutionFile"), existing)) return ChangedSolution();
            if (!templates.TryGetValue(Value(fields, "module"), out var template)) return Results.BadRequest("Неизвестный шаблон проекта.");
            var solution = existing == null ? null : workspaces.InspectSolution(existing);
            try
            {
                string project = Value(fields, "projectName"), task = Value(fields, "task");
                if (!template.Tasks.Any(t => t.Id == task)) throw new ArgumentException("Выберите тип разметки из списка.");
                if (solution == null)
                {
                    string name = Value(fields, "solutionName");
                    string file = SolutionPage.NewFile(Value(fields, "folder"), name.Length == 0 ? project : name);
                    var created = WorkspaceProjectCreator.Create(workspaces, file, DomainName(Value(fields, "domainName")),
                        Classes(Value(fields, "classes")), project, task, template.Module);
                    select(context, created.File);
                }
                else
                {
                    string domainPath = Path.GetFullPath(Value(fields, "domainFolder"), Path.GetDirectoryName(solution.File)!);
                    var domain = solution.Domains.FirstOrDefault(d => PathEquals(d.Folder, domainPath))
                        ?? throw new ArgumentException("Выберите домен решения.");
                    string selection = Value(fields, "classIds");
                    if (selection.Length == 0 && Value(fields, "classSelection") == "explicit")
                        throw new ArgumentException("Выберите хотя бы один класс домена.");
                    int[] ids = selection.Length == 0 ? domain.Classes.Keys.Order().ToArray()
                        : selection.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(ParseId).ToArray();
                    if (ids.Length == 0 || ids.Any(id => !domain.Classes.ContainsKey(id)) || ids.Distinct().Count() != ids.Length)
                        throw new ArgumentException("Укажите разные ID из словаря выбранного домена.");
                    workspaces.CreateProject(solution.File, domain.Folder, project, task, template.Module, ids);
                }
                return Results.LocalRedirect("/projects");
            }
            catch (Exception ex) when (IsInputError(ex))
            {
                return Page(ProjectPages.Configure(template, SolutionWebHost.HasNativeDialogs(context.Request), solution, fields, ex.Message), 400);
            }
        }
    }

    private static IResult Page(string content, int status = 200) =>
        Results.Content(content, "text/html; charset=utf-8", statusCode: status);

    private static async Task<Dictionary<string, string>> ReadFields(HttpContext context) =>
        (await context.Request.ReadFormAsync()).ToDictionary(p => p.Key, p => p.Value.ToString().Trim());

    private static string Value(IReadOnlyDictionary<string, string> values, string key) => values.GetValueOrDefault(key, "");

    private static bool IsInputError(Exception ex) => ex is IOException or InvalidDataException or ArgumentException
        or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException;

    private static bool PathEquals(string a, string b) => string.Equals(a, b, OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static IResult ChangedSolution() => Results.Content(
        WebShell.Begin("Выбор решения изменился", back: true)
        + "<main><p>В другой вкладке выбрано другое решение.</p><a href='/projects'>Перейти к его проектам</a></main></body></html>",
        "text/html; charset=utf-8", statusCode: 409);

    private static string DomainName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.') ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException("Введите имя папки домена без пути и специальных символов.");
        return name;
    }

    private static int ParseId(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        ? id : throw new ArgumentException("ID класса должен быть целым неотрицательным числом.");

    private static Dictionary<int, string> Classes(string text)
    {
        var result = new Dictionary<int, string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) throw new ArgumentException("В каждой строке укажите ID, пробел и название класса.");
            if (!result.TryAdd(ParseId(parts[0]), parts[1]) || !names.Add(parts[1]))
                throw new ArgumentException("Каждому классу нужны уникальные ID и название.");
        }
        if (result.Count == 0) throw new ArgumentException("Добавьте хотя бы один класс домена.");
        return result;
    }
}
