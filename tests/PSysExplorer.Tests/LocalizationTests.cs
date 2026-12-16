using System.Text.RegularExpressions;
using PSysExplorer.Core.Localization;

namespace PSysExplorer.Tests;

public class LocalizationTests
{
    /// <summary>Every L.T("...") / L.F("...") text in the source has a Japanese translation with the same placeholders.</summary>
    [Fact]
    public void Every_text_in_the_code_has_Japanese()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "PSysExplorer.sln")))
            dir = dir.Parent!;
        var call = new Regex(@"\bL\.(?:T|F)\(\s*""((?:[^""\\]|\\.)*)""");
        var problems = new List<string>();
        int found = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(dir.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in call.Matches(File.ReadAllText(file)))
            {
                string key = Regex.Unescape(m.Groups[1].Value);
                string japanese = L.Translate(key, UiLanguage.Japanese);
                found++;
                if (japanese == key || !Placeholders(key).SequenceEqual(Placeholders(japanese)))
                    problems.Add(key);
            }
        }
        Assert.True(found > 40, $"only {found} texts found");
        Assert.Empty(problems);
    }

    private static IEnumerable<string> Placeholders(string s) =>
        Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Distinct().Order();
}
