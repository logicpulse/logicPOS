using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class ClosedDayCommandGateTests
{
    [Fact]
    public void Day_closed_allows_backoffice_and_blocks_new_sale()
    {
        Assert.True(ClosedDayCommandGate.Allows(ClosedDayCommand.BackOffice, dayOpen: false));
        Assert.False(ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, dayOpen: false));
    }

    [Fact]
    public void Day_open_allows_backoffice_and_new_sale()
    {
        Assert.True(ClosedDayCommandGate.Allows(ClosedDayCommand.BackOffice, dayOpen: true));
        Assert.True(ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, dayOpen: true));
    }
}
