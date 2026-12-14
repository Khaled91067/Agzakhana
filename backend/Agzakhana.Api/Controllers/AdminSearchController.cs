using Agzakhana.Api.Concurrency;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Agzakhana.Api.Controllers;

[ApiController]
[Route("api/admin/search")]
public class AdminSearchController : ControllerBase
{
    private readonly IDrugRepository _drugRepository;
    private readonly IDrugSearchEngine _drugSearchEngine;
    private readonly ISymptomRepository _symptomRepository;
    private readonly ISymptomSearchEngine _symptomSearchEngine;
    private readonly MeilisearchOptions _options;

    public AdminSearchController(
        IDrugRepository drugRepository,
        IDrugSearchEngine drugSearchEngine,
        ISymptomRepository symptomRepository,
        ISymptomSearchEngine symptomSearchEngine,
        IOptions<MeilisearchOptions> options)
    {
        _drugRepository = drugRepository;
        _drugSearchEngine = drugSearchEngine;
        _symptomRepository = symptomRepository;
        _symptomSearchEngine = symptomSearchEngine;
        _options = options.Value;
    }

    [HttpPost("reindex")]
    public Task<IActionResult> Reindex(CancellationToken ct = default) =>
        AdminJobGate.TryRunAsync(
            "search-reindex",
            "A search reindex operation is already in progress.",
            async () =>
            {
                var drugs = await _drugRepository.GetAllForSearchIndexAsync(ct);
                var indexedCount = await _drugSearchEngine.ReindexAllDrugsAsync(drugs, ct);

                var symptoms = await _symptomRepository.GetAllForSearchIndexAsync(ct);
                var symptomsIndexedCount = await _symptomSearchEngine.ReindexAllSymptomsAsync(symptoms, ct);

                return Ok(new
                {
                    indexedCount,
                    indexName = _options.IndexName,
                    symptomsIndexedCount,
                    symptomsIndexName = _options.SymptomsIndexName
                });
            },
            ct);

    [HttpPost("reindex-symptoms")]
    public Task<IActionResult> ReindexSymptoms(CancellationToken ct = default) =>
        AdminJobGate.TryRunAsync(
            "search-reindex",
            "A search reindex operation is already in progress.",
            async () =>
            {
                var symptoms = await _symptomRepository.GetAllForSearchIndexAsync(ct);
                var symptomsIndexedCount = await _symptomSearchEngine.ReindexAllSymptomsAsync(symptoms, ct);

                return Ok(new
                {
                    symptomsIndexedCount,
                    symptomsIndexName = _options.SymptomsIndexName
                });
            },
            ct);

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct = default)
    {
        var (isHealthy, documentCount) = await _drugSearchEngine.GetStatusAsync(ct);
        var (symptomsHealthy, symptomsDocumentCount) = await _symptomSearchEngine.GetStatusAsync(ct);

        return Ok(new
        {
            enabled = _options.Enabled,
            isHealthy,
            documentCount,
            indexName = _options.IndexName,
            symptomsHealthy,
            symptomsDocumentCount,
            symptomsIndexName = _options.SymptomsIndexName
        });
    }
}
