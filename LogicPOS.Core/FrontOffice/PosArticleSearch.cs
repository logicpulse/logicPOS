using System.Globalization;
using System.Text;

namespace LogicPOS.Core.FrontOffice;

public enum PosArticleSearchKind
{
    None,
    Single,
    Many
}

public sealed record PosArticleSearchResult(PosArticleSearchKind Kind, IReadOnlyList<PosArticle> Articles);

/// <summary>What the entry line of the lines screen finds for the typed text: exact code or barcode first, then the name.</summary>
public static class PosArticleSearch
{
    public static PosArticleSearchResult Find(PosCatalog catalog, string? text)
    {
        var exact = catalog.FindByCode(text);
        if (exact is not null)
        {
            return new PosArticleSearchResult(PosArticleSearchKind.Single, [exact]);
        }

        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new PosArticleSearchResult(PosArticleSearchKind.None, []);
        }

        var phrase = string.Join(' ', words);
        var found = catalog.Articles
            .Select(article => (Article: article, Name: Normalize(article.Designation), Alias: Normalize(article.Text)))
            .Where(item => words.All(word => item.Name.Contains(word, StringComparison.Ordinal) || item.Alias.Contains(word, StringComparison.Ordinal)))
            .OrderBy(item => item.Name.StartsWith(phrase, StringComparison.Ordinal) || item.Alias.StartsWith(phrase, StringComparison.Ordinal) ? 0 : 1)
            .Select(item => item.Article)
            .ToList();

        return new PosArticleSearchResult(
            found.Count switch
            {
                0 => PosArticleSearchKind.None,
                1 => PosArticleSearchKind.Single,
                _ => PosArticleSearchKind.Many
            },
            found);
    }

    /// <summary>What to offer while the text is being typed: part of a code, a barcode or a name, the closest first.</summary>
    public static IReadOnlyList<PosArticle> Suggest(PosCatalog catalog, string? text, int limit)
    {
        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return [];
        }

        var phrase = string.Join(' ', words);
        return catalog.Articles
            .Select(article => (
                Article: article,
                Code: Normalize(article.Code),
                Barcode: Normalize(article.Barcode),
                Name: Normalize(article.Designation),
                Alias: Normalize(article.Text)))
            .Where(item => item.Barcode.StartsWith(phrase, StringComparison.Ordinal)
                || words.All(word => item.Code.Contains(word, StringComparison.Ordinal)
                    || item.Name.Contains(word, StringComparison.Ordinal)
                    || item.Alias.Contains(word, StringComparison.Ordinal)))
            .OrderBy(item => item.Code == phrase || item.Barcode == phrase ? 0
                : item.Code.StartsWith(phrase, StringComparison.Ordinal) ? 1
                : item.Name.StartsWith(phrase, StringComparison.Ordinal) || item.Alias.StartsWith(phrase, StringComparison.Ordinal) ? 2
                : 3)
            .Take(limit)
            .Select(item => item.Article)
            .ToList();
    }

    /// <summary>Lower case, without accents, single spaces.</summary>
    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var character in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }
}
