using System.Security.Cryptography;
using System.Text;

namespace Aegis.Security.ApiKeys;

/// <summary>A freshly minted key. <see cref="Key"/> is shown to the user once and never stored.</summary>
public sealed record GeneratedApiKey(string Key, string KeyPrefix, byte[] KeyHash);

/// <summary>
/// Aegis API keys: <c>aeg_</c> + 40 random alphanumerics (~238 bits). Only the SHA-256 hash is persisted; a fast
/// hash is appropriate because the key itself is high-entropy (unlike a password).
/// </summary>
public static class ApiKeyCodec
{
    public const string Prefix = "aeg_";
    public const int RandomLength = 40;
    public const int DisplayPrefixLength = 12;

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    public static GeneratedApiKey Generate()
    {
        var key = Prefix + RandomNumberGenerator.GetString(Alphabet, RandomLength);
        return new GeneratedApiKey(key, key[..DisplayPrefixLength], Hash(key));
    }

    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>Cheap shape check before touching the database.</summary>
    public static bool LooksValid(string? key) =>
        key is { Length: >= 16 and <= 256 } && key.StartsWith(Prefix, StringComparison.Ordinal);
}
