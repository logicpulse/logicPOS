using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests;

public sealed class AtcudFormatShouldPrintTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0-1")]
    [InlineData("ABC1234X-")]
    public void ShouldPrint_returns_false_for_missing_or_placeholder_atcud(string? atcud)
        => Assert.False(AtcudFormat.ShouldPrint(atcud));

    [Fact]
    public void ShouldPrint_returns_true_for_valid_atcud()
        => Assert.True(AtcudFormat.ShouldPrint("ABC1234X-1"));

    [Fact]
    public void ForPrint_reads_qr_field_h_when_stored_atcud_is_a_placeholder()
        => Assert.Equal(
            "ATCOD10-5",
            AtcudFormat.ForPrint("-5", "A:210803177*H:ATCOD10-5*R:2543"));
}
