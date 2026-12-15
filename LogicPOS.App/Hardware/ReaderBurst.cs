namespace LogicPOS.App.Hardware;

/// <summary>
/// Tells a reader from a person when both write in the same text box: the reader sends
/// its keys only a few milliseconds apart.
/// </summary>
public sealed class ReaderBurst
{
    private const int MinimumKeys = 4;
    private static readonly TimeSpan MaximumAverageGap = TimeSpan.FromMilliseconds(50);
    internal static readonly TimeSpan RestartAfter = TimeSpan.FromMilliseconds(200);

    private TimeSpan _first;
    private TimeSpan _last;
    private int _keys;

    /// <summary>Stays true until <see cref="Reset"/>, so a stall of the app does not hide a reading already recognised.</summary>
    public bool IsReader { get; private set; }

    public void Press(TimeSpan at)
    {
        if (_keys == 0 || (at - _last > RestartAfter && IsReader == false))
        {
            _first = at;
            _keys = 0;
        }

        _last = at;
        _keys++;
        IsReader = IsReader || (_keys >= MinimumKeys && (_last - _first) / (_keys - 1) <= MaximumAverageGap);
    }

    public void Reset()
    {
        _keys = 0;
        IsReader = false;
    }
}
