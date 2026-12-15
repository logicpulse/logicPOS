namespace LogicPOS.App.Hardware;

/// <summary>
/// Numbers typed on a keyboard while an on-screen keypad is open. A reading made then is not a number:
/// the keypad goes back to what it had.
/// </summary>
public sealed class KeypadTyping
{
    private readonly ReaderBurst _burst = new();
    private readonly TextBeforeReading _before = new();
    private TimeSpan _last;

    /// <summary>The keypad button a typed character stands for, or null.</summary>
    public static string? CaptionOf(string? symbol) => symbol switch
    {
        "." or "," => ",",
        { Length: 1 } when char.IsAsciiDigit(symbol[0]) => symbol,
        _ => null
    };

    public string TextBeforeReading => _before.Text;

    /// <summary>Call for each typed number, before it reaches the keypad. True when it comes from a reader.</summary>
    public bool IsReading(TimeSpan at, string text)
    {
        if (_burst.IsReader && Paused(at))
        {
            Reset();
        }

        _before.Press(at, text, _burst.IsReader);
        _burst.Press(at);
        _last = at;
        return _burst.IsReader;
    }

    /// <summary>Call on Enter. True when it is the end of a reading and must not confirm the dialog.</summary>
    public bool EndsReading(TimeSpan at)
    {
        var ends = _burst.IsReader && Paused(at) == false;
        Reset();
        return ends;
    }

    public void Reset()
    {
        _burst.Reset();
        _before.Reset();
    }

    private bool Paused(TimeSpan at) => at - _last > ReaderBurst.RestartAfter;
}
