namespace LogicPOS.Core.FrontOffice;

/// <summary>Actions of the lines screen that have a shortcut. The names are stored, so they do not change.</summary>
public enum PosShortcutAction
{
    Quantity,
    Price,
    Discount,
    Customer,
    Orders,
    Drawer,
    Payments
}

public enum PosShortcutProblemKind
{
    /// <summary>Two actions have the same key.</summary>
    Duplicate,

    /// <summary>The key already has a use in the front office, or writes text.</summary>
    Reserved,

    /// <summary>The stored text is not a list of shortcuts.</summary>
    Invalid
}

/// <summary>Why a set of shortcuts cannot be saved.</summary>
public sealed record PosShortcutProblem(
    PosShortcutProblemKind Kind,
    PosShortcutAction Action = default,
    PosShortcutAction Other = default,
    string Key = "")
{
    public string Message => Kind switch
    {
        PosShortcutProblemKind.Duplicate =>
            $"As ações «{Name(Action)}» e «{Name(Other)}» têm a mesma tecla: {Key}.",
        PosShortcutProblemKind.Reserved =>
            $"A tecla {Key} não pode ser atribuída à ação «{Name(Action)}».",
        _ => "Os atalhos do ecrã de linhas não são válidos."
    };

    private static string Name(PosShortcutAction action) => action switch
    {
        PosShortcutAction.Quantity => "Quantidade",
        PosShortcutAction.Price => "Preço",
        PosShortcutAction.Discount => "Desconto",
        PosShortcutAction.Customer => "Cliente",
        PosShortcutAction.Orders => "Ordens",
        PosShortcutAction.Drawer => "Gaveta",
        _ => "Pagamentos"
    };
}

/// <summary>
/// Shortcut keys of the lines screen, kept in one preference such as <c>Quantity=F3;Drawer=</c>.
/// One value for all of them, so exchanging two keys never passes through a repeated one.
/// An action left out has its default key, and an empty key means no shortcut.
/// </summary>
public sealed class PosShortcuts
{
    public const string PreferenceToken = "POS_LINES_SHORTCUTS";

    private static readonly PosShortcutAction[] Actions = Enum.GetValues<PosShortcutAction>();

    private static readonly Dictionary<PosShortcutAction, string> Defaults = new()
    {
        [PosShortcutAction.Quantity] = "F3",
        [PosShortcutAction.Price] = "F4",
        [PosShortcutAction.Discount] = "F5",
        [PosShortcutAction.Customer] = "F6",
        [PosShortcutAction.Orders] = "F7",
        [PosShortcutAction.Drawer] = "F8",
        [PosShortcutAction.Payments] = "F9"
    };

    private readonly Dictionary<PosShortcutAction, string> _keys;

    private PosShortcuts(Dictionary<PosShortcutAction, string> keys) => _keys = keys;

    /// <summary>
    /// Only function keys: every other key writes, moves the cursor or may come from a reader.
    /// F2 is out because it opens the focused cell.
    /// </summary>
    public static IReadOnlyList<string> AssignableKeys { get; } =
        ["F1", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12"];

    /// <summary>Never fails: what cannot be used falls back to the default key, or to none if that is taken.</summary>
    public static PosShortcuts Parse(string? stored)
    {
        TryRead(stored, out var read);
        var keys = new Dictionary<PosShortcutAction, string>();
        foreach (var action in Actions)
        {
            if (read.TryGetValue(action, out var key) && AssignableKeys.Contains(key) && keys.ContainsValue(key) == false)
            {
                keys[action] = key;
            }
        }

        foreach (var action in Actions)
        {
            var chosen = read.TryGetValue(action, out var key) && (key.Length == 0 || AssignableKeys.Contains(key));
            if (chosen == false && keys.ContainsValue(Defaults[action]) == false)
            {
                keys[action] = Defaults[action];
            }
        }

        return new PosShortcuts(keys);
    }

    /// <summary>Null when the value can be saved.</summary>
    public static PosShortcutProblem? Validate(string? stored)
    {
        if (TryRead(stored, out var read) == false)
        {
            return new PosShortcutProblem(PosShortcutProblemKind.Invalid);
        }

        var used = new Dictionary<string, PosShortcutAction>();
        foreach (var action in Actions)
        {
            var key = read.GetValueOrDefault(action, Defaults[action]);
            if (key.Length == 0)
            {
                continue;
            }

            if (AssignableKeys.Contains(key) == false)
            {
                return new PosShortcutProblem(PosShortcutProblemKind.Reserved, action, Key: key);
            }

            if (used.TryAdd(key, action) == false)
            {
                return new PosShortcutProblem(PosShortcutProblemKind.Duplicate, used[key], action, key);
            }
        }

        return null;
    }

    public static string Format(IReadOnlyDictionary<PosShortcutAction, string?> keys)
        => string.Join(';', Actions.Where(keys.ContainsKey).Select(action => $"{action}={keys[action]}"));

    public string? KeyOf(PosShortcutAction action) => _keys.GetValueOrDefault(action);

    public PosShortcutAction? ActionOf(string key)
    {
        foreach (var (action, assigned) in _keys)
        {
            if (assigned == key)
            {
                return action;
            }
        }

        return null;
    }

    private static bool TryRead(string? stored, out Dictionary<PosShortcutAction, string> keys)
    {
        keys = [];
        var valid = true;
        foreach (var part in (stored ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = part.IndexOf('=');
            var name = split < 0 ? part : part[..split].Trim();
            // By name only: Enum.TryParse would also take numbers
            var index = Array.FindIndex(Actions, action => action.ToString().Equals(name, StringComparison.OrdinalIgnoreCase));
            if (split < 0 || index < 0 || keys.ContainsKey(Actions[index]))
            {
                valid = false;
                continue;
            }

            var key = part[(split + 1)..].Trim();
            keys[Actions[index]] = AssignableKeys.FirstOrDefault(item => item.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key;
        }

        return valid;
    }
}
