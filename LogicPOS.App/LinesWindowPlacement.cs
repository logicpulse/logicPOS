using System.Globalization;

namespace LogicPOS.App;

/// <summary>
/// Where the window of the lines screen was left: position in screen pixels, size in units.
/// Stored beside the app (same pattern as ui-culture.txt).
/// </summary>
public sealed record LinesWindowPlacement(int X, int Y, double Width, double Height, bool Maximized)
{
    private static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, "fo-lines-window.txt");

    public static LinesWindowPlacement? Parse(string? stored)
    {
        var parts = (stored ?? string.Empty).Trim().Split(';');
        return parts.Length == 5
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var x)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var y)
            && double.TryParse(parts[2], CultureInfo.InvariantCulture, out var width)
            && double.TryParse(parts[3], CultureInfo.InvariantCulture, out var height)
            && double.IsFinite(width) && double.IsFinite(height)
            && width > 0 && height > 0
            && bool.TryParse(parts[4], out var maximized)
                ? new LinesWindowPlacement(x, y, width, height, maximized)
                : null;
    }

    public string Format() => string.Create(CultureInfo.InvariantCulture, $"{X};{Y};{Width:0.##};{Height:0.##};{Maximized}");

    public static LinesWindowPlacement? Load()
    {
        try
        {
            return File.Exists(Path) ? Parse(File.ReadAllText(Path)) : null;
        }
        catch
        {
            return null;
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(Path, Format());
        }
        catch
        {
            // The window opens at its default place if the install folder is not writable.
        }
    }
}
