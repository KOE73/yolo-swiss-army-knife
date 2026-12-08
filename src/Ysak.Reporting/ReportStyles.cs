namespace Ysak.Reporting;

public static class ReportStyles
{
    public static string Palette { get; } = Read("themes.css");
    public static string Graph { get; } = Read("graph.css");

    private static string Read(string file)
    {
        using var stream = typeof(ReportStyles).Assembly.GetManifestResourceStream("Ysak.Report." + file)
            ?? throw new InvalidOperationException($"Missing report stylesheet {file}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
