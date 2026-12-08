using Agzakhana.Application.DTOs.Drugs;

namespace Agzakhana.Application.Interfaces;

public interface IDrugImageProvider
{
    string SourceName { get; }
    string ScraperKey => SourceName;
    int Priority { get; }
    Task<string?> TryGetImageUrlAsync(DrugSearchItemDto drug, CancellationToken ct = default);
}
