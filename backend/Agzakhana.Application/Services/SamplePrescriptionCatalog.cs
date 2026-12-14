using Agzakhana.Application.DTOs.Drugs;
using Agzakhana.Application.DTOs.Orders;
using Agzakhana.Application.Interfaces;

namespace Agzakhana.Application.Services;

/// <summary>
/// Curated bilingual demo prescriptions displayed on the landing page.
/// </summary>
internal static class SamplePrescriptionCatalog
{
    private sealed record SampleDefinition(
        string Id,
        string Title,
        string TitleAr,
        string Description,
        string DescriptionAr,
        string[] Queries);

    private static readonly SampleDefinition[] Definitions =
    [
        new(
            Id: "family-flu-pain-relief",
            Title: "Family Flu & Pain Relief",
            TitleAr: "علاج البرد والمسكنات",
            Description: "Includes Panadol Extra, Congestal, and Brufen 400 mg to showcase Paracetamol duplication warnings alongside 6-pharmacy cost optimization.",
            DescriptionAr: "تضم بانادول إكسترا وكونجستال وبروفين 400 مجم لاستعراض تنبيه تكرار الباراسيتامول وتحسين التكلفة عبر الصيدليات الست.",
            Queries: ["PANADOL EXTRA", "CONGESTAL", "BRUFEN 400"]),
        new(
            Id: "chronic-care-essentials",
            Title: "Chronic Care & Anti-Inflammatory",
            TitleAr: "أدوية الرعاية المزمنة والالتهابات",
            Description: "Compares live stock and medication prices across Egyptian pharmacies for Concor, Cataflam, and Antinal to find the lowest-cost plan.",
            DescriptionAr: "مقارنة التوافر المباشر وأسعار الأدوية عبر الصيدليات المصرية لكونكور وكتافلام وأنتينال لاختيار أقل خطة تكلفة.",
            Queries: ["CONCOR", "CATAFLAM", "ANTINAL"]),
        new(
            Id: "antibiotic-fever-care",
            Title: "Antibiotic & Fever Care",
            TitleAr: "مضاد حيوي وخافض للحرارة",
            Description: "Checks live pharmacy availability for Augmentin 1 gm and Panadol, automatically substituting with exact-ingredient alternatives when needed.",
            DescriptionAr: "فحص التوافر المباشر لأوجمنتين 1 جم وبانادول مع الاستبدال التلقائي ببديل مطابق للمادة الفعالة عند عدم التوافر.",
            Queries: ["AUGMENTIN 1 GM", "PANADOL"])
    ];

    public static async Task<List<SamplePrescriptionDto>> ResolveAllAsync(
        IDrugService drugService,
        CancellationToken ct = default)
    {
        var samples = new List<SamplePrescriptionDto>(Definitions.Length);

        foreach (var def in Definitions)
        {
            var resolved = new List<DrugSearchItemDto>(def.Queries.Length);
            var seenIds = new HashSet<int>();

            foreach (var query in def.Queries)
            {
                var searchResult = await drugService.SearchAsync(query, page: 1, pageSize: 5, hydrateImages: true, ct: ct);
                var pick = searchResult.Items.FirstOrDefault(m => seenIds.Add(m.Id));
                if (pick is not null)
                {
                    resolved.Add(pick);
                }
            }

            if (resolved.Count > 0)
            {
                samples.Add(new SamplePrescriptionDto(
                    Id: def.Id,
                    Title: def.Title,
                    TitleAr: def.TitleAr,
                    Description: def.Description,
                    DescriptionAr: def.DescriptionAr,
                    Drugs: resolved));
            }
        }

        return samples;
    }
}
