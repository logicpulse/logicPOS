namespace LogicPOS.App.Hardware;

/// <summary>
/// Numbers typed on a keyboard while an on-screen keypad is open. A reading made then is not a number:
/// the keypad goes back to what it had.
/// </summary>
public sealed class KeypadTyping
{
    /// <summary>Between two keys, and between the last one and Enter. Nobody types numbers this fast.</summary>
    private static readonly TimeSpan ReaderGap = TimeSpan.FromMilliseconds(30);

    /// <summary>A letter is never part of a number, so a slower reader is enough.</summary>
    private static readonly TimeSpan ReaderGapWithLetters = TimeSpan.FromMilliseconds(50);

    private readonly ReaderBurst _burst = new();
    private readonly TextBeforeReading _before = new();
    private TimeSpan _first;
    private TimeSpan _last;
    private int _keys;
    private bool _letters;
    private bool _reading;

    /// <summary>The last key came so recently that a space now belongs to the same code.</summary>
    public bool IsTyping(TimeSpan at) => _keys > 0 && at - _last <= ReaderGapWithLetters;

    /// <summary>The keypad button a typed character stands for, or null.</summary>
    public static string? CaptionOf(string? symbol) => symbol switch
    {
        "." or "," => ",",
        { Length: 1 } when char.IsAsciiDigit(symbol[0]) => symbol,
        _ => null
    };

    public string TextBeforeReading => _before.Text;

    /// <summary>Call for each typed character, before it reaches the keypad. True when it comes from a reader.</summary>
    public bool IsReading(TimeSpan at, string text, bool isNumber = true)
    {
        if (Paused(at))
        {
            Reset();
        }

        if (_keys == 0)
        {
            _first = at;
        }

        _before.Press(at, text, _reading);
        _burst.Press(at);
        _last = at;
        _keys++;
        _letters |= isNumber == false;
        _reading = _reading || _burst.IsReader || IsTooFast(at, _keys - 1);
        return _reading;
    }

    /// <summary>
    /// Call on Enter. True when it is the end of a reading: it must not confirm the dialog, and the keypad goes
    /// back to <see cref="TextBeforeReading"/>, because a code of few characters is only recognised here.
    /// </summary>
    public bool EndsReading(TimeSpan at)
    {
        var ends = Paused(at) == false && (_reading || IsTooFast(at, _keys));
        Reset();
        return ends;
    }

    public void Reset()
    {
        _burst.Reset();
        _before.Reset();
        _keys = 0;
        _letters = false;
        _reading = false;
    }

    private bool IsTooFast(TimeSpan at, int gaps)
        => gaps > 0 && (at - _first) / gaps <= (_letters ? ReaderGapWithLetters : ReaderGap);

    private bool Paused(TimeSpan at) => at - _last > ReaderBurst.RestartAfter;
}
