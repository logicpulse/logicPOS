namespace LogicPOS.App.Hardware;

/// <summary>
/// Tells a reader from a person when both write in the same text box: the reader sends
/// its keys only a few milliseconds apart.
/// </summary>
public sealed class ReaderBurst
{
    private const int MinimumKeys = 4;
    private static readonly TimeSpan MaximumAverageGap = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RestartAfter = TimeSpan.FromMilliseconds(200);

    private TimeSpan _first;
    private TimeSpan _last;
    private int _keys;

    public bool IsReader => _keys >= MinimumKeys && (_last - _first) / (_keys - 1) <= MaximumAverageGap;

    public void Press(TimeSpan at)
    {
        if (_keys == 0 || at - _last > RestartAfter)
        {
            _first = at;
            _keys = 0;
        }

        _last = at;
        _keys++;
    }

    public void Reset() => _keys = 0;
}
