using System.Data;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace MANAGERMENT_STUDENT_SIMS.Data;

/// <summary>
/// SQL Server access for the data kept in SimsDb (accounts, permissions, password resets, tuition, audit log).
/// Connection string: ConnectionStrings:SimsDb (appsettings.json), default LocalDB.
/// Errors are translated to the exceptions the app already handles for CSV storage:
///   unique/foreign-key violations -> InvalidOperationException (shown to the user as a message),
///   any other database failure    -> IOException ("could not save, try again").
/// </summary>
public sealed class SqlDatabase(IConfiguration configuration)
{
    public const string DefaultConnectionString =
        @"Server=(localdb)\MSSQLLocalDB;Database=SimsDb;Trusted_Connection=True;TrustServerCertificate=True";

    public string ConnectionString { get; } = configuration.GetConnectionString("SimsDb") is { Length: > 0 } value
        ? value : DefaultConnectionString;

    public async Task<SqlConnection> OpenAsync(CancellationToken token = default)
    {
        var connection = new SqlConnection(ConnectionString);
        try { await connection.OpenAsync(token); return connection; }
        catch (SqlException ex) { await connection.DisposeAsync(); throw Translate(ex); }
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<SqlDataReader, T> map, CancellationToken token = default,
        params SqlParameter[] parameters)
    {
        var rows = new List<T>();
        await foreach (var row in StreamAsync(sql, map, token, parameters)) rows.Add(row);
        return rows;
    }

    public async IAsyncEnumerable<T> StreamAsync<T>(string sql, Func<SqlDataReader, T> map,
        [EnumeratorCancellation] CancellationToken token = default, params SqlParameter[] parameters)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, sql, parameters);
        SqlDataReader reader;
        try { reader = await command.ExecuteReaderAsync(token); }
        catch (SqlException ex) { throw Translate(ex); }
        await using (reader)
        {
            while (true)
            {
                bool more;
                try { more = await reader.ReadAsync(token); }
                catch (SqlException ex) { throw Translate(ex); }
                if (!more) yield break;
                yield return map(reader);
            }
        }
    }

    public async Task<int> ExecuteAsync(string sql, CancellationToken token = default, params SqlParameter[] parameters)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, sql, parameters);
        try { return await command.ExecuteNonQueryAsync(token); }
        catch (SqlException ex) { throw Translate(ex); }
    }

    public async Task<object?> ScalarAsync(string sql, CancellationToken token = default, params SqlParameter[] parameters)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, sql, parameters);
        try { var value = await command.ExecuteScalarAsync(token); return value is DBNull ? null : value; }
        catch (SqlException ex) { throw Translate(ex); }
    }

    /// <summary>Runs several statements in one transaction (all or nothing).</summary>
    public async Task InTransactionAsync(Func<SqlConnection, SqlTransaction, Task> work, CancellationToken token = default)
    {
        await using var connection = await OpenAsync(token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            await work(connection, transaction);
            await transaction.CommitAsync(token);
        }
        catch (SqlException ex)
        {
            await SafeRollback(transaction);
            throw Translate(ex);
        }
        catch
        {
            await SafeRollback(transaction);
            throw;
        }
    }

    public static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql, params SqlParameter[] parameters)
    {
        var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 30 };
        command.Parameters.AddRange(parameters);
        return command;
    }

    public static SqlParameter P(string name, object? value) => new(name, value ?? DBNull.Value);
    public static SqlParameter P(string name, string? value) =>
        new(name, SqlDbType.NVarChar, value is { Length: > 4000 } ? -1 : 4000) { Value = value ?? string.Empty };

    public static string Str(SqlDataReader reader, int i) => reader.IsDBNull(i) ? string.Empty : reader.GetString(i);
    public static DateTime? Date(SqlDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetDateTime(i);

    public static Exception Translate(SqlException ex) => ex.Number switch
    {
        2601 or 2627 => new InvalidOperationException("This record already exists (duplicate value).", ex),
        547 => new InvalidOperationException("The change conflicts with related data and was not saved.", ex),
        _ => new IOException("The database could not be reached or the change could not be saved.", ex)
    };

    private static async Task SafeRollback(SqlTransaction transaction)
    {
        try { await transaction.RollbackAsync(); } catch (InvalidOperationException) { } catch (SqlException) { }
    }
}

/// <summary>
/// Prepares the database on startup by running Database/SimsDb.sql (the same script you can open in SSMS).
/// Two cases:
///   - the database already exists (a shared online database such as Azure SQL, or LocalDB after the first run):
///     the script runs inside it, without its CREATE DATABASE / USE statements (Azure SQL allows neither);
///   - LocalDB without the database yet: the script runs from master and creates it.
/// The script only creates what is missing and applies each data snapshot once, so running it on every start is safe.
/// </summary>
public sealed class SqlDatabaseInitializer(SqlDatabase database, IWebHostEnvironment environment, ILogger<SqlDatabaseInitializer> logger,
    IConfiguration configuration)
{
    public async Task InitializeAsync(CancellationToken token = default)
    {
        var path = Path.Combine(environment.ContentRootPath, "Database", "SimsDb.sql");
        if (!File.Exists(path)) throw new FileNotFoundException("Database script not found.", path);
        var builder = new SqlConnectionStringBuilder(database.ConnectionString);
        var name = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "SimsDb" : builder.InitialCatalog;
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_-]+$")) throw new InvalidOperationException("Invalid database name in ConnectionStrings:SimsDb.");
        var server = builder.DataSource;
        var isLocalDb = server.Contains("(localdb)", StringComparison.OrdinalIgnoreCase) || server.Contains("LOCALDB#", StringComparison.OrdinalIgnoreCase);
        // The script names the database SimsDb; another name in the connection string (a test copy, a shared database) is honoured.
        var script = Regex.Replace(await File.ReadAllTextAsync(path, token), @"\bSimsDb\b", name.Contains('-') ? $"[{name}]" : name);
        var batches = Regex.Split(script, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Where(x => !string.IsNullOrWhiteSpace(x)).ToList();

        try
        {
            if (await DatabaseExistsAsync(builder.ConnectionString, isLocalDb, token))
                await RunAsync(builder.ConnectionString, batches.Where(x => !IsServerLevel(x)), token);
            // LocalDB, or a private SQL Server container (GitHub Codespaces) that allows it with Database:CreateIfMissing.
            else if (isLocalDb || configuration.GetValue<bool>("Database:CreateIfMissing"))
                await RunAsync(new SqlConnectionStringBuilder(builder.ConnectionString) { InitialCatalog = "master" }.ConnectionString, batches, token);
            else
            {
                logger.LogError("The shared database {Database} does not exist on {Server}. Create it first (for Azure SQL: in the Azure portal), " +
                    "then press F5 again: the app creates the tables and loads the data itself.", name, server);
                throw new InvalidOperationException($"Database {name} does not exist on {server}.");
            }
        }
        catch (SqlException ex)
        {
            // Error 50/-1/2/53/10061 = the server could not be reached; 18456 = wrong user/password; else = a problem in SimsDb.sql.
            if (ex.Number is -1 or 2 or 50 or 53 or 10061 && isLocalDb)
                logger.LogError(ex, "SQL Server LocalDB could not be reached, so the app cannot start. Fix: open PowerShell and run " +
                    "\"SqlLocalDB start MSSQLLocalDB\" (if that fails: \"SqlLocalDB stop MSSQLLocalDB\" then start again). " +
                    "If SqlLocalDB is not found, install the Visual Studio workload \"ASP.NET and web development\" or SQL Server Express LocalDB.");
            else if (ex.Number is -1 or 2 or 53 or 10060 or 10061 or 40615 or 40532)
                logger.LogError(ex, "The shared SQL Server {Server} could not be reached. Check your internet connection and that your IP address " +
                    "is allowed in the server firewall (Azure portal > SQL server > Networking). To use the local database instead, run " +
                    "Setup-SharedDatabase.ps1 -UseLocal.", server);
            else if (ex.Number == 18456)
                logger.LogError(ex, "Sign-in to SQL Server {Server} was refused: wrong user name or password. Run Setup-SharedDatabase.ps1 again.", server);
            else
                logger.LogError(ex, "Database/SimsDb.sql failed while preparing database {Database} (SQL error {Number}, line {Line}). " +
                    "Check the script for a typing mistake, or restore it from git.", name, ex.Number, ex.LineNumber);
            throw;
        }
        logger.LogInformation("SQL Server database {Database} on {Server} is ready.", name, isLocalDb ? "LocalDB" : server);
    }

    /// <summary>CREATE DATABASE / USE only make sense when the script itself creates the database (LocalDB first run).</summary>
    private static bool IsServerLevel(string batch) =>
        Regex.IsMatch(batch, @"\bCREATE\s+DATABASE\b", RegexOptions.IgnoreCase)
        || Regex.IsMatch(batch.Trim(), @"^USE\s+\S+\s*;?$", RegexOptions.IgnoreCase);

    private static async Task<bool> DatabaseExistsAsync(string connectionString, bool isLocalDb, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        try { await connection.OpenAsync(token); return true; }
        // 4060 = cannot open the requested database; LocalDB also reports a missing database as 18456 for Windows sign-in.
        catch (SqlException ex) when (ex.Number == 4060 || (isLocalDb && ex.Number == 18456)) { SqlConnection.ClearPool(connection); return false; }
    }

    private async Task RunAsync(string connectionString, IEnumerable<string> batches, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        // PRINT output of the script (e.g. whether the data snapshot was applied) goes to the app log.
        connection.InfoMessage += (_, e) =>
        {
            if (!e.Message.Contains("snapshot", StringComparison.OrdinalIgnoreCase)) return;
            if (e.Message.Contains("not applied", StringComparison.OrdinalIgnoreCase)) logger.LogWarning("{Message}", e.Message);
            else logger.LogInformation("{Message}", e.Message);
        };
        await connection.OpenAsync(token);
        foreach (var batch in batches)
        {
            await using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
            await command.ExecuteNonQueryAsync(token);
        }
    }
}
