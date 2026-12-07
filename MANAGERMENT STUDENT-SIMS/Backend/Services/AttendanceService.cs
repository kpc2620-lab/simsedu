using System.Collections.Concurrent;
using System.Security.Cryptography;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class AttendanceService(
    IAttendanceSessionContext sessions, AttendanceContextCsv records,
    IEnrollmentContext enrollments, ClassSectionContextCsv sections)
{
    public const int CodeLifetimeMinutes = 10;
    public const int LateAfterClassStartMinutes = 15;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly ConcurrentDictionary<string, int> wrongAttempts = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AttendanceSession?> GetOpen(string sectionCode, int sessionNo, CancellationToken token = default)
        => (await sessions.GetAll(token)).Where(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)
            && x.SessionNo == sessionNo && x.ClosedAt is null && x.ExpiresAt > DateTime.Now)
            .OrderByDescending(x => x.OpenedAt).FirstOrDefault();

    public async Task<AttendanceSession> Open(string sectionCode, int sessionNo, string teacher, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            if (sessionNo is < 1 or > 30) throw new InvalidOperationException("Invalid session.");
            var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Class section not found.");
            var ids = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered
                && (x.SectionId == section.Id || x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)))
                .Select(x => x.Id).ToHashSet();
            if ((await records.GetAllAsync(token)).Any(x => ids.Contains(x.EnrollmentId) && x.SessionNo == sessionNo && x.IsLocked))
                throw new InvalidOperationException("The session is finalized; code attendance cannot be opened.");
            var now = DateTime.Now;
            var start = ClassPeriods.StartOf(section.StartPeriod) ?? new TimeOnly(7, 0);
            var session = new AttendanceSession
            {
                SectionCode = section.SectionCode, SessionNo = sessionNo,
                Code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6"),
                OpenedAt = now, ExpiresAt = now.AddMinutes(CodeLifetimeMinutes),
                LateAfter = now.Date.Add(start.ToTimeSpan()).AddMinutes(LateAfterClassStartMinutes),
                OpenedBy = teacher
            };
            await sessions.OpenIfAvailable(session, token);
            return session;
        }
        finally { gate.Release(); }
    }

    public async Task Close(string sectionCode, int sessionNo, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var session = await GetOpen(sectionCode, sessionNo, token)
                ?? throw new InvalidOperationException("No open attendance session.");
            await sessions.Close(session.Id, DateTime.Now, token);
        }
        finally { gate.Release(); }
    }

    public async Task<RuleResult> CheckIn(string studentCode, string sectionCode, int sessionNo, string code, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var session = await GetOpen(sectionCode, sessionNo, token);
            if (session is null) return RuleResult.Failure("The attendance session is not open or has expired.");
            var attemptKey = $"{session.Id}:{studentCode}";
            if (wrongAttempts.GetValueOrDefault(attemptKey) > 5)
                return RuleResult.Failure("You entered a wrong code more than 5 times. Code entry is locked for your account in this session.");
            var enrollment = (await enrollments.GetByStudent(studentCode, token)).FirstOrDefault(x => x.Status == EnrollmentStatus.Registered
                && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
            if (enrollment is null) return RuleResult.Failure("You are not registered for this class section.");
            if (code.Trim() != session.Code)
            {
                var failures = wrongAttempts.AddOrUpdate(attemptKey, 1, (_, count) => count + 1);
                return RuleResult.Failure(failures > 5 ? "You entered a wrong code more than 5 times. Code entry is locked for your account in this session." : "Incorrect attendance code.");
            }
            var existing = (await records.GetAllAsync(token)).FirstOrDefault(x => x.EnrollmentId == enrollment.Id && x.SessionNo == sessionNo);
            if (existing?.IsLocked == true) return RuleResult.Failure("Session finalized.");
            if (existing is not null) return RuleResult.Success("Your attendance for this session is recorded.");
            var status = DateTime.Now > session.LateAfter ? AttendanceStatus.Late : AttendanceStatus.Present;
            await records.SaveSessionAsync([new AttendanceRecord
            {
                EnrollmentId = enrollment.Id, SessionNo = sessionNo, Status = status, Source = "Student"
            }], token);
            return RuleResult.Success(status == AttendanceStatus.Late ? "Recorded: Late." : "Recorded: Present.");
        }
        finally { gate.Release(); }
    }
}
