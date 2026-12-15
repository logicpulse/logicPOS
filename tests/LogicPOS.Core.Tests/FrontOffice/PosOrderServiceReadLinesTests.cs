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

    [Fact]
    public async Task Saved_lines_come_in_the_order_they_were_registered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"logicpos-order-lines-{Guid.NewGuid():N}.db");
        var orderId = Guid.NewGuid();
        var first = new DateTime(2026, 5, 4, 10, 0, 0);
        try
        {
            var services = new ServiceCollection();
            services.AddScoped(_ => OpenDatabase(path));
            await using var provider = services.BuildServiceProvider();
            await using (var scope = provider.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                await database.Database.MigrateAsync();
                var firstTicket = new Ticket { OrderId = orderId, TicketId = 1 };
                var secondTicket = new Ticket { OrderId = orderId, TicketId = 2 };
                database.AddRange(firstTicket, secondTicket);
                // Stored out of order, one at a time: the last registered goes in first
                await AddDetailAsync(database, secondTicket, "4", first.AddMinutes(5));
                await AddDetailAsync(database, firstTicket, "3", first.AddMilliseconds(2));
                await AddDetailAsync(database, firstTicket, "1", first);
                await AddDetailAsync(database, firstTicket, "2", first.AddMilliseconds(1));
                // Moved from another table: it was registered here last, whatever its age
                var movedTicket = new Ticket { OrderId = orderId, TicketId = 3 };
                database.Add(movedTicket);
                await AddDetailAsync(database, movedTicket, "5", first.AddHours(-1));
            }

            var orders = new PosOrderService(provider.GetRequiredService<IServiceScopeFactory>());

            var lines = await orders.ReadLinesAsync(orderId);

            Assert.Equal(["1", "2", "3", "4", "5"], lines.Select(line => line.Code));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private static async Task AddDetailAsync(LogicPOSDbContext database, Ticket ticket, string code, DateTime createdAt)
    {
        database.Add(new OrderDetail
        {
            TicketId = ticket.Id,
            ArticleId = Guid.NewGuid(),
            Code = code,
            Designation = code,
            Unit = "Un",
            Quantity = 1m,
            Price = 1m,
            CreatedAt = createdAt
        });
        await database.SaveChangesAsync();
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
