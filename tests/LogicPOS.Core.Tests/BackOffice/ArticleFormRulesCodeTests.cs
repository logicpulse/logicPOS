using LogicPOS.Core.BackOffice;

namespace LogicPOS.Core.Tests.BackOffice;

public class ArticleFormRulesCodeTests
{
    [Fact]
    public void New_article_accepts_a_blank_locked_code()
    {
        var missing = Article();
        missing.Remove("Code");
        var blank = Article();
        blank["Code"] = "";

        Assert.Null(ArticleFormRules.Validate(missing, vatRequiresExemption: false, articleId: null));
        Assert.Null(ArticleFormRules.Validate(blank, vatRequiresExemption: false, articleId: null));
    }

    [Fact]
    public void Existing_article_still_requires_its_code()
    {
        var cleared = Article();
        cleared["Code"] = " ";
        var kept = Article();

        Assert.Equal(
            "Indique o código.",
            ArticleFormRules.Validate(cleared, vatRequiresExemption: false, Guid.NewGuid()));
        Assert.Null(ArticleFormRules.Validate(kept, vatRequiresExemption: false, Guid.NewGuid()));
    }

    private static Dictionary<string, string> Article() => new()
    {
        ["Code"] = "A1",
        ["Designation"] = "Artigo teste",
        ["SubfamilyId"] = Guid.NewGuid().ToString(),
        ["TypeId"] = Guid.NewGuid().ToString(),
        ["ClassId"] = Guid.NewGuid().ToString(),
        ["MeasurementUnitId"] = Guid.NewGuid().ToString(),
        ["SizeUnitId"] = Guid.NewGuid().ToString(),
        ["VatDirectSellingId"] = Guid.NewGuid().ToString(),
        ["VatOnTableId"] = Guid.NewGuid().ToString(),
        ["Price1"] = "1"
    };
}
