using System.Text;
using Aegis.Contracts.Security;

namespace Aegis.Security.Redaction;

/// <summary>One-way redaction: spans become <c>[REDACTED:TYPE]</c> and cannot be recovered.</summary>
public static class Redactor
{
    public static string Redact(string text, IEnumerable<DetectedEntity> entities)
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
                continue;
            }

            builder.Append(text, position, entity.Start - position);
            builder.Append("[REDACTED:").Append(entity.Type).Append(']');
            position = entity.End;
        }

        builder.Append(text, position, text.Length - position);
        return builder.ToString();
    }
}
