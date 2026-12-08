using Agzakhana.Application.DTOs.Common;

namespace Agzakhana.Tests;

public class PagedResultDtoTests
{
    [Theory]
    [InlineData(0, 12, 12, 1, 12)]
    [InlineData(-5, 10, 12, 1, 10)]
    [InlineData(2, 0, 12, 2, 12)]
    [InlineData(3, -4, 10, 3, 10)]
    [InlineData(1, 100, 12, 1, 24)]
    [InlineData(4, 24, 12, 4, 24)]
    public void Normalize_ClampsPageAndPageSizeWithinBounds(
        int inputPage,
        int inputPageSize,
        int defaultPageSize,
        int expectedPage,
        int expectedPageSize)
    {
        var (page, pageSize) = PagedResultDto<string>.Normalize(inputPage, inputPageSize, defaultPageSize);

        Assert.Equal(expectedPage, page);
        Assert.Equal(expectedPageSize, pageSize);
    }

    [Fact]
    public void Create_ComputesTotalPagesAndNavigationFlagsCorrectly()
    {
        var page1 = PagedResultDto<int>.Create([1, 2, 3], page: 1, pageSize: 12, totalCount: 30);
        Assert.Equal(3, page1.TotalPages);
        Assert.False(page1.HasPreviousPage);
        Assert.True(page1.HasNextPage);

        var page2 = PagedResultDto<int>.Create([4, 5, 6], page: 2, pageSize: 12, totalCount: 30);
        Assert.Equal(3, page2.TotalPages);
        Assert.True(page2.HasPreviousPage);
        Assert.True(page2.HasNextPage);

        var page3 = PagedResultDto<int>.Create([7, 8], page: 3, pageSize: 12, totalCount: 30);
        Assert.Equal(3, page3.TotalPages);
        Assert.True(page3.HasPreviousPage);
        Assert.False(page3.HasNextPage);
    }

    [Fact]
    public void Create_HandlesZeroTotalCountCleanly()
    {
        var empty = PagedResultDto<int>.Create(Array.Empty<int>(), page: 1, pageSize: 12, totalCount: 0);

        Assert.Empty(empty.Items);
        Assert.Equal(0, empty.TotalCount);
        Assert.Equal(0, empty.TotalPages);
        Assert.False(empty.HasPreviousPage);
        Assert.False(empty.HasNextPage);
    }
}
