using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosOrderServiceReadLinesTests
{
    [Fact]
    public async Task Saved_order_returns_the_article_code()
    {
        var path = Path.Combine(Path.GetTempPath(), $"logicpos-order-lines-{Guid.NewGuid():N}.db");
        var orderId = Guid.NewGuid();
        try
        {
            var services = new ServiceCollection();
            services.AddScoped(_ => OpenDatabase(path));
            await using var provider = services.BuildServiceProvider();
            await using (var scope = provider.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                await database.Database.MigrateAsync();
                var ticket = new Ticket { Id = Guid.NewGuid(), OrderId = orderId };
                database.Add(ticket);
                database.Add(new OrderDetail
                {
                    Id = Guid.NewGuid(),
                    TicketId = ticket.Id,
                    ArticleId = Guid.NewGuid(),
                    Code = "CAFE",
                    Designation = "Café",
                    Unit = "Un",
                    Quantity = 2m,
                    Price = 1m
                });
                await database.SaveChangesAsync();
            }

            var orders = new PosOrderService(provider.GetRequiredService<IServiceScopeFactory>());

            var line = Assert.Single(await orders.ReadLinesAsync(orderId));

            Assert.Equal("CAFE", line.Code);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    // Foreign keys are off so the test only needs the rows the order reading looks at
    private static LogicPOSDbContext OpenDatabase(string path)
    {
        var options = new DbContextOptionsBuilder<LogicPOSDbContext>()
            .UseSqlite($"Data Source={path};Foreign Keys=False", sqlite =>
                sqlite.MigrationsAssembly("LogicPOS.Persistence.Migrators.SQLite"))
            .Options;
        return new LogicPOSDbContext(options, new AuditingInterceptor(new NullAuditing()));
    }

    private sealed class NullAuditing : IAuditingInformationService
    {
        public Guid? GetUserId() => Guid.Empty;

        public Guid? GetTerminalId() => Guid.Empty;

        public void SetUser(Guid? userId)
        {
        }

        public void SetTerminal(Guid? terminalId)
        {
        }
    }
}
