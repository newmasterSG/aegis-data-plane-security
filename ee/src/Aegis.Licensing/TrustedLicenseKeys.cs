using System.Security.Cryptography;

namespace Aegis.Licensing;

/// <summary>Public keys whose signatures Aegis accepts, by key id. Several may be trusted during key rotation.</summary>
public sealed class TrustedLicenseKeys
{
    private const string ResourcePrefix = "Aegis.Licensing.Keys.";

    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal); // kid → SubjectPublicKeyInfo

    public TrustedLicenseKeys(IEnumerable<KeyValuePair<string, string>> publicKeyPems)
    {
        foreach (var (kid, pem) in publicKeyPems)
        {
            if (pem.Contains("PRIVATE KEY", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"License key '{kid}' is a PRIVATE key. Never ship it: remove it and rotate the key.");
            }

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            if (ecdsa.ExportParameters(includePrivateParameters: false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
            {
                throw new InvalidOperationException($"License key '{kid}' is not a P-256 key.");
            }

            _keys.Add(kid, ecdsa.ExportSubjectPublicKeyInfo());
        }
    }

    public int Count => _keys.Count;

    /// <summary>The keys compiled into this assembly.</summary>
    public static TrustedLicenseKeys FromEmbedded()
    {
        var assembly = typeof(TrustedLicenseKeys).Assembly;
        return new TrustedLicenseKeys(assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".pem", StringComparison.Ordinal))
            .Select(name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return KeyValuePair.Create(name[ResourcePrefix.Length..^".pem".Length], reader.ReadToEnd());
            }));
    }

    internal bool Verify(string kid, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (!_keys.TryGetValue(kid, out var spki))
        {
            return false;
        }

        using var ecdsa = ECDsa.Create(); // ECDsa instances are not thread-safe
        ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
        return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }
}
