using System.Globalization;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosShortcutCaptionsTests
{
    [Theory]
    [InlineData("pt-PT", "As ações «Quantidade» e «Preço» têm a mesma tecla: F4.", "A tecla Enter não pode ser atribuída à ação «Pagamentos».", "Os atalhos do ecrã de linhas não são válidos.")]
    [InlineData("en-US", "The actions “Quantity” and “Price” have the same key: F4.", "The key Enter cannot be assigned to the action “Payments”.", "The shortcuts of the lines screen are not valid.")]
    [InlineData("es-ES", "Las acciones «Cantidad» y «Precio» tienen la misma tecla: F4.", "La tecla Enter no se puede asignar a la acción «Pagos».", "Los accesos directos de la pantalla de líneas no son válidos.")]
    public void A_refusal_is_told_in_the_language_of_the_screen(string culture, string duplicate, string reserved, string invalid)
    {
        Assert.Equal(duplicate, Describe("Quantity=F4;Price=F4", culture));
        Assert.Equal(reserved, Describe("Payments=Enter", culture));
        Assert.Equal(invalid, Describe("F9", culture));
    }

    [Theory]
    [InlineData("pt-PT")]
    [InlineData("pt-AO")]
    [InlineData("pt-BR")]
    [InlineData("pt-MZ")]
    [InlineData("en-GB")]
    [InlineData("en-US")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    public void Every_culture_has_its_own_texts(string culture)
    {
        var english = culture.StartsWith("en", StringComparison.Ordinal);
        foreach (var keys in new[] { "Quantity=F4;Price=F4", "Payments=Enter", "F9" })
        {
            Assert.Equal(english, Describe(keys, culture) == Describe(keys, "en-US"));
        }
    }

    [Fact]
    public void Orders_are_called_tables_outside_retail()
    {
        var culture = CultureInfo.GetCultureInfo("pt-PT");

        Assert.Equal("Ordens", PosShortcutCaptions.Name(PosShortcutAction.Orders, retail: true, culture));
        Assert.Equal("Mesas", PosShortcutCaptions.Name(PosShortcutAction.Orders, retail: false, culture));
    }

    private static string Describe(string keys, string culture)
        => PosShortcutCaptions.Describe(PosShortcuts.Validate(keys)!, retail: true, CultureInfo.GetCultureInfo(culture));
}
