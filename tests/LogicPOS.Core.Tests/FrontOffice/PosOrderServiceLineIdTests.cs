using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.FrontOffice;

/// <summary>Two lines of one order with the same article and net price: only their VAT tells them apart.</summary>
public sealed class PosOrderServiceLineIdTests : IAsyncLifetime
{
    private static readonly Guid CoffeeId = Guid.NewGuid();
    private static readonly Guid OrderId = Guid.NewGuid();
    private static readonly Guid OtherOrderId = Guid.NewGuid();

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"logicpos-order-line-id-{Guid.NewGuid():N}.db");
    private ServiceProvider _provider = null!;
    private PosOrderService _orders = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => OpenDatabase(_path));
        _provider = services.BuildServiceProvider();
        _orders = new PosOrderService(_provider.GetRequiredService<IServiceScopeFactory>());
        await using var scope = _provider.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        await database.Database.MigrateAsync();
        Add(database, OrderId, 0m, 10m);
        Add(database, OtherOrderId, 23m);
        await database.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    public async Task Deleting_one_line_keeps_the_other(int deleted, int kept)
    {
        var line = await LineAsync(deleted);

        var reduced = await _orders.ReduceLineAsync(OrderId, CoffeeId, 1.00m, 2m, line);

        Assert.True(reduced.Succeeded, reduced.Error);
        Assert.Equal([((decimal)kept, 2m)], await LinesAsync());
    }

    [Fact]
    public async Task Two_paid_parts_of_the_second_line_never_reach_the_first()
    {
        var second = await LineAsync(10m);

        Assert.True((await _orders.ReduceLineAsync(OrderId, CoffeeId, 1.00m, 1m, second)).Succeeded);
        Assert.Equal([(0m, 2m), (10m, 1m)], await LinesAsync());
        Assert.True((await _orders.ReduceLineAsync(OrderId, CoffeeId, 1.00m, 1m, second)).Succeeded);
        Assert.Equal([(0m, 2m)], await LinesAsync());
    }

    [Fact]
    public async Task A_split_payment_leaves_the_rest_on_its_own_line()
    {
        var second = await LineAsync(10m);

        var reduced = await _orders.SetLineRemainingAsync(OrderId, CoffeeId, 1.00m, 2m, 0.5m, 1.00m, second);

        Assert.True(reduced.Succeeded, reduced.Error);
        Assert.Equal([(0m, 2m), (10m, 0.5m)], await LinesAsync());
    }

    [Fact]
    public async Task A_line_of_another_order_is_refused_and_nothing_changes()
    {
        var foreign = (await _orders.ReadLinesAsync(OtherOrderId)).Single().OrderLineId;

        Assert.False((await _orders.ReduceLineAsync(OrderId, CoffeeId, 1.00m, 2m, foreign)).Succeeded);
        Assert.False((await _orders.SetLineRemainingAsync(OrderId, CoffeeId, 1.00m, 2m, 0m, 1.00m, foreign)).Succeeded);

        Assert.Equal([(0m, 2m), (10m, 2m)], await LinesAsync());
        Assert.Single(await _orders.ReadLinesAsync(OtherOrderId));
    }

    [Fact]
    public async Task Without_the_line_the_quantity_still_comes_from_every_equal_line()
    {
        var reduced = await _orders.ReduceLineAsync(OrderId, CoffeeId, 1.00m, 3m);

        Assert.True(reduced.Succeeded, reduced.Error);
        Assert.Equal(1m, (await LinesAsync()).Sum(line => line.Quantity));
    }

    private async Task<Guid?> LineAsync(decimal vat)
    {
        var line = (await _orders.ReadLinesAsync(OrderId)).Single(item => item.VatPercentage == vat);
        Assert.NotNull(line.OrderLineId);
        return line.OrderLineId;
    }

    private async Task<IEnumerable<(decimal Vat, decimal Quantity)>> LinesAsync()
        => (await _orders.ReadLinesAsync(OrderId)).Select(line => (line.VatPercentage ?? -1m, line.Quantity)).ToList();

    private static void Add(LogicPOSDbContext database, Guid orderId, params decimal[] vats)
    {
        database.Add(new Order { Id = orderId, TableId = Guid.NewGuid() });
        var ticket = new Ticket { Id = Guid.NewGuid(), OrderId = orderId, TicketId = 1 };
        database.Add(ticket);
        for (var index = 0; index < vats.Length; index++)
        {
            database.Add(new OrderDetail
            {
                Id = Guid.NewGuid(),
                TicketId = ticket.Id,
                ArticleId = CoffeeId,
                Code = "CAFE",
                Designation = "Café",
                Unit = "Un",
                Quantity = 2m,
                Price = 1.00m,
                Vat = vats[index],
                CreatedAt = new DateTime(2026, 5, 4, 10, 0, index)
            });
        }
    }

    // The foreign keys are off: the test only needs the rows of the orders
    private static LogicPOSDbContext OpenDatabase(string path)
    {
        var options = new DbContextOptionsBuilder<LogicPOSDbContext>()
            .UseSqlite(
                $"Data Source={path};Foreign Keys=False",
                sqlite => sqlite.MigrationsAssembly("LogicPOS.Persistence.Migrators.SQLite"))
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
