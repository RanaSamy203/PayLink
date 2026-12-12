using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace PayLink.Infrastructure.Persistence;

/// <summary>
/// Applies the SQL migration scripts that are embedded in an assembly (the scripts are stored in the repository).
/// Each script runs once, in file-name order, inside a transaction. The applied scripts are listed in schema_migrations.
/// A SQL Server application lock makes it safe when several services start at the same time.
/// </summary>
public static class DatabaseMigrator
{
    public static async Task MigrateAsync(
        string connectionString,
        Assembly assembly,
        string module,
        string resourcePrefix,
        ILogger logger,
        CancellationToken ct = default)
    {
        await EnsureDatabaseAsync(connectionString, logger, ct);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);

        await ExecuteAsync(connection, null, """
            DECLARE @result INT;
            EXEC @result = sp_getapplock @Resource = N'paylink-migrations', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 60000;
            IF @result < 0 THROW 50000, 'Could not get the migration lock.', 1;
            """, ct);

        try
        {
            await ExecuteAsync(connection, null, """
                IF OBJECT_ID(N'schema_migrations', N'U') IS NULL
                CREATE TABLE schema_migrations (
                    module VARCHAR(100) NOT NULL,
                    script VARCHAR(200) NOT NULL,
                    applied_at DATETIME2 NOT NULL CONSTRAINT df_schema_migrations_applied_at DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT pk_schema_migrations PRIMARY KEY (module, script)
                );
                """, ct);

            var scripts = assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(resourcePrefix, StringComparison.Ordinal)
                    && name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            foreach (var resource in scripts)
            {
                var scriptName = resource[resourcePrefix.Length..];
                if (await IsAppliedAsync(connection, module, scriptName, ct))
                {
                    continue;
                }

                await using var stream = assembly.GetManifestResourceStream(resource)
                    ?? throw new InvalidOperationException($"Migration script {resource} was not found.");
                using var reader = new StreamReader(stream);
                var sql = await reader.ReadToEndAsync(ct);

                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
                await ExecuteAsync(connection, transaction, sql, ct);
                await using (var record = connection.CreateCommand())
                {
                    record.Transaction = transaction;
                    record.CommandText = "INSERT INTO schema_migrations (module, script) VALUES (@module, @script)";
                    record.Parameters.AddWithValue("@module", module);
                    record.Parameters.AddWithValue("@script", scriptName);
                    await record.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
                logger.LogInformation("Applied migration {Module}/{Script}", module, scriptName);
            }
        }
        finally
        {
            await ExecuteAsync(connection, null, "EXEC sp_releaseapplock @Resource = N'paylink-migrations', @LockOwner = 'Session';", ct);
        }
    }

    /// <summary>Creates the database if it does not exist yet. Retries while SQL Server is still starting.</summary>
    public static async Task EnsureDatabaseAsync(string connectionString, ILogger logger, CancellationToken ct = default)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database))
        {
            return;
        }

        builder.InitialCatalog = "master";

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(builder.ConnectionString);
                await connection.OpenAsync(ct);
                await using var command = connection.CreateCommand();
                command.CommandText = "IF DB_ID(@db) IS NULL EXEC('CREATE DATABASE [' + @db + ']')";
                command.Parameters.AddWithValue("@db", database);
                await command.ExecuteNonQueryAsync(ct);
                return;
            }
            catch (SqlException ex) when (attempt < 30)
            {
                logger.LogWarning("Database server is not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    private static async Task<bool> IsAppliedAsync(SqlConnection connection, string module, string script, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM schema_migrations WHERE module = @module AND script = @script";
        command.Parameters.AddWithValue("@module", module);
        command.Parameters.AddWithValue("@script", script);
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) > 0;
    }

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync(ct);
    }
}
