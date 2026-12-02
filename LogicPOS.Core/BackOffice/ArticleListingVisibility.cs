using LogicPOS.Domain.Entities;

namespace LogicPOS.Core.BackOffice;

/// <summary>
/// Article "desativado" is inactive (<see cref="Article.Disabled"/>).
/// A logically deleted row stays out of both the active list and the disabled list.
/// </summary>
public static class ArticleListingVisibility
{
    public static bool IsChecked(string? raw)
        => string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "sim", StringComparison.OrdinalIgnoreCase);

    public static void Apply(Article article, string? raw)
    {
        article.Disabled = IsChecked(raw);
        article.UpdatedAt = DateTime.Now;
    }

    public static bool Shows(bool isDeleted, bool disabled, string? mode)
    {
        if (isDeleted)
        {
            return false;
        }

        var status = string.IsNullOrWhiteSpace(mode) ? "Ativo" : mode;
        return status switch
        {
            "Inativo" => disabled,
            "Todos" => true,
            _ => disabled == false
        };
    }
}
