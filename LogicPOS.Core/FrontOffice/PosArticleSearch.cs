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
