using Ysak.Materials;
using Ysak.Preview;
using Ysak.Workspaces;
using Ysak.Yolo;
using static Ysak.Web.WebText;

namespace Ysak.Web;

internal static class MaterialEndpoints
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    internal const string Route = "/projects/materials";

    public static void AddServices(IServiceCollection services)
    {
        services.AddSingleton<IMaterialService, MaterialService>();
        services.AddYoloAnnotationOverlays();
        services.AddSingleton<MaterialPreview>();
    }

    public static string Url(string project) => Route + Parameters(project);

    internal static string Parameters(string project, string? source = null, string? stem = null)
    {
        var query = QueryString.Create("project", project);
        if (source != null) query = query.Add("source", source);
        if (stem != null) query = query.Add("stem", stem);
        return query.ToString();
    }

    public static MaterialFolder ReadSource(IMaterialService materials, WorkspaceSnapshot solution, ProjectInfo project, string folder)
    {
        var known = FindProject(solution, project.File);
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException(T("Select a material folder.", "Выберите папку материалов."));
        string sourcePath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        foreach (string root in solution.Roots)
        {
            var relative = Path.GetRelativePath(root, sourcePath);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || Path.IsPathRooted(relative)) continue;
            string path = root;
            RejectLink(path);
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                if (part == ".") continue;
                path = Path.Combine(path, part);
                RejectLink(path);
            }
            var source = materials.ReadDescription(sourcePath);
            if (source.Description.Task != known.Task)
                throw new InvalidDataException(T("The annotation type differs from the project task.", "Тип разметки отличается от задачи проекта."));
            return source;
        }
        throw new ArgumentException(T("Choose a material folder under a registered root.", "Выберите папку материалов внутри подключённого корня."));
    }

    public static MaterialFolder ReadExample(IMaterialService materials, MaterialPreview preview, WorkspaceSnapshot solution,
        ProjectInfo project, string folder, string stem)
    {
        var candidate = ReadSource(materials, solution, project, folder);
        _ = preview.Render(candidate.Folder, stem, out bool annotated);
        if (!annotated)
            throw new InvalidDataException(T("Choose a sample with an annotation.", "Выберите кадр с разметкой."));
        return candidate;
    }

    private static void RejectLink(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException(T("Symbolic links in material paths are unsupported.", "Ссылки в пути к папке материалов не поддерживаются."));
    }

    private static ProjectInfo FindProject(WorkspaceSnapshot snapshot, string file) =>
        snapshot.Projects.FirstOrDefault(p => Paths.Equals(p.File, file) && !string.IsNullOrEmpty(p.Task))
        ?? throw new ArgumentException(T("Select a project from the current solution.", "Выберите проект текущего решения."));

    public static void Map(WebApplication app, Func<HttpContext, string?> selected)
    {
        var workspaces = app.Services.GetRequiredService<IWorkspaceService>();
        var materials = app.Services.GetRequiredService<IMaterialService>();
        var preview = app.Services.GetRequiredService<MaterialPreview>();
        var tasks = app.Services.GetServices<IAnnotationOverlayProvider>().Select(p => p.Task).ToHashSet(StringComparer.Ordinal);

        IResult Page(HttpContext context, WorkspaceSnapshot snapshot, ProjectInfo project, string? folder, string? stem,
            string? rootError = null, int status = 200, string rootValue = "")
        {
            var candidates = new Dictionary<string, MaterialFolder>(Paths);
            var issues = new List<string>();
            foreach (var root in snapshot.Roots)
            {
                try
                {
                    foreach (var candidate in materials.Discover([root]))
                        if (candidate.Description.Task == project.Task) candidates.TryAdd(candidate.Folder, candidate);
                }
                catch (Exception e) when (InputError(e)) { issues.Add($"{root} · {e.Message}"); }
            }
            MaterialFolder? source = null;
            IReadOnlyList<MaterialPair> pairs = [];
            int index = 0;
            string? previewError = null;
            if (!string.IsNullOrEmpty(folder))
            {
                try
                {
                    source = ReadSource(materials, snapshot, project, folder);
                    pairs = materials.ReadPairs(source.Folder);
                    if (stem != null)
                    {
                        index = Enumerable.Range(0, pairs.Count).FirstOrDefault(i => pairs[i].RelativeStem == stem, -1);
                        if (index < 0) throw new FileNotFoundException(T("Unknown sample.", "Пример не найден."));
                    }
                }
                catch (Exception e) when (InputError(e)) { previewError = e.Message; status = 400; pairs = []; }
            }
            var body = MaterialPages.Render(snapshot, project, candidates.Values.OrderBy(m => m.Folder, Paths),
                source, pairs, index, tasks.Contains(project.Task!), SolutionWebHost.HasNativeDialogs(context.Request),
                issues, rootError, rootValue, previewError);
            return Results.Content(body, "text/html; charset=utf-8", statusCode: status);
        }

        app.MapGet(Route, (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.LocalRedirect("/solutions");
            try
            {
                var snapshot = workspaces.InspectSolution(file);
                var query = context.Request.Query;
                return Page(context, snapshot, FindProject(snapshot, query["project"].ToString()),
                    query["source"].FirstOrDefault(), query["stem"].FirstOrDefault());
            }
            catch (Exception e) when (InputError(e)) { return Results.BadRequest(e.Message); }
        });

        app.MapGet(Route + "/preview", (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.NotFound();
            try
            {
                var snapshot = workspaces.InspectSolution(file);
                var query = context.Request.Query;
                var source = ReadSource(materials, snapshot, FindProject(snapshot, query["project"].ToString()), query["source"].ToString());
                context.Response.Headers.XContentTypeOptions = "nosniff";
                var image = preview.Render(source.Folder, query["stem"].ToString(), out bool annotated);
                context.Response.Headers["X-Ysak-Annotated"] = annotated ? "true" : "false";
                return Results.File(image, "image/png");
            }
            catch (Exception e) when (InputError(e)) { return Results.BadRequest(e.Message); }
        });

        app.MapPost(Route, async (HttpContext context) =>
        {
            if (selected(context) is not { } file) return Results.LocalRedirect("/solutions");
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            if (!Paths.Equals(form["solutionFile"].ToString(), file))
                return Results.Conflict(T("The selected solution has changed.", "Выбранное решение изменилось."));
            var snapshot = workspaces.InspectSolution(file);
            ProjectInfo project;
            try { project = FindProject(snapshot, form["project"].ToString()); }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
            var folder = form["folder"].ToString().Trim();
            var selectedSource = form["source"].FirstOrDefault();
            var selectedStem = form["stem"].FirstOrDefault();
            try
            {
                if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException(T("Enter an absolute folder path.", "Укажите полный путь к папке."));
                RejectLink(folder);
                workspaces.AddRoot(file, folder);
                return Results.LocalRedirect(Route + Parameters(project.File, selectedSource, selectedStem));
            }
            catch (Exception e) when (InputError(e))
            {
                return Page(context, snapshot, project, selectedSource, selectedStem, e.Message, 400, folder);
            }
        });
    }

    private static bool InputError(Exception e) => e is IOException or InvalidDataException or ArgumentException
        or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException
        or System.Text.RegularExpressions.RegexMatchTimeoutException;
}
