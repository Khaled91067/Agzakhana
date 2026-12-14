using Agzakhana.Application.Clinical;
using Agzakhana.Application.DTOs.AI;
using Agzakhana.Application.DTOs.Symptoms;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Agzakhana.Infrastructure.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Agzakhana.Infrastructure.Persistence.Repositories;

public class SymptomRepository : ISymptomRepository
{
    public const string AllSymptomsCacheKey = "symptoms:all";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private readonly AppDbContext _dbContext;
    private readonly IMemoryCache? _cache;

    public SymptomRepository(AppDbContext dbContext, IMemoryCache? cache = null)
    {
        _dbContext = dbContext;
        _cache = cache;
    }

    public async Task<List<Symptom>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return new List<Symptom>();
        }

        var all = await GetAllSnapshotsAsync(ct);
        var idSet = ids as HashSet<int> ?? ids.ToHashSet();
        return all.Where(s => idSet.Contains(s.Id)).Select(ToSymptomEntity).ToList();
    }

    public async Task<List<SymptomSearchItemDto>> GetByCodesAsync(IReadOnlyList<string> codes, CancellationToken ct = default)
    {
        if (codes.Count == 0)
        {
            return new List<SymptomSearchItemDto>();
        }

        var all = await GetAllSnapshotsAsync(ct);
        var codeSet = new HashSet<string>(codes, StringComparer.OrdinalIgnoreCase);

        return all
            .Where(s => codeSet.Contains(s.Code))
            .Select(ToSearchItemDto)
            .ToList();
    }

    public async Task<List<SymptomSearchItemDto>> SearchFallbackAsync(
        string query,
        int limit = 10,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new List<SymptomSearchItemDto>();
        }

        var all = await GetAllSnapshotsAsync(ct);
        return RankSnapshots(all, query, limit);
    }

    public async Task<List<SymptomSearchDocument>> GetAllForSearchIndexAsync(CancellationToken ct = default)
    {
        var all = await GetAllSnapshotsAsync(ct);
        return all
            .Select(s => new SymptomSearchDocument(
                s.Id,
                s.Code,
                s.NameEn,
                s.NameAr,
                s.SynonymsEn,
                s.SynonymsAr,
                s.BodySystem,
                s.IsCriticalRedFlag))
            .ToList();
    }

    private async Task<IReadOnlyList<CachedSymptomSnapshot>> GetAllSnapshotsAsync(CancellationToken ct)
    {
        if (_cache is not null &&
            _cache.TryGetValue(AllSymptomsCacheKey, out IReadOnlyList<CachedSymptomSnapshot>? cached) &&
            cached is not null)
        {
            return cached;
        }

        var symptoms = await _dbContext.Symptoms
            .AsNoTracking()
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

        var snapshots = symptoms
            .Select(CreateSnapshot)
            .ToArray();

        IReadOnlyList<CachedSymptomSnapshot> readOnly = Array.AsReadOnly(snapshots);
        if (_cache is not null && snapshots.Length > 0)
        {
            _cache.Set(AllSymptomsCacheKey, readOnly, CacheDuration);
        }

        return readOnly;
    }

    public async Task<(IReadOnlyList<DrugSideEffectDto> Common, IReadOnlyList<DrugSideEffectDto> Serious)> GetSideEffectsByDrugIdAsync(
        int drugId,
        CancellationToken ct = default)
    {
        var rows = await _dbContext.DrugIngredients
            .AsNoTracking()
            .Where(di => di.DrugId == drugId)
            .SelectMany(di => di.ActiveIngredient.SideEffects)
            .Select(se => new SideEffectProjection(
                se.SymptomId,
                se.Symptom.Code,
                se.Symptom.NameEn,
                se.Symptom.NameAr,
                se.Severity,
                se.Symptom.BodySystem))
            .ToListAsync(ct);

        return DeduplicateAndSplitSideEffects(rows);
    }

    public async Task<IReadOnlyList<DrugSideEffectAlertDto>> FindDrugSideEffectAlertsAsync(
        IReadOnlyCollection<int> drugIds,
        IReadOnlyCollection<int> symptomIds,
        CancellationToken ct = default)
    {
        if (drugIds.Count == 0 || symptomIds.Count == 0)
        {
            return Array.Empty<DrugSideEffectAlertDto>();
        }

        var rawRows = await _dbContext.Drugs
            .AsNoTracking()
            .Where(d => drugIds.Contains(d.Id))
            .SelectMany(d => d.DrugIngredients
                .SelectMany(di => di.ActiveIngredient.SideEffects
                    .Where(se => symptomIds.Contains(se.SymptomId))
                    .Select(se => new
                    {
                        DrugId = d.Id,
                        DrugNameEn = d.CommercialNameEn,
                        DrugNameAr = d.CommercialNameAr,
                        ActiveIngredientName = di.ActiveIngredient.Name,
                        se.SymptomId,
                        SymptomCode = se.Symptom.Code,
                        SymptomNameEn = se.Symptom.NameEn,
                        SymptomNameAr = se.Symptom.NameAr,
                        se.Severity
                    })))
            .ToListAsync(ct);

        if (rawRows.Count == 0)
        {
            return Array.Empty<DrugSideEffectAlertDto>();
        }

        var deduped = new Dictionary<(int DrugId, int SymptomId), DrugSideEffectAlertDto>();
        foreach (var row in rawRows)
        {
            var key = (row.DrugId, row.SymptomId);
            var severityLabel = row.Severity.ToString();

            if (deduped.TryGetValue(key, out var existing))
            {
                if (row.Severity == SideEffectSeverity.Serious &&
                    !string.Equals(existing.Severity, nameof(SideEffectSeverity.Serious), StringComparison.OrdinalIgnoreCase))
                {
                    deduped[key] = existing with
                    {
                        Severity = nameof(SideEffectSeverity.Serious),
                        ActiveIngredientName = row.ActiveIngredientName
                    };
                }
            }
            else
            {
                deduped[key] = new DrugSideEffectAlertDto(
                    DrugId: row.DrugId,
                    DrugNameEn: row.DrugNameEn,
                    DrugNameAr: row.DrugNameAr,
                    ActiveIngredientName: row.ActiveIngredientName,
                    SymptomId: row.SymptomId,
                    SymptomCode: row.SymptomCode,
                    SymptomNameEn: row.SymptomNameEn,
                    SymptomNameAr: row.SymptomNameAr,
                    Severity: severityLabel);
            }
        }

        return deduped.Values
            .OrderByDescending(a => string.Equals(a.Severity, nameof(SideEffectSeverity.Serious), StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(a => a.DrugNameEn, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.SymptomNameEn, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static List<SymptomSearchItemDto> RankSymptoms(
        IReadOnlyList<Symptom> allSymptoms,
        string query,
        int limit) =>
        RankSnapshots(allSymptoms.Select(CreateSnapshot).ToList(), query, limit);

    private static List<SymptomSearchItemDto> RankSnapshots(
        IReadOnlyList<CachedSymptomSnapshot> allSymptoms,
        string query,
        int limit)
    {
        var normalizedQuery = SymptomRedFlagAnalyzer.NormalizeForMatching(query).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedQuery))
        {
            return new List<SymptomSearchItemDto>();
        }

        var queryTokens = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(CachedSymptomSnapshot Symptom, int Score)>();

        foreach (var symptom in allSymptoms)
        {
            var score = 0;

            if (symptom.NormNameEn == normalizedQuery ||
                symptom.NormNameAr == normalizedQuery ||
                symptom.NormCode == normalizedQuery)
            {
                score = 1000;
            }
            else if (symptom.NormNameEn.StartsWith(normalizedQuery, StringComparison.Ordinal) ||
                     symptom.NormNameAr.StartsWith(normalizedQuery, StringComparison.Ordinal))
            {
                score = 800;
            }
            else if (symptom.NormNameEn.Contains(normalizedQuery, StringComparison.Ordinal) ||
                     symptom.NormNameAr.Contains(normalizedQuery, StringComparison.Ordinal))
            {
                score = 600;
            }
            else if (symptom.NormSynonymsEn.Contains(normalizedQuery, StringComparison.Ordinal) ||
                     symptom.NormSynonymsAr.Contains(normalizedQuery, StringComparison.Ordinal))
            {
                score = 450;
            }
            else if (queryTokens.Length > 1 &&
                     queryTokens.All(t => symptom.CombinedNormalized.Contains(t, StringComparison.Ordinal)))
            {
                score = 350;
            }

            if (score > 0)
            {
                scored.Add((symptom, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Symptom.NameEn, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit, 1, 25))
            .Select(x => ToSearchItemDto(x.Symptom))
            .ToList();
    }

    internal static (IReadOnlyList<DrugSideEffectDto> Common, IReadOnlyList<DrugSideEffectDto> Serious) DeduplicateAndSplitSideEffects(
        IEnumerable<SideEffectProjection> rows)
    {
        var bySymptomId = new Dictionary<int, SideEffectProjection>();
        foreach (var row in rows)
        {
            if (bySymptomId.TryGetValue(row.SymptomId, out var existing))
            {
                if (row.Severity == SideEffectSeverity.Serious && existing.Severity != SideEffectSeverity.Serious)
                {
                    bySymptomId[row.SymptomId] = row;
                }
            }
            else
            {
                bySymptomId[row.SymptomId] = row;
            }
        }

        var common = bySymptomId.Values
            .Where(r => r.Severity == SideEffectSeverity.Common)
            .OrderBy(r => r.NameEn, StringComparer.OrdinalIgnoreCase)
            .Select(r => new DrugSideEffectDto(r.SymptomId, r.Code, r.NameEn, r.NameAr, nameof(SideEffectSeverity.Common), r.BodySystem))
            .ToList();

        var serious = bySymptomId.Values
            .Where(r => r.Severity == SideEffectSeverity.Serious)
            .OrderBy(r => r.NameEn, StringComparer.OrdinalIgnoreCase)
            .Select(r => new DrugSideEffectDto(r.SymptomId, r.Code, r.NameEn, r.NameAr, nameof(SideEffectSeverity.Serious), r.BodySystem))
            .ToList();

        return (common, serious);
    }

    private static CachedSymptomSnapshot CreateSnapshot(Symptom s)
    {
        var normNameEn = SymptomRedFlagAnalyzer.NormalizeForMatching(s.NameEn).ToLowerInvariant();
        var normNameAr = SymptomRedFlagAnalyzer.NormalizeForMatching(s.NameAr).ToLowerInvariant();
        var normSynEn = string.IsNullOrWhiteSpace(s.SynonymsEn)
            ? string.Empty
            : SymptomRedFlagAnalyzer.NormalizeForMatching(s.SynonymsEn).ToLowerInvariant();
        var normSynAr = string.IsNullOrWhiteSpace(s.SynonymsAr)
            ? string.Empty
            : SymptomRedFlagAnalyzer.NormalizeForMatching(s.SynonymsAr).ToLowerInvariant();
        var normCode = s.Code.ToLowerInvariant();

        return new CachedSymptomSnapshot(
            s.Id,
            s.Code,
            s.NameEn,
            s.NameAr,
            s.SynonymsEn,
            s.SynonymsAr,
            s.BodySystem,
            s.IsCriticalRedFlag,
            normNameEn,
            normNameAr,
            normSynEn,
            normSynAr,
            normCode,
            $"{normNameEn} {normNameAr} {normSynEn} {normSynAr} {normCode}");
    }

    private static Symptom ToSymptomEntity(CachedSymptomSnapshot s) => new()
    {
        Id = s.Id,
        Code = s.Code,
        NameEn = s.NameEn,
        NameAr = s.NameAr,
        SynonymsEn = s.SynonymsEn,
        SynonymsAr = s.SynonymsAr,
        BodySystem = s.BodySystem,
        IsCriticalRedFlag = s.IsCriticalRedFlag
    };

    private static SymptomSearchItemDto ToSearchItemDto(CachedSymptomSnapshot s) => new(
        s.Id,
        s.Code,
        s.NameEn,
        s.NameAr,
        s.BodySystem,
        s.IsCriticalRedFlag);

    private sealed record CachedSymptomSnapshot(
        int Id,
        string Code,
        string NameEn,
        string NameAr,
        string? SynonymsEn,
        string? SynonymsAr,
        string BodySystem,
        bool IsCriticalRedFlag,
        string NormNameEn,
        string NormNameAr,
        string NormSynonymsEn,
        string NormSynonymsAr,
        string NormCode,
        string CombinedNormalized);

    internal readonly record struct SideEffectProjection(
        int SymptomId,
        string Code,
        string NameEn,
        string NameAr,
        SideEffectSeverity Severity,
        string BodySystem);
}
