using LogicPOS.App.Hardware;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class TextBeforeReadingTests
{
    private readonly TextBeforeReading _before = new();

    [Fact]
    public void A_reading_gives_back_the_text_typed_before_it()
    {
        Type(0, "2,00");
        Type(1000, "1");
        for (var key = 1; key < 13; key++)
        {
            Type(1000 + key * 8, "1" + new string('5', key));
        }

        Assert.Equal("1", _before.Text);
    }

    [Fact]
    public void Only_the_first_key_after_a_pause_starts_a_run()
    {
        Assert.True(Type(0, ""));
        Assert.False(Type(100, "1"));
        Assert.True(Type(400, "12"));
    }

    [Fact]
    public void After_a_correction_the_next_key_starts_a_run()
    {
        Type(0, "2,00");
        _before.Reset();

        Assert.True(Type(50, "2,0"));
        Assert.Equal("2,0", _before.Text);
    }

    [Fact]
    public void A_stall_in_the_middle_of_a_reading_keeps_the_text_from_before_it()
    {
        Type(0, "4");
        Type(8, "45");

        Assert.False(_before.Press(TimeSpan.FromMilliseconds(700), "456", reading: true));
        Assert.Equal("4", _before.Text);
    }

    private bool Type(int atMs, string text) => _before.Press(TimeSpan.FromMilliseconds(atMs), text, reading: false);
}
