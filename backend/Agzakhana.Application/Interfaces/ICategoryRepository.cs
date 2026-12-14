using Agzakhana.Application.DTOs.Categories;

namespace Agzakhana.Application.Interfaces;

public interface ICategoryRepository
{
    Task<List<CategoryDto>> GetAllWithCountsAsync(CancellationToken ct = default);
    Task<CategoryDrugsResponseDto?> GetDrugsBySlugAsync(
        string slug,
        int page = 1,
        int pageSize = 12,
        CancellationToken ct = default);
    void InvalidateCache();
}
