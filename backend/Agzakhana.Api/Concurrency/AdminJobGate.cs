using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.Concurrency;

internal static class AdminJobGate
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    public static async Task<IActionResult> TryRunAsync(
        string jobKey,
        string conflictMessage,
        Func<Task<IActionResult>> work,
        CancellationToken ct)
    {
        var gate = Gates.GetOrAdd(jobKey, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct))
        {
            return new ConflictObjectResult(new { message = conflictMessage });
        }

        try
        {
            return await work();
        }
        finally
        {
            gate.Release();
        }
    }
}
