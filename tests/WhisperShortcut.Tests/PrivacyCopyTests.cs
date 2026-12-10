using System.Text.RegularExpressions;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

/// <summary>The privacy promise is a list of facts: these checks keep it from promising the Mac's facts on Windows.</summary>
public sealed class PrivacyCopyTests
{
    [Fact]
    public void Promise_HasTheMacsFourBullets()
    {
        Assert.Equal(4, PrivacyCopy.PromiseBullets.Count);
        Assert.All(PrivacyCopy.PromiseBullets, b => Assert.False(string.IsNullOrWhiteSpace(b)));
    }

    /// <summary>Windows talks only to Gemini and OpenAI; the Mac bullet names five providers and the Keychain.</summary>
    [Fact]
    public void Promise_NamesOnlyWhatWindowsHas()
    {
        var all = string.Join(" ", PrivacyCopy.PromiseBullets);
        foreach (var macOnly in new[] { "OpenRouter", "Anthropic", "xAI", "Schlüsselbund", "Keychain", "Mac", "Nutzungsdaten speichern" })
            Assert.DoesNotContain(macOnly, all);
        Assert.Contains("Google Gemini", all);
        Assert.Contains("OpenAI", all);
    }

    /// <summary>Windows says „du“ throughout (macos-referenz.md §8).</summary>
    [Fact]
    public void Promise_SaysDu()
    {
        var all = string.Join(" ", PrivacyCopy.PromiseBullets.Append(PrivacyCopy.SectionSubtitle).Append(PrivacyCopy.OpenSourceDetail).Append(PrivacyCopy.TourLine));
        // „Sie“ alone may mean the keys („Sie verlassen ihn nur …“); the possessive and dative are always the polite form.
        Assert.DoesNotMatch(new Regex(@"\b(Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres|Ihnen)\b"), all);
        Assert.Contains("du", all);
    }

    /// <summary>Mac OfflineModeSection lists four ✓ lines; the Windows ones name no Mac engine (MLX, Whisper, Ollama).</summary>
    [Fact]
    public void OfflineBullets_AreFourAndNameOnlyWindowsParts()
    {
        Assert.Equal(4, PrivacyCopy.OfflineBullets.Count);
        var all = string.Join(" ", PrivacyCopy.OfflineBullets);
        foreach (var macOnly in new[] { "Mac", "MLX", "Whisper", "Ollama", "LM Studio", "Trello", "Google-Integration" })
            Assert.DoesNotContain(macOnly, all);
        Assert.Contains("Parakeet", all);
        Assert.Contains("Windows-Stimmen", all);
        Assert.DoesNotMatch(new Regex(@"\b(Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres|Ihnen)\b"), all);
    }

    [Fact]
    public void Repository_IsTheWindowsRepo() =>
        Assert.Equal("https://github.com/mgsgde/whisper-shortcut-windows", PrivacyCopy.RepositoryUrl);
}
