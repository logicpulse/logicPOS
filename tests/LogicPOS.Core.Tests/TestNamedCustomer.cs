using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests;

/// <summary>
/// FT invoices cannot be issued to the final consumer, so fixtures that issue FT use a named customer
/// cloned from the seeded final consumer.
/// </summary>
internal static class TestNamedCustomer
{
    public static async Task<Guid> CreateAsync(IServiceProvider services)
    {
        var finalConsumer = await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync(CancellationToken.None);
        Assert.NotNull(finalConsumer);

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var source = await database.Customers.AsNoTracking().SingleAsync(item => item.Id == finalConsumer.Id);
        var now = DateTime.Now;
        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            Order = source.Order + 1000,
            Code = "TST-NAMED",
            Name = "Cliente Teste",
            FiscalNumber = "123456789",
            CountryId = source.CountryId,
            CustomerTypeId = source.CustomerTypeId,
            PriceTypeId = source.PriceTypeId,
            Discount = 0,
            CreatedAt = now,
            UpdatedAt = now
        };
        database.Customers.Add(customer);
        await database.SaveChangesAsync();
        return customer.Id;
    }
}
