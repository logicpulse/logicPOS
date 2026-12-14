using LogicPOS.Domain.Results;

namespace LogicPOS.Application.Features.System.Licensing;

public interface ILicenseSessionService
{
    Task<Result<Guid>> TryClaimAsync(
        Guid userId,
        string clientKind,
        Guid? terminalId,
        int allowedDevices,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Points an already granted seat at another user. A quick switch on a device
    /// that already signed in does not open a second seat.
    /// </summary>
    Task<Result<Guid>> TryReassignAsync(
        Guid sessionKey,
        Guid userId,
        Guid? terminalId,
        CancellationToken cancellationToken = default);

    Task<Result> HeartbeatAsync(Guid sessionKey, CancellationToken cancellationToken = default);

    Task ReleaseAsync(Guid sessionKey, CancellationToken cancellationToken = default);
}