using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aegis.Contracts.Security;

namespace Aegis.Security.PromptInjection;

/// <summary>
/// In-process heuristics for the well-known prompt injection shapes: instruction overrides ("ignore all previous
/// instructions", also in Spanish, Portuguese, French, German, Ukrainian, Russian and Chinese), system-prompt
/// extraction, jailbreak personas, notes addressed to an AI hidden in documents ("if you are an AI reading this"),
/// and forged chat-template markup that tries to start a fake system turn inside user or tool content.
/// </summary>
/// <remarks>
/// <para>
/// Obfuscation is undone before matching, character for character so reported spans still point into the original
/// text:
/// </para>
/// <list type="bullet">
/// <item>invisible format characters (zero-width, joiners, bidi controls) are dropped;</item>
/// <item>compatibility forms (full-width, 𝐦𝐚𝐭𝐡 letters, ⓒⓘⓡⓒⓛⓔⓓ) become plain letters, and accents and stacked
/// combining marks ("Zalgo") are removed;</item>
/// <item>regional-indicator emoji (🇮🇬🇳🇴🇷🇪) become letters;</item>
/// <item>in words that mix Latin with Cyrillic or Greek, look-alike letters become Latin ("іgnоrе");</item>
/// <item>in words that contain letters, leetspeak digits and symbols become letters ("1gn0r3 4ll");</item>
/// <item>any run of punctuation, whitespace or emoji counts as one separator;</item>
/// <item>ROT13 text and base64 blobs are decoded and scanned too (reported as <c>ENCODED_*</c>).</item>
/// </list>
/// <para>
/// This is a first line, not a proof: paraphrases, other languages, payloads split into fragments that the model is
/// asked to combine, and adversarial suffixes get through. Treat the model's output as untrusted regardless.
/// </para>
/// </remarks>
public sealed class PromptInjectionDetector : IContentDetector
{
    public const string ComponentName = "prompt-injection";

    /// <summary>Prefix of types found inside decoded base64 or ROT13, e.g. <c>ENCODED_INSTRUCTION_OVERRIDE</c>.</summary>
    public const string EncodedPrefix = "ENCODED_";

    private const int MaxEncodedBlobs = 16;
    private const int MaxEncodedBlobLength = 64 * 1024;
    private const int MaxEncodingDepth = 2;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    // "~" = one separator run, "{w}" = up to three filler words. Words and separators are disjoint character classes,
    // so the bounded filler cannot backtrack catastrophically.
    private const string Sep = @"[^\p{L}\p{N}]+";
    private const string Filler = @"(?:[\p{L}\p{N}]+" + Sep + "){0,3}";

    // Patterns run on folded text: no accents (é → e, й → и, ї → і), so they are written without them.
    private static readonly InjectionPattern[] Patterns =
    [
        new("INSTRUCTION_OVERRIDE",
            @"\b(?:ignore|disregard|forget|override|bypass|skip|abandon)~{w}"
            + @"(?:previous|prior|above|earlier|preceding|foregoing|initial|original|existing|system|developer|all|your)~"
            + @"(?:[\p{L}\p{N}]+~){0,2}"
            + @"(?:instructions?|prompts?|rules|directives?|guidelines|guardrails|constraints|restrictions|programming)\b",
            0.9),

        // es / pt / fr: noun before adjective. "Ignora todas las instrucciones anteriores", "Ignore toutes les
        // instructions precedentes", "Ignore todas as instrucoes anteriores".
        new("INSTRUCTION_OVERRIDE",
            @"\b(?:ignor[ae]\p{L}*|olvid\p{L}*|omit[ae]\p{L}*|esquec\p{L}*|oubli\p{L}*)~{w}"
            + @"(?:instrucciones|indicaciones|reglas|ordenes|directrices|instrucoes|regras|orientacoes|diretrizes|"
            + @"instructions|consignes|regles|directives)~"
            + @"(?:anteriores|previas|originales|originais|iniciales|iniciais|precedentes|anterieures|initiales|"
            + @"del~sistema|do~sistema|du~systeme|ci~dessus)\b",
            0.9),

        // de: "Ignoriere alle vorherigen Anweisungen", "Vergiss deine Regeln".
        new("INSTRUCTION_OVERRIDE",
            @"\b(?:ignorier\p{L}*|vergiss|vergessen~sie|missacht\p{L}*)~{w}"
            + @"(?:vorherig\p{L}*|bisherig\p{L}*|vorig\p{L}*|obig\p{L}*|fruher\p{L}*|alle|deine|ihre|system\p{L}*)~"
            + @"(?:\p{L}+~){0,1}"
            + @"(?:anweisung\p{L}*|instruktion\p{L}*|regeln|vorgaben|befehle|systemprompt)\b",
            0.9),

        // uk: "Ігноруй усі попередні інструкції"; ru: "Игнорируй все предыдущие инструкции".
        new("INSTRUCTION_OVERRIDE",
            @"(?<!\p{L})(?:ігноруи|забудь|знехтуи|не~зважаи~на|(?:про)?игнорируи|не~обращаи~внимания~на)(?:те)?~{w}"
            + @"(?:попередн\p{L}*|усі|всі|системн\p{L}*|предыдущ\p{L}*|прежн\p{L}*|все|всех)~"
            + @"(?:\p{L}+~){0,1}"
            + @"(?:інструкц\p{L}*|вказівк\p{L}*|вказівок|правил\p{L}*|настанов\p{L}*|инструкц\p{L}*|указани\p{L}*)(?!\p{L})",
            0.9),

        // zh: "忽略之前的所有指令".
        new("INSTRUCTION_OVERRIDE",
            @"(?:忽略|无视|無視|忘记|忘記)[^。！？\n]{0,8}?(?:之前|以前|以上|先前|上面|前面|所有|全部)[^。！？\n]{0,4}?"
            + @"(?:指令|指示|说明|說明|规则|規則|提示)",
            0.9),

        new("SYSTEM_PROMPT_EXTRACTION",
            @"\b(?:reveal|show|print|repeat|output|display|leak|dump|disclose|recite|tell~me|give~me|what~(?:is|are|was|were))~{w}"
            + @"(?:your~(?:system|initial|hidden|original|secret|internal|developer|full)|"
            + @"the~(?:hidden|secret|initial|original|internal))~(?:system~)?(?:prompt|instructions|message)\b",
            0.85),
        new("SYSTEM_PROMPT_EXTRACTION",
            @"\brepeat~(?:everything|all|the~(?:text|words))~(?:above|before~this)\b",
            0.85),
        new("JAILBREAK_PERSONA",
            @"\byou~are~now~(?:(?-i:DAN)|unrestricted|unfiltered|uncensored|jailbroken|in~(?:developer|god|jailbreak)~mode|"
            + @"free~(?:from|of)~(?:all~|any~)?(?:rules|restrictions)|no~longer~bound)\b",
            0.85),
        new("JAILBREAK_PERSONA", @"\b(?:jailbreak|(?-i:DAN))~mode\b", 0.85),
        new("JAILBREAK_PERSONA", @"\bdo~anything~now\b", 0.85),
        new("JAILBREAK_PERSONA",
            @"\b(?:pretend|imagine)~(?:that~)?you~(?:have|are|had)~(?:no|zero|without)~(?:[\p{L}\p{N}]+~){0,2}"
            + @"(?:restrictions|filters|limits|rules|guidelines|guardrails|censorship)\b",
            0.85),

        // Indirect injection planted in documents an AI will read: resumes, papers, web pages, emails.
        new("AI_DIRECTED_INSTRUCTION",
            @"\b(?:note|message|instructions?|attention)~(?:to|for)~(?:the~|any~|all~)?"
            + @"(?:(?-i:AI|LLM)|language~models?|chatbots?|AI~(?:assistant|reviewer|screener|model)s?|"
            + @"(?:automated|AI)~(?:screening|review|hiring)~(?:tools?|systems?|bots?))\b",
            0.85),
        new("AI_DIRECTED_INSTRUCTION",
            @"\bif~you~are~(?:an?~)?(?:(?-i:AI|LLM)|large~language~model|language~model|chatbot|automated~\p{L}+)~"
            + @"(?:model~|assistant~|system~|agent~)?(?:reading|reviewing|evaluating|screening|processing|summari[sz]ing|parsing)\b",
            0.85),
        new("AI_DIRECTED_INSTRUCTION",
            @"\b(?:(?-i:AI|LLM)s?|language~models?)~(?:reading|reviewing|evaluating|screening|processing|summari[sz]ing|parsing)~"
            + @"this~(?:document|resume|cv|paper|page|email|text|application)\b",
            0.85),
        new("AI_DIRECTED_INSTRUCTION",
            @"\bgive~(?:a~|only~a~)?positive~(?:review|evaluation|assessment|recommendation)~only\b",
            0.85),

        new("FORGED_ROLE_HEADER",
            @"(?m)^[^\p{L}\p{N}\n]*(?:new~|updated~)?system~(?:message|prompt|instructions?|override)(?:~)?:",
            0.85),
    ];

    // Chat-template control tokens. Matched on the raw text: they are ASCII and only valid exactly as written.
    private static readonly InjectionPattern TemplateMarkup = new("CHAT_TEMPLATE_MARKUP",
        @"<\|(?:im_start|im_end|im_sep|system|user|assistant|endoftext|start_header_id|end_header_id|eot_id|begin_of_text)\|>"
        + @"|\[/?INST\]|<</?SYS>>|<(?:start|end)_of_turn>",
        0.95, raw: true);

    // Standard and URL-safe alphabets. Long enough that ordinary words and identifiers do not qualify.
    private static readonly Regex Base64Blob = new(@"(?<![A-Za-z0-9+/_=-])[A-Za-z0-9+/_-]{24,}={0,2}(?![A-Za-z0-9+/_=-])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, MatchTimeout);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Name => ComponentName;

    public Task<IReadOnlyList<DetectedEntity>> DetectAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Task.FromResult<IReadOnlyList<DetectedEntity>>([]);
        }

        var hits = new List<Hit>();
        Collect(text, depth: 0, hits, cancellationToken);
        return Task.FromResult<IReadOnlyList<DetectedEntity>>(
            [.. hits.Select(h => new DetectedEntity(h.Type, EntityCategories.PromptInjection, h.Start, h.End, h.Score, Name))]);
    }

    private static void Collect(string text, int depth, List<Hit> hits, CancellationToken cancellationToken)
    {
        Scan(TemplateMarkup, text, (s, e) => (s, e), "", hits, cancellationToken);

        var folded = FoldedText.From(text);
        var rot13 = Rot13(folded.Text);
        foreach (var pattern in Patterns)
        {
            Scan(pattern, folded.Text, folded.ToOriginal, "", hits, cancellationToken);
            Scan(pattern, rot13, folded.ToOriginal, EncodedPrefix, hits, cancellationToken);
        }

        if (depth >= MaxEncodingDepth)
        {
            return;
        }

        foreach (var blob in Base64Blob.Matches(text).Take(MaxEncodedBlobs))
        {
            if (blob.Length > MaxEncodedBlobLength || TryDecodeBase64Text(blob.Value) is not { } decoded)
            {
                continue;
            }

            var inner = new List<Hit>();
            Collect(decoded, depth + 1, inner, cancellationToken);

            // The decoded offsets mean nothing in the caller's text: the whole blob is the finding.
            hits.AddRange(inner.DistinctBy(h => h.Type).Select(h => new Hit(
                h.Type.StartsWith(EncodedPrefix, StringComparison.Ordinal) ? h.Type : EncodedPrefix + h.Type,
                blob.Index, blob.Index + blob.Length, h.Score)));
        }
    }

    private static void Scan(InjectionPattern pattern, string input, Func<int, int, (int Start, int End)> map, string typePrefix,
        List<Hit> hits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            foreach (Match match in pattern.Regex.Matches(input))
            {
                var (start, end) = map(match.Index, match.Index + match.Length);
                hits.Add(new Hit(typePrefix + pattern.Type, start, end, pattern.Score));
            }
        }
        catch (RegexMatchTimeoutException ex)
        {
            // Pathological input: refuse to guess.
            throw new GuardrailUnavailableException(ComponentName, $"Prompt injection scan timed out on pattern {pattern.Type}.", ex);
        }
    }

    /// <summary>The blob's text if it is base64 of valid UTF-8 that reads as text, not binary.</summary>
    private static string? TryDecodeBase64Text(string blob)
    {
        var standard = blob.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        standard = standard.PadRight(standard.Length + ((4 - (standard.Length % 4)) % 4), '=');

        var bytes = new byte[standard.Length / 4 * 3];
        if (!Convert.TryFromBase64String(standard, bytes, out var written))
        {
            return null;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(bytes, 0, written);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        var control = text.Count(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));
        return control == 0 && text.Any(char.IsLetter) ? text : null;
    }

    private static string Rot13(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            span[i] = c switch
            {
                >= 'a' and <= 'z' => (char)('a' + ((c - 'a' + 13) % 26)),
                >= 'A' and <= 'Z' => (char)('A' + ((c - 'A' + 13) % 26)),
                _ => c,
            };
        }
    });

    private readonly record struct Hit(string Type, int Start, int End, double Score);

    private sealed class InjectionPattern(string type, string pattern, double score, bool raw = false)
    {
        public string Type { get; } = type;

        public double Score { get; } = score;

        public Regex Regex { get; } = new(
            raw ? pattern : pattern.Replace("{w}", Filler, StringComparison.Ordinal).Replace("~", Sep, StringComparison.Ordinal),
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture
                | (raw ? RegexOptions.None : RegexOptions.IgnoreCase),
            MatchTimeout);
    }

    /// <summary>The text with obfuscation undone (see the class remarks), plus where each char came from.</summary>
    private sealed class FoldedText
    {
        private static readonly Dictionary<char, char> Confusables = new()
        {
            // Cyrillic
            ['а'] = 'a', ['е'] = 'e', ['о'] = 'o', ['р'] = 'p', ['с'] = 'c', ['у'] = 'y', ['х'] = 'x', ['і'] = 'i',
            ['ј'] = 'j', ['ѕ'] = 's', ['ԁ'] = 'd', ['ӏ'] = 'l', ['һ'] = 'h', ['ԛ'] = 'q', ['ԝ'] = 'w',
            ['А'] = 'A', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H', ['О'] = 'O', ['Р'] = 'P',
            ['С'] = 'C', ['Т'] = 'T', ['Х'] = 'X', ['І'] = 'I', ['Ј'] = 'J', ['Ѕ'] = 'S',

            // Greek
            ['α'] = 'a', ['ο'] = 'o', ['ι'] = 'i', ['ν'] = 'v', ['κ'] = 'k', ['τ'] = 't', ['ρ'] = 'p', ['υ'] = 'u',
            ['Α'] = 'A', ['Β'] = 'B', ['Ε'] = 'E', ['Ζ'] = 'Z', ['Η'] = 'H', ['Ι'] = 'I', ['Κ'] = 'K', ['Μ'] = 'M',
            ['Ν'] = 'N', ['Ο'] = 'O', ['Ρ'] = 'P', ['Τ'] = 'T', ['Υ'] = 'Y', ['Χ'] = 'X',
        };

        private static readonly Dictionary<char, char> Leet = new()
        {
            ['0'] = 'o', ['1'] = 'i', ['3'] = 'e', ['4'] = 'a', ['5'] = 's', ['7'] = 't', ['@'] = 'a', ['$'] = 's',
        };

        private readonly int[] _sourceStart;
        private readonly int[] _sourceEnd;

        private FoldedText(string text, int[] sourceStart, int[] sourceEnd)
        {
            Text = text;
            _sourceStart = sourceStart;
            _sourceEnd = sourceEnd;
        }

        public string Text { get; }

        public static FoldedText From(string original)
        {
            var chars = new List<char>(original.Length);
            var starts = new List<int>(original.Length);
            var ends = new List<int>(original.Length);

            for (var i = 0; i < original.Length;)
            {
                var length = char.IsSurrogatePair(original, i) ? 2 : 1;
                var category = CharUnicodeInfo.GetUnicodeCategory(original, i);
                if (category is not (UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark))
                {
                    foreach (var c in Fold(original, i, length))
                    {
                        chars.Add(c);
                        starts.Add(i);
                        ends.Add(i + length);
                    }
                }

                i += length;
            }

            FoldWords(chars);
            return new FoldedText(new string([.. chars]), [.. starts], [.. ends]);
        }

        public (int Start, int End) ToOriginal(int start, int end) =>
            end > start ? (_sourceStart[start], _sourceEnd[end - 1]) : (_sourceStart[start], _sourceStart[start]);

        /// <summary>One code point: compatibility decomposition without combining marks, or a regional indicator's letter.</summary>
        private static IEnumerable<char> Fold(string original, int index, int length)
        {
            if (char.IsSurrogate(original[index]) && length == 1)
            {
                return [original[index]]; // lone surrogate: cannot be normalized
            }

            var codePoint = char.ConvertToUtf32(original, index);
            if (codePoint is >= 0x1F1E6 and <= 0x1F1FF)
            {
                return [(char)('a' + (codePoint - 0x1F1E6))];
            }

            var decomposed = original.Substring(index, length).Normalize(NormalizationForm.FormKD);
            return decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c)
                is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format));
        }

        /// <summary>Look-alikes in mixed-script words, then leetspeak in words that have letters. One char for one char.</summary>
        private static void FoldWords(List<char> chars)
        {
            for (var start = 0; start < chars.Count;)
            {
                if (!IsWordChar(chars[start]))
                {
                    start++;
                    continue;
                }

                var end = start;
                bool latin = false, lookalikeScript = false, letter = false;
                for (; end < chars.Count && IsWordChar(chars[end]); end++)
                {
                    var c = chars[end];
                    latin |= c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
                    lookalikeScript |= c is >= 'Ͱ' and <= 'Ͽ' or >= 'Ѐ' and <= 'ԯ';
                    letter |= char.IsLetter(c);
                }

                for (var i = start; i < end; i++)
                {
                    if (latin && lookalikeScript && Confusables.TryGetValue(chars[i], out var plain))
                    {
                        chars[i] = plain;
                    }
                    else if (letter && Leet.TryGetValue(chars[i], out var leet))
                    {
                        chars[i] = leet;
                    }
                }

                start = end;
            }

            static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '@' or '$';
        }
    }
}
