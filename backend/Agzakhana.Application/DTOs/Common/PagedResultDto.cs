namespace Agzakhana.Application.DTOs.Common;

public sealed record PagedResultDto<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage)
{
    public const int MaxPageSize = 24;

    public static (int Page, int PageSize) Normalize(int page, int pageSize, int defaultPageSize = 12)
    {
        var safePage = page < 1 ? 1 : page;
        var rawSize = pageSize <= 0 ? defaultPageSize : pageSize;
        var safeSize = Math.Clamp(rawSize, 1, MaxPageSize);
        return (safePage, safeSize);
    }

    public static PagedResultDto<T> Create(
        IReadOnlyList<T> items,
        int page,
        int pageSize,
        int totalCount)
    {
        var safePage = page < 1 ? 1 : page;
        var safeSize = Math.Clamp(pageSize <= 0 ? 1 : pageSize, 1, MaxPageSize);
        var safeCount = Math.Max(0, totalCount);
        var totalPages = safeCount == 0 ? 0 : (int)Math.Ceiling(safeCount / (double)safeSize);

        return new PagedResultDto<T>(
            Items: items,
            Page: safePage,
            PageSize: safeSize,
            TotalCount: safeCount,
            TotalPages: totalPages,
            HasPreviousPage: safePage > 1 && totalPages > 0,
            HasNextPage: safePage < totalPages);
    }
}
