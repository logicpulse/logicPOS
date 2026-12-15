using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;
using Avalonia.Input;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosShortcutsTests
{
    [Fact]
    public void Without_a_stored_value_every_action_has_its_default_key()
    {
        foreach (var stored in new[] { null, "", "  " })
        {
            var shortcuts = PosShortcuts.Parse(stored);

            Assert.Equal("F3", shortcuts.KeyOf(PosShortcutAction.Quantity));
            Assert.Equal("F4", shortcuts.KeyOf(PosShortcutAction.Price));
            Assert.Equal("F5", shortcuts.KeyOf(PosShortcutAction.Discount));
            Assert.Equal("F6", shortcuts.KeyOf(PosShortcutAction.Customer));
            Assert.Equal("F7", shortcuts.KeyOf(PosShortcutAction.Orders));
            Assert.Equal("F8", shortcuts.KeyOf(PosShortcutAction.Drawer));
            Assert.Equal("F9", shortcuts.KeyOf(PosShortcutAction.Payments));
        }
    }

    [Fact]
    public void A_stored_key_replaces_the_default_and_an_empty_one_leaves_the_action_without_key()
    {
        var shortcuts = PosShortcuts.Parse("Payments=f12;Drawer=");

        Assert.Equal("F12", shortcuts.KeyOf(PosShortcutAction.Payments));
        Assert.Null(shortcuts.KeyOf(PosShortcutAction.Drawer));
        Assert.Equal("F3", shortcuts.KeyOf(PosShortcutAction.Quantity));
        Assert.Equal(PosShortcutAction.Payments, shortcuts.ActionOf("F12"));
        Assert.Null(shortcuts.ActionOf("F8"));
        Assert.Null(shortcuts.ActionOf("F9"));
        Assert.Null(shortcuts.ActionOf("Enter"));
    }

    [Fact]
    public void What_is_stored_reads_back_the_same()
    {
        var keys = new Dictionary<PosShortcutAction, string?>
        {
            [PosShortcutAction.Payments] = "F1",
            [PosShortcutAction.Quantity] = null,
            [PosShortcutAction.Price] = "F3",
            [PosShortcutAction.Discount] = "F4",
            [PosShortcutAction.Customer] = "",
            [PosShortcutAction.Orders] = "F11",
            [PosShortcutAction.Drawer] = "F12"
        };

        var stored = PosShortcuts.Format(keys);
        var shortcuts = PosShortcuts.Parse(stored);

        Assert.Null(PosShortcuts.Validate(stored));
        Assert.All(keys, pair => Assert.Equal(string.IsNullOrEmpty(pair.Value) ? null : pair.Value, shortcuts.KeyOf(pair.Key)));
    }

    [Fact]
    public void Two_actions_with_the_same_key_are_refused_and_named()
    {
        var problem = PosShortcuts.Validate("Payments=F9;Quantity=F4;Price=F4");

        Assert.NotNull(problem);
        Assert.Equal(PosShortcutProblemKind.Duplicate, problem.Kind);
        Assert.Equal("F4", problem.Key);
        Assert.Equal(PosShortcutAction.Quantity, problem.Action);
        Assert.Equal(PosShortcutAction.Price, problem.Other);
        Assert.Contains("«Quantidade»", problem.Message);
        Assert.Contains("«Preço»", problem.Message);
        Assert.Contains("F4", problem.Message);
    }

    [Fact]
    public void A_key_that_repeats_the_default_of_an_action_left_out_is_refused()
        => Assert.Equal(PosShortcutProblemKind.Duplicate, PosShortcuts.Validate("Payments=F3")?.Kind);

    [Fact]
    public void Several_actions_may_have_no_key()
        => Assert.Null(PosShortcuts.Validate("Payments=;Quantity=;Price=;Discount=;Customer=;Orders=;Drawer="));

    [Fact]
    public void Exchanging_two_keys_is_accepted()
        => Assert.Null(PosShortcuts.Validate("Quantity=F4;Price=F3"));

    [Theory]
    [InlineData("Enter")]
    [InlineData("Return")]
    [InlineData("Escape")]
    [InlineData("Esc")]
    [InlineData("Up")]
    [InlineData("Down")]
    [InlineData("Left")]
    [InlineData("Right")]
    [InlineData("Tab")]
    // Opens the focused cell of the lines screen
    [InlineData("F2")]
    // Keys that write, or correct, what is being typed
    [InlineData("A")]
    [InlineData("D1")]
    [InlineData("NumPad1")]
    [InlineData("Space")]
    [InlineData("Add")]
    [InlineData("Delete")]
    [InlineData("Back")]
    public void Reserved_keys_are_refused(string key)
    {
        var problem = PosShortcuts.Validate($"Payments={key}");

        Assert.NotNull(problem);
        Assert.Equal(PosShortcutProblemKind.Reserved, problem.Kind);
        Assert.Equal(PosShortcutAction.Payments, problem.Action);
        Assert.Contains(key, problem.Message);
        Assert.Equal("F9", PosShortcuts.Parse($"Payments={key}").KeyOf(PosShortcutAction.Payments));
    }

    [Theory]
    [InlineData("Payments")]
    [InlineData("Refund=F9")]
    [InlineData("0=F9")]
    [InlineData("Payments=F9;Payments=F12")]
    public void Text_that_is_not_a_list_of_shortcuts_is_refused(string stored)
        => Assert.Equal(PosShortcutProblemKind.Invalid, PosShortcuts.Validate(stored)?.Kind);

    [Fact]
    public void A_repeated_key_already_stored_stays_only_with_one_action()
    {
        var shortcuts = PosShortcuts.Parse("Quantity=F4;Price=F4");

        var withKey = Enum.GetValues<PosShortcutAction>().Where(action => shortcuts.KeyOf(action) == "F4");
        Assert.Single(withKey);
    }

    /// <summary>A reader writes its code with the keys below, whatever the terminal configuration.</summary>
    [Fact]
    public void No_key_that_can_be_assigned_belongs_to_a_reading()
    {
        var scanner = new ScannerInputReader(200, [13], []);
        foreach (var name in PosShortcuts.AssignableKeys)
        {
            Assert.True(Enum.TryParse<Key>(name, out var key), name);
            Assert.False(scanner.TryHandleKey(key, KeyModifiers.None, out _), name);
        }
    }
}
