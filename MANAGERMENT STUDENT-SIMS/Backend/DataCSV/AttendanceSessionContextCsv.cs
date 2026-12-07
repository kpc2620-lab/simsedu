using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface IAttendanceSessionContext
{
    Task<IReadOnlyList<AttendanceSession>> GetAll(CancellationToken token = default);
    Task Add(AttendanceSession session, CancellationToken token = default);
    Task Update(AttendanceSession session, CancellationToken token = default);
    Task OpenIfAvailable(AttendanceSession session, CancellationToken token = default);
    Task Close(string id, DateTime closedAt, CancellationToken token = default);
}

public sealed class AttendanceSessionContextCsv(IWebHostEnvironment environment)
    : CsvRepository<AttendanceSession>(environment, "attendancesessions.csv"), IAttendanceSessionContext
{
    public Task<IReadOnlyList<AttendanceSession>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task Add(AttendanceSession session, CancellationToken token = default) => AddAsync(session, token);
    public Task Update(AttendanceSession session, CancellationToken token = default) => UpdateAsync(session, token);
    public Task OpenIfAvailable(AttendanceSession session, CancellationToken token = default) => MutateAsync(items =>
    {
        if (items.Any(x => x.SectionCode.Equals(session.SectionCode, StringComparison.OrdinalIgnoreCase)
            && x.SessionNo == session.SessionNo && x.ClosedAt is null && x.ExpiresAt > session.OpenedAt))
            throw new InvalidOperationException("This session already has an open code.");
        items.Add(session);
    }, token);
    public Task Close(string id, DateTime closedAt, CancellationToken token = default) => MutateAsync(items =>
    {
        var session = items.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("Attendance session not found.");
        if (session.ClosedAt is not null) throw new InvalidOperationException("The attendance session is closed.");
        session.ClosedAt = closedAt;
    }, token);
}
