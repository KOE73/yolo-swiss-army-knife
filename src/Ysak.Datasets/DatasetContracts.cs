namespace Ysak.Datasets;

public enum DatasetMode { Replace, Add }

public sealed record DatasetInput(string ImagePath, string LabelPath, string Group, Dictionary<int, string> SourceClasses);

public sealed record DatasetRequest(
    string ProjectFolder, string Task, string Module, Dictionary<int, string> Classes,
    IReadOnlyList<DatasetInput> Inputs, int Count, int Seed, int TrainPercent, int ValPercent, int TestPercent,
    DatasetMode Mode = DatasetMode.Replace, string? BaseVersion = null, int[]? KeypointShape = null);

public sealed record DatasetVersion(string Id, string Folder, string ManifestPath, string DataFile, int Count,
    Dictionary<int, int> ClassMap)
{
    public string? Module { get; init; }
    public Dictionary<int, string>? Classes { get; init; }

    internal static DatasetVersion FromManifest(string id, string folder, string dataFile, DatasetManifest manifest) =>
        new(id, folder, Path.Combine(folder, "manifest.json"), dataFile, manifest.Items.Count, manifest.ClassMap)
        { Module = manifest.Module, Classes = manifest.Classes };
}

public sealed record DatasetItem(string ImagePath, string LabelPath, string Group, string Split,
    string ImageHash, string LabelHash, string OriginalLabelHash, string Extension);

public sealed record DatasetManifest(int Schema, string Module, string Task, Dictionary<int, string> Classes,
    Dictionary<int, int> ClassMap, int Seed, int TrainPercent, int ValPercent, int TestPercent, int[]? KeypointShape,
    string? BaseVersion, List<DatasetItem> Items, string ConfigurationHash = "");

public interface IDatasetCatalog
{
    DatasetVersion Get(string projectFolder, string task, string id);
    DatasetVersion[] List(string projectFolder, string task);
}

public interface IDatasetBuilder
{
    DatasetVersion Build(DatasetRequest request, CancellationToken cancellationToken = default);
}

public interface IDatasetFormat
{
    string ModuleId { get; }
    IDatasetLayout CreateLayout(DatasetRequest request);
}

public interface IDatasetLayout
{
    Dictionary<int, int> ClassMap { get; }
    string ConfigurationFile { get; }
    void ConvertLabel(DatasetInput input, Stream original, Stream destination);
    (string Image, string Label) PathsFor(DatasetItem item);
    void WriteConfiguration(string directory, DatasetManifest manifest);
}
