using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Data;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.Data.SqlClient;
using static MANAGERMENT_STUDENT_SIMS.Data.SqlDatabase;

namespace MANAGERMENT_STUDENT_SIMS.Repositories;

// SQL Server implementations of the storage interfaces for data that lives in SimsDb.
// Services and controllers use the same interfaces as before, so none of them changed.

public interface IUserRepository
{
    Task<User?> FindByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<User>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(User user, CancellationToken cancellationToken = default);
    Task UpdateAsync(User user, CancellationToken cancellationToken = default);
    Task DeleteAsync(int id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Accounts live in two tables: dbo.UserTeacher (Teacher and Admin) and dbo.UserStudent (Student).
/// Reads go through dbo.vw_AllUsers (both tables). Id and Username are unique across both tables: checked here,
/// inside one serializable transaction, before every insert or update.
/// </summary>
public sealed class SqlUserRepository(SqlDatabase db) : IUserRepository
{
    private const string Columns = "Id, Username, FullName, Email, PasswordHash, Role, DepartmentName, Status, LastLogin, RelatedEntityId";
    private const string Values = "@id, @u, @n, @e, @h, @r, @d, @s, @l, @rel";
    public const string TeacherTable = "dbo.UserTeacher";
    public const string StudentTable = "dbo.UserStudent";

    /// <summary>Students go to dbo.UserStudent; Teacher, Admin (and any other role, which the table then rejects) to dbo.UserTeacher.</summary>
    public static string TableFor(string role) => role == "Student" ? StudentTable : TeacherTable;

    public async Task<User?> FindByUsernameAsync(string username, CancellationToken token = default) =>
        (await db.QueryAsync($"SELECT {Columns} FROM dbo.vw_AllUsers WHERE Username = @u", Map, token, P("@u", username?.Trim()))).FirstOrDefault();

    public async Task<IReadOnlyList<User>> GetAllAsync(CancellationToken token = default) =>
        await db.QueryAsync($"SELECT {Columns} FROM dbo.vw_AllUsers ORDER BY Id", Map, token);

    public Task AddAsync(User user, CancellationToken token = default) => db.InTransactionAsync(async (connection, transaction) =>
    {
        if (await Exists(connection, transaction, "Id = @id", token, P("@id", user.Id)))
            throw new InvalidOperationException($"An item with Id '{user.Id}' already exists.");
        if (await Exists(connection, transaction, "Username = @u", token, P("@u", user.Username.Trim())))
            throw new InvalidOperationException("This record already exists (duplicate value).");
        await using var insert = Command(connection, transaction, $"INSERT {TableFor(NormalRole(user))} ({Columns}) VALUES ({Values})", Parameters(user));
        await insert.ExecuteNonQueryAsync(token);
    }, token);

    public Task UpdateAsync(User user, CancellationToken token = default) => db.InTransactionAsync(async (connection, transaction) =>
    {
        await using var find = Command(connection, transaction,
            $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {StudentTable} WHERE Id = @id) THEN N'{StudentTable}' " +
            $"WHEN EXISTS (SELECT 1 FROM {TeacherTable} WHERE Id = @id) THEN N'{TeacherTable}' END", P("@id", user.Id));
        if (await find.ExecuteScalarAsync(token) is not string current)
            throw new KeyNotFoundException($"No item with Id '{user.Id}' was found.");
        if (await Exists(connection, transaction, "Username = @u AND Id <> @id", token, P("@u", user.Username.Trim()), P("@id", user.Id)))
            throw new InvalidOperationException("This record already exists (duplicate value).");

        var target = TableFor(NormalRole(user));
        // A role change between student and staff moves the account to the other table (same Id, same password).
        var sql = target == current
            ? $"UPDATE {target} SET Username = @u, FullName = @n, Email = @e, PasswordHash = @h, Role = @r, DepartmentName = @d, " +
              "Status = @s, LastLogin = @l, RelatedEntityId = @rel WHERE Id = @id"
            : $"DELETE {current} WHERE Id = @id; INSERT {target} ({Columns}) VALUES ({Values})";
        await using var save = Command(connection, transaction, sql, Parameters(user));
        await save.ExecuteNonQueryAsync(token);
    }, token);

    public Task DeleteAsync(int id, CancellationToken token = default) => db.InTransactionAsync(async (connection, transaction) =>
    {
        if (!await Exists(connection, transaction, "Id = @id", token, P("@id", id)))
            throw new KeyNotFoundException($"No item with Id '{id}' was found.");
        // The account's password-reset links go with it.
        await using var delete = Command(connection, transaction,
            $"DELETE {StudentTable} WHERE Id = @id; DELETE {TeacherTable} WHERE Id = @id; DELETE dbo.PasswordResetTokens WHERE UserId = @id;",
            P("@id", id));
        await delete.ExecuteNonQueryAsync(token);
    }, token);

    private static async Task<bool> Exists(SqlConnection connection, SqlTransaction transaction, string where, CancellationToken token,
        params SqlParameter[] parameters)
    {
        await using var command = Command(connection, transaction, $"SELECT 1 FROM dbo.vw_AllUsers WHERE {where}", parameters);
        return await command.ExecuteScalarAsync(token) is not null;
    }

    private static string NormalRole(User user) => user.Role == "Faculty" ? "Teacher" : user.Role;

    private static SqlParameter[] Parameters(User user) =>
    [
        P("@id", user.Id), P("@u", user.Username.Trim()), P("@n", user.FullName), P("@e", user.Email), P("@h", user.PasswordHash),
        P("@r", user.Role == "Faculty" ? "Teacher" : user.Role), P("@d", user.DepartmentName), P("@s", user.Status.ToString()),
        P("@l", user.LastLogin), P("@rel", user.RelatedEntityId)
    ];

    private static User Map(SqlDataReader r)
    {
        var role = Str(r, 5);
        var related = Str(r, 9);
        User user = role switch
        {
            "Admin" => new Admin(),
            "Teacher" or "Faculty" => new Faculty { FacultyCode = related },
            _ => new Student { StudentCode = related }
        };
        user.Id = r.GetInt32(0); user.Username = Str(r, 1); user.FullName = Str(r, 2); user.Email = Str(r, 3);
        user.PasswordHash = Str(r, 4); user.Role = role == "Faculty" ? "Teacher" : role; user.DepartmentName = Str(r, 6);
        user.Status = Enum.TryParse<AccountStatus>(Str(r, 7), true, out var status) ? status : AccountStatus.Active;
        user.LastLogin = Date(r, 8); user.RelatedEntityId = related;
        return user;
    }
}

public interface IAuditLogRepository
{
    Task<IReadOnlyList<AuditLog>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(AuditLog log, CancellationToken cancellationToken = default);
    /// <summary>Oldest first, read row by row (the audit log can be large).</summary>
    IAsyncEnumerable<AuditLog> StreamAsync(CancellationToken cancellationToken = default);
}

public sealed class SqlAuditLogRepository(SqlDatabase db) : IAuditLogRepository
{
    private const string Select = "SELECT Id, Timestamp, Username, Role, Action, EntityType, EntityId, Details, Severity, IpAddress FROM dbo.AuditLogs ORDER BY Seq";

    public async Task<IReadOnlyList<AuditLog>> GetAllAsync(CancellationToken token = default) => await db.QueryAsync(Select, Map, token);

    public IAsyncEnumerable<AuditLog> StreamAsync(CancellationToken token = default) => db.StreamAsync(Select, Map, token);

    public Task AddAsync(AuditLog log, CancellationToken token = default) => db.ExecuteAsync("""
        INSERT dbo.AuditLogs (Id, Timestamp, Username, Role, Action, EntityType, EntityId, Details, Severity, IpAddress)
        VALUES (@id, @t, @u, @r, @a, @et, @ei, @d, @s, @ip)
        """, token,
        P("@id", string.IsNullOrWhiteSpace(log.Id) ? Guid.NewGuid().ToString("N") : log.Id), P("@t", log.Timestamp == default ? DateTime.Now : log.Timestamp),
        P("@u", log.Username), P("@r", log.Role), P("@a", log.Action), P("@et", log.EntityType), P("@ei", log.EntityId),
        P("@d", log.Details), P("@s", string.IsNullOrWhiteSpace(log.Severity) ? "INFO" : log.Severity), P("@ip", log.IpAddress));

    private static AuditLog Map(SqlDataReader r) => new()
    {
        Id = Str(r, 0), Timestamp = r.GetDateTime(1), Username = Str(r, 2), Role = Str(r, 3), Action = Str(r, 4),
        EntityType = Str(r, 5), EntityId = Str(r, 6), Details = Str(r, 7), Severity = Str(r, 8), IpAddress = Str(r, 9)
    };
}

public sealed class SqlRoleContext(SqlDatabase db) : IRoleContext
{
    public async Task<IReadOnlyList<Role>> GetAll(CancellationToken token = default) =>
        await db.QueryAsync("SELECT Name FROM dbo.Roles ORDER BY CASE Name WHEN N'Admin' THEN 0 WHEN N'Teacher' THEN 1 ELSE 2 END",
            r => new Role { Name = Str(r, 0) }, token);

    // The database script creates the three fixed roles; this keeps a database restored without them usable.
    public Task SeedIfMissing(CancellationToken token = default) => db.ExecuteAsync("""
        MERGE dbo.Roles AS t USING (VALUES (N'Admin'), (N'Teacher'), (N'Student')) AS s(Name) ON t.Name = s.Name
        WHEN NOT MATCHED THEN INSERT (Name) VALUES (s.Name);
        """, token);
}

public sealed class SqlPermissionContext(SqlDatabase db) : IPermissionContext
{
    public async Task<IReadOnlyList<Permission>> GetAll(CancellationToken token = default) =>
        await db.QueryAsync("SELECT RoleName, Module, Action FROM dbo.Permissions",
            r => new Permission { RoleName = Str(r, 0), Module = Str(r, 1), Action = Str(r, 2) }, token);

    /// <summary>Default matrix only when the table is completely empty (never re-adds rights an admin removed).</summary>
    public async Task SeedIfMissing(CancellationToken token = default)
    {
        if (await db.ScalarAsync("SELECT TOP (1) 1 FROM dbo.Permissions", token) is not null) return;
        await ReplaceAll(PermissionService.SeedPermissions(), token);
    }

    public Task ReplaceForRole(string role, IReadOnlyList<Permission> permissions, CancellationToken token = default) =>
        db.InTransactionAsync(async (connection, transaction) =>
        {
            await using (var delete = Command(connection, transaction, "DELETE dbo.Permissions WHERE RoleName = @r", P("@r", role)))
                await delete.ExecuteNonQueryAsync(token);
            await Insert(connection, transaction, permissions, token);
        }, token);

    private Task ReplaceAll(IEnumerable<Permission> permissions, CancellationToken token) =>
        db.InTransactionAsync((connection, transaction) => Insert(connection, transaction, permissions, token), token);

    private static async Task Insert(SqlConnection connection, SqlTransaction transaction, IEnumerable<Permission> permissions, CancellationToken token)
    {
        foreach (var p in permissions.DistinctBy(x => (x.RoleName.ToUpperInvariant(), x.Module.ToUpperInvariant(), x.Action.ToUpperInvariant())))
        {
            await using var insert = Command(connection, transaction, "INSERT dbo.Permissions (RoleName, Module, Action) VALUES (@r, @m, @a)",
                P("@r", p.RoleName == "Faculty" ? "Teacher" : p.RoleName), P("@m", p.Module), P("@a", p.Action));
            await insert.ExecuteNonQueryAsync(token);
        }
    }
}

public sealed class SqlPasswordResetContext(SqlDatabase db) : IPasswordResetContext
{
    public async Task<IReadOnlyList<PasswordResetToken>> GetAll(CancellationToken token = default) =>
        await db.QueryAsync("SELECT Id, UserId, TokenHash, CreatedAt, ExpiresAt, UsedAt FROM dbo.PasswordResetTokens ORDER BY Id",
            r => new PasswordResetToken { Id = r.GetInt32(0), UserId = r.GetInt32(1), TokenHash = Str(r, 2), CreatedAt = r.GetDateTime(3),
                ExpiresAt = r.GetDateTime(4), UsedAt = Date(r, 5) }, token);

    public async Task Add(PasswordResetToken row, CancellationToken token = default) =>
        row.Id = Convert.ToInt32(await db.ScalarAsync("""
            INSERT dbo.PasswordResetTokens (UserId, TokenHash, CreatedAt, ExpiresAt, UsedAt) OUTPUT INSERTED.Id
            VALUES (@u, @h, @c, @e, @used)
            """, token, P("@u", row.UserId), P("@h", row.TokenHash), P("@c", row.CreatedAt), P("@e", row.ExpiresAt), P("@used", row.UsedAt)));

    // One UPDATE marks the token used and returns its user, so the same link can never be used twice.
    public async Task<int?> Consume(string tokenHash, DateTime now, CancellationToken token = default) =>
        await db.ScalarAsync("""
            UPDATE TOP (1) dbo.PasswordResetTokens SET UsedAt = @now OUTPUT INSERTED.UserId
            WHERE TokenHash = @h AND UsedAt IS NULL AND ExpiresAt > @now
            """, token, P("@h", tokenHash), P("@now", now)) is int userId ? userId : (int?)null;
}

public sealed class SqlPaymentContext(SqlDatabase db) : IPaymentContext
{
    private const string Select = "SELECT Id, StudentCode, SemesterName, Amount, PaidAt, Method, Note, RecordedBy FROM dbo.Payments";

    public async Task<IReadOnlyList<Payment>> GetAll(CancellationToken token = default) => await db.QueryAsync(Select + " ORDER BY Id", Map, token);

    public async Task<Payment?> GetById(int id, CancellationToken token = default) =>
        (await db.QueryAsync(Select + " WHERE Id = @id", Map, token, P("@id", id))).FirstOrDefault();

    public async Task Add(Payment payment, CancellationToken token = default)
    {
        if (await db.ScalarAsync("SELECT 1 FROM dbo.Payments WHERE Id = @id", token, P("@id", payment.Id)) is not null)
            throw new InvalidOperationException($"An item with Id '{payment.Id}' already exists.");
        await db.ExecuteAsync("""
            INSERT dbo.Payments (Id, StudentCode, SemesterName, Amount, PaidAt, Method, Note, RecordedBy)
            VALUES (@id, @s, @sem, @a, @p, @m, @n, @r)
            """, token, Parameters(payment));
    }

    public async Task Update(Payment payment, CancellationToken token = default)
    {
        if (await db.ExecuteAsync("""
            UPDATE dbo.Payments SET StudentCode = @s, SemesterName = @sem, Amount = @a, PaidAt = @p, Method = @m, Note = @n, RecordedBy = @r
            WHERE Id = @id
            """, token, Parameters(payment)) == 0)
            throw new KeyNotFoundException($"No item with Id '{payment.Id}' was found.");
    }

    public async Task Delete(int id, CancellationToken token = default)
    {
        if (await db.ExecuteAsync("DELETE dbo.Payments WHERE Id = @id", token, P("@id", id)) == 0)
            throw new KeyNotFoundException($"No item with Id '{id}' was found.");
    }

    private static SqlParameter[] Parameters(Payment x) =>
        [P("@id", x.Id), P("@s", x.StudentCode), P("@sem", x.SemesterName), P("@a", x.Amount), P("@p", x.PaidAt), P("@m", x.Method), P("@n", x.Note), P("@r", x.RecordedBy)];

    private static Payment Map(SqlDataReader r) => new()
    {
        Id = r.GetInt32(0), StudentCode = Str(r, 1), SemesterName = Str(r, 2), Amount = r.GetDecimal(3), PaidAt = r.GetDateTime(4),
        Method = Str(r, 5), Note = Str(r, 6), RecordedBy = Str(r, 7)
    };
}

public sealed class SqlFeeChargeContext(SqlDatabase db) : IFeeChargeContext
{
    public async Task<IReadOnlyList<FeeCharge>> GetAll(CancellationToken token = default) =>
        await db.QueryAsync("SELECT Id, Name, Amount, DueDate, SemesterName, TargetType, TargetSectionCode, CreatedBy, CreatedAt FROM dbo.FeeCharges ORDER BY Id",
            r => new FeeCharge
            {
                Id = r.GetInt32(0), Name = Str(r, 1), Amount = r.GetDecimal(2), DueDate = DateOnly.FromDateTime(r.GetDateTime(3)),
                SemesterName = Str(r, 4), TargetType = Str(r, 5), TargetSectionCode = Str(r, 6), CreatedBy = Str(r, 7), CreatedAt = r.GetDateTime(8)
            }, token);

    public async Task Add(FeeCharge charge, CancellationToken token = default) =>
        charge.Id = Convert.ToInt32(await db.ScalarAsync("""
            INSERT dbo.FeeCharges (Name, Amount, DueDate, SemesterName, TargetType, TargetSectionCode, CreatedBy, CreatedAt) OUTPUT INSERTED.Id
            VALUES (@n, @a, @d, @sem, @tt, @ts, @by, @at)
            """, token, P("@n", charge.Name), P("@a", charge.Amount), P("@d", charge.DueDate.ToDateTime(TimeOnly.MinValue)),
            P("@sem", charge.SemesterName), P("@tt", charge.TargetType), P("@ts", charge.TargetSectionCode), P("@by", charge.CreatedBy),
            P("@at", charge.CreatedAt)));
}

public sealed class SqlPaymentOrderContext(SqlDatabase db) : IPaymentOrderContext
{
    private const string Select = """
        SELECT Id, TxnRef, StudentCode, SemesterName, Amount, Status, CreatedAt, CompletedAt, ResponseCode, TransactionNo, BankCode, PaymentId, Note
        FROM dbo.PaymentOrders
        """;

    public async Task<IReadOnlyList<PaymentOrder>> GetAll(CancellationToken token = default) => await db.QueryAsync(Select + " ORDER BY Id", Map, token);

    public async Task<PaymentOrder?> GetByTxnRef(string txnRef, CancellationToken token = default) =>
        (await db.QueryAsync(Select + " WHERE TxnRef = @t", Map, token, P("@t", txnRef))).FirstOrDefault();

    // Id comes from the database; TxnRef is built from it inside the same transaction, as before.
    public Task Add(PaymentOrder order, CancellationToken token = default) => db.InTransactionAsync(async (connection, transaction) =>
    {
        await using var insert = Command(connection, transaction, """
            INSERT dbo.PaymentOrders (TxnRef, StudentCode, SemesterName, Amount, Status, CreatedAt, CompletedAt, ResponseCode, TransactionNo, BankCode, PaymentId, Note)
            OUTPUT INSERTED.Id VALUES (N'', @s, @sem, @a, @st, @c, @done, @rc, @tn, @bc, @pid, @n)
            """, P("@s", order.StudentCode), P("@sem", order.SemesterName), P("@a", order.Amount), P("@st", order.Status.ToString()),
            P("@c", order.CreatedAt), P("@done", order.CompletedAt), P("@rc", order.ResponseCode), P("@tn", order.TransactionNo),
            P("@bc", order.BankCode), P("@pid", order.PaymentId), P("@n", order.Note));
        order.Id = Convert.ToInt32(await insert.ExecuteScalarAsync(token));
        order.TxnRef = $"{order.CreatedAt:yyyyMMddHHmmss}{order.Id:D6}";
        await using var setRef = Command(connection, transaction, "UPDATE dbo.PaymentOrders SET TxnRef = @t WHERE Id = @id", P("@t", order.TxnRef), P("@id", order.Id));
        await setRef.ExecuteNonQueryAsync(token);
    }, token);

    // Locks the row, so a Return URL and an IPN arriving together complete the order only once.
    public async Task<(PaymentOrder? Order, bool Changed)> Complete(string txnRef, Action<PaymentOrder> apply, CancellationToken token = default)
    {
        PaymentOrder? found = null;
        var changed = false;
        await db.InTransactionAsync(async (connection, transaction) =>
        {
            await using (var read = Command(connection, transaction, Select.Replace("FROM dbo.PaymentOrders", "FROM dbo.PaymentOrders WITH (UPDLOCK, ROWLOCK)") + " WHERE TxnRef = @t", P("@t", txnRef)))
            await using (var reader = await read.ExecuteReaderAsync(token))
                if (await reader.ReadAsync(token)) found = Map(reader);
            if (found is null || found.Status != PaymentOrderStatus.Pending) return;
            apply(found);
            await using var write = Command(connection, transaction, UpdateSql, UpdateParameters(found));
            await write.ExecuteNonQueryAsync(token);
            changed = true;
        }, token);
        return (found, changed);
    }

    public async Task Update(PaymentOrder order, CancellationToken token = default)
    {
        if (await db.ExecuteAsync(UpdateSql, token, UpdateParameters(order)) == 0)
            throw new KeyNotFoundException($"No item with Id '{order.Id}' was found.");
    }

    private const string UpdateSql = """
        UPDATE dbo.PaymentOrders SET TxnRef = @t, StudentCode = @s, SemesterName = @sem, Amount = @a, Status = @st, CreatedAt = @c,
            CompletedAt = @done, ResponseCode = @rc, TransactionNo = @tn, BankCode = @bc, PaymentId = @pid, Note = @n
        WHERE Id = @id
        """;

    private static SqlParameter[] UpdateParameters(PaymentOrder x) =>
    [
        P("@id", x.Id), P("@t", x.TxnRef), P("@s", x.StudentCode), P("@sem", x.SemesterName), P("@a", x.Amount), P("@st", x.Status.ToString()),
        P("@c", x.CreatedAt), P("@done", x.CompletedAt), P("@rc", x.ResponseCode), P("@tn", x.TransactionNo), P("@bc", x.BankCode),
        P("@pid", x.PaymentId), P("@n", x.Note)
    ];

    private static PaymentOrder Map(SqlDataReader r) => new()
    {
        Id = r.GetInt32(0), TxnRef = Str(r, 1), StudentCode = Str(r, 2), SemesterName = Str(r, 3), Amount = r.GetDecimal(4),
        Status = Enum.TryParse<PaymentOrderStatus>(Str(r, 5), true, out var status) ? status : PaymentOrderStatus.Pending,
        CreatedAt = r.GetDateTime(6), CompletedAt = Date(r, 7), ResponseCode = Str(r, 8), TransactionNo = Str(r, 9), BankCode = Str(r, 10),
        PaymentId = r.IsDBNull(11) ? null : r.GetInt32(11), Note = Str(r, 12)
    };
}
