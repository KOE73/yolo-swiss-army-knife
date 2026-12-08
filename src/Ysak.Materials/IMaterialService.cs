namespace Ysak.Materials;

public sealed record MaterialDescription(
    string Task, Dictionary<int, string> Classes, string Comment,
    string Images = ".", string Labels = ".", Dictionary<string, string>? Attributes = null,
    string? GroupByStemRegex = null, string LabelExtension = ".txt", bool RecursivePairs = false);

public sealed record MaterialFolder(string Folder, MaterialDescription Description);
public sealed record MaterialPair(string ImagePath, string LabelPath, string RelativeStem, string? Group);

public sealed record MaterialMatch(bool Compatible, IReadOnlyList<string> Warnings, IReadOnlyList<string> Errors)
{
    /// <summary>IDs from the source mapped to domain IDs for the selected project classes.</summary>
    public IReadOnlyDictionary<int, int> SourceToProject { get; init; } = new Dictionary<int, int>();
}

public interface IMaterialService
{
    MaterialFolder WriteDescription(string folder, MaterialDescription description, bool overwrite = false);
    MaterialFolder ReadDescription(string folder);
    IReadOnlyList<MaterialFolder> Discover(IEnumerable<string> roots);
    MaterialMatch CheckCompatibility(MaterialFolder source, string task, IReadOnlyDictionary<int, string> projectClasses);
    IReadOnlyList<MaterialPair> ReadPairs(string folder);
}
