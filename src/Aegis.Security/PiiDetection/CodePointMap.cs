namespace Aegis.Security.PiiDetection;

/// <summary>
/// Converts Unicode code-point offsets (what Python/Presidio report) to UTF-16 offsets (what .NET strings use).
/// They differ only after a surrogate pair, e.g. most emoji: in "😀 Bob", Presidio says Bob starts at 2,
/// .NET says 3. Getting this wrong would pseudonymize the wrong characters.
/// </summary>
internal readonly struct CodePointMap
{
    // utf16Offsets[codePointIndex] = UTF-16 index; one extra entry for the end of the string. Null = identity.
    private readonly int[]? _utf16Offsets;

    private CodePointMap(int[] utf16Offsets) => _utf16Offsets = utf16Offsets;

    public static CodePointMap Create(string text)
    {
        if (!text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            return default;
        }

        var offsets = new List<int>(text.Length + 1);
        for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
        {
            offsets.Add(i);
        }

        offsets.Add(text.Length);
        return new CodePointMap(offsets.ToArray());
    }

    /// <summary>Returns the UTF-16 offset, or -1 if <paramref name="codePointOffset"/> is out of range.</summary>
    public int ToUtf16(int codePointOffset, int textLength)
    {
        if (_utf16Offsets is null)
        {
            return codePointOffset >= 0 && codePointOffset <= textLength ? codePointOffset : -1;
        }

        return codePointOffset >= 0 && codePointOffset < _utf16Offsets.Length ? _utf16Offsets[codePointOffset] : -1;
    }
}
