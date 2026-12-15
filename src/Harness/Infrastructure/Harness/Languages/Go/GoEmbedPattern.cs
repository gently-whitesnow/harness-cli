using System.Text;

namespace Harness.Infrastructure.Languages.Go;

/// <summary>Go path.Match over slash-separated names, followed by the embed directory walk.</summary>
internal sealed class GoEmbedPattern(List<List<Func<Rune, bool>?>> segments, bool all)
{
    public static GoEmbedPattern? Parse(string pattern)
    {
        var all = pattern.StartsWith("all:", StringComparison.Ordinal);
        var segments = new List<List<Func<Rune, bool>?>>();
        foreach (var segment in (all ? pattern[4..] : pattern).Split('/'))
        {
            if (segment is "" or "." or ".." || ParseSegment(segment) is not { } parsed)
            {
                return null;
            }

            segments.Add(parsed);
        }

        return new GoEmbedPattern(segments, all);
    }

    public bool Matches(ReadOnlySpan<string> path)
    {
        if (path.Length < segments.Count)
        {
            return false;
        }

        for (var index = 0; index < segments.Count; index++)
        {
            if (!MatchesSegment(segments[index], path[index]))
            {
                return false;
            }
        }

        foreach (var segment in path[segments.Count..])
        {
            if (!all && segment[0] is '.' or '_')
            {
                return false;
            }
        }

        return true;
    }

    private static List<Func<Rune, bool>?>? ParseSegment(string segment)
    {
        ReadOnlySpan<Rune> chars = segment.EnumerateRunes().ToArray();
        var tokens = new List<Func<Rune, bool>?>();
        while (!chars.IsEmpty)
        {
            var token = chars[0];
            chars = chars[1..];
            switch (token.Value)
            {
                case '*':
                    tokens.Add(null); // The only token that can match a sequence.
                    break;
                case '?':
                    tokens.Add(_ => true);
                    break;
                case '[':
                    if (ParseClass(ref chars) is not { } characterClass)
                    {
                        return null;
                    }

                    tokens.Add(characterClass);
                    break;
                case '\\':
                    if (chars.IsEmpty)
                    {
                        return null;
                    }

                    token = chars[0];
                    chars = chars[1..];
                    goto default;
                default:
                    tokens.Add(character => character == token);
                    break;
            }
        }

        return tokens;
    }

    private static Func<Rune, bool>? ParseClass(ref ReadOnlySpan<Rune> chars)
    {
        var negated = !chars.IsEmpty && chars[0].Value == '^';
        if (negated)
        {
            chars = chars[1..];
        }

        var ranges = new List<(Rune First, Rune Last)>();
        while (!chars.IsEmpty && chars[0].Value != ']')
        {
            if (!TakeClassRune(ref chars, out var first))
            {
                return null;
            }

            var last = first;
            if (!chars.IsEmpty && chars[0].Value == '-')
            {
                chars = chars[1..];
                if (!TakeClassRune(ref chars, out last))
                {
                    return null;
                }
            }

            ranges.Add((first, last));
        }

        if (chars.IsEmpty || ranges.Count == 0)
        {
            return null;
        }

        chars = chars[1..];
        return character => negated != ranges.Any(range => range.First <= character && character <= range.Last);
    }

    private static bool TakeClassRune(ref ReadOnlySpan<Rune> chars, out Rune rune)
    {
        rune = default;
        if (chars.IsEmpty || chars[0].Value is '-' or ']')
        {
            return false;
        }

        if (chars[0].Value == '\\')
        {
            chars = chars[1..];
        }

        if (chars.IsEmpty)
        {
            return false;
        }

        rune = chars[0];
        chars = chars[1..];
        return true;
    }

    // Retry from the last star, consuming one more rune each time it needs to expand.
    private static bool MatchesSegment(List<Func<Rune, bool>?> tokens, string segment)
    {
        var name = segment.EnumerateRunes().ToArray();
        var token = 0;
        var character = 0;
        var star = -1;
        var starEnd = 0;
        while (character < name.Length)
        {
            if (token < tokens.Count && tokens[token] is null)
            {
                star = token++;
                starEnd = character;
            }
            else if (token < tokens.Count && tokens[token]?.Invoke(name[character]) == true)
            {
                token++;
                character++;
            }
            else if (star >= 0)
            {
                token = star + 1;
                character = ++starEnd;
            }
            else
            {
                return false;
            }
        }

        return tokens.Skip(token).All(remaining => remaining is null);
    }
}
