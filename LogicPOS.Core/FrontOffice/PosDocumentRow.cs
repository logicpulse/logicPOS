using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

public sealed class PosDocumentPage
{
    public IReadOnlyList<PosDocumentRow> Items { get; init; } = [];

    public int Page { get; init; } = 1;

    public int TotalPages { get; init; } = 1;

    public int TotalCount { get; init; }
}

public sealed class PosDocumentRow
{
    public Guid Id { get; init; }

    public DateTime DocumentDate { get; init; }

    public string DocumentDateText => LogicPOS.Core.UiDateTimeFormat.FormatShortDateTime(DocumentDate, seconds: true);

    public string Number { get; init; } = string.Empty;

    /// <summary>Document type acronym (FT, FS, GR, …).</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>Raw fiscal status code (N/A/F) before display mapping.</summary>
    public string StatusCode { get; init; } = string.Empty;

    public bool IsDraft { get; init; }

    public string Status { get; init; } = string.Empty;

    public string EntityName { get; init; } = string.Empty;

    public string TaxId { get; init; } = string.Empty;

    public decimal FinalTotal { get; init; }

    public string FinalTotalText => DocumentMoneyTotal.Format(FinalTotal);

    public decimal PaidAmount { get; init; }

    public string PaidAmountText => DocumentMoneyTotal.Format(PaidAmount);

    public decimal DebitAmount { get; init; }

    public string DebitAmountText => DocumentMoneyTotal.Format(DebitAmount);

    public string AssociatedDocuments { get; init; } = string.Empty;

    public bool CanEdit => Status == "Rascunho";

    public bool CanView => CanEdit == false;

    public string EditActionText => CanEdit ? "Editar" : "Ver";

    /// <summary>Only drafts may be removed; fiscal documents are cancelled, never deleted.</summary>
    public bool CanDelete => IsDraft || string.Equals(Status, "Rascunho", StringComparison.OrdinalIgnoreCase);

    /// <summary>Cancel / void is allowed for any document that is not already cancelled (including drafts).</summary>
    public bool CanCancel => string.Equals(Status, "Anulado", StringComparison.OrdinalIgnoreCase) == false;

    /// <summary>GTK: row may be used as Documento de origem (not draft/cancelled/invoiced; valid source type).</summary>
    public bool CanUseAsSource => PosDocumentRules.CanUseAsSourceDocument(
        ResolvedType,
        EffectiveStatusCode(),
        IsDraft || string.Equals(Status, "Rascunho", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Cloud list mappers may leave <see cref="Type"/> empty; document numbers are "FT A001/1".
    /// </summary>
    public string ResolvedType
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Type) == false)
            {
                return Type;
            }

            var token = Number.Trim().Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return token ?? string.Empty;
        }
    }

    private string EffectiveStatusCode()
    {
        if (string.IsNullOrWhiteSpace(StatusCode) == false)
        {
            return StatusCode;
        }

        return Status switch
        {
            "Normal" => "N",
            "Anulado" => "A",
            "Faturado" => "F",
            "Rascunho" => "Rascunho",
            _ => string.Empty
        };
    }
}
