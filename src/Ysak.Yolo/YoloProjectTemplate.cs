using YamlDotNet.Serialization;
using Ysak.Workspaces;

namespace Ysak.Yolo;

public sealed class YoloProjectTemplate : IProjectTemplate
{
    public string Module => "yolo";

    public string CreateYaml(string name, string task)
    {
        var suffix = task switch
        {
            "detect" => "",
            "obb" => "-obb",
            "segment" => "-seg",
            "pose" => "-pose",
            _ => throw new ArgumentException($"Unsupported YOLO dataset task '{task}'.", nameof(task))
        };
        return new SerializerBuilder().Build().Serialize(new
        {
            version = 2,
            train = new { projectName = name, task, modelName = $"yolo11n{suffix}.pt" }
        });
    }
}
