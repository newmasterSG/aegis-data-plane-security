using Aegis.Contracts.Security;
using Aegis.Security.ApiKeys;
using Aegis.Security.Inspection;
using Aegis.Security.Redaction;

namespace Aegis.Security.Tests;

public sealed class RedactionTests
{
    private static DetectedEntity Pii(string text, string value, string type, double score = 0.9)
    {
        var start = text.IndexOf(value, StringComparison.Ordinal);
        Assert.True(start >= 0, $"'{value}' not in text");
        return new DetectedEntity(type, EntityCategories.Pii, start, start + value.Length, score, "test");
    }

    [Fact]
    public void Pseudonymize_uses_stable_numbered_placeholders_across_messages()
    {
        var vault = new PseudonymVault();
        const string first = "Alice wrote to bob@acme.com and Alice cc'd carol@acme.com";

        var masked = vault.Pseudonymize(first,
        [
            Pii(first, "Alice", "PERSON"),
            new DetectedEntity("PERSON", "pii", first.LastIndexOf("Alice", StringComparison.Ordinal), first.LastIndexOf("Alice", StringComparison.Ordinal) + 5, 0.9, "t"),
            Pii(first, "bob@acme.com", "EMAIL_ADDRESS"),
            Pii(first, "carol@acme.com", "EMAIL_ADDRESS"),
        ]);

        Assert.Equal("<PERSON_1> wrote to <EMAIL_ADDRESS_1> and <PERSON_1> cc'd <EMAIL_ADDRESS_2>", masked);

        const string second = "Is Alice the manager?";
        Assert.Equal("Is <PERSON_1> the manager?", vault.Pseudonymize(second, [Pii(second, "Alice", "PERSON")]));
        Assert.Equal(3, vault.Count);
    }

    [Fact]
    public void Restore_puts_values_back_with_or_without_brackets()
    {
        var vault = new PseudonymVault();
        const string text = "Alice <alice@acme.com>";
        vault.Pseudonymize(text, [Pii(text, "Alice", "PERSON"), Pii(text, "alice@acme.com", "EMAIL_ADDRESS")]);

        var restored = vault.Restore("Hi <PERSON_1>! I will write to EMAIL_ADDRESS_1 today. PERSON_1X stays.");

        Assert.Equal("Hi Alice! I will write to alice@acme.com today. PERSON_1X stays.", restored);
    }

    [Fact]
    public void Restore_does_not_confuse_PERSON_1_with_PERSON_10()
    {
        var vault = new PseudonymVault();
        var names = Enumerable.Range(1, 10).Select(i => $"Name{i:00}").ToList();
        var text = string.Join(' ', names);
        vault.Pseudonymize(text, names.Select(n => Pii(text, n, "PERSON")));

        Assert.Equal("Name10 then Name01", vault.Restore("<PERSON_10> then <PERSON_1>"));
    }

    [Fact]
    public void FindPlaceholders_locates_tokens_and_restore_is_noop_without_values()
    {
        var empty = new PseudonymVault();
        Assert.Equal("<PERSON_1>", empty.Restore("<PERSON_1>"));
        Assert.Empty(empty.FindPlaceholders("<PERSON_1>"));

        var vault = new PseudonymVault();
        vault.Pseudonymize("Bob", [new DetectedEntity("PERSON", "pii", 0, 3, 0.9, "t")]);
        Assert.Equal([(6, 16)], vault.FindPlaceholders("Hello <PERSON_1>!"));
    }

    [Fact]
    public void Redactor_replaces_spans_one_way()
    {
        const string text = "Call 555-0100 or mail x@y.com";

        var redacted = Redactor.Redact(text, [Pii(text, "555-0100", "PHONE_NUMBER"), Pii(text, "x@y.com", "EMAIL_ADDRESS")]);

        Assert.Equal("Call [REDACTED:PHONE_NUMBER] or mail [REDACTED:EMAIL_ADDRESS]", redacted);
    }

    [Fact]
    public void Merger_keeps_secrets_over_pii_then_higher_score_and_drops_overlaps()
    {
        var merged = EntityMerger.Merge(
        [
            new DetectedEntity("US_BANK_NUMBER", "pii", 10, 20, 0.4, "presidio"),
            new DetectedEntity("PHONE_NUMBER", "pii", 10, 20, 0.75, "presidio"),
            new DetectedEntity("EMAIL_ADDRESS", "pii", 30, 45, 1.0, "presidio"),
            new DetectedEntity("URI_CREDENTIALS", "secret", 35, 40, 0.9, "secret-patterns"),
            new DetectedEntity("PERSON", "pii", 0, 5, 0.85, "presidio"),
        ]);

        Assert.Equal(["PERSON", "PHONE_NUMBER", "URI_CREDENTIALS"], merged.Select(e => e.Type));
    }

    [Fact]
    public void Api_keys_are_random_prefixed_and_hash_deterministically()
    {
        var a = ApiKeyCodec.Generate();
        var b = ApiKeyCodec.Generate();

        Assert.NotEqual(a.Key, b.Key);
        Assert.StartsWith("aeg_", a.Key);
        Assert.Equal(44, a.Key.Length);
        Assert.Equal(a.Key[..12], a.KeyPrefix);
        Assert.Equal(32, a.KeyHash.Length);
        Assert.Equal(a.KeyHash, ApiKeyCodec.Hash(a.Key));
        Assert.True(ApiKeyCodec.LooksValid(a.Key));
        Assert.False(ApiKeyCodec.LooksValid("sk-something-else-entirely"));
    }
}
