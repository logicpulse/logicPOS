using System.Globalization;
using System.Resources;
using LogicPOS.Globalization;

namespace LogicPOS.Core.FrontOffice;

/// <summary>What each action of the lines screen is called: the only place that goes from an action to its caption.</summary>
public static class PosShortcutCaptions
{
    // The shared RESX, embedded next to its names
    private static readonly ResourceManager Resources = new("LogicPOS.Application.Localization.Resx", typeof(ResourceNames).Assembly);

    /// <summary>The name of the caption in the RESX, and the one its front office button is registered with.</summary>
    /// <param name="retail">The module says orders instead of tables.</param>
    public static (string Resource, string Button) Of(PosShortcutAction action, bool retail) => action switch
    {
        PosShortcutAction.Quantity => (ResourceNames.GLOBAL_QUANTITY, "Quantidade"),
        PosShortcutAction.Price => (ResourceNames.GLOBAL_PRICE, "Preço"),
        PosShortcutAction.Discount => (ResourceNames.GLOBAL_DISCOUNT, "Desconto"),
        PosShortcutAction.Customer => (ResourceNames.GLOBAL_CUSTOMER, "Cliente"),
        PosShortcutAction.Orders => retail
            ? (ResourceNames.POS_BUTTON_LABEL_TABLES_APPMODE_RETAIL, "Ordens")
            : (ResourceNames.POS_BUTTON_LABEL_TABLES_APPMODE_DEFAULT, "Mesas"),
        PosShortcutAction.Drawer => (ResourceNames.POS_LINES_SHORTCUT_DRAWER, "Gaveta"),
        _ => (ResourceNames.POS_BUTTON_LABEL_PAYMENTS, "Pagamentos")
    };

    public static string Name(PosShortcutAction action, bool retail, CultureInfo culture)
        => Text(Of(action, retail).Resource, culture);

    /// <summary>Why the shortcuts cannot be saved, in the words of the screen.</summary>
    public static string Describe(PosShortcutProblem problem, bool retail, CultureInfo culture) => problem.Kind switch
    {
        PosShortcutProblemKind.Duplicate => string.Format(
            culture,
            Text(ResourceNames.POS_LINES_SHORTCUT_DUPLICATE, culture),
            Name(problem.Action, retail, culture),
            Name(problem.Other, retail, culture),
            problem.Key),
        PosShortcutProblemKind.Reserved => string.Format(
            culture,
            Text(ResourceNames.POS_LINES_SHORTCUT_RESERVED, culture),
            problem.Key,
            Name(problem.Action, retail, culture)),
        _ => Text(ResourceNames.POS_LINES_SHORTCUT_INVALID, culture)
    };

    private static string Text(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? key;
}
