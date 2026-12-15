namespace LogicPOS.App.Hardware;

/// <summary>
/// Remembers what a text box had before a run of keys, so a reading made while someone edits can be undone.
/// </summary>
public sealed class TextBeforeReading
{
    private TimeSpan? _last;

    public string Text { get; private set; } = string.Empty;

    /// <summary>Call before the key reaches the text box. True when the key starts a new run.</summary>
    public bool Press(TimeSpan at, string text, bool reading)
    {
        var starts = _last is not { } last || (reading == false && at - last > ReaderBurst.RestartAfter);
        if (starts)
        {
            Text = text;
        }

        _last = at;
        return starts;
    }

    public void Reset() => _last = null;
}
