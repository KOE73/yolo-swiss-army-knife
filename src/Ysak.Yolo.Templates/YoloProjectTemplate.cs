using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YamlDotNet.Serialization;
using Ysak.Workspaces;

namespace Ysak.Yolo;

public sealed class YoloProjectTemplate : IProjectTemplate
{
    private static readonly (string Id, string English, string Russian, string ModelSuffix)[] Definitions =
    [
        ("detect", "Object detection", "Обнаружение объектов", ""),
        ("obb", "Oriented bounding boxes (OBB)", "Ориентированные рамки (OBB)", "-obb"),
        ("segment", "Instance segmentation", "Сегментация объектов", "-seg"),
        ("pose", "Keypoints", "Ключевые точки", "-pose")
    ];

    private static bool Russian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";

    public string Module => "yolo";
    public string Title => "Ultralytics YOLO";
    public string Description => Russian ? "Обучение моделей YOLO и экспорт в ONNX." : "Train YOLO models and export to ONNX.";
    public IReadOnlyList<ProjectTaskInfo> Tasks =>
        Definitions.Select(option => new ProjectTaskInfo(option.Id, Russian ? option.Russian : option.English)).ToArray();

    public string CreateYaml(string name, string task)
    {
        var option = Array.Find(Definitions, entry => entry.Id == task);
        if (option.Id is null)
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
