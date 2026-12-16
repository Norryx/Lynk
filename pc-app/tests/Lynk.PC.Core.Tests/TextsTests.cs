using System.Globalization;
using System.Text.RegularExpressions;
using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public sealed class TextsTests
{
    private static string[] Placeholders(string text) => Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order().ToArray();

    [Fact]
    public void Every_text_has_both_languages_with_the_same_placeholders()
    {
        foreach (var (key, (en, cs)) in Texts.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(en), key);
            Assert.False(string.IsNullOrWhiteSpace(cs), key);
            Assert.Equal(Placeholders(en), Placeholders(cs));
        }
    }

    [Theory]
    [InlineData("", "cs-CZ", true)]
    [InlineData("", "de-DE", false)]
    [InlineData("en", "cs-CZ", false)]
    [InlineData("cs", "en-US", true)]
    public void The_saved_choice_wins_over_Windows(string choice, string system, bool czech)
    {
        var before = Texts.Czech;
        try
        {
            Texts.Use(choice, new CultureInfo(system));
            Assert.Equal(czech, Texts.Czech);
        }
        finally
        {
            Texts.Czech = before;
        }
    }
}
