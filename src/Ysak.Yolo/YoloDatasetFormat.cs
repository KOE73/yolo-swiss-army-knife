using System.Globalization;
using System.Text;
using System.Text.Json;

using Ysak.Datasets;

namespace Ysak.Yolo;

public sealed class YoloDatasetFormat : IDatasetFormat
{
    public string ModuleId => "yolo";
    public IDatasetLayout CreateLayout(DatasetRequest request)
    {
        if (request.Task is not ("detect" or "obb" or "pose" or "segment"))
            throw new NotSupportedException($"Unsupported YOLO dataset task '{request.Task}'.");
        if (request.Task == "pose" && request.KeypointShape is not [> 0, 2 or 3])
            throw new ArgumentException("YOLO pose requires KeypointShape [count, 2 or 3].");
        return new Layout(request);
    }

    private sealed class Layout(DatasetRequest request) : IDatasetLayout
    {
        public Dictionary<int, int> ClassMap { get; } = request.Classes.Keys.Order()
            .Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index);
        public string ConfigurationFile => "data.yaml";

        public void ConvertLabel(DatasetInput input, Stream original, Stream destination)
        {
            var selected = request.Classes.ToDictionary(pair => pair.Value, pair => ClassMap[pair.Key], StringComparer.Ordinal);
            var declared = input.SourceClasses.Values.ToHashSet(StringComparer.Ordinal);
            if (declared.Count != input.SourceClasses.Count || !declared.IsSupersetOf(selected.Keys))
                throw new InvalidDataException($"Ambiguous or incomplete class coverage: {input.LabelPath}");
            using var reader = new StreamReader(original, new UTF8Encoding(false, true), true, leaveOpen: true);
            using var writer = new StreamWriter(destination, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
            while (reader.ReadLine() is { } line)
            {
                var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 0) continue;
                if (!int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                    !input.SourceClasses.TryGetValue(id, out var name) || !ValidFields(fields))
                    throw new InvalidDataException($"Invalid {request.Task} annotation in {input.LabelPath}: {line}");
                if (!selected.TryGetValue(name, out int target)) continue;
                fields[0] = target.ToString(CultureInfo.InvariantCulture);
                writer.WriteLine(string.Join(' ', fields));
            }
        }

        private bool ValidFields(string[] fields)
        {
            bool validLength = request.Task switch
            {
                "detect" => fields.Length == 5,
                "obb" => fields.Length == 9,
                "segment" => fields.Length >= 7 && fields.Length % 2 == 1,
                "pose" => fields.Length == 5L + (long)request.KeypointShape![0] * request.KeypointShape[1],
                _ => false
            };
            if (!validLength) return false;
            for (int i = 1; i < fields.Length; i++)
            {
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
                    !double.IsFinite(value)) return false;
                bool visibility = request.Task == "pose" && request.KeypointShape![1] == 3 && i >= 5 && (i - 5) % 3 == 2;
                if (visibility ? value is not (0 or 1 or 2) : value is < 0 or > 1) return false;
            }
            return true;
        }

        public (string Image, string Label) PathsFor(DatasetItem item) =>
            ($"images/{item.Split}/{item.ImageHash}{item.Extension}", $"labels/{item.Split}/{item.ImageHash}.txt");

        public void WriteConfiguration(string directory, DatasetManifest manifest)
        {
            using var writer = new StreamWriter(Path.Combine(directory, ConfigurationFile), false, new UTF8Encoding(false));
            foreach (var split in manifest.Items.Select(item => item.Split).Distinct().Order(StringComparer.Ordinal))
                writer.WriteLine($"{split}: images/{split}");
            if (request.Task == "pose") writer.WriteLine($"kpt_shape: [{string.Join(", ", request.KeypointShape!)}]");
            writer.WriteLine("names:");
            foreach (var (id, index) in ClassMap)
                writer.WriteLine($"  {index}: {JsonSerializer.Serialize(request.Classes[id])}");
        }
    }
}
