using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.Finance;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Tests.Finance;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PAYLINK_TEST_SQLSERVER")))
        {
            Skip = "Set PAYLINK_TEST_SQLSERVER to run the SQL Server integration test.";
        }
    }
}

public sealed class SqlServerFinanceTests
{
    private sealed class Monitor : IOptionsMonitor<FinanceOptions>
    {
        public FinanceOptions CurrentValue { get; } = new();
        public FinanceOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<FinanceOptions, string?> listener) => null;
    }

    [SqlServerFact]
    public async Task Migrations_create_finance_and_payment_tables_and_concurrent_holds_preserve_balance()
    {
        var rootConnectionString = Environment.GetEnvironmentVariable("PAYLINK_TEST_SQLSERVER")!;
        var databaseName = $"PayLinkFinanceTests_{Guid.NewGuid():N}";
        var connectionString = new SqlConnectionStringBuilder(rootConnectionString)
        {
            InitialCatalog = databaseName
        }.ConnectionString;

        try
        {
            await DatabaseMigrator.MigrateAsync(
                connectionString,
                typeof(FinanceModule).Assembly,
                "finance",
                "PayLink.Api.Modules.Finance.Migrations.",
                NullLogger.Instance);

            await DatabaseMigrator.MigrateAsync(
                connectionString,
                typeof(FinanceModule).Assembly,
                "finance",
                "PayLink.Api.Modules.Finance.Migrations.",
                NullLogger.Instance);

            var financeOptions = new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(connectionString).Options;
            await using (var paymentDb = new PaymentDbContext(
                new DbContextOptionsBuilder<PaymentDbContext>().UseSqlServer(connectionString).Options))
            {
                await paymentDb.Database.MigrateAsync();
            }

            await using (var migrationConnection = new SqlConnection(connectionString))
            {
                await migrationConnection.OpenAsync();
                await using var migrationCommand = migrationConnection.CreateCommand();
                migrationCommand.CommandText = """
                    SELECT COUNT(*) FROM sys.tables
                    WHERE name IN (N'wallets', N'ledger_entries', N'holds', N'transactions', N'payments', N'audit_logs', N'fraud_payment_attempts')
                    """;
                Assert.Equal(7, Convert.ToInt32(await migrationCommand.ExecuteScalarAsync()));
            }

            var walletId = Guid.NewGuid();
            var customerId = Guid.NewGuid();
            await using (var db = new FinanceDbContext(financeOptions))
            {
                db.Wallets.AddRange(
                    new Wallet { Id = walletId, Type = WalletType.Customer },
                    new Wallet { Id = Wallet.PaylinkFeesId, Type = WalletType.PaylinkFees });
                db.Customers.Add(new Customer
                {
                    Id = customerId,
                    WalletId = walletId,
                    FullName = "SQL Finance Test",
                    Phone = $"9{Guid.NewGuid():N}"[..20],
                    VerificationLevel = VerificationLevel.Basic,
                    Status = AccountStatus.Active
                });
                await db.SaveChangesAsync();
            }

            await using (var db = new FinanceDbContext(financeOptions))
            {
                var wallet = new WalletService(db, new Monitor(), TimeProvider.System);
                await wallet
                    .TopUpAsync(walletId, 100m, "sql-seed");
            }

            await using (var db = new FinanceDbContext(financeOptions))
            {
                await new WalletService(db, new Monitor(), TimeProvider.System)
                    .TopUpAsync(walletId, 100m, "sql-seed");
            }

            var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
            {
                await using var db = new FinanceDbContext(financeOptions);
                var service = new WalletService(db, new Monitor(), TimeProvider.System);
                return await service.HoldAsync(new PayLink.Contracts.HoldRequest(
                    Guid.NewGuid(), customerId, 60m, 0m));
            }));

            Assert.Single(results, x => x.Success);
            await using var verify = new FinanceDbContext(financeOptions);
            var balance = await new WalletService(verify, new Monitor(), TimeProvider.System).GetBalanceAsync(walletId);
            Assert.Equal(new PayLink.Contracts.WalletBalance(40m, 60m), balance);

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM audit_logs";
            var ex = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(51000, ex.Number);
        }
        finally
        {
            var master = new SqlConnectionStringBuilder(rootConnectionString) { InitialCatalog = "master" };
            await using var connection = new SqlConnection(master.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"IF DB_ID(N'{databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]; END";
            await command.ExecuteNonQueryAsync();
        }
    }
}
