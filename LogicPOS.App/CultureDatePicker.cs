using Avalonia.Controls;
using LogicPOS.Core;

namespace LogicPOS.App;

/// <summary>Calendar date fields use the app culture short pattern, not a fixed dd/MM/yyyy mask.</summary>
internal static class CultureDatePicker
{
    public static CalendarDatePicker Create(DateTime? selected)
    {
        var picker = new CalendarDatePicker { SelectedDate = selected };
        Apply(picker);
        return picker;
    }

    public static void Apply(CalendarDatePicker picker)
    {
        picker.SelectedDateFormat = CalendarDatePickerFormat.Custom;
        picker.CustomDateFormatString = UiDateTimeFormat.ShortDatePattern();
    }
}
