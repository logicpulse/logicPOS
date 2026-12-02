using LogicPOS.Core;

namespace LogicPOS.Core.Tests;

[Collection(UiCultureCollection.Name)]
public sealed class UiCaptionTests
{
    [Fact]
    public void Display_translates_known_captions_in_english()
    {
        var previous = Capture();
        try
        {
            UiCulture.SetCachedForTests("en-US");
            Assert.Equal("Save", UiCaption.Display("Guardar"));
            Assert.Equal("Customer", UiCaption.Display("Cliente"));
            Assert.Equal("2 of 5 required steps completed", UiCaption.Display("2 de 5 passos obrigatórios concluídos"));
            Assert.Equal("Recommended next step: Save", UiCaption.Display("Próximo passo recomendado: Guardar"));
            Assert.Equal("Unit price", UiCaption.Display("Unit price"));
        }
        finally
        {
            Restore(previous);
        }
    }

    [Fact]
    public void Display_uses_the_same_english_for_en_GB()
    {
        var previous = Capture();
        try
        {
            UiCulture.SetCachedForTests("en-GB");
            Assert.Equal("Save", UiCaption.Display("Guardar"));
        }
        finally
        {
            Restore(previous);
        }
    }

    [Fact]
    public void Save_backup_session_and_cash_texts_follow_culture()
    {
        var previous = Capture();
        try
        {
            UiCulture.SetCachedForTests("en-US");
            Assert.Equal("en-US", UiCulture.LanguageSetting("pt-PT"));
            Assert.Equal("Settings saved successfully.", UiCaption.Display("Parâmetros gravados com sucesso."));
            Assert.Equal("Record saved.", UiCaption.Display("Registo gravado."));
            Assert.Equal("Could not create the backup (.bak): disk full", UiCaption.Display("Não foi possível criar a cópia de segurança (.bak): disk full"));
            Assert.Equal("Backup created at C:\\bak", UiCaption.Display("Backup criado em C:\\bak"));
            Assert.Equal("Work sessions", UiCaption.Display("Sessões de Trabalho"));
            Assert.Equal("Session opened.", UiCaption.Display("Sessão aberta."));
            Assert.Equal("Close the terminal session before closing the day.", UiCaption.Display("Feche a sessão do terminal antes de fechar o dia."));
            Assert.Equal("Cash drawer in", UiCaption.Display("Entrada caixa"));
            Assert.Equal("Cash drawer entry", UiCaption.Display("Entrada de caixa"));

            UiCulture.SetCachedForTests("pt-PT");
            Assert.Equal("pt-PT", UiCulture.LanguageSetting("en-US"));
            Assert.Equal("Parâmetros gravados com sucesso.", UiCaption.ForUi("Parâmetros gravados com sucesso."));
            Assert.Equal("Registo gravado.", UiCaption.ForUi("Registo gravado."));
            Assert.Equal("Não foi possível criar a cópia de segurança (.bak): disk full", UiCaption.ForUi("Não foi possível criar a cópia de segurança (.bak): disk full"));
            Assert.Equal("Backup criado em C:\\bak", UiCaption.ForUi("Backup criado em C:\\bak"));
            Assert.Equal("Sessões de Trabalho", UiCaption.ForUi("Sessões de Trabalho"));
            Assert.Equal("Sessão aberta.", UiCaption.ForUi("Sessão aberta."));
            Assert.Equal("Feche a sessão do terminal antes de fechar o dia.", UiCaption.ForUi("Feche a sessão do terminal antes de fechar o dia."));
            Assert.Equal("Entrada caixa", UiCaption.ForUi("Entrada caixa"));
            Assert.Equal("Entrada de caixa", UiCaption.ForUi("Entrada de caixa"));
            Assert.Equal("Parâmetros gravados com sucesso.", UiCaption.Revert("Settings saved successfully."));
            Assert.Equal("Não foi possível criar a cópia de segurança (.bak): disk full", UiCaption.Revert("Could not create the backup (.bak): disk full"));
        }
        finally
        {
            Restore(previous);
        }
    }

    [Fact]
    public void Display_keeps_portuguese_outside_english_and_restores_it()
    {
        var previous = Capture();
        try
        {
            UiCulture.SetCachedForTests("pt-PT");
            Assert.Equal("Guardar", UiCaption.Display("Guardar"));
            Assert.Equal("Save", UiCaption.Display("Save"));
            Assert.Equal("Guardar", UiCaption.Revert("Save"));
            Assert.Equal("Moçambique", UiCaption.Display("Moçambique"));

            UiCulture.SetCachedForTests("fr-FR");
            Assert.Equal("Guardar", UiCaption.Display("Guardar"));
            Assert.Equal("Documents", UiCaption.Display("Documents"));
            Assert.Equal("Documentos", UiCaption.Revert("Documents"));
        }
        finally
        {
            Restore(previous);
        }
    }

    private static string Capture() => UiCulture.Read(null);

    private static void Restore(string previous)
    {
        UiCulture.SetCachedForTests(previous);
    }
}
