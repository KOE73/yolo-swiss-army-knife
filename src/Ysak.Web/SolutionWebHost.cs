using System.Net;
using System.Globalization;
using static Ysak.Web.WebText;
using System.Collections.Concurrent;
using Ysak.Jobs;
using Ysak.Reporting;
using Ysak.Yolo;

using Ysak.Workspaces;

namespace Ysak.Web;

public static class SolutionWebHost
{
    public const string DesktopAgentToken = "YsakDesktop/1";
    internal static bool HasNativeDialogs(HttpRequest request) =>
        request.Headers.UserAgent.ToString().Split(' ').Contains(DesktopAgentToken, StringComparer.Ordinal);

    public static WebApplication Create(string[] args, string defaultUrl = "http://127.0.0.1:54832")
    {
        var arguments = new ConfigurationBuilder().AddCommandLine(args).Build();
        var initialSolution = arguments["solution"] is { } file ? Path.GetFullPath(file) : null;
        if (initialSolution != null) _ = JobPaths.QueueFolder(initialSolution);
        var selections = new ConcurrentDictionary<Guid, string>();
        const string cookieName = "ysak-solution";
        string url = arguments["urls"] ?? defaultUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "http" || !uri.IsLoopback
            || uri.Port is 443 || uri.PathAndQuery != "/" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Expected a loopback HTTP URL with a port other than 443.");
        var address = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? IPAddress.Loopback : IPAddress.Parse(uri.DnsSafeHost);
        if (!IPAddress.IsLoopback(address)) throw new ArgumentException("Expected a loopback IP address.");

        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(address, uri.Port));
        builder.Services.AddRoutingCore();
        builder.Services.AddSingleton<IJobQueue, JobQueue>();
        builder.Services.AddYoloProjectTemplates();
        MaterialEndpoints.AddServices(builder.Services);
        builder.Services.AddSingleton<IWorkspaceService, WorkspaceService>();
        var userData = arguments["user-data-dir"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YSAK");
        builder.Services.AddSingleton<IRecentSolutions>(new RecentSolutions(Path.Combine(Path.GetFullPath(userData), "recent-solutions.json")));
        builder.Services.AddSingleton<ModelHistory>();
        builder.Logging.AddSimpleConsole();
        builder.Host.UseConsoleLifetime();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            string host = context.Request.Host.Host.Trim('[', ']');
            if (!host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                && !(IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'self' 'unsafe-inline'; script-src 'self'; font-src 'self'; img-src 'self'; connect-src 'self'; frame-src 'self'; frame-ancestors 'self'; base-uri 'none'; form-action 'self'";
            if (HttpMethods.IsPost(context.Request.Method))
            {
                var request = context.Request;
                if (!string.Equals(request.Headers.Origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (!request.HasFormContentType)
                {
                    context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                    return;
                }
            }
            var language = context.Request.Cookies[WebText.CookieName] == "ru" ? "ru" : "en";
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture;
            var path = context.Request.Path.Value;
            WebText.ReturnUrl = HttpMethods.IsGet(context.Request.Method)
                ? context.Request.PathBase + context.Request.Path + context.Request.QueryString
                : path switch
                {
                    "/solutions/create" => "/solutions/new?template=empty",
                    "/solutions/open" => "/solutions/open",
                    "/solutions/project" => "/solutions/new",
                    "/projects/create" => "/projects/new",
                    _ => "/projects"
                };
            context.Response.Headers.ContentLanguage = language;
            await next();
        });
        if (initialSolution != null) Remember(initialSolution);
        app.MapGet("/solutions", (HttpRequest request, IRecentSolutions recent) =>
            Html(StartPage.Render(recent.List(), HasNativeDialogs(request))));
        app.MapGet("/ui/shell/{name}", (string name) => WebShell.Asset(name));
        app.MapGet("/ui/recent.js", () => Results.Text(StartPage.SearchScript, "text/javascript; charset=utf-8"));
        app.MapGet("/favicon.ico", BrandAssets.Favicon);
        app.MapGet("/language/{language}", (HttpContext context, string language, string? returnUrl) =>
        {
            if (!WebText.Languages.Contains(language)) return Results.NotFound();
            context.Response.Cookies.Append(WebText.CookieName, language, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365), Path = "/"
            });
            return Results.LocalRedirect(returnUrl is { Length: > 0 } && returnUrl[0] == '/'
                && (returnUrl.Length == 1 || returnUrl[1] is not ('/' or '\\'))
                && !returnUrl.Any(char.IsControl) ? returnUrl : "/solutions");
        });
        ProjectEndpoints.Map(app, CurrentSolution, SelectSolution);
        MaterialEndpoints.Map(app, CurrentSolution);
        app.MapGet("/solutions/open", (HttpRequest request) => Html(SolutionPage.Render(HasNativeDialogs(request), action: "open")));
        app.MapPost("/solutions/{action}", async (string action, HttpContext context, IWorkspaceService workspaces) =>
        {
            var request = context.Request;
            if (action is not ("open" or "create")) return Results.NotFound();
            var form = await request.ReadFormAsync();
            string name = form["name"].ToString().Trim(), folder = form["folder"].ToString().Trim();
            string path = form["file"].ToString().Trim().Trim('"');
            try
            {
                WorkspaceSnapshot snapshot;
                if (action == "create")
                    snapshot = workspaces.CreateSolution(SolutionPage.NewFile(folder, name));
                else
                {
                    if (!Path.IsPathFullyQualified(path)) throw new ArgumentException(T("Enter an absolute path to a .yaskx file.", "Укажите полный путь к файлу .yaskx."));
                    snapshot = workspaces.InspectSolution(path);
                }
                SelectSolution(context, snapshot.File);
                return Results.LocalRedirect("/");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException
                or System.Text.Json.JsonException or NotSupportedException)
            {
                app.Logger.LogWarning(ex, "Could not {Action} solution.", action);
                return Results.Content(SolutionPage.Render(HasNativeDialogs(request), name, folder, path, action, action == "open"
                    ? T("Could not open the solution. Check the path and file.", "Не удалось открыть решение. Проверьте путь и файл.")
                    : T("Could not create the solution. Check the name, folder and write access.", "Не удалось создать решение. Проверьте имя, папку и права на запись.")), "text/html; charset=utf-8", statusCode: 400);
            }
        });
        app.MapGet("/", (HttpContext c, IJobQueue queue) => Selected(c, s => Html(QueuePages.Jobs(s, queue.List(JobPaths.QueueFolder(s)), true))));
        app.MapGet("/jobs", (HttpContext c, IJobQueue queue) => Selected(c, s => Html(QueuePages.Jobs(s, queue.List(JobPaths.QueueFolder(s)), false))));
        app.MapGet("/jobs/{id}", (HttpContext c, string id, IJobQueue queue) => Selected(c, s =>
            queue.List(JobPaths.QueueFolder(s)).FirstOrDefault(job => job.Id == id) is { } job
                ? Html(QueuePages.Detail(s, job)) : Results.NotFound()));
        app.MapGet("/history", (HttpContext c, ModelHistory history) => Selected(c, s => Html(WebShell.Begin(T("Model history", "История моделей"), s) + history.RenderContent(s) + "</body></html>")));
        app.MapGet("/history/graph", (HttpContext c, ModelHistory history) => Selected(c, s => Html(WebShell.Begin(T("Model history", "История моделей"), embedded: true) + history.RenderContent(s) + "</body></html>")));
        return app;

        void Remember(string solutionFile)
        {
            try { app.Services.GetRequiredService<IRecentSolutions>().Record(solutionFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                app.Logger.LogWarning(ex, "Could not update recent solutions.");
            }
        }

        static IResult Html(string content) => Results.Content(content, "text/html; charset=utf-8");

        void SelectSolution(HttpContext context, string file)
        {
            if (!Guid.TryParse(context.Request.Cookies[cookieName], out var id) || !selections.ContainsKey(id)) id = Guid.NewGuid();
            selections[id] = file;
            Remember(file);
            context.Response.Cookies.Append(cookieName, id.ToString(), new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
        }

        IResult Selected(HttpContext context, Func<string, IResult> show) =>
            CurrentSolution(context) is { } file ? show(file) : Results.LocalRedirect("/solutions");

        string? CurrentSolution(HttpContext context)
        {
            var solution = Guid.TryParse(context.Request.Cookies[cookieName], out var id) && selections.TryGetValue(id, out var value)
                ? value : initialSolution;
            return solution != null && File.Exists(solution) ? solution : null;
        }
    }
}
