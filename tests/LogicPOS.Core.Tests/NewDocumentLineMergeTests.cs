using LogicPOS.App.Views;

namespace LogicPOS.Core.Tests;

public sealed class NewDocumentLineMergeTests
{
    private static readonly Guid ArticleId = Guid.Parse("10000000-0000-0000-0000-000000000010");

    [Fact]
    public void Same_article_without_serial_or_notes_accumulates()
    {
        Assert.True(NewDocumentWindow.CanAccumulateInto(ArticleId, null, null, ArticleId));
        Assert.True(NewDocumentWindow.CanAccumulateInto(ArticleId, "", "  ", ArticleId));
    }

    [Fact]
    public void Line_with_notes_keeps_the_new_article_on_its_own_line()
    {
        Assert.False(NewDocumentWindow.CanAccumulateInto(ArticleId, null, "teste", ArticleId));
    }

    [Fact]
    public void Line_with_serial_number_never_accumulates()
    {
        Assert.False(NewDocumentWindow.CanAccumulateInto(ArticleId, "SN-1", null, ArticleId));
    }

    [Fact]
    public void Different_article_never_accumulates()
    {
        Assert.False(NewDocumentWindow.CanAccumulateInto(ArticleId, null, null, Guid.NewGuid()));
    }
}
