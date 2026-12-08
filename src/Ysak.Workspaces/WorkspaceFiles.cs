using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ysak.Workspaces;

internal static class WorkspaceFiles
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    internal static T Read<T>(string file)
    {
        using var data = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(data, Json) ?? throw new InvalidDataException($"Empty metadata: {file}");
    }

    internal static void Write<T>(string file, T value, bool replace)
    {
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var data = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(data, value, Json);
                data.Flush(flushToDisk: true);
            }
            File.Move(temporary, file, replace);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // All changes to one root share a lock across local UI and MCP processes.
    internal static T WithLock<T>(string solution, Func<T> action)
    {
        string directory = Path.GetDirectoryName(solution)!;
        string key = OperatingSystem.IsWindows() ? directory.ToUpperInvariant() : directory;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        using var mutex = new Mutex(false, $"YsakWorkspace-{hash}");
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(15)))
                throw new IOException($"Workspace busy: {directory}");
        }
        catch (AbandonedMutexException) { /* This thread now owns the abandoned mutex. */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    internal static bool Contains(string parent, string candidate)
    {
        string relative = Path.GetRelativePath(parent, candidate);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static string Resolve(string parent, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value, parent));
    }

    internal static void ValidateName(string name, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, parameter);
        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.Contains('/') || name.Contains('\\') || name.TrimEnd(' ', '.') != name)
            throw new ArgumentException("Expected a single valid file name.", parameter);
        if (ReservedFolder(name)) throw new ArgumentException($"Reserved workspace directory: {name}", parameter);
    }

    internal static bool IsLink(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    internal static bool ReservedFolder(string name) =>
        Paths.Equals(name, ".git") || Paths.Equals(name, ".ysak-jobs") || Paths.Equals(name, ".ysak-augmentation")
        || Paths.Equals(name, ".ysak-staging") || name.StartsWith(".ysak-staging-", StringComparison.OrdinalIgnoreCase);

    internal static void CheckDirectory(string directory, string solution)
    {
        string root = Path.GetDirectoryName(solution)!;
        if (!Contains(root, directory)) throw new ArgumentException($"Path outside solution: {directory}");
        for (string current = directory; !Paths.Equals(current, root); current = Path.GetDirectoryName(current)!)
        {
            if (ReservedFolder(Path.GetFileName(current)))
                throw new ArgumentException($"Reserved workspace directory: {current}");
            if (Paths.Equals(Path.GetFileName(current), "datasets")
                && Directory.Exists(Path.GetDirectoryName(current))
                && Directory.EnumerateFiles(Path.GetDirectoryName(current)!, "*.ysak").Any())
                throw new ArgumentException($"Directory contains generated datasets: {current}");
            if (!Directory.Exists(current)) continue;
            if (IsLink(current)) throw new IOException($"Linked directory: {current}");
            if (Directory.EnumerateFiles(current, "*.yaskx").Any())
                throw new IOException($"Directory belongs to a nested solution: {current}");
        }
    }
}
