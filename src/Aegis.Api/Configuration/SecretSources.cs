using Amazon;
using Amazon.Extensions.Configuration.SystemsManager;
using Amazon.Extensions.NETCore.Setup;
using Azure.Core;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace Aegis.Api.Configuration;

/// <summary>
/// <c>Aegis:Secrets</c>: where to read secrets (connection strings, the license key, the OPA token, ...) from the
/// customer's own cloud account. Read from the usual configuration (appsettings, environment, user-secrets).
/// </summary>
public sealed class SecretSourceOptions
{
    public const string SectionName = "Aegis:Secrets";

    public AzureKeyVaultSecretOptions AzureKeyVault { get; set; } = new();

    public AwsSecretOptions Aws { get; set; } = new();
}

public sealed class AzureKeyVaultSecretOptions
{
    /// <summary>e.g. <c>https://contoso-aegis.vault.azure.net/</c>. Empty: not used.</summary>
    public string? Uri { get; set; }

    /// <summary>
    /// Only secrets named <c>{Prefix}--...</c> are read, without the prefix, so one vault can serve several
    /// installations. Empty: every enabled secret in the vault.
    /// </summary>
    public string? Prefix { get; set; }

    /// <summary>Client id of a user-assigned managed identity. Empty: <see cref="DefaultAzureCredential"/>.</summary>
    public string? ManagedIdentityClientId { get; set; }
}

public sealed class AwsSecretOptions
{
    /// <summary>e.g. <c>eu-central-1</c>. Empty: the SDK's default (<c>AWS_REGION</c>, profile, instance metadata).</summary>
    public string? Region { get; set; }

    /// <summary>
    /// Parameter Store path, e.g. <c>/aegis/prod</c>: <c>/aegis/prod/ConnectionStrings/Aegis</c> becomes
    /// <c>ConnectionStrings:Aegis</c>. Empty: not used.
    /// </summary>
    public string? ParameterStorePath { get; set; }

    /// <summary>
    /// Name or ARN of a Secrets Manager secret holding a JSON object, e.g.
    /// <c>{"ConnectionStrings": {"Aegis": "..."}}</c>. Empty: not used.
    /// </summary>
    public string? SecretsManagerSecretId { get; set; }
}

/// <summary>
/// Adds the customer's vault to configuration. Credentials are never configured: Aegis uses the identity it runs as
/// (managed identity / workload identity on Azure, the IAM role of the instance or pod on AWS), and the customer
/// grants that identity read access. Secrets are read once, at startup; a vault that cannot be read stops startup.
/// </summary>
public static class SecretSources
{
    internal const string SecretsManagerReferencePath = "/aws/reference/secretsmanager/";

    /// <summary>Must run before anything reads configuration. Vault values win over appsettings and environment.</summary>
    public static void AddAegisSecretSources(this IConfigurationManager configuration)
    {
        var options = configuration.GetSection(SecretSourceOptions.SectionName).Get<SecretSourceOptions>() ?? new();
        Validate(options);

        if (!string.IsNullOrWhiteSpace(options.AzureKeyVault.Uri))
        {
            var azure = options.AzureKeyVault;
            TokenCredential credential = string.IsNullOrWhiteSpace(azure.ManagedIdentityClientId)
                ? new DefaultAzureCredential()
                : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(azure.ManagedIdentityClientId));
            AddAzureKeyVault(configuration, azure, credential);
        }

        if (!string.IsNullOrWhiteSpace(options.Aws.ParameterStorePath) || !string.IsNullOrWhiteSpace(options.Aws.SecretsManagerSecretId))
        {
            var aws = new AWSOptions();
            if (!string.IsNullOrWhiteSpace(options.Aws.Region))
            {
                aws.Region = RegionEndpoint.GetBySystemName(options.Aws.Region);
            }

            AddAws(configuration, options.Aws, aws);
        }
    }

    internal static void Validate(SecretSourceOptions options)
    {
        var azure = options.AzureKeyVault;
        if (!string.IsNullOrWhiteSpace(azure.Uri)
            && !(System.Uri.TryCreate(azure.Uri, UriKind.Absolute, out var uri) && uri.Scheme == System.Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{SecretSourceOptions.SectionName}:AzureKeyVault:Uri must be an https URL.");
        }

        if (azure.Prefix is { Length: > 0 } prefix && (prefix.Contains("--", StringComparison.Ordinal) || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
        {
            throw new InvalidOperationException(
                $"{SecretSourceOptions.SectionName}:AzureKeyVault:Prefix may contain letters, digits and single dashes (Key Vault secret names).");
        }

        if (options.Aws.ParameterStorePath is { Length: > 0 } path && !path.StartsWith('/'))
        {
            throw new InvalidOperationException($"{SecretSourceOptions.SectionName}:Aws:ParameterStorePath must start with '/'.");
        }
    }

    internal static void AddAzureKeyVault(
        IConfigurationBuilder builder, AzureKeyVaultSecretOptions options, TokenCredential credential, SecretClientOptions? clientOptions = null)
    {
        var client = new SecretClient(new Uri(options.Uri!), credential, clientOptions ?? new SecretClientOptions());
        Load($"Azure Key Vault {options.Uri}",
            "Grant Aegis's identity the 'Key Vault Secrets User' role on the vault.",
            () => builder.AddAzureKeyVault(client, new AzureKeyVaultConfigurationOptions { Manager = new PrefixSecretManager(options.Prefix) }));
    }

    internal static void AddAws(IConfigurationBuilder builder, AwsSecretOptions options, AWSOptions aws)
    {
        if (!string.IsNullOrWhiteSpace(options.ParameterStorePath))
        {
            Load($"AWS Parameter Store {options.ParameterStorePath}",
                "Allow Aegis's IAM role ssm:GetParametersByPath on the path, and kms:Decrypt for SecureString parameters.",
                () => builder.AddSystemsManager(s =>
                {
                    s.Path = options.ParameterStorePath;
                    s.AwsOptions = aws;
                    s.Optional = false;
                }));
        }

        if (!string.IsNullOrWhiteSpace(options.SecretsManagerSecretId))
        {
            Load($"AWS Secrets Manager secret {options.SecretsManagerSecretId}",
                "Allow Aegis's IAM role secretsmanager:GetSecretValue on the secret, and ssm:GetParameter (Parameter Store reads it for us).",
                () => builder.AddSystemsManager(s =>
                {
                    s.Path = SecretsManagerReferencePath + options.SecretsManagerSecretId;
                    s.AwsOptions = aws;
                    s.Optional = false;
                    s.ParameterProcessor = new JsonParameterProcessor();
                }));
        }
    }

    /// <summary>A configuration manager loads a source as soon as it is added, so failures surface here, at startup.</summary>
    private static void Load(string source, string hint, Action add)
    {
        try
        {
            add();
        }
        catch (Exception ex) when (ex is not InvalidOperationException { Source: nameof(SecretSources) })
        {
            // The message names the source, never a secret value.
            throw new InvalidOperationException($"Could not read secrets from {source}: {ex.Message.TrimEnd().TrimEnd('.')}. {hint}", ex) { Source = nameof(SecretSources) };
        }
    }

    /// <summary><c>{prefix}--Aegis--Licensing--LicenseKey</c> → <c>Aegis:Licensing:LicenseKey</c>; other secrets are skipped.</summary>
    internal sealed class PrefixSecretManager(string? prefix) : KeyVaultSecretManager
    {
        private readonly string? _prefix = string.IsNullOrWhiteSpace(prefix) ? null : prefix + "--";

        public override bool Load(SecretProperties secret) =>
            _prefix is null || secret.Name.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase);

        public override string GetKey(KeyVaultSecret secret) =>
            base.GetKey(secret)[(_prefix is null ? 0 : _prefix.Length - 1)..]; // base turns "--" into ":"
    }
}
