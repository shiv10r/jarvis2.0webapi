using System.Runtime.CompilerServices;

namespace Jarvis.Providers;

public sealed class ProviderRouterOptions
{
    public TimeSpan FirstTokenDeadline { get; init; } = TimeSpan.FromSeconds(8);
    public int FailureThreshold { get; init; } = 3;
    public TimeSpan OpenDuration { get; init; } = TimeSpan.FromSeconds(30);
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    /// <summary>Told when a provider fails and the router moves on: provider name, error code and our own short message (never a key or a response body).</summary>
    public Action<string>? OnFailure { get; init; }
    /// <summary>When set, and an earlier provider was busy, the router waits this long and tries them all once more before using the LAST provider (the fallback).</summary>
    public TimeSpan? BusyRetryDelay { get; init; }
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
}

/// <summary>
/// Ordered failover (adapted from v1 LlmProviderRouter): tries providers in order, fails over if a
/// provider errors or sends no first chunk before the deadline, skips providers whose breaker is open.
/// After the first chunk the stream is committed; later errors propagate (no mid-answer switching).
/// </summary>
public sealed class ProviderRouter : ILlmProvider
{
    private sealed record Attempt(
        CancellationTokenSource Cts, IAsyncEnumerator<ProviderChunk> Enumerator,
        ProviderChunk? First, ProviderException? Error);

    private readonly IReadOnlyList<ILlmProvider> _providers;
    private readonly ProviderRouterOptions _options;
    private readonly Dictionary<string, CircuitBreaker> _breakers = new();

    public ProviderRouter(IEnumerable<ILlmProvider> providers, ProviderRouterOptions? options = null)
    {
        _providers = providers.ToList();
        _options = options ?? new ProviderRouterOptions();
        foreach (var p in _providers)
            _breakers[p.Name] = new CircuitBreaker(_options.FailureThreshold, _options.OpenDuration, _options.Clock);
    }

    public string Name => "router";

    public bool IsCircuitOpen(string providerName) => _breakers[providerName].IsOpen;

    public async IAsyncEnumerable<ProviderChunk> StreamAsync(
        ProviderRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var failedOver = false;
        ProviderException? last = null;
        var busy = false;
        var retried = false;
        for (var i = 0; i < _providers.Count; i++)
        {
            if (!retried && busy && i == _providers.Count - 1 && i > 0 && _options.BusyRetryDelay is { } wait)
            {
                retried = true;
                await _options.Delay(wait, cancellationToken);
                i = 0;
            }
            var provider = _providers[i];
            var breaker = _breakers[provider.Name];
            if (!breaker.TryAcquire()) { failedOver = true; continue; }

            var attempt = await StartAsync(provider, request, cancellationToken);
            if (attempt.Error is not null)
            {
                breaker.RecordFailure();
                last = attempt.Error;
                busy |= last.Code is ErrorCodes.ProviderUnavailable or ErrorCodes.Timeout;
                _options.OnFailure?.Invoke($"{provider.Name} failed ({last.Code}): {last.Message}");
                if (!last.Failover) throw last;
                failedOver = true;
                continue;
            }

            try
            {
                yield return Stamp(attempt.First!, failedOver);
                while (await attempt.Enumerator.MoveNextAsync())
                    yield return Stamp(attempt.Enumerator.Current, failedOver);
                breaker.RecordSuccess();
                yield break;
            }
            finally
            {
                await attempt.Enumerator.DisposeAsync();
                attempt.Cts.Dispose();
            }
        }
        throw new ProviderException(ErrorCodes.ProviderUnavailable,
            last is null ? "All model providers are unavailable." : $"All model providers failed; last: {last.Code}.");
    }

    private static ProviderChunk Stamp(ProviderChunk chunk, bool failedOver) =>
        chunk.Usage is null || !failedOver ? chunk : chunk with { Usage = chunk.Usage with { Failover = true } };

    private async Task<Attempt> StartAsync(ILlmProvider provider, ProviderRequest request, CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var enumerator = provider.StreamAsync(request, cts.Token).GetAsyncEnumerator(cts.Token);
        try
        {
            var moved = await enumerator.MoveNextAsync().AsTask().WaitAsync(_options.FirstTokenDeadline, ct);
            if (moved) return new Attempt(cts, enumerator, enumerator.Current, null);
            return Fail(cts, enumerator, new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider.Name} returned no output."));
        }
        catch (TimeoutException)
        {
            return Fail(cts, enumerator, new ProviderException(ErrorCodes.Timeout, $"{provider.Name} sent no first token in time."));
        }
        catch (ProviderException ex)
        {
            return Fail(cts, enumerator, ex);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(cts, enumerator, new ProviderException(ErrorCodes.Timeout, $"{provider.Name} was cancelled."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail(cts, enumerator, new ProviderException(ErrorCodes.ProviderUnavailable, $"{provider.Name} failed: {ex.GetType().Name}."));
        }
        catch
        {
            cts.Dispose(); // caller cancelled: propagate
            throw;
        }
    }

    // The provider may ignore cancellation, so never await its disposal on the failure path.
    private static Attempt Fail(CancellationTokenSource cts, IAsyncEnumerator<ProviderChunk> enumerator, ProviderException error)
    {
        cts.Cancel();
        // An async iterator that is still inside MoveNextAsync cannot be disposed (throws); it ends when cancelled.
        try { _ = enumerator.DisposeAsync().AsTask().ContinueWith(static t => _ = t.Exception, TaskScheduler.Default); }
        catch (NotSupportedException) { }
        return new Attempt(cts, enumerator, null, error);
    }
}
