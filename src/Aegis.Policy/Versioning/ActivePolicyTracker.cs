using System.Threading.Channels;
using Aegis.Contracts.Policy;
using Microsoft.Extensions.DependencyInjection;

namespace Aegis.Policy.Versioning;

/// <summary>Confirms that a decision came from the policy version Postgres says is active.</summary>
public interface IPolicyVersionGuard
{
    /// <returns><c>false</c> when <paramref name="opaVersion"/> is not the active version, even after a refresh.</returns>
    Task<bool> ConfirmAsync(int? opaVersion, CancellationToken cancellationToken);
}

/// <summary>
/// Remembers which policy version should be in force and checks every OPA decision against it. A mismatch (OPA
/// restarted with nothing, or someone changed OPA behind Aegis's back) first re-reads the database (another
/// instance may have activated a newer version), then fails the decision closed and wakes the sync loop.
/// </summary>
public sealed class ActivePolicyTracker(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : IPolicyVersionGuard
{
    private static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly Channel<bool> _syncRequests =
        Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private int _expected; // 0 = unknown
    private int _pending;  // version being activated right now, 0 = none
    private long _lastRefresh;

    public int? Expected => Volatile.Read(ref _expected) is var v && v > 0 ? v : null;

    /// <summary>Serializes everything that publishes to OPA within this instance (activation and sync).</summary>
    public SemaphoreSlim PublishLock { get; } = new(1, 1);

    /// <summary>While a version is being activated, decisions from it are legitimate before the database commits.</summary>
    public void BeginActivation(int version) => Volatile.Write(ref _pending, version);

    public void EndActivation() => Volatile.Write(ref _pending, 0);

    /// <summary>Completes when someone asked for an immediate re-sync.</summary>
    public ChannelReader<bool> SyncRequests => _syncRequests.Reader;

    public void SetExpected(int version) => Volatile.Write(ref _expected, version);

    public void RequestSync() => _syncRequests.Writer.TryWrite(true);

    public async Task<bool> ConfirmAsync(int? opaVersion, CancellationToken cancellationToken)
    {
        if (Matches(opaVersion))
        {
            return true;
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Throttled: under attack every request mismatches; one database read per second is enough.
            if (_lastRefresh == 0 || timeProvider.GetElapsedTime(_lastRefresh) >= MinRefreshInterval)
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var active = await scope.ServiceProvider.GetRequiredService<IPolicyVersionStore>()
                    .GetActiveAsync(cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _expected, active?.Info.Version ?? 0);
                _lastRefresh = timeProvider.GetTimestamp();
            }
        }
        finally
        {
            _refreshLock.Release();
        }

        if (Matches(opaVersion))
        {
            return true;
        }

        RequestSync();
        return false;
    }

    private bool Matches(int? opaVersion) =>
        opaVersion is { } v && v > 0 && (v == Volatile.Read(ref _expected) || v == Volatile.Read(ref _pending));
}
