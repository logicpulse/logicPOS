using LogicPOS.App.Views;

namespace LogicPOS.Core.Tests.BackOffice;

public class ListingFilterMatchTests
{
    [Fact]
    public void MatchText_finds_a_fragment_anywhere_ignoring_case_and_accents()
    {
        Assert.True(ListingFilters.MatchText("silva", "Padaria Silva"));
        Assert.True(ListingFilters.MatchText("PADARIA", "Padaria Silva"));
        Assert.True(ListingFilters.MatchText("joao", "João"));
        Assert.True(ListingFilters.MatchText("ft", "Fatura", "FT"));
        Assert.False(ListingFilters.MatchText("maria", "Padaria Silva", "FT"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MatchText_blank_search_keeps_every_row(string? search)
        => Assert.True(ListingFilters.MatchText(search, "Padaria Silva"));
}
