using LogicPOS.Core.BackOffice;
using LogicPOS.Domain.Entities;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class ArticleListingVisibilityTests
{
    [Fact]
    public void Disable_sets_inactive_and_leaves_logical_delete_unset()
    {
        var article = new Article();

        ArticleListingVisibility.Apply(article, "true");

        Assert.True(article.Disabled);
        Assert.False(article.IsDeleted);
        Assert.Equal(default, article.DeletedAt);
    }

    [Fact]
    public void Enable_clears_inactive_and_returns_the_row_to_the_active_list()
    {
        var article = new Article { Disabled = true };

        ArticleListingVisibility.Apply(article, "false");

        Assert.False(article.Disabled);
        Assert.False(article.IsDeleted);
        Assert.True(ArticleListingVisibility.Shows(article.IsDeleted, article.Disabled, "Ativo"));
        Assert.False(ArticleListingVisibility.Shows(article.IsDeleted, article.Disabled, "Inativo"));
    }

    [Theory]
    [InlineData(false, false, "Ativo", true)]
    [InlineData(false, true, "Ativo", false)]
    [InlineData(false, true, "Inativo", true)]
    [InlineData(false, false, "Inativo", false)]
    [InlineData(true, false, "Inativo", false)]
    [InlineData(true, true, "Inativo", false)]
    [InlineData(true, true, "Todos", false)]
    [InlineData(false, true, "Todos", true)]
    [InlineData(false, false, null, true)]
    [InlineData(true, false, "Ativo", false)]
    public void Disabled_view_lists_inactive_rows_only(bool isDeleted, bool disabled, string? mode, bool visible)
    {
        Assert.Equal(visible, ArticleListingVisibility.Shows(isDeleted, disabled, mode));
    }
}
