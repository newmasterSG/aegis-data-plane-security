using System.Security.Cryptography;
using System.Text;
using Aegis.Contracts.Models.Chat;

namespace Aegis.Audit;

/// <summary>
/// SHA-256 over the original conversation, so audits can correlate identical prompts (repeat abuse, replay)
/// without storing their content.
/// </summary>
public static class PromptFingerprint
{
    public static byte[] Compute(IEnumerable<ChatMessage> messages)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var message in messages)
        {
            // Length-prefixing keeps ("ab","c") and ("a","bc") distinct.
            Append(hash, message.Role.ToString());
            Append(hash, message.Content);
        }

        return hash.GetHashAndReset();
    }

    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
