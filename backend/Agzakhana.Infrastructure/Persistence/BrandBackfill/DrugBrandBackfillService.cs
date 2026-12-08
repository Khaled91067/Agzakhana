using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.Helpers;
using Agzakhana.Application.Interfaces;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Persistence.BrandBackfill;

public sealed class DrugBrandBackfillService : IDrugBrandBackfillService
{
    private const int SaveBatchSize = 1000;

    private readonly AppDbContext _dbContext;
    private readonly ILogger<DrugBrandBackfillService> _logger;

    public DrugBrandBackfillService(
        AppDbContext dbContext,
        ILogger<DrugBrandBackfillService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task<BrandBackfillResultDto> BackfillAsync(CancellationToken ct = default)
    {
        var drugRows = await _dbContext.Drugs
            .AsNoTracking()
            .Select(d => new DrugProjection(
                d.Id,
                d.CommercialNameEn,
                d.CommercialNameAr,
                d.Concentration,
                d.Route,
                d.CategoryId,
                d.BrandId,
                d.DosageLabel))
            .ToListAsync(ct);

        if (drugRows.Count == 0)
        {
            return new BrandBackfillResultDto(0, 0, 0, 0);
        }

        // Compute brand extraction for every drug
        var extractions = new List<(DrugProjection Drug, DrugBrandGroupingHelper.BrandExtractionResult Extracted)>(drugRows.Count);
        foreach (var row in drugRows)
        {
            var extracted = DrugBrandGroupingHelper.ExtractBrandAndDosage(
                row.CommercialNameEn,
                row.CommercialNameAr,
                row.Concentration,
                row.Route);
            extractions.Add((row, extracted));
        }

        // Load existing brands by slug for idempotency
        var existingBrands = await _dbContext.DrugBrands
            .ToDictionaryAsync(b => b.Slug, StringComparer.OrdinalIgnoreCase, ct);

        var totalBrandsExisting = existingBrands.Count;
        var newBrands = new List<DrugBrand>();

        foreach (var group in extractions.GroupBy(x => x.Extracted.Slug, StringComparer.OrdinalIgnoreCase))
        {
            var first = group.First().Extracted;
            var dominantCategoryId = group
                .Where(x => x.Drug.CategoryId.HasValue)
                .GroupBy(x => x.Drug.CategoryId!.Value)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key)
                .Select(g => (int?)g.Key)
                .FirstOrDefault();

            var bestArabicName = group
                .Select(x => x.Extracted.BaseBrandNameAr)
                .FirstOrDefault(ar => !string.IsNullOrWhiteSpace(ar));

            if (existingBrands.TryGetValue(group.Key, out var existing))
            {
                if (existing.CategoryId is null && dominantCategoryId.HasValue)
                {
                    existing.CategoryId = dominantCategoryId;
                }
                if (string.IsNullOrWhiteSpace(existing.NameAr) && !string.IsNullOrWhiteSpace(bestArabicName))
                {
                    existing.NameAr = bestArabicName;
                }
            }
            else
            {
                var brand = new DrugBrand
                {
                    Name = first.BaseBrandName,
                    NameAr = bestArabicName,
                    Slug = first.Slug,
                    CategoryId = dominantCategoryId
                };
                existingBrands[brand.Slug] = brand;
                newBrands.Add(brand);
            }
        }

        // Insert new brands in batches
        for (var i = 0; i < newBrands.Count; i += SaveBatchSize)
        {
            var batch = newBrands.Skip(i).Take(SaveBatchSize).ToList();
            _dbContext.DrugBrands.AddRange(batch);
            await _dbContext.SaveChangesAsync(ct);
        }

        // Persist any CategoryId/NameAr updates on existing brands
        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(ct);
        }

        // Clear change tracker before bulk-updating Drugs (never touch Drug.CommercialNameEn!)
        _dbContext.ChangeTracker.Clear();

        var slugToBrandId = existingBrands.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.Id,
            StringComparer.OrdinalIgnoreCase);

        var drugsToUpdate = extractions
            .Where(x =>
                x.Drug.BrandId != slugToBrandId[x.Extracted.Slug] ||
                !string.Equals(x.Drug.DosageLabel, x.Extracted.DosageLabel, StringComparison.Ordinal))
            .ToList();

        var previousAutoDetect = _dbContext.ChangeTracker.AutoDetectChangesEnabled;
        try
        {
            _dbContext.ChangeTracker.AutoDetectChangesEnabled = false;

            for (var i = 0; i < drugsToUpdate.Count; i += SaveBatchSize)
            {
                var batch = drugsToUpdate.Skip(i).Take(SaveBatchSize).ToList();
                foreach (var (drugRow, extracted) in batch)
                {
                    var stub = new Drug
                    {
                        Id = drugRow.Id,
                        BrandId = slugToBrandId[extracted.Slug],
                        DosageLabel = extracted.DosageLabel
                    };

                    var entry = _dbContext.Drugs.Attach(stub);
                    entry.Property(d => d.BrandId).IsModified = true;
                    entry.Property(d => d.DosageLabel).IsModified = true;
                }

                await _dbContext.SaveChangesAsync(ct);
                _dbContext.ChangeTracker.Clear();
            }
        }
        finally
        {
            _dbContext.ChangeTracker.AutoDetectChangesEnabled = previousAutoDetect;
        }

        _logger.LogInformation(
            "DrugBrand backfill complete: processed={Processed}, created={Created}, existing={Existing}, linked={Linked}.",
            drugRows.Count,
            newBrands.Count,
            totalBrandsExisting,
            drugsToUpdate.Count);

        return new BrandBackfillResultDto(
            TotalDrugsProcessed: drugRows.Count,
            TotalBrandsCreated: newBrands.Count,
            TotalBrandsExisting: totalBrandsExisting,
            DrugsLinked: drugsToUpdate.Count);
    }

    private sealed record DrugProjection(
        int Id,
        string CommercialNameEn,
        string CommercialNameAr,
        string? Concentration,
        string? Route,
        int? CategoryId,
        int? BrandId,
        string? DosageLabel);
}
