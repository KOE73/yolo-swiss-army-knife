using Ysak.Web;

await using var app = SolutionWebHost.Create(args);
await app.RunAsync();
