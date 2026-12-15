using LogicPOS.App.Hardware;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class ReaderBurstTests
{
    [Theory]
    [InlineData(150, 40, 40)]
    [InlineData(90, 40, 45)]
    [InlineData(40, 120, 30)]
    public void Typing_with_some_quick_keys_is_not_the_reader(params int[] gaps)
    {
        var burst = new ReaderBurst();
        var at = 0;
        burst.Press(TimeSpan.Zero);
        foreach (var gap in gaps)
        {
            at += gap;
            burst.Press(TimeSpan.FromMilliseconds(at));
        }

        Assert.False(burst.IsReader);
    }

    [Fact]
    public void A_stall_of_the_app_in_the_middle_does_not_hide_the_reading()
    {
        var burst = new ReaderBurst();
        for (var key = 0; key < 13; key++)
        {
            burst.Press(TimeSpan.FromMilliseconds(key * 8 + (key < 5 ? 0 : 900)));
        }

        Assert.True(burst.IsReader);

        var late = new ReaderBurst();
        for (var key = 0; key < 13; key++)
        {
            late.Press(TimeSpan.FromMilliseconds(key * 8 + (key < 11 ? 0 : 900)));
        }

        Assert.True(late.IsReader);
    }

    [Fact]
    public void Keys_a_few_milliseconds_apart_come_from_the_reader()
    {
        Assert.True(Press(count: 13, gapMs: 8).IsReader);
    }

    [Fact]
    public void Fast_typing_is_not_the_reader()
    {
        Assert.False(Press(count: 13, gapMs: 90).IsReader);
    }

    [Fact]
    public void Too_few_keys_are_not_the_reader()
    {
        Assert.False(Press(count: 3, gapMs: 8).IsReader);
    }

    [Fact]
    public void Reading_right_after_typing_still_counts_as_the_reader()
    {
        var burst = Press(count: 2, gapMs: 100);
        for (var index = 0; index < 8; index++)
        {
            burst.Press(TimeSpan.FromMilliseconds(1000 + (index * 8)));
        }

        Assert.True(burst.IsReader);
    }

    [Fact]
    public void Reset_forgets_the_previous_reading()
    {
        var burst = Press(count: 13, gapMs: 8);

        burst.Reset();

        Assert.False(burst.IsReader);
    }

    private static ReaderBurst Press(int count, int gapMs)
    {
        var burst = new ReaderBurst();
        for (var index = 0; index < count; index++)
        {
            burst.Press(TimeSpan.FromMilliseconds(index * gapMs));
        }

        return burst;
    }
}
