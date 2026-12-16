using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Globalization;

namespace LogicPOS.App.Views;

/// <summary>
/// Settings field of the shortcuts: one list of keys for each action, all kept in the same preference.
/// The lists only offer keys that can be assigned, and work with touch and with the keyboard.
/// </summary>
internal sealed class PosShortcutsField : Control
{
    private readonly Dictionary<PosShortcutAction, ComboBox> _boxes = [];

    public PosShortcutsField(string? value)
    {
        var shortcuts = PosShortcuts.Parse(value);
        foreach (var action in Enum.GetValues<PosShortcutAction>())
        {
            var current = shortcuts.KeyOf(action) ?? string.Empty;
            var box = new ComboBox
            {
                Classes = { "bo_entity_input" },
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            foreach (var key in PosShortcuts.AssignableKeys.Prepend(string.Empty))
            {
                var item = new ComboBoxItem
                {
                    Content = key.Length == 0 ? PreferenceLabels.Text(ResourceNames.POS_LINES_SHORTCUT_NONE, "Sem tecla") : key,
                    Tag = key
                };
                box.Items.Add(item);
                if (key == current)
                {
                    box.SelectedItem = item;
                }
            }

            _boxes[action] = box;
        }
    }

    public string Value => PosShortcuts.Format(_boxes.ToDictionary(
        pair => pair.Key,
        pair => (pair.Value.SelectedItem as ComboBoxItem)?.Tag as string));

    /// <summary>Each list with the name of its action, the same that the button has.</summary>
    public IEnumerable<(string Label, ComboBox Box)> LabelledLists => _boxes.Select(pair => (Label(pair.Key), pair.Value));

    /// <summary>Why the chosen keys cannot be saved, or null when they can.</summary>
    public string? Problem()
        => PosShortcuts.Validate(Value) is not { } problem
            ? null
            : PosShortcutCaptions.Describe(problem, PosWindow.UsesRetailOrderVocabulary(), Culture);

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(UiCulture.Read(null));

    private static string Label(PosShortcutAction action)
        => PosShortcutCaptions.Name(action, PosWindow.UsesRetailOrderVocabulary(), Culture);
}
