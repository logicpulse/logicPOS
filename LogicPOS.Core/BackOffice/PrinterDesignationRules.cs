using LogicPOS.Domain.Errors;

namespace LogicPOS.Core.BackOffice;

/// <summary>
/// Logical printer designation versus the Windows spooler name.
/// Uniqueness is the designation the user wrote. The installed printer name may be shared.
/// </summary>
public static class PrinterDesignationRules
{
    public const string InputTag = "printer-designation";

    /// <summary>
    /// Designation to persist. Typed text wins when it differs from the selected Windows printer.
    /// </summary>
    public static string Resolve(string? typedText, string? selectedWindowsName)
    {
        var typed = typedText?.Trim() ?? string.Empty;
        var selected = selectedWindowsName?.Trim() ?? string.Empty;
        if (typed.Length > 0 && string.Equals(typed, selected, StringComparison.Ordinal) == false)
        {
            return typed;
        }

        return selected.Length > 0 ? selected : typed;
    }

    public static bool IsDuplicateDesignation(string? candidate, IEnumerable<string?> existingDesignations)
    {
        var wanted = candidate?.Trim() ?? string.Empty;
        if (wanted.Length == 0)
        {
            return false;
        }

        foreach (var existing in existingDesignations)
        {
            if (string.Equals(existing?.Trim(), wanted, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static string? ConflictMessage(string? candidate, IEnumerable<string?> existingDesignations)
        => IsDuplicateDesignation(candidate, existingDesignations)
            ? Error.DesignationExistsError.Message
            : null;
}
