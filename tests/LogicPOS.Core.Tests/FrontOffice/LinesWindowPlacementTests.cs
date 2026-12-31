using LogicPOS.App;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class LinesWindowPlacementTests
{
    [Fact]
    public void Placement_is_read_as_it_was_stored()
    {
        var placement = new LinesWindowPlacement(-1200, 40, 1280.5, 800, Maximized: true);

        Assert.Equal(placement, LinesWindowPlacement.Parse(placement.Format()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("10;20;300")]
    [InlineData("10;20;0;600;False")]
    [InlineData("10;20;NaN;600;False")]
    [InlineData("a;20;900;600;False")]
    public void Unusable_text_opens_the_window_at_its_default_place(string? stored)
    {
        Assert.Null(LinesWindowPlacement.Parse(stored));
    }
}
