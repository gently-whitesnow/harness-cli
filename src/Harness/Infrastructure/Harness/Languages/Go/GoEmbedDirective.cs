using System.Text;
using System.Text.Unicode;
using Harness.Languages;

namespace Harness.Infrastructure.Languages.Go;

internal static class GoEmbedDirective
{
    private const string Prefix = "//go:embed";

    public static IEnumerable<string> Read(string text)
    {
        if (!text.Contains(Prefix, StringComparison.Ordinal))
        {
            yield break;
        }

        var (_, regions) = GoMask.Apply(text);
        foreach (var region in regions.Where(region => region.Content == MaskedContent.Comment))
        {
            var comment = text.AsSpan(region.Start, region.End - region.Start);
            if (comment.Length <= Prefix.Length || !comment.StartsWith(Prefix, StringComparison.Ordinal)
                || !char.IsWhiteSpace(comment[Prefix.Length]) || !StartsLine(text, region.Start))
            {
                continue;
            }

            foreach (var pattern in ParseArguments(comment[Prefix.Length..]))
            {
                yield return pattern;
            }
        }
    }

    private static bool StartsLine(string text, int start)
    {
        var line = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        return text.AsSpan(line, start - line).Trim().IsEmpty;
    }

    private static List<string> ParseArguments(ReadOnlySpan<char> args)
    {
        var patterns = new List<string>();
        args = args.TrimStart();
        while (!args.IsEmpty)
        {
            var pattern = args[0] switch
            {
                '`' => TakeRaw(ref args),
                '"' => TakeInterpreted(ref args),
                _ => TakeWord(ref args),
            };
            if (pattern is null || (!args.IsEmpty && !char.IsWhiteSpace(args[0])))
            {
                return [];
            }

            patterns.Add(pattern);
            args = args.TrimStart();
        }

        return patterns;
    }

    private static string TakeWord(ref ReadOnlySpan<char> args)
    {
        var length = 0;
        while (length < args.Length && !char.IsWhiteSpace(args[length]))
        {
            length++;
        }

        var word = args[..length].ToString();
        args = args[length..];
        return word;
    }

    private static string? TakeRaw(ref ReadOnlySpan<char> args)
    {
        var end = args[1..].IndexOf('`') + 1;
        if (end == 0)
        {
            return null;
        }

        var value = args[1..end].ToString().Replace("\r", string.Empty, StringComparison.Ordinal);
        args = args[(end + 1)..];
        return value;
    }

    private static string? TakeInterpreted(ref ReadOnlySpan<char> args)
    {
        args = args[1..];
        var bytes = new List<byte>();
        while (!args.IsEmpty)
        {
            var special = args.IndexOfAny('"', '\\');
            if (special < 0)
            {
                return null;
            }

            bytes.AddRange(Encoding.UTF8.GetBytes(args[..special].ToString()));
            var delimiter = args[special];
            args = args[(special + 1)..];
            if (delimiter == '"')
            {
                var encoded = bytes.ToArray();
                return Utf8.IsValid(encoded) ? Encoding.UTF8.GetString(encoded) : null;
            }

            if (!ReadEscape(ref args, bytes))
            {
                return null;
            }
        }

        return null;
    }

    private static bool ReadEscape(ref ReadOnlySpan<char> args, List<byte> bytes)
    {
        if (args.IsEmpty)
        {
            return false;
        }

        var escape = args[0];
        args = args[1..];
        const string names = "abfnrtv\\\"";
        var simple = names.IndexOf(escape);
        if (simple >= 0)
        {
            bytes.Add((byte)"\a\b\f\n\r\t\v\\\""[simple]);
            return true;
        }

        return escape switch
        {
            'x' => ReadNumericEscape(ref args, bytes, 2, 16, 0, asRune: false),
            'u' => ReadNumericEscape(ref args, bytes, 4, 16, 0, asRune: true),
            'U' => ReadNumericEscape(ref args, bytes, 8, 16, 0, asRune: true),
            >= '0' and <= '7' => ReadNumericEscape(ref args, bytes, 2, 8, escape - '0', asRune: false),
            _ => false,
        };
    }

    private static bool ReadNumericEscape(
        ref ReadOnlySpan<char> args, List<byte> bytes, int digits, int radix, int value, bool asRune)
    {
        if (args.Length < digits)
        {
            return false;
        }

        foreach (var character in args[..digits])
        {
            var digit = "0123456789abcdef".IndexOf(char.ToLowerInvariant(character));
            if (digit < 0 || digit >= radix || value > 0x10ffff)
            {
                return false;
            }

            value = value * radix + digit;
        }

        args = args[digits..];
        if (asRune && Rune.TryCreate(value, out var rune))
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(rune.ToString()));
            return true;
        }

        if (!asRune && value <= byte.MaxValue)
        {
            bytes.Add((byte)value);
            return true;
        }

        return false;
    }
}
