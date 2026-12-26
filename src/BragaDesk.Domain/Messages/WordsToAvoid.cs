using System.Text.RegularExpressions;
using BragaDesk.Domain.Capture;

namespace BragaDesk.Domain.Messages;

/// <summary>"Words to never use", in a message the user is about to send. It is only asked about, never refused.</summary>
public static class WordsToAvoid
{
    /// <summary>
    /// The words that are in the subject or the text, as whole words in any letter case. The company's name and the observation
    /// don't count: those are about the reader.
    /// </summary>
    public static IReadOnlyList<string> In(string? subject, string body, IReadOnlyList<string> words, string? company, string? observation)
    {
        var text = $"{subject} | {body}";
        foreach (var own in new[] { observation, company }.Where(o => !string.IsNullOrWhiteSpace(o)))
        {
            // Whole words here too: a company called "Dev" must not take a bite out of "developer".
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(own!.Trim())}(?![\p{{L}}\p{{N}}])", " | ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return words.Where(w => Verbatim.HasWords(text, w)).ToList();
    }

    /// <summary>This message says "developer".</summary>
    public static string Sentence(IReadOnlyList<string> found) =>
        $"This message says {string.Join(" and ", new[] { string.Join(", ", found.SkipLast(1).Select(Quoted)), Quoted(found[^1]) }.Where(p => p.Length > 0))}.";

    private static string Quoted(string word) => $"\"{word}\"";
}
