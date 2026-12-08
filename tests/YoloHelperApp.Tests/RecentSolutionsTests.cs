using Ysak.Workspaces;

namespace YoloHelperApp.Tests;

public class RecentSolutionsTests
{
    [Fact]
    public void IndependentWindowsShareHistoryAndReopeningMovesOneEntryToTheTop()
    {
        var root = Directory.CreateTempSubdirectory("ysak-recent-");
        try
        {
            var storage = Path.Combine(root.FullName, "settings", "history.json");
            var paths = Enumerable.Range(0, 12).Select(i => Path.Combine(root.FullName, $"{i}.yaskx")).ToArray();
            Parallel.ForEach(paths, file => new RecentSolutions(storage).Record(file));
            new RecentSolutions(storage).Record(paths[3]);
            var entries = new RecentSolutions(storage).List();
            Assert.Equal(paths.Length, entries.Length);
            Assert.Equal(paths[3], entries[0].File);
            Assert.Equal(paths.Order(), entries.Select(entry => entry.File).Order());
        }
        finally { root.Delete(true); }
    }
}
