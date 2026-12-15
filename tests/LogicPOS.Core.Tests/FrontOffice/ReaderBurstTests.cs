using LogicPOS.App.Hardware;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class ReaderBurstTests
{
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
