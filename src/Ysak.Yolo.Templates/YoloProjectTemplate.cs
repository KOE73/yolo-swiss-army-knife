using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YamlDotNet.Serialization;
using Ysak.Workspaces;

namespace Ysak.Yolo;

public sealed class YoloProjectTemplate : IProjectTemplate
{
    private static readonly (ProjectTaskInfo Task, string ModelSuffix)[] Definitions =
    [
        (new("detect", "Обнаружение объектов"), ""),
        (new("obb", "Ориентированные рамки (OBB)"), "-obb"),
        (new("segment", "Сегментация объектов"), "-seg"),
        (new("pose", "Ключевые точки"), "-pose")
    ];

    public string Module => "yolo";
    public string Title => "Ultralytics YOLO";
    public string Description => "Обучение моделей YOLO и экспорт в ONNX.";
    public IReadOnlyList<ProjectTaskInfo> Tasks { get; } = Array.AsReadOnly(Definitions.Select(option => option.Task).ToArray());

    public string CreateYaml(string name, string task)
    {
        var option = Array.Find(Definitions, entry => entry.Task.Id == task);
        if (option.Task is null)
            throw new ArgumentException($"Unsupported YOLO dataset task '{task}'.", nameof(task));
        return new SerializerBuilder().Build().Serialize(new
        {
            version = 2,
            train = new { projectName = name, task, modelName = $"yolo11n{option.ModelSuffix}.pt" }
        });
    }
}

public static class YoloTemplateRegistration
{
    public static IServiceCollection AddYoloProjectTemplates(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IProjectTemplate, YoloProjectTemplate>());
        return services;
    }
}
