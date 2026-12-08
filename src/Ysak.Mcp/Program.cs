using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ysak.Application;
using Ysak.Datasets;
using Ysak.Jobs;
using Ysak.Materials;
using Ysak.Preview;
using Ysak.Reporting;
using Ysak.Workspaces;
using Ysak.Yolo;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton<IProjectTemplate, YoloProjectTemplate>();
builder.Services.AddSingleton<IDatasetFormat, YoloDatasetFormat>();
builder.Services.AddSingleton<IAnnotationOverlayProvider, YoloObbOverlayProvider>();
builder.Services.AddSingleton<IAnnotationOverlayProvider, YoloDetectOverlayProvider>();
builder.Services.AddSingleton<IWorkspaceService, WorkspaceService>();
builder.Services.AddSingleton<IMaterialService, MaterialService>();
builder.Services.AddSingleton<IDatasetBuilder, DatasetBuilder>();
builder.Services.AddSingleton<IDatasetCatalog, DatasetCatalog>();
builder.Services.AddSingleton<IJobQueue, JobQueue>();
builder.Services.AddSingleton<IParameterProfiles, ParameterProfiles>();
builder.Services.AddSingleton<MaterialPreview>();
builder.Services.AddSingleton<DatasetWorkflow>();
builder.Services.AddSingleton<JobWorkflow>();
builder.Services.AddSingleton<ModelHistory>();
builder.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly()
    .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, token) =>
    {
        try { return await next(context, token); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException
            or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return new ModelContextProtocol.Protocol.CallToolResult
            {
                IsError = true,
                Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = ex.Message }]
            };
        }
    }));
using var host = builder.Build();
await host.RunAsync();
