using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ysak.Datasets;

public sealed class DatasetBuilder(IEnumerable<IDatasetFormat> formats) : IDatasetBuilder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<string, IDatasetFormat> providers = formats.ToDictionary(f => f.ModuleId, StringComparer.Ordinal);

    public DatasetVersion Build(DatasetRequest request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        if (!providers.TryGetValue(request.Module, out var provider))
            throw new NotSupportedException($"Unknown dataset module '{request.Module}'.");
        var layout = provider.CreateLayout(request);
        string root = DatasetCatalog.TaskFolder(request.ProjectFolder, request.Task);
        string versions = Inside(root, "versions");
        Directory.CreateDirectory(versions);
        using var guard = new FileStream(Inside(root, ".build.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string staging = Directory.CreateDirectory(Path.Combine(root, ".build-" + Guid.NewGuid().ToString("N"))).FullName;
        var store = new ObjectStore(Inside(root, "objects"), staging);
        try
        {
            var retained = ReadParent(request, versions, store, layout, cancellationToken);
            var additions = Select(request, retained, store, layout, cancellationToken);
            AssignSplits(request, retained, additions);
            var manifest = new DatasetManifest(1, request.Module, request.Task, request.Classes.OrderBy(p => p.Key).ToDictionary(),
                layout.ClassMap, request.Seed, request.TrainPercent, request.ValPercent, request.TestPercent,
                request.KeypointShape, request.BaseVersion, retained.Concat(additions).OrderBy(i => i.ImageHash, StringComparer.Ordinal).ToList());
            layout.WriteConfiguration(staging, manifest);
            string configuration = Inside(staging, layout.ConfigurationFile);
            manifest = manifest with { ConfigurationHash = ObjectStore.HashFile(configuration) };
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, Json);
            string id = Convert.ToHexStringLower(SHA256.HashData(bytes));
            string folder = Inside(versions, id);
            if (Directory.Exists(folder))
                return new DatasetCatalog(providers.Values).Get(request.ProjectFolder, request.Task, id);
            foreach (var item in manifest.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var paths = layout.PathsFor(item);
                store.Link(item.ImageHash, Inside(staging, paths.Image));
                store.Link(item.LabelHash, Inside(staging, paths.Label));
            }
            string manifestFile = Path.Combine(staging, "manifest.json");
            File.WriteAllBytes(manifestFile, bytes);
            foreach (string file in new[] { configuration, manifestFile })
                File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, folder);
            return new(id, folder, Path.Combine(folder, "manifest.json"), Inside(folder, layout.ConfigurationFile), manifest.Items.Count, layout.ClassMap);
        }
        finally
        {
            store.DiscardStaging();
        }
    }

    internal static string Inside(string directory, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new InvalidDataException($"Expected a relative dataset path: {relative}");
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string path = Path.GetFullPath(Path.Combine(directory, relative));
        string local = Path.GetRelativePath(directory, path);
        if (local is "." or ".." || Path.IsPathRooted(local) || local.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException($"Dataset path escapes its directory: {relative}");
        string current = directory;
        foreach (string part in local.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (new FileInfo(current).LinkTarget != null)
                throw new InvalidDataException($"A dataset path traverses a symbolic link or junction: {current}");
        }
        return path;
    }

    private static void Validate(DatasetRequest r)
    {
        if (r.Count < 1 || r.Seed < 0 || r.TrainPercent is < 1 or > 100 || r.ValPercent is < 0 or > 100 ||
            r.TestPercent is < 0 or > 100 || r.TrainPercent + r.ValPercent + r.TestPercent != 100)
            throw new ArgumentException("Count must be positive, seed nonnegative and split percentages must total 100 with train > 0.");
        if (r.Classes.Count == 0 || r.Classes.Keys.Any(id => id < 0) || r.Classes.Values.Any(string.IsNullOrWhiteSpace) ||
            r.Classes.Values.Distinct(StringComparer.Ordinal).Count() != r.Classes.Count)
            throw new ArgumentException("Expected unique class names and nonnegative class IDs.");
        if (!Enum.IsDefined(r.Mode) || (r.Mode == DatasetMode.Add) != (r.BaseVersion != null) ||
            (r.BaseVersion is { } id && !DatasetCatalog.IsId(id)))
            throw new ArgumentException("Add needs an existing version ID; Replace has no base version.");
    }

    private static List<DatasetItem> ReadParent(DatasetRequest r, string versions, ObjectStore store, IDatasetLayout layout, CancellationToken token)
    {
        if (r.BaseVersion == null) return [];
        string path = Inside(versions, Path.Combine(r.BaseVersion, "manifest.json"));
        var bytes = File.ReadAllBytes(path);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != r.BaseVersion)
            throw new InvalidDataException("The base manifest was modified.");
        var prior = JsonSerializer.Deserialize<DatasetManifest>(bytes, Json) ?? throw new InvalidDataException("Missing manifest.");
        if (prior.Schema != 1 || prior.Task != r.Task || prior.Module != r.Module ||
            !prior.Classes.OrderBy(p => p.Key).SequenceEqual(r.Classes.OrderBy(p => p.Key)) ||
            !prior.ClassMap.OrderBy(p => p.Key).SequenceEqual(layout.ClassMap.OrderBy(p => p.Key)) ||
            !(prior.KeypointShape ?? []).SequenceEqual(r.KeypointShape ?? []))
            throw new InvalidDataException("Add requires the same module, task, keypoint shape and classes as the base version.");
        foreach (var item in prior.Items)
        {
            token.ThrowIfCancellationRequested();
            store.Verify(item.ImageHash);
            store.Verify(item.LabelHash);
        }
        return prior.Items;
    }

    private static List<DatasetItem> Select(DatasetRequest request, List<DatasetItem> retained, ObjectStore store,
        IDatasetLayout layout, CancellationToken token)
    {
        var previous = retained.ToDictionary(item => item.ImageHash);
        var known = retained.ToDictionary(item => item.ImageHash, item => item.Group);
        var candidates = new Dictionary<string, DatasetInput>();
        foreach (var input in request.Inputs)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(input.Group)) throw new InvalidDataException($"Missing provenance group: {input.ImagePath}.");
            if (!File.Exists(input.LabelPath)) throw new FileNotFoundException("Missing label.", input.LabelPath);
            string hash = ObjectStore.HashFile(input.ImagePath);
            if (known.TryGetValue(hash, out string? group))
            {
                if (group != input.Group) throw new InvalidDataException($"Identical image assigned to conflicting groups: {input.ImagePath}.");
                if (previous.TryGetValue(hash, out var prior))
                {
                    using var converted = new MemoryStream();
                    string rawHash = ConvertLabel(input, layout, converted);
                    if (prior.OriginalLabelHash != rawHash || prior.LabelHash != ObjectStore.Hash(converted))
                        throw new InvalidDataException($"The annotation for a retained image changed: {input.ImagePath}. Use Replace to rebuild it.");
                }
                if (candidates.TryGetValue(hash, out var other) &&
                    (ObjectStore.HashFile(other.LabelPath) != ObjectStore.HashFile(input.LabelPath) ||
                    !other.SourceClasses.OrderBy(p => p.Key).SequenceEqual(input.SourceClasses.OrderBy(p => p.Key))))
                    throw new InvalidDataException($"Identical image has conflicting annotations: {input.ImagePath}.");
                continue;
            }
            known.Add(hash, input.Group);
            candidates.Add(hash, input);
        }
        if (candidates.Count < request.Count)
            throw new InvalidDataException($"Requested {request.Count} new unique images, available {candidates.Count}.");
        var ranked = candidates.OrderBy(p => Rank(request.Seed, p.Key), StringComparer.Ordinal).ToArray();
        int splitCount = new[] { request.TrainPercent, request.ValPercent, request.TestPercent }.Count(p => p > 0);
        int missingSplits = splitCount - retained.Select(item => item.Split).Distinct().Count();
        var groups = retained.Select(item => item.Group).ToHashSet(StringComparer.Ordinal);
        var required = ranked.Where(p => groups.Add(p.Value.Group)).Take(Math.Max(0, missingSplits)).ToArray();
        if (required.Length < missingSplits || request.Count < required.Length)
            throw new InvalidDataException("Too few independent provenance groups for all requested splits.");
        var chosen = required.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var selected = new List<DatasetItem>();
        foreach (var (hash, input) in required.Concat(ranked.Where(p => !chosen.Contains(p.Key))).Take(request.Count))
        {
            token.ThrowIfCancellationRequested();
            using var image = File.OpenRead(input.ImagePath);
            store.Put(image, hash);
            using var converted = new MemoryStream();
            string rawHash = ConvertLabel(input, layout, converted);
            string label = store.Put(converted);
            selected.Add(new DatasetItem(Path.GetFullPath(input.ImagePath), Path.GetFullPath(input.LabelPath), input.Group,
                "", hash, label, rawHash, Path.GetExtension(input.ImagePath).ToLowerInvariant()));
        }
        return selected;
    }

    private static string ConvertLabel(DatasetInput input, IDatasetLayout layout, MemoryStream converted)
    {
        byte[] original = File.ReadAllBytes(input.LabelPath);
        using var raw = new MemoryStream(original, false);
        layout.ConvertLabel(input, raw, converted);
        converted.Position = 0;
        return Convert.ToHexStringLower(SHA256.HashData(original));
    }

    private static string Rank(int seed, string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{seed}:{key}"))));

    private static void AssignSplits(DatasetRequest r, List<DatasetItem> retained, List<DatasetItem> additions)
    {
        var percentages = new Dictionary<string, int> { ["train"] = r.TrainPercent, ["val"] = r.ValPercent, ["test"] = r.TestPercent };
        var active = percentages.Keys.Where(name => percentages[name] > 0).ToArray();
        var assigned = retained.GroupBy(i => i.Group).ToDictionary(g => g.Key, g => g.Select(i => i.Split).Distinct().Single());
        if (assigned.Values.Any(split => !active.Contains(split))) throw new InvalidDataException("A base version split is disabled.");
        var groups = additions.GroupBy(i => i.Group).ToDictionary(g => g.Key, g => g.Count());
        var counts = active.ToDictionary(split => split, split => retained.Count(i => i.Split == split));
        foreach (var (group, size) in groups)
            if (assigned.TryGetValue(group, out var existing)) counts[existing] += size;
        var pending = groups.Where(p => !assigned.ContainsKey(p.Key)).OrderByDescending(p => p.Value)
            .ThenBy(p => Rank(r.Seed, p.Key), StringComparer.Ordinal).ToArray();
        if (counts.Values.Count(c => c == 0) > pending.Length)
            throw new InvalidDataException("Too few independent provenance groups for all requested splits.");
        int total = retained.Count + additions.Count;
        for (int i = 0; i < pending.Length; i++)
        {
            var (group, size) = pending[i];
            var choices = pending.Length - i == counts.Values.Count(c => c == 0) ? active.Where(s => counts[s] == 0) : active;
            string split = choices.MaxBy(s => percentages[s] * (long)total - 100L * counts[s])!;
            counts[split] += size;
            assigned[group] = split;
        }
        for (int i = 0; i < additions.Count; i++) additions[i] = additions[i] with { Split = assigned[additions[i].Group] };
    }
}
