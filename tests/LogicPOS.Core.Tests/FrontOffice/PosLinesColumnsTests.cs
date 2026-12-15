using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosLinesColumnsTests
{
    private static readonly PosLineColumn[] Always =
    [
        PosLineColumn.Code, PosLineColumn.Designation, PosLineColumn.Quantity, PosLineColumn.Price, PosLineColumn.Total
    ];

    [Theory]
    [InlineData(1060, 17)]
    [InlineData(748, 15)]
    [InlineData(648, 15)]
    public void Wide_grid_shows_every_column(double width, double fontSize)
    {
        Assert.Equal(
            [
                PosLineColumn.Code, PosLineColumn.Designation, PosLineColumn.Quantity, PosLineColumn.Price,
                PosLineColumn.Discount, PosLineColumn.Vat, PosLineColumn.Total
            ],
            PosLinesColumns.Visible(width, fontSize));
    }

    [Theory]
    [InlineData(600, 15)]
    [InlineData(528, 13)]
    public void Vat_is_the_first_to_hide(double width, double fontSize)
    {
        Assert.Equal(
            [
                PosLineColumn.Code, PosLineColumn.Designation, PosLineColumn.Quantity, PosLineColumn.Price,
                PosLineColumn.Discount, PosLineColumn.Total
            ],
            PosLinesColumns.Visible(width, fontSize));
    }

    [Theory]
    [InlineData(500, 15)]
    [InlineData(450, 13)]
    public void Discount_is_the_second_to_hide(double width, double fontSize)
    {
        Assert.Equal(Always, PosLinesColumns.Visible(width, fontSize));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(0)]
    public void The_other_columns_never_hide(double width)
    {
        Assert.Equal(Always, PosLinesColumns.Visible(width, 15));
    }

    [Fact]
    public void Larger_text_needs_more_width()
    {
        Assert.Contains(PosLineColumn.Vat, PosLinesColumns.Visible(648, 15));
        Assert.DoesNotContain(PosLineColumn.Vat, PosLinesColumns.Visible(648, 20));
    }

    [Fact]
    public void Discount_stays_while_its_cell_is_being_changed()
    {
        var columns = PosLinesColumns.Visible(450, 13, editingDiscount: true);

        Assert.Contains(PosLineColumn.Discount, columns);
        Assert.DoesNotContain(PosLineColumn.Vat, columns);
    }
}
