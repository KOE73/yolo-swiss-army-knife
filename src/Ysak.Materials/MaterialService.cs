using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ysak.Materials;

public sealed class MaterialService : IMaterialService
{
    public const string DescriptorFileName = "material.ysak.json";
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".webp" };
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public MaterialFolder WriteDescription(string folder, MaterialDescription description, bool overwrite = false)
    {
        folder = GetDirectory(folder);
        Validate(folder, description);
        var target = Path.Combine(folder, DescriptorFileName);
        var temp = Path.Combine(folder, $".{DescriptorFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, description, JsonOptions);
            File.Move(temp, target, overwrite);
        }
        finally
        {
            File.Delete(temp);
        }
        return new(folder, description);
    }

    public MaterialFolder ReadDescription(string folder)
    {
        folder = GetDirectory(folder);
        var path = Path.Combine(folder, DescriptorFileName);
        RejectLink(path);
        MaterialDescription description;
        try
        {
            using var stream = File.OpenRead(path);
            description = JsonSerializer.Deserialize<MaterialDescription>(stream, JsonOptions)
                ?? throw new JsonException("Expected a material description.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"Invalid material descriptor {path}: {e.Message}", e);
        }
        Validate(folder, description);
        return new(folder, description);
    }

    public IReadOnlyList<MaterialFolder> Discover(IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var seen = new HashSet<string>(PathComparer);
        var found = new List<MaterialFolder>();
        var pending = new Stack<string>(roots.Select(GetDirectory));
        while (pending.TryPop(out var dir))
        {
            if (!seen.Add(dir)) continue;
            if (File.Exists(Path.Combine(dir, DescriptorFileName))) found.Add(ReadDescription(dir));
            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                if (!IsLink(child)) pending.Push(child);
            }
        }
        return found.OrderBy(x => x.Folder, StringComparer.Ordinal).ToArray();
    }

    public MaterialMatch CheckCompatibility(MaterialFolder source, string task, IReadOnlyDictionary<int, string> projectClasses)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateClasses(source.Description.Classes);
        ValidateClasses(projectClasses);
        var errors = new List<string>();
        var warnings = new List<string>();
        var mapping = new Dictionary<int, int>();
        if (!string.Equals(source.Description.Task, task, StringComparison.Ordinal))
            errors.Add($"Material task '{source.Description.Task}' differs from project task '{task}'.");
        var sourceIds = source.Description.Classes.ToDictionary(x => x.Value, x => x.Key, StringComparer.Ordinal);
        foreach (var (targetId, name) in projectClasses.OrderBy(x => x.Key))
        {
            if (!sourceIds.TryGetValue(name, out var sourceId))
            {
                errors.Add($"The source does not declare annotation coverage for '{name}'.");
                continue;
            }
            mapping.Add(sourceId, targetId);
            if (sourceId != targetId) warnings.Add($"'{name}' maps from source ID {sourceId} to project ID {targetId}.");
        }
        if (sourceIds.Count > mapping.Count)
            warnings.Add("Only the selected project classes are included from this material.");
        return new(errors.Count == 0, warnings, errors) { SourceToProject = mapping };
    }

    public IReadOnlyList<MaterialPair> ReadPairs(string folder)
    {
        var material = ReadDescription(folder);
        var d = material.Description;
        var images = ResolveDirectory(material.Folder, d.Images);
        var labels = ResolveDirectory(material.Folder, d.Labels);
        var groups = CompileGroupPattern(d.GroupByStemRegex);
        var stems = new HashSet<string>(PathComparer);
        var pairs = new List<MaterialPair>();
        var pending = new Stack<string>();
        pending.Push(images);
        while (pending.TryPop(out var dir))
        {
            foreach (var image in Directory.EnumerateFiles(dir).Where(p => ImageExtensions.Contains(Path.GetExtension(p))))
            {
                RejectLink(image);
                var stem = Path.ChangeExtension(Path.GetRelativePath(images, image), null)!.Replace(Path.DirectorySeparatorChar, '/');
                if (!stems.Add(stem)) throw new InvalidDataException($"Multiple images share annotation stem '{stem}' in {images}.");
                var labelPath = Path.Combine(labels, stem.Replace('/', Path.DirectorySeparatorChar) + d.LabelExtension);
                if (!File.Exists(labelPath)) throw new FileNotFoundException($"Missing annotation for '{image}'.", labelPath);
                ResolveDirectory(labels, Path.GetRelativePath(labels, Path.GetDirectoryName(labelPath)!));
                RejectLink(labelPath);
                string? group = null;
                if (groups != null)
                {
                    group = groups.Match(stem).Groups["group"].Value;
                    if (string.IsNullOrWhiteSpace(group))
                        throw new InvalidDataException($"Grouping expression does not identify a group for '{stem}'.");
                }
                pairs.Add(new(image, labelPath, stem, group));
            }
            if (!d.RecursivePairs) continue;
            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                if (!IsLink(child) && !File.Exists(Path.Combine(child, DescriptorFileName))) pending.Push(child);
            }
        }
        return pairs.OrderBy(p => p.RelativeStem, StringComparer.Ordinal).ToArray();
    }

    private static void Validate(string folder, MaterialDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (string.IsNullOrWhiteSpace(description.Task) || description.Task.Trim() != description.Task)
            throw new InvalidDataException("A single annotation task name is required.");
        if (string.IsNullOrWhiteSpace(description.Comment)) throw new InvalidDataException("A material comment is required.");
        ValidateClasses(description.Classes);
        if (description.LabelExtension is null || !Regex.IsMatch(description.LabelExtension, @"^\.[A-Za-z0-9]+\z"))
            throw new InvalidDataException("Expected a label file extension such as '.txt'.");
        ResolveDirectory(folder, description.Images);
        ResolveDirectory(folder, description.Labels);
        CompileGroupPattern(description.GroupByStemRegex);
    }

    private static void ValidateClasses(IReadOnlyDictionary<int, string> classes)
    {
        if (classes is null || classes.Count == 0) throw new InvalidDataException("Class IDs and names are required.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, name) in classes)
            if (id < 0 || string.IsNullOrWhiteSpace(name) || name != name.Trim() || !names.Add(name))
                throw new InvalidDataException($"Invalid or duplicate class declaration '{id}: {name}'.");
    }

    private static Regex? CompileGroupPattern(string? expression)
    {
        if (expression == null) return null;
        var regex = new Regex(expression, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        if (!regex.GetGroupNames().Contains("group", StringComparer.Ordinal))
            throw new InvalidDataException("GroupByStemRegex requires a named capture 'group'.");
        return regex;
    }

    private static string GetDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException(dir);
        RejectLink(dir);
        return dir;
    }

    private static string ResolveDirectory(string folder, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
            throw new InvalidDataException($"Expected a path relative to the material folder: '{relative}'.");
        var dir = folder;
        foreach (var part in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") throw new InvalidDataException($"Material path escapes its folder: '{relative}'.");
            dir = GetDirectory(Path.Combine(dir, part));
        }
        return dir;
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    private static void RejectLink(string path)
    {
        if (IsLink(path)) throw new InvalidDataException($"Expected a regular material file or directory: {path}");
    }
}
