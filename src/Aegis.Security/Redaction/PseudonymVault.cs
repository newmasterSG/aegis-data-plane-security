using System.Text;
using System.Text.RegularExpressions;
using Aegis.Contracts.Security;

namespace Aegis.Security.Redaction;

/// <summary>
/// Reversible pseudonymization for one gateway request. Sensitive values are swapped for stable placeholders
/// (<c>john@acme.com</c> → <c>&lt;EMAIL_ADDRESS_1&gt;</c>) before the prompt leaves Aegis, and swapped back in
/// the model's answer. The same value always gets the same placeholder within a request, so the model can still
/// reason about "who is who". The mapping lives only in memory for the duration of the request.
/// Not thread-safe; use one instance per request.
/// </summary>
public sealed class PseudonymVault
{
    private readonly Dictionary<(string Type, string Value), string> _tokenByValue = [];
    private readonly Dictionary<string, string> _valueByName = new(StringComparer.Ordinal); // "PERSON_1" -> "Bob"
    private readonly Dictionary<string, int> _counterByType = new(StringComparer.Ordinal);
    private Regex? _tokenPattern;

    /// <summary>Number of distinct values pseudonymized so far.</summary>
    public int Count => _valueByName.Count;

    /// <summary>Replaces each entity span in <paramref name="text"/> with its placeholder.</summary>
    public string Pseudonymize(string text, IEnumerable<DetectedEntity> entities)
    {
        var ordered = entities
            .Where(e => e.Start >= 0 && e.End <= text.Length && e.End > e.Start)
            .OrderBy(e => e.Start)
            .ToList();

        if (ordered.Count == 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var position = 0;
        foreach (var entity in ordered)
        {
            if (entity.Start < position)
            {
                continue; // overlapping span; the earlier one already covered it
            }

            builder.Append(text, position, entity.Start - position);
            builder.Append('<').Append(NameFor(entity.Type, text[entity.Start..entity.End])).Append('>');
            position = entity.End;
        }

        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }

    /// <summary>
    /// Puts the original values back. Tolerates models that drop the angle brackets (<c>PERSON_1</c>), but never
    /// touches a longer name (<c>PERSON_10</c> is not <c>PERSON_1</c>).
    /// </summary>
    public string Restore(string text)
    {
        if (_valueByName.Count == 0 || string.IsNullOrEmpty(text))
        {
            return text;
        }

        return GetTokenPattern().Replace(text, m => _valueByName[m.Groups["name"].Value]);
    }

    /// <summary>Spans of placeholders in <paramref name="text"/>, so detectors' hits on them can be ignored.</summary>
    public IReadOnlyList<(int Start, int End)> FindPlaceholders(string text)
    {
        if (_valueByName.Count == 0 || string.IsNullOrEmpty(text))
        {
            return [];
        }

        return GetTokenPattern().Matches(text).Select(m => (m.Index, m.Index + m.Length)).ToList();
    }

    private string NameFor(string type, string value)
    {
        if (_tokenByValue.TryGetValue((type, value), out var existing))
        {
            return existing;
        }

        var next = _counterByType.GetValueOrDefault(type) + 1;
        _counterByType[type] = next;

        var name = $"{SanitizeType(type)}_{next}";
        _tokenByValue[(type, value)] = name;
        _valueByName[name] = value;
        _tokenPattern = null;
        return name;
    }

    private Regex GetTokenPattern()
    {
        if (_tokenPattern is not null)
        {
            return _tokenPattern;
        }

        var alternatives = string.Join('|', _valueByName.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape));
        _tokenPattern = new Regex($@"<?\b(?<name>{alternatives})\b>?", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return _tokenPattern;
    }

    private static string SanitizeType(string type)
    {
        var chars = type.ToUpperInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray();
        return chars.Length == 0 ? "ENTITY" : new string(chars);
    }
}
