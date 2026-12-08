using System.Security.Cryptography;
using System.Text.Json;

namespace Ysak.Datasets;

public sealed class DatasetCatalog(IEnumerable<IDatasetFormat> formats) : IDatasetCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, IDatasetFormat> providers = formats.ToDictionary(f => f.ModuleId, StringComparer.Ordinal);

    internal static bool IsId(string id) => id is { Length: 64 } && id.All(char.IsAsciiHexDigitLower);

    internal static string TaskFolder(string projectFolder, string task)
    {
        if (!Directory.Exists(projectFolder)) throw new DirectoryNotFoundException(projectFolder);
        if (string.IsNullOrWhiteSpace(task) || !task.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new ArgumentException("Invalid dataset task.");
        return DatasetBuilder.Inside(projectFolder, Path.Combine("datasets", task));
    }

    public DatasetVersion Get(string projectFolder, string task, string id) => Read(projectFolder, task, id, true);

    public DatasetVersion[] List(string projectFolder, string task)
    {
        string versions = DatasetBuilder.Inside(TaskFolder(projectFolder, task), "versions");
        if (!Directory.Exists(versions)) return [];
        return Directory.EnumerateDirectories(versions).Select(Path.GetFileName).OfType<string>().Where(IsId)
            .Order(StringComparer.Ordinal).Select(id => Read(projectFolder, task, id, false)).ToArray();
    }

    private DatasetVersion Read(string projectFolder, string task, string id, bool verifyItems)
    {
        if (!IsId(id)) throw new ArgumentException("Expected a lowercase SHA-256 dataset version ID.");
        string folder = DatasetBuilder.Inside(TaskFolder(projectFolder, task), Path.Combine("versions", id));
        string path = DatasetBuilder.Inside(folder, "manifest.json");
        byte[] bytes = File.ReadAllBytes(path);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != id) throw new InvalidDataException("Changed dataset manifest.");
        var manifest = JsonSerializer.Deserialize<DatasetManifest>(bytes, Json) ?? throw new InvalidDataException("Missing manifest.");
        if (manifest.Schema != 1 || manifest.Task != task || !providers.TryGetValue(manifest.Module, out var provider))
            throw new InvalidDataException("Unknown dataset manifest schema, task or module.");
        var request = new DatasetRequest(projectFolder, task, manifest.Module, manifest.Classes, [], manifest.Items.Count,
            manifest.Seed, manifest.TrainPercent, manifest.ValPercent, manifest.TestPercent, KeypointShape: manifest.KeypointShape);
        var layout = provider.CreateLayout(request);
        var data = DatasetBuilder.Inside(folder, layout.ConfigurationFile);
        Verify(data, manifest.ConfigurationHash);
        if (verifyItems)
        {
            var expected = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var directories = new HashSet<string>(expected.Comparer);
            foreach (var item in manifest.Items)
            {
                var paths = layout.PathsFor(item);
                foreach (var (name, hash) in new[] { (paths.Image, item.ImageHash), (paths.Label, item.LabelHash) })
                {
                    string file = DatasetBuilder.Inside(folder, name);
                    Verify(file, hash);
                    expected.Add(file);
                    directories.Add(Path.GetDirectoryName(file)!);
                }
            }
            expected.Add(path);
            expected.Add(data);
            foreach (string directory in directories)
                foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    if (!expected.Contains(file)) throw new InvalidDataException($"Unexpected file in a dataset split: {file}");
        }
        return new(id, folder, path, data, manifest.Items.Count, manifest.ClassMap);
    }

    private static void Verify(string path, string hash)
    {
        if (ObjectStore.HashFile(path) != hash) throw new InvalidDataException($"Changed dataset file: {path}");
    }
}
