using LogicPOS.App.Hardware;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class KeypadTypingTests
{
    private readonly KeypadTyping _typing = new();

    [Theory]
    [InlineData("0", "0")]
    [InlineData("7", "7")]
    [InlineData(",", ",")]
    [InlineData(".", ",")]
    [InlineData("a", null)]
    [InlineData("٣", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Numbers_and_the_decimal_mark_have_a_keypad_button(string? symbol, string? caption)
        => Assert.Equal(caption, KeypadTyping.CaptionOf(symbol));

    [Fact]
    public void A_person_typing_is_not_a_reading_and_Enter_confirms()
    {
        Assert.False(_typing.IsReading(At(0), "1,00"));
        Assert.False(_typing.IsReading(At(120), "1"));
        Assert.False(_typing.IsReading(At(240), "1,"));
        Assert.False(_typing.IsReading(At(360), "1,2"));
        Assert.False(_typing.IsReading(At(480), "1,23"));

        Assert.False(_typing.EndsReading(At(600)));
    }

    [Fact]
    public void A_reading_gives_back_what_the_keypad_had_and_its_Enter_does_not_confirm()
    {
        Assert.False(_typing.IsReading(At(0), "1,00"));
        Assert.False(_typing.IsReading(At(1000), "3"));
        Read(from: 2000, text: "3,5");

        Assert.Equal("3,5", _typing.TextBeforeReading);
        Assert.True(_typing.EndsReading(At(2110)));
        Assert.False(_typing.EndsReading(At(2900)));
    }

    [Fact]
    public void After_a_reading_without_Enter_a_person_can_type_and_confirm()
    {
        Read(from: 0, text: "1,00");

        Assert.False(_typing.IsReading(At(1500), "1,00"));
        Assert.False(_typing.EndsReading(At(2000)));
    }

    [Fact]
    public void Enter_long_after_a_reading_confirms()
    {
        Read(from: 0, text: "1,00");

        Assert.False(_typing.EndsReading(At(3000)));
    }

    private void Read(int from, string text)
    {
        var last = false;
        for (var key = 0; key < 13; key++)
        {
            last = _typing.IsReading(At(from + key * 8), key == 0 ? text : "5");
        }

        Assert.True(last);
    }

    private static TimeSpan At(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
