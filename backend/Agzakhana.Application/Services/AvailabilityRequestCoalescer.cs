using System.Collections.Concurrent;
using Agzakhana.Application.DTOs.Availability;

namespace Agzakhana.Application.Services;

/// <summary>
/// Coalesces concurrent live availability lookups for the same drugId so simultaneous
/// requests share a single scrape batch and avoid unique-index races on PharmacyDrugStocks.
/// </summary>
public sealed class AvailabilityRequestCoalescer
{
    private readonly ConcurrentDictionary<int, InFlightEntry> _inFlight = new();

    public async Task<DrugAvailabilityResponseDto?> GetOrRunAsync(
        int drugId,
        bool forceRefresh,
        Func<Task<DrugAvailabilityResponseDto?>> factory,
        CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();

            if (_inFlight.TryGetValue(drugId, out var existing))
            {
                if (!forceRefresh || existing.IsForceRefresh)
                {
                    return await existing.Task.Value.WaitAsync(ct);
                }

                // Caller requested forceRefresh while a normal check is in flight:
                // wait for it to finish so DB upserts cannot race, then start a fresh refresh.
                try
                {
                    await existing.Task.Value.WaitAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Previous call failed; proceed to execute the forced refresh.
                }

                continue;
            }

            InFlightEntry? created = null;
            created = new InFlightEntry(
                forceRefresh,
                new Lazy<Task<DrugAvailabilityResponseDto?>>(
                    () => RunAndCleanupAsync(drugId, created!, factory),
                    LazyThreadSafetyMode.ExecutionAndPublication));

            if (_inFlight.TryAdd(drugId, created))
            {
                return await created.Task.Value.WaitAsync(ct);
            }
        }
    }

    private async Task<DrugAvailabilityResponseDto?> RunAndCleanupAsync(
        int drugId,
        InFlightEntry entry,
        Func<Task<DrugAvailabilityResponseDto?>> factory)
    {
        try
        {
            return await factory();
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<int, InFlightEntry>(drugId, entry));
        }
    }

    private sealed record InFlightEntry(
        bool IsForceRefresh,
        Lazy<Task<DrugAvailabilityResponseDto?>> Task);
}
