using System.Diagnostics;
using System.Text.Json;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Persistence.Seeding;

public class DrugDatabaseSeeder
{
    private const int BatchSize = 2000;

    private readonly AppDbContext _dbContext;
    private readonly ILogger<DrugDatabaseSeeder> _logger;

    public DrugDatabaseSeeder(AppDbContext dbContext, ILogger<DrugDatabaseSeeder> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task SeedAsync(string? jsonFilePath, CancellationToken cancellationToken = default)
    {
        await SeedPharmaciesAsync(cancellationToken);
        await SeedDrugsAsync(jsonFilePath, cancellationToken);
    }

    private async Task SeedPharmaciesAsync(CancellationToken cancellationToken)
    {
        var existingPharmacies = await _dbContext.Pharmacies.ToListAsync(cancellationToken);

        if (existingPharmacies.Count == 0)
        {
            var pharmacies = new List<Pharmacy>
            {
                new()
                {
                    Name = "Seif Pharmacies",
                    ScraperKey = "seif",
                    BaseUrl = "https://seif-online.com",
                    IsOnlineOnly = false,
                    IsActive = true
                },
                new()
                {
                    Name = "Chefaa",
                    ScraperKey = "chefaa",
                    BaseUrl = "https://chefaa.com",
                    IsOnlineOnly = true,
                    IsActive = true
                },
                new()
                {
                    Name = "Al Fouad Pharmacies",
                    ScraperKey = "alfouad",
                    BaseUrl = "https://alfouadpharmacies.com",
                    IsOnlineOnly = false,
                    IsActive = true
                },
                new()
                {
                    Name = "Vezeeta Pharmacy",
                    ScraperKey = "vezeeta",
                    BaseUrl = "https://www.vezeeta.com/en-eg/pharmacy",
                    IsOnlineOnly = true,
                    IsActive = true
                },
                new()
                {
                    Name = "Tay Pharmacies",
                    ScraperKey = "tay",
                    BaseUrl = "https://taypharmacies.com",
                    IsOnlineOnly = false,
                    IsActive = true
                },
                new()
                {
                    Name = "Al Masry Pharmacy",
                    ScraperKey = "almasry",
                    BaseUrl = "https://almasrypharmacy.com",
                    IsOnlineOnly = false,
                    IsActive = true
                },
                new()
                {
                    Name = "Delmar & Attalla",
                    ScraperKey = "delmar",
                    BaseUrl = "https://www.delmar-attalla.com",
                    IsOnlineOnly = false,
                    IsActive = true
                }
            };

            await _dbContext.Pharmacies.AddRangeAsync(pharmacies, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();

            _logger.LogInformation("Seeded {Count} initial pharmacies.", pharmacies.Count);
            return;
        }

        // Idempotently replace legacy 'misr' pharmacy row with 'seif' and clear stale 'misr' stock records
        var legacyMisr = existingPharmacies.FirstOrDefault(
            p => string.Equals(p.ScraperKey, "misr", StringComparison.OrdinalIgnoreCase));

        if (legacyMisr is not null &&
            !existingPharmacies.Any(p => string.Equals(p.ScraperKey, "seif", StringComparison.OrdinalIgnoreCase)))
        {
            var staleStocks = await _dbContext.PharmacyDrugStocks
                .Where(s => s.PharmacyId == legacyMisr.Id)
                .ToListAsync(cancellationToken);

            if (staleStocks.Count > 0)
            {
                _dbContext.PharmacyDrugStocks.RemoveRange(staleStocks);
            }

            legacyMisr.Name = "Seif Pharmacies";
            legacyMisr.ScraperKey = "seif";
            legacyMisr.BaseUrl = "https://seif-online.com";
            legacyMisr.IsOnlineOnly = false;
            legacyMisr.IsActive = true;

            await _dbContext.SaveChangesAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();

            _logger.LogInformation(
                "Replaced legacy Misr Pharmacies entry with Seif Pharmacies and cleared {Count} stale stock rows.",
                staleStocks.Count);
        }
        else
        {
            _logger.LogInformation("Pharmacies already seeded.");
        }

        // Idempotently ensure newer pharmacies exist and IsOnlineOnly flags match policy in existing databases
        var onlineOnlyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chefaa", "vezeeta" };
        var updatedExisting = false;
        foreach (var existing in existingPharmacies)
        {
            var expectedOnlineOnly = onlineOnlyKeys.Contains(existing.ScraperKey);
            if (existing.IsOnlineOnly != expectedOnlineOnly)
            {
                existing.IsOnlineOnly = expectedOnlineOnly;
                updatedExisting = true;
            }
        }

        var requiredPharmacies = new[]
        {
            new Pharmacy
            {
                Name = "Vezeeta Pharmacy",
                ScraperKey = "vezeeta",
                BaseUrl = "https://www.vezeeta.com/en-eg/pharmacy",
                IsOnlineOnly = true,
                IsActive = true
            },
            new Pharmacy
            {
                Name = "Tay Pharmacies",
                ScraperKey = "tay",
                BaseUrl = "https://taypharmacies.com",
                IsOnlineOnly = false,
                IsActive = true
            },
            new Pharmacy
            {
                Name = "Al Masry Pharmacy",
                ScraperKey = "almasry",
                BaseUrl = "https://almasrypharmacy.com",
                IsOnlineOnly = false,
                IsActive = true
            },
            new Pharmacy
            {
                Name = "Delmar & Attalla",
                ScraperKey = "delmar",
                BaseUrl = "https://www.delmar-attalla.com",
                IsOnlineOnly = false,
                IsActive = true
            }
        };

        var addedAny = false;
        foreach (var candidate in requiredPharmacies)
        {
            if (!existingPharmacies.Any(p => string.Equals(p.ScraperKey, candidate.ScraperKey, StringComparison.OrdinalIgnoreCase)))
            {
                _dbContext.Pharmacies.Add(candidate);
                addedAny = true;
                _logger.LogInformation("Seeded {PharmacyName} into Pharmacies table.", candidate.Name);
            }
        }

        if (addedAny || updatedExisting)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
        }
    }

    private async Task SeedDrugsAsync(string? jsonFilePath, CancellationToken cancellationToken)
    {
        if (await _dbContext.Drugs.AnyAsync(cancellationToken))
        {
            _logger.LogInformation("Drugs already seeded. Skipping drug seeding.");
            return;
        }

        if (string.IsNullOrWhiteSpace(jsonFilePath) || !File.Exists(jsonFilePath))
        {
            _logger.LogWarning(
                "Drug data JSON file was not found at '{JsonFilePath}'. Skipping drug seeding.",
                jsonFilePath);
            return;
        }

        var stopwatch = Stopwatch.StartNew();

        List<RawDrugJsonDto>? rawDrugs;
        await using (var stream = File.OpenRead(jsonFilePath))
        {
            rawDrugs = await JsonSerializer.DeserializeAsync<List<RawDrugJsonDto>>(
                stream,
                cancellationToken: cancellationToken);
        }

        if (rawDrugs is null || rawDrugs.Count == 0)
        {
            _logger.LogWarning("Drug data JSON file '{JsonFilePath}' contained no records.", jsonFilePath);
            return;
        }

        var parsedRecords = new List<(RawDrugJsonDto Raw, IReadOnlyList<string> Ingredients, string? Key)>(rawDrugs.Count);
        var uniqueIngredients = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in rawDrugs)
        {
            var (ingredients, key) = DrugDataNormalizer.ParseIngredients(raw.ScientificName);

            var boundedIngredients = new List<string>(ingredients.Count);
            var seenForDrug = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ingredient in ingredients)
            {
                var truncated = Truncate(ingredient, 250)!;
                if (seenForDrug.Add(truncated))
                {
                    boundedIngredients.Add(truncated);
                    uniqueIngredients.Add(truncated);
                }
            }

            parsedRecords.Add((raw, boundedIngredients, Truncate(key, 450)));
        }

        var originalAutoDetectChanges = _dbContext.ChangeTracker.AutoDetectChangesEnabled;
        try
        {
            _dbContext.ChangeTracker.AutoDetectChangesEnabled = false;

            // 1. Insert all unique ActiveIngredients first
            var existingIngredientNames = await _dbContext.ActiveIngredients
                .AsNoTracking()
                .Select(a => a.Name)
                .ToHashSetAsync(StringComparer.Ordinal, cancellationToken);

            var newIngredients = uniqueIngredients
                .Where(name => !existingIngredientNames.Contains(name))
                .Select(name => new ActiveIngredient { Name = name })
                .ToList();

            for (var i = 0; i < newIngredients.Count; i += BatchSize)
            {
                var batch = newIngredients.GetRange(i, Math.Min(BatchSize, newIngredients.Count - i));
                _dbContext.ActiveIngredients.AddRange(batch);
                await _dbContext.SaveChangesAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();
            }

            // Build Name -> Id lookup map
            var ingredientMap = await _dbContext.ActiveIngredients
                .AsNoTracking()
                .ToDictionaryAsync(a => a.Name, a => a.Id, StringComparer.Ordinal, cancellationToken);

            _logger.LogInformation(
                "Prepared {Count} unique active ingredients in {ElapsedMs} ms.",
                ingredientMap.Count,
                stopwatch.ElapsedMilliseconds);

            // 2. Insert Drugs + DrugIngredients in batches of 2000
            var totalInserted = 0;
            for (var i = 0; i < parsedRecords.Count; i += BatchSize)
            {
                var count = Math.Min(BatchSize, parsedRecords.Count - i);
                var drugBatch = new List<Drug>(count);

                for (var j = i; j < i + count; j++)
                {
                    var (raw, ingredients, normalizedKey) = parsedRecords[j];

                    var commercialNameEn = Truncate(raw.CommercialNameEn?.Trim(), 300) ?? string.Empty;
                    var commercialNameAr = Truncate(raw.CommercialNameAr?.Trim(), 300) ?? string.Empty;

                    var drug = new Drug
                    {
                        CommercialNameEn = commercialNameEn,
                        CommercialNameAr = commercialNameAr,
                        ScientificNameRaw = Truncate(raw.ScientificName?.Trim(), 1000),
                        Manufacturer = Truncate(raw.Manufacturer?.Trim(), 250),
                        DrugClass = Truncate(raw.DrugClass?.Trim(), 250),
                        Route = Truncate(raw.Route?.Trim(), 100),
                        ReferencePriceEgp = raw.PriceEgp,
                        Concentration = Truncate(DrugDataNormalizer.ExtractConcentration(commercialNameEn), 100),
                        NormalizedIngredientsKey = normalizedKey,
                        HasActiveIngredients = ingredients.Count > 0
                    };

                    foreach (var ingredientName in ingredients)
                    {
                        if (ingredientMap.TryGetValue(ingredientName, out var ingredientId))
                        {
                            drug.DrugIngredients.Add(new DrugIngredient
                            {
                                ActiveIngredientId = ingredientId
                            });
                        }
                    }

                    drugBatch.Add(drug);
                }

                _dbContext.Drugs.AddRange(drugBatch);
                await _dbContext.SaveChangesAsync(cancellationToken);
                _dbContext.ChangeTracker.Clear();

                totalInserted += drugBatch.Count;
            }

            stopwatch.Stop();
            _logger.LogInformation(
                "Seeded {Count} drugs and their active ingredient links in {ElapsedMs} ms.",
                totalInserted,
                stopwatch.ElapsedMilliseconds);
        }
        finally
        {
            _dbContext.ChangeTracker.AutoDetectChangesEnabled = originalAutoDetectChanges;
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
