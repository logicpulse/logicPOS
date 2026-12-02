using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Errors;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.BackOffice;

[Collection(AppCompositionCollection.Name)]
public sealed class PrinterDesignationRulesTests
{
    [Fact]
    public void Resolve_keeps_the_designation_the_user_typed()
    {
        Assert.Equal(
            "Sala",
            PrinterDesignationRules.Resolve("  Sala  ", "Microsoft Print to PDF"));
    }

    [Fact]
    public void Windows_printer_already_used_is_not_a_designation_conflict()
    {
        var existing = new[] { "Microsoft Print to PDF" };

        Assert.False(PrinterDesignationRules.IsDuplicateDesignation("Sala", existing));
        Assert.Equal(
            Error.DesignationExistsError.Message,
            PrinterDesignationRules.ConflictMessage("Microsoft Print to PDF", existing));
    }

    [Fact]
    public async Task Novo_saves_another_printer_that_shares_the_windows_name()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-gh24-printer-");
        try
        {
            Configure(root);
            var services = AppComposition.Services!;
            var typeId = Guid.NewGuid();
            var existingId = Guid.NewGuid();
            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                database.PrinterTypes.Add(new PrinterType
                {
                    Id = typeId,
                    Code = "1",
                    Order = 1,
                    Designation = "Windows",
                    Token = "GENERIC_PRINTER_WINDOWS",
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now
                });
                database.Printers.Add(new Printer
                {
                    Id = existingId,
                    Code = "1",
                    Order = 1,
                    Designation = "Microsoft Print to PDF",
                    NetworkName = "Microsoft Print to PDF",
                    TypeId = typeId,
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now
                });
                await database.SaveChangesAsync();
            }

            var listing = services.GetRequiredService<IBackOfficeListingService>();
            var created = await listing.SaveAsync("Impressoras", null, new Dictionary<string, string>
            {
                ["Designation"] = "Sala",
                ["NetworkName"] = "Microsoft Print to PDF",
                ["TypeId"] = typeId.ToString()
            });

            Assert.True(created.Succeeded, created.Error);
            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                var existing = await database.Printers.SingleAsync(item => item.Id == existingId);
                var added = await database.Printers.SingleAsync(item => item.Id == created.Id);
                Assert.Equal("Microsoft Print to PDF", existing.Designation);
                Assert.Equal("Microsoft Print to PDF", existing.NetworkName);
                Assert.Equal("Sala", added.Designation);
                Assert.Equal("Microsoft Print to PDF", added.NetworkName);
            }

            var duplicate = await listing.SaveAsync("Impressoras", null, new Dictionary<string, string>
            {
                ["Designation"] = "Sala",
                ["NetworkName"] = "Microsoft Print to PDF",
                ["TypeId"] = typeId.ToString()
            });

            Assert.False(duplicate.Succeeded);
            Assert.Equal(Error.DesignationExistsError.Message, duplicate.Error);
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void Configure(DirectoryInfo root)
    {
        var databasePath = Path.Combine(root.FullName, "logicpos.db");
        File.WriteAllText(
            Path.Combine(root.FullName, "appsettings.json"),
            $$"""
            {
              "Culture": "pt-PT",
              "DatabaseSettings": {
                "DatabaseType": "Sqlite",
                "ConnectionString": "Data Source={{databasePath.Replace("\\", "\\\\")}}",
                "UseCloud": false,
                "UseSeed": false,
                "Module": "cafe"
              }
            }
            """);

        AppComposition.Configure(root.FullName);
        Assert.Null(AppComposition.StartupError);
        Assert.NotNull(AppComposition.Services);
    }

    private static void Cleanup(DirectoryInfo root)
    {
        SqliteConnection.ClearAllPools();
        AppLogging.CloseAndFlush();
        if (root.Exists)
        {
            try
            {
                root.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
