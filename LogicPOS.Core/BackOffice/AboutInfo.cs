namespace LogicPOS.Core.BackOffice;

/// <summary>Figures shown on the BackOffice About dialog. Client id and API version are set only in cloud mode.</summary>
public sealed record AboutInfo
{
    public int Users { get; init; }

    public int Logins { get; init; }

    public int Terminals { get; init; }

    public int SmsAcquired { get; init; }

    public int SmsSent { get; init; }

    public int SmsAvailable { get; init; }

    public bool ElectronicInvoicing { get; init; }

    public bool StockManagement { get; init; }

    public string HardwareId { get; init; } = "—";

    /// <summary>Cloud client id. Null outside cloud mode.</summary>
    public string? ClientId { get; init; }

    /// <summary>Deployed API version. Null outside cloud mode.</summary>
    public string? ApiVersion { get; init; }
}

public interface IAboutInfoProvider
{
    Task<AboutInfo> LoadAsync(CancellationToken cancellationToken = default);
}
