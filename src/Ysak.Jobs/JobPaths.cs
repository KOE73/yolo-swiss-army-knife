namespace Ysak.Jobs;

public static class JobPaths
{
    public static string QueueFolder(string solutionFile)
    {
        string file = Path.GetFullPath(solutionFile);
        if (!string.Equals(Path.GetExtension(file), ".yaskx", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            throw new FileNotFoundException("Expected an existing .yaskx solution.", file);
        return Path.Combine(Path.GetDirectoryName(file)!, ".ysak-jobs");
    }
}
