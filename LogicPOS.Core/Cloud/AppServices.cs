using LogicPOS.Domain.Enums;

namespace LogicPOS.Core.Authentication;

public interface ILoginService
{
    Task<IReadOnlyList<UserOption>> GetUsersAsync(CancellationToken cancellationToken = default);

    Task<string?> GetFirstTerminalNameAsync(CancellationToken cancellationToken = default);

    Task<Guid?> GetFirstTerminalIdAsync(CancellationToken cancellationToken = default);

    /// <summary>Sale screen chosen for this terminal. Tiles when the source does not say.</summary>
    Task<FrontOfficeScreen> GetFrontOfficeScreenAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(FrontOfficeScreen.Tiles);

    Task<TerminalLookup> LookupTerminalAsync(CancellationToken cancellationToken = default);

    void RememberTerminal(Guid terminalId, string name);

    Task<LoginAttemptResult> ClaimTerminalAsync(Guid terminalId, CancellationToken cancellationToken = default);

    Task<LoginAttemptResult> SignInAsync(Guid userId, string pin, CancellationToken cancellationToken = default);

    /// <summary>Checks the PIN of an already signed-in user. Does not change the session.</summary>
    Task<LoginAttemptResult> VerifyPinAsync(Guid userId, string pin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Best-effort release of cloud licence seats (no-op in the local edition).
    /// </summary>
    Task SignOutAsync(CancellationToken cancellationToken = default);

    Task<LoginAttemptResult> ReplaceDefaultPinAsync(Guid userId, string newPin, string? oldPin = null, CancellationToken cancellationToken = default);
}
