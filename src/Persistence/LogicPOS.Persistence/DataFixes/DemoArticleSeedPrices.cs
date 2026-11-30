using System.Globalization;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.ValueObjects;
using LogicPOS.Persistence.Database;

namespace LogicPOS.Persistence.DataFixes;

/// <summary>
/// Gives a positive net price to restaurant/cafe demo articles that were seeded at 0.
/// Only rows still at zero, created by the seed user on the seed day, and not open-price (PVPVariable).
/// </summary>
public static class DemoArticleSeedPrices
{
    public static readonly Guid SeedAuthorId = Guid.Parse("090c5684-52ba-4d7a-8bc3-a00320ef503d");

    public static readonly DateTime SeedDayStart = new(2014, 2, 28, 0, 0, 0, DateTimeKind.Unspecified);

    public static readonly DateTime SeedDayEnd = SeedDayStart.AddDays(1);

    public static bool IsZeroPriceDemo(Article article)
    {
        if (article.CreatedBy != SeedAuthorId || article.PVPVariable)
            return false;

        if (article.CreatedAt < SeedDayStart || article.CreatedAt >= SeedDayEnd)
            return false;

        return IsUnset(article.Price1)
            && IsUnset(article.Price2)
            && IsUnset(article.Price3)
            && IsUnset(article.Price4)
            && IsUnset(article.Price5);
    }

    public static decimal PriceFor(Article article)
    {
        var basis = 1;
        if (int.TryParse(article.Code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) && code != 0)
            basis = Math.Abs(code);
        else if (article.Order > 0)
            basis = (int)(article.Order % int.MaxValue);

        var price = 0.80m + (basis % 80) * 0.15m;
        return decimal.Round(price, 2, MidpointRounding.AwayFromZero);
    }

    public static void Assign(Article article)
    {
        var price = PriceFor(article);
        article.Price1 = Set(article.Price1, price);
        article.Price2 = Set(article.Price2, price);
        article.Price3 = Set(article.Price3, price);
        article.Price4 = Set(article.Price4, price);
        article.Price5 = Set(article.Price5, price);
    }

    public static int Apply(LogicPOSDbContext database)
    {
        ArgumentNullException.ThrowIfNull(database);

        var candidates = database.Articles
            .Where(a => a.CreatedBy == SeedAuthorId
                && a.CreatedAt >= SeedDayStart
                && a.CreatedAt < SeedDayEnd
                && a.PVPVariable == false
                && a.Price1.Value == 0
                && a.Price2.Value == 0
                && a.Price3.Value == 0
                && a.Price4.Value == 0
                && a.Price5.Value == 0)
            .ToList();

        var changed = 0;
        foreach (var article in candidates)
        {
            if (!IsZeroPriceDemo(article))
                continue;

            Assign(article);
            changed++;
        }

        if (changed > 0)
            database.SaveChanges();

        return changed;
    }

    private static bool IsUnset(ArticlePrice? price) =>
        price is null || (price.Value == 0m && price.PromotionValue == 0m);

    private static ArticlePrice Set(ArticlePrice? slot, decimal price)
    {
        slot ??= new ArticlePrice();
        slot.Value = price;
        return slot;
    }
}
