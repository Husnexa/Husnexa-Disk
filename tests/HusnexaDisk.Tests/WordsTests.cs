using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using HusnexaDisk.Core;

namespace HusnexaDisk.Tests;

public partial class WordsTests
{
    [GeneratedRegex("""\b(?:T|Mark)\(("(?:[^"\\]|\\.)*")""")] private static partial Regex InCode();
    [GeneratedRegex("""\{l:T '((?:[^'\\]|\\.)*)'\}""")] private static partial Regex InXaml();
    [GeneratedRegex("""\{\d\}""")] private static partial Regex Places();

    private static HashSet<string> Used([CallerFilePath] string here = "")
    {
        string source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, @"..\..\src"));
        var keys = new HashSet<string>();
        foreach (string file in Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains(@"\obj\") || file.Contains(@"\bin\") || file.EndsWith("Demo.cs")) continue;
            if (file.EndsWith(".cs")) foreach (Match m in InCode().Matches(File.ReadAllText(file))) keys.Add(JsonSerializer.Deserialize<string>(m.Groups[1].Value)!);
            if (file.EndsWith(".xaml")) foreach (Match m in InXaml().Matches(File.ReadAllText(file))) keys.Add(m.Groups[1].Value.Replace("\\'", "'"));
        }
        return keys;
    }

    [Theory, InlineData("ur"), InlineData("ar"), InlineData("es"), InlineData("pt"), InlineData("fr"), InlineData("de"), InlineData("zh")]
    public void Every_text_is_translated_with_the_same_places(string language)
    {
        var used = Used();
        var words = Words.Load(language);
        Assert.True(used.Count > 200);
        Assert.Empty(used.Except(words.Keys));
        Assert.Empty(words.Keys.Except(used));
        foreach (var (english, text) in words)
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.Equal(Places().Matches(english).Select(m => m.Value).Order(), Places().Matches(text).Select(m => m.Value).Order());
        }
    }
}
