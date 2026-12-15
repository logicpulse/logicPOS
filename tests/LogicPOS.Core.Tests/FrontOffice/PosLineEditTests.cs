using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosLineEditTests
{
    [Theory]
    [InlineData(PosLineField.Quantity, "2", "2")]
    [InlineData(PosLineField.Quantity, "1,250", "1.250")]
    [InlineData(PosLineField.Quantity, "1.5", "1.5")]
    [InlineData(PosLineField.Price, "12,50", "12.50")]
    [InlineData(PosLineField.Price, "12.50", "12.50")]
    [InlineData(PosLineField.Discount, "0", "0")]
    [InlineData(PosLineField.Discount, "12,5", "12.5")]
    [InlineData(PosLineField.Discount, "100", "100")]
    public void Accepts_the_decimal_separator_of_any_culture(PosLineField field, string text, string expected)
    {
        Assert.True(PosLineEdit.TryRead(field, text, isSaved: false, out var value));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData(PosLineField.Quantity, "")]
    [InlineData(PosLineField.Quantity, "abc")]
    [InlineData(PosLineField.Quantity, "-1")]
    [InlineData(PosLineField.Price, "")]
    [InlineData(PosLineField.Price, "0")]
    [InlineData(PosLineField.Price, "-1")]
    [InlineData(PosLineField.Price, "1,2,3")]
    [InlineData(PosLineField.Discount, "-1")]
    [InlineData(PosLineField.Discount, "100,01")]
    [InlineData(PosLineField.Discount, "x")]
    public void Refuses_what_the_dialog_refuses(PosLineField field, string text)
    {
        Assert.False(PosLineEdit.TryRead(field, text, isSaved: false, out _));
        Assert.False(PosLineEdit.TryRead(field, text, isSaved: true, out _));
    }

    [Fact]
    public void Quantity_zero_only_applies_to_a_saved_line()
    {
        Assert.True(PosLineEdit.TryRead(PosLineField.Quantity, "0", isSaved: true, out _));
        Assert.False(PosLineEdit.TryRead(PosLineField.Quantity, "0", isSaved: false, out _));
    }

    [Theory]
    [InlineData(PosLineField.Quantity, 0, true, true)]
    [InlineData(PosLineField.Quantity, 0.5, true, false)]
    [InlineData(PosLineField.Quantity, 0, false, false)]
    [InlineData(PosLineField.Discount, 0, true, false)]
    public void Only_quantity_zero_on_a_saved_line_deletes_it(PosLineField field, double value, bool isSaved, bool deletes)
    {
        Assert.Equal(deletes, PosLineEdit.DeletesLine(field, (decimal)value, isSaved));
    }
}
