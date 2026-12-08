using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Agzakhana.Controllers;

[ApiController]
[Route("api/admin/search")]
public class AdminSearchController : ControllerBase
{
    private static readonly SemaphoreSlim ReindexLock = new(1, 1);

    private readonly IDrugRepository _drugRepository;
    private readonly IDrugSearchEngine _drugSearchEngine;
    private readonly MeilisearchOptions _options;

    public AdminSearchController(
        IDrugRepository drugRepository,
        IDrugSearchEngine drugSearchEngine,
        IOptions<MeilisearchOptions> options)
    {
        _drugRepository = drugRepository;
        _drugSearchEngine = drugSearchEngine;
        _options = options.Value;
    }

    [HttpPost("reindex")]
    public async Task<IActionResult> Reindex(CancellationToken ct = default)
    {
        if (!await ReindexLock.WaitAsync(0, ct))
        {
            return Conflict(new
            {
                message = "A search reindex operation is already in progress."
            });
        }

        try
        {
            var drugs = await _drugRepository.GetAllForSearchIndexAsync(ct);
            var indexedCount = await _drugSearchEngine.ReindexAllDrugsAsync(drugs, ct);

            return Ok(new
            {
                indexedCount,
                indexName = _options.IndexName
            });
        }
        finally
        {
            ReindexLock.Release();
        }
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct = default)
    {
        var (isHealthy, documentCount) = await _drugSearchEngine.GetStatusAsync(ct);

        return Ok(new
        {
            enabled = _options.Enabled,
            isHealthy,
            documentCount,
            indexName = _options.IndexName
        });
    }
}
