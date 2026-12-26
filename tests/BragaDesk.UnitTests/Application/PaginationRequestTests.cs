using BragaDesk.Application.Common.Paging;

namespace BragaDesk.UnitTests.Application;

public sealed class PaginationRequestTests
{
    [Theory]
    [InlineData(101)]
    [InlineData(500)]
    [InlineData(int.MaxValue)]
    public void PageSize_is_clamped_to_100(int requested)
    {
        Assert.Equal(PaginationRequest.MaxPageSize, new PaginationRequest { PageSize = requested }.PageSize);
        Assert.Equal(100, PaginationRequest.MaxPageSize);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(25)]
    [InlineData(100)]
    public void PageSize_within_range_is_kept(int requested)
    {
        Assert.Equal(requested, new PaginationRequest { PageSize = requested }.PageSize);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void PageSize_below_one_uses_the_default(int requested)
    {
        Assert.Equal(PaginationRequest.DefaultPageSize, new PaginationRequest { PageSize = requested }.PageSize);
    }

    [Fact]
    public void Defaults_are_first_page_of_25()
    {
        var paging = new PaginationRequest();

        Assert.Equal(1, paging.Page);
        Assert.Equal(25, paging.PageSize);
        Assert.Equal(0, paging.Skip);
        Assert.Null(paging.Search);
        Assert.Null(paging.SortBy);
        Assert.False(paging.SortDescending);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Page_below_one_becomes_one(int requested)
    {
        Assert.Equal(1, new PaginationRequest { Page = requested }.Page);
    }

    [Fact]
    public void Skip_does_not_overflow_for_huge_pages()
    {
        var paging = new PaginationRequest { Page = int.MaxValue, PageSize = 100 };

        Assert.True(paging.Skip >= 0);
    }

    [Theory]
    [InlineData("  acme  ", "acme")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Search_is_trimmed_and_blank_becomes_null(string? input, string? expected)
    {
        Assert.Equal(expected, new PaginationRequest { Search = input }.Search);
    }
}
