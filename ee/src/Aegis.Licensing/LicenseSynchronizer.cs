using Aegis.Contracts.Licensing;
using Aegis.Contracts.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aegis.Licensing;

/// <summary>
/// Moves the license between its three places: the license server (renewal), the database (shared by replicas) and
/// <see cref="LicenseProvider"/> (memory). Only tokens that verify are ever stored.
/// </summary>
public sealed class LicenseSynchronizer(
    LicenseProvider provider,
    IServiceScopeFactory scopeFactory,
    LicenseServerClient server,
    IOptions<LicenseOptions> options,
    ISecurityEventSink securityEvents,
    TimeProvider timeProvider,
    ILogger<LicenseSynchronizer> logger)
{
    private const string SystemActor = "system";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private DateTimeOffset _nextRefresh = DateTimeOffset.MinValue;
    private LicenseStatus _reported = LicenseStatus.NotLoaded;

    /// <summary>Re-reads the stored license and, when due, renews it online.</summary>
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stored = await ReloadAsync(cancellationToken).ConfigureAwait(false);
            if (options.Value.IsOnline && timeProvider.GetUtcNow() >= _nextRefresh)
            {
                await RefreshAsync(stored.DeploymentId, cancellationToken).ConfigureAwait(false);
            }

            ReportStatus();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Installs a token supplied by an administrator (air-gapped deployments). Returns why it was refused.</summary>
    public async Task<string?> InstallAsync(string token, string actor, CancellationToken cancellationToken = default)
    {
        token = token.Trim();
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stored = await ReloadAsync(cancellationToken).ConfigureAwait(false);
            var validation = provider.Validate(token, stored.DeploymentId);
            if (validation.Claims is not { } claims)
            {
                return validation.Error;
            }

            if (LicenseValidator.StatusAt(claims, timeProvider.GetUtcNow()) == LicenseStatus.Expired)
            {
                return "The license has expired.";
            }

            await SaveAsync(token, stored.DeploymentId, cancellationToken).ConfigureAwait(false);
            Publish(SecurityEventTypes.LicenseInstalled, SecuritySeverity.Low, actor, new()
            {
                ["license_id"] = claims.LicenseId, ["plan"] = claims.Plan, ["expires_at"] = claims.ExpiresAt,
            });
            ReportStatus();
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RefreshAsync(Guid deploymentId, CancellationToken ct)
    {
        // Assume failure; corrected on success. Keeps a broken server from being called on every reload.
        _nextRefresh = timeProvider.GetUtcNow() + options.Value.RetryInterval;

        LicenseServerReply reply;
        try
        {
            reply = await server.RequestTokenAsync(options.Value.LicenseKey!.Trim(), deploymentId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "License renewal failed; the installed license stays in force. Retrying in {Interval}", options.Value.RetryInterval);
            return;
        }

        if (reply.Token is null)
        {
            logger.LogError("The license server refused to renew the license: {Code}", reply.ErrorCode);
            if (reply.ErrorCode == LicenseServerClient.RevokedCode)
            {
                await SaveAsync(null, deploymentId, ct).ConfigureAwait(false);
            }

            return; // any other refusal: the installed token simply runs out
        }

        if (provider.Validate(reply.Token, deploymentId) is { Error: { } error })
        {
            logger.LogError("The license server sent a token that does not verify: {Error}", error);
            return;
        }

        await SaveAsync(reply.Token, deploymentId, ct).ConfigureAwait(false);
        _nextRefresh = timeProvider.GetUtcNow() + options.Value.RefreshInterval;
    }

    private async Task<StoredLicense> ReloadAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<ILicenseStore>().GetAsync(ct).ConfigureAwait(false);
        provider.Apply(stored);
        return stored;
    }

    private async Task SaveAsync(string? token, Guid deploymentId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ILicenseStore>().SaveTokenAsync(token, ct).ConfigureAwait(false);
        provider.Apply(new StoredLicense(deploymentId, token));
    }

    private void ReportStatus()
    {
        var current = provider.Current;
        if (current.Status == _reported)
        {
            return;
        }

        var severity = current.Status switch
        {
            LicenseStatus.Valid => SecuritySeverity.Info,
            LicenseStatus.Grace => SecuritySeverity.Medium,
            LicenseStatus.Missing when _reported == LicenseStatus.NotLoaded => SecuritySeverity.Info, // plain Community
            _ => SecuritySeverity.High, // paid features stopped
        };
        Publish(SecurityEventTypes.LicenseStatusChanged, severity, SystemActor, new()
        {
            ["from"] = _reported.ToString().ToLowerInvariant(),
            ["to"] = current.Status.ToString().ToLowerInvariant(),
            ["license_id"] = current.Claims?.LicenseId,
            ["expires_at"] = current.Claims?.ExpiresAt,
            ["error"] = current.Error,
        });
        logger.Log(severity == SecuritySeverity.Info ? LogLevel.Information : LogLevel.Warning,
            "License status is {Status} (edition {Edition}, expires {ExpiresAt}) {Error}",
            current.Status, current.Edition, current.Claims?.ExpiresAt, current.Error);
        _reported = current.Status;
    }

    private void Publish(string type, SecuritySeverity severity, string actor, Dictionary<string, object?> details) =>
        securityEvents.Publish(new SecurityEvent
        {
            EventType = type,
            Severity = severity,
            OccurredAt = timeProvider.GetUtcNow(),
            PrincipalType = actor == SystemActor ? "system" : "user",
            Subject = actor,
            Details = details,
        });
}
