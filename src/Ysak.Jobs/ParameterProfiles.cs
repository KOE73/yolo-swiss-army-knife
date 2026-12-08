using System.Security.Cryptography;
using System.Text.Json;

namespace Ysak.Jobs;

public sealed record ParameterProfile(string Id, string Name, Dictionary<string, string> Parameters);

public interface IParameterProfiles
{
    ParameterProfile Save(string projectFile, string name, Dictionary<string, string> parameters);
    ParameterProfile Get(string projectFile, string version);
    ParameterProfile[] List(string projectFile);
}

public sealed class ParameterProfiles : IParameterProfiles
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public ParameterProfile Save(string projectFile, string name, Dictionary<string, string> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(parameters);
        var values = new Dictionary<string, string>(parameters, StringComparer.Ordinal);
        if (values.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null))
            throw new ArgumentException("Profile parameters require non-empty keys and string values.", nameof(parameters));
        string id = ComputeId(name, values);
        var profile = new ParameterProfile(id, name, values);
        string folder = ProfileFolder(projectFile);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, id + ".json");
        if (File.Exists(path)) return Read(path, id);
        string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var data = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(data, profile, Json);
                data.Flush(flushToDisk: true);
            }
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { return Read(path, id); }
            return profile;
        }
        finally { File.Delete(temporary); }
    }

    public ParameterProfile Get(string projectFile, string version)
    {
        if (version is not { Length: 64 } || !version.All(char.IsAsciiHexDigit))
            throw new ArgumentException("Expected a hex SHA256 profile version.", nameof(version));
        string id = version.ToLowerInvariant();
        return Read(Path.Combine(ProfileFolder(projectFile), id + ".json"), id);
    }

    public ParameterProfile[] List(string projectFile)
    {
        string folder = ProfileFolder(projectFile);
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "*.json")
            .Select(path => Get(projectFile, Path.GetFileNameWithoutExtension(path)))
            .OrderBy(profile => profile.Name, StringComparer.Ordinal)
            .ThenBy(profile => profile.Id, StringComparer.Ordinal).ToArray();
    }

    private static string ComputeId(string name, Dictionary<string, string> parameters)
    {
        // UTF-8 JSON with ordinal keys makes the version independent of insertion order and locale.
        var canonical = new { version = 1, name, parameters = new SortedDictionary<string, string>(parameters, StringComparer.Ordinal) };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }

    private static ParameterProfile Read(string path, string id)
    {
        RejectLink(path);
        using var data = File.OpenRead(path);
        var profile = JsonSerializer.Deserialize<ParameterProfile>(data, Json);
        if (profile is null || profile.Id != id || ComputeId(profile.Name, profile.Parameters) != id)
            throw new InvalidDataException($"Augmentation profile content does not match version {id}.");
        return profile;
    }

    private static string ProfileFolder(string file)
    {
        string project = Path.GetFullPath(file);
        if (!Path.GetExtension(project).Equals(".ysak", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected a .ysak project file.", nameof(file));
        if (!File.Exists(project)) throw new FileNotFoundException("Project not found.", project);
        RejectLink(project);
        string root = Path.Combine(Path.GetDirectoryName(project)!, ".ysak-augmentation");
        string folder = Path.Combine(root, Path.GetFileName(project));
        if (Directory.Exists(root)) RejectLink(root);
        if (Directory.Exists(folder)) RejectLink(folder);
        return folder;
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Linked profile path: {path}");
    }
}
