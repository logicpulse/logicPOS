using LogicPOS.Core.Licensing;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.BackOffice;

/// <summary>Local database counts. Paid modules and cloud identity stay with the host providers.</summary>
public sealed class LocalAboutInfoProvider : IAboutInfoProvider
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILicenseModule _license;

    public LocalAboutInfoProvider(IServiceScopeFactory scopes, ILicenseModule license)
    {
        _scopes = scopes;
        _license = license;
    }

    public async Task<AboutInfo> LoadAsync(CancellationToken cancellationToken = default)
    {
        var (users, terminals) = await CountDirectoryAsync(_scopes, cancellationToken).ConfigureAwait(false);
        var hardware = _license.HardwareId;
        return new AboutInfo
        {
            Users = users,
            Terminals = terminals,
            HardwareId = string.IsNullOrWhiteSpace(hardware) ? "—" : hardware
        };
    }

    public static async Task<(int Users, int Terminals)> CountDirectoryAsync(
        IServiceScopeFactory scopes,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var database = scope.ServiceProvider.GetService<LogicPOSDbContext>();
            if (database is null)
            {
                return (0, 0);
            }

            var users = await database.Users.CountAsync(user => user.IsDeleted == false, cancellationToken)
                .ConfigureAwait(false);
            var terminals = await database.Terminals.CountAsync(terminal => terminal.IsDeleted == false, cancellationToken)
                .ConfigureAwait(false);
            return (users, terminals);
        }
        catch
        {
            return (0, 0);
        }
    }
}
