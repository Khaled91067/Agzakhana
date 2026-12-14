using System.Text.Json;
using Agzakhana.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure.Persistence.Seeding;

public sealed class SymptomDatabaseSeeder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppDbContext _dbContext;
    private readonly ILogger<SymptomDatabaseSeeder> _logger;

    public SymptomDatabaseSeeder(
        AppDbContext dbContext,
        ILogger<SymptomDatabaseSeeder> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        var seedPath = Path.Combine(
            AppContext.BaseDirectory,
            "Persistence",
            "Seeding",
            "Data",
            "symptoms-seed.json");

        if (!File.Exists(seedPath))
        {
            _logger.LogWarning("Symptom seed file not found at '{Path}'. Skipping symptom seeding.", seedPath);
            return;
        }

        List<SymptomSeedRow>? rows;
        await using (var stream = File.OpenRead(seedPath))
        {
            rows = await JsonSerializer.DeserializeAsync<List<SymptomSeedRow>>(stream, JsonOptions, ct);
        }

        if (rows is null || rows.Count == 0)
        {
            _logger.LogWarning("Symptom seed file '{Path}' is empty.", seedPath);
            return;
        }

        var existingByCode = await _dbContext.Symptoms
            .ToDictionaryAsync(s => s.Code, StringComparer.OrdinalIgnoreCase, ct);

        var inserted = 0;
        var updated = 0;

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Code) ||
                string.IsNullOrWhiteSpace(row.NameEn) ||
                string.IsNullOrWhiteSpace(row.NameAr) ||
                string.IsNullOrWhiteSpace(row.BodySystem))
            {
                continue;
            }

            var code = row.Code.Trim().ToLowerInvariant();
            if (code.Length > 80) code = code[..80];
            var nameEn = Truncate(row.NameEn.Trim(), 150)!;
            var nameAr = Truncate(row.NameAr.Trim(), 150)!;
            var synEn = Truncate(row.SynonymsEn?.Trim(), 600);
            var synAr = Truncate(row.SynonymsAr?.Trim(), 600);
            var bodySystem = Truncate(row.BodySystem.Trim(), 60)!;

            if (existingByCode.TryGetValue(code, out var existing))
            {
                if (existing.NameEn != nameEn ||
                    existing.NameAr != nameAr ||
                    existing.SynonymsEn != synEn ||
                    existing.SynonymsAr != synAr ||
                    existing.BodySystem != bodySystem ||
                    existing.IsCriticalRedFlag != row.IsCriticalRedFlag)
                {
                    existing.NameEn = nameEn;
                    existing.NameAr = nameAr;
                    existing.SynonymsEn = synEn;
                    existing.SynonymsAr = synAr;
                    existing.BodySystem = bodySystem;
                    existing.IsCriticalRedFlag = row.IsCriticalRedFlag;
                    updated++;
                }
            }
            else
            {
                var created = new Symptom
                {
                    Code = code,
                    NameEn = nameEn,
                    NameAr = nameAr,
                    SynonymsEn = synEn,
                    SynonymsAr = synAr,
                    BodySystem = bodySystem,
                    IsCriticalRedFlag = row.IsCriticalRedFlag
                };
                _dbContext.Symptoms.Add(created);
                existingByCode[code] = created;
                inserted++;
            }
        }

        if (inserted > 0 || updated > 0)
        {
            await _dbContext.SaveChangesAsync(ct);
            _dbContext.ChangeTracker.Clear();
            _logger.LogInformation(
                "Symptom knowledge graph seeded: {Inserted} inserted, {Updated} updated ({Total} total).",
                inserted,
                updated,
                existingByCode.Count);
        }
        else
        {
            _logger.LogInformation("Symptoms already up to date ({Total} rows).", existingByCode.Count);
        }
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private sealed record SymptomSeedRow(
        string Code,
        string NameEn,
        string NameAr,
        string? SynonymsEn,
        string? SynonymsAr,
        string BodySystem,
        bool IsCriticalRedFlag);
}
