using System.Net;
using Ysak.Jobs;
using Ysak.Reporting;
using Ysak.Web;

var arguments = new ConfigurationBuilder().AddCommandLine(args).Build();
var solution = Path.GetFullPath(arguments["solution"]
    ?? throw new ArgumentException("Usage: Ysak.Web --solution <file.yaskx> [--urls http://127.0.0.1:54832]"));
string queueFolder = JobPaths.QueueFolder(solution);
string url = arguments["urls"] ?? "http://127.0.0.1:54832";
if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "http" || !uri.IsLoopback
    || uri.Port is <= 0 or 443 || uri.PathAndQuery != "/" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
    throw new ArgumentException("Expected a loopback HTTP URL with a port other than 443.");
var address = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
    ? IPAddress.Loopback : IPAddress.Parse(uri.DnsSafeHost);
if (!IPAddress.IsLoopback(address)) throw new ArgumentException("Expected a loopback IP address.");

var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [] });
builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(address, uri.Port));
builder.Services.AddRoutingCore();
builder.Services.AddSingleton<IJobQueue, JobQueue>();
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
    context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-src 'self'; frame-ancestors 'self'; base-uri 'none'";
    await next();
});
app.MapGet("/", (IJobQueue queue) => Html(QueuePages.Jobs(solution, queue.List(queueFolder), overview: true)));
app.MapGet("/jobs", (IJobQueue queue) => Html(QueuePages.Jobs(solution, queue.List(queueFolder), overview: false)));
app.MapGet("/jobs/{id}", (string id, IJobQueue queue) =>
    queue.List(queueFolder).FirstOrDefault(job => job.Id == id) is { } job
        ? Html(QueuePages.Detail(solution, job)) : Results.NotFound());
app.MapGet("/history", (ModelHistory history) => Html(history.Render(solution, webNavigation: true)));
app.MapGet("/history/graph", (ModelHistory history) => Html(history.Render(solution)));
app.Run();

static IResult Html(string content) => Results.Content(content, "text/html; charset=utf-8");
