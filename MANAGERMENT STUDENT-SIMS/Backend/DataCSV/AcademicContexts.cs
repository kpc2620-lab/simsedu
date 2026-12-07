using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface IStudentContext
{
    Task AddStudent(Student student, CancellationToken cancellationToken = default);
    Task UpdateStudent(string studentCode, Student student, CancellationToken cancellationToken = default);
    Task DeleteStudent(string studentCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Student>> GetPage(int page, int size, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Student>> GetAll(CancellationToken cancellationToken = default);
    Task<Student?> GetByCode(string studentCode, CancellationToken cancellationToken = default);
}

public sealed class StudentContextCsv(IWebHostEnvironment environment) : CsvRepository<Student>(environment, "students.csv"), IStudentContext
{
    public Task AddStudent(Student student, CancellationToken cancellationToken = default) => AddAsync(student, cancellationToken);
    public async Task UpdateStudent(string code, Student student, CancellationToken token = default) { var old = await GetByCode(code, token) ?? throw new KeyNotFoundException(code); student.Id = old.Id; await UpdateAsync(student, token); }
    public async Task DeleteStudent(string code, CancellationToken token = default) { var old = await GetByCode(code, token) ?? throw new KeyNotFoundException(code); await DeleteAsync(old.Id.ToString(), token); }
    public async Task<IReadOnlyList<Student>> GetPage(int page, int size, CancellationToken token = default) => (await GetAllAsync(token)).Skip((Math.Max(1, page) - 1) * size).Take(size).ToList();
    public Task<IReadOnlyList<Student>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public async Task<Student?> GetByCode(string code, CancellationToken token = default) => (await GetAllAsync(token)).FirstOrDefault(x => x.StudentCode.Equals(code, StringComparison.OrdinalIgnoreCase));
    public Task SeedAsync(IEnumerable<Student> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
}

public interface ICourseContext
{
    Task AddCourse(Course course, CancellationToken cancellationToken = default);
    Task UpdateCourse(string courseCode, Course course, CancellationToken cancellationToken = default);
    Task DeleteCourse(string courseCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Course>> GetAll(CancellationToken cancellationToken = default);
    Task<Course?> GetByCode(string courseCode, CancellationToken cancellationToken = default);
}
public sealed class CourseContextCsv(IWebHostEnvironment environment) : CsvRepository<Course>(environment, "courses.csv"), ICourseContext
{
    public Task AddCourse(Course course, CancellationToken token = default) => AddAsync(course, token);
    public async Task UpdateCourse(string code, Course course, CancellationToken token = default) { var old = await GetByCode(code, token) ?? throw new KeyNotFoundException(code); course.Id = old.Id; await UpdateAsync(course, token); }
    public async Task DeleteCourse(string code, CancellationToken token = default) { var old = await GetByCode(code, token) ?? throw new KeyNotFoundException(code); await DeleteAsync(old.Id.ToString(), token); }
    public Task<IReadOnlyList<Course>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public async Task<Course?> GetByCode(string code, CancellationToken token = default) => (await GetAllAsync(token)).FirstOrDefault(x => x.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase));
    public Task SeedAsync(IEnumerable<Course> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
}

public interface IEnrollmentContext
{
    Task AddEnrollment(Enrollment enrollment, CancellationToken cancellationToken = default);
    Task AddBatchEnrollment(IReadOnlyList<Enrollment> batch, IReadOnlyDictionary<string, int> maximumBySection, bool allowOverflow, CancellationToken cancellationToken = default);
    Task ApprovePending(string studentCode, string sectionCode, CancellationToken cancellationToken = default);
    Task DeleteEnrollment(string studentCode, string sectionCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Enrollment>> GetByStudent(string studentCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Enrollment>> GetAll(CancellationToken cancellationToken = default);
}
public sealed class EnrollmentContextCsv(IWebHostEnvironment environment) : CsvRepository<Enrollment>(environment, "enrollments.csv"), IEnrollmentContext
{
    public Task AddEnrollment(Enrollment enrollment, CancellationToken token = default) => AddAsync(enrollment, token);
    public Task ApprovePending(string studentCode, string sectionCode, CancellationToken token = default) => MutateAsync(items =>
    {
        var row = items.FirstOrDefault(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase) &&
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase) && x.Status == EnrollmentStatus.PendingApproval)
            ?? throw new InvalidOperationException("No pending over-capacity registration found.");
        row.Status = EnrollmentStatus.Registered;
    }, token);
    public Task AddBatchEnrollment(IReadOnlyList<Enrollment> batch, IReadOnlyDictionary<string, int> maximumBySection, bool allowOverflow, CancellationToken token = default) => MutateAsync(items =>
    {
        if (batch.Count == 0) throw new InvalidOperationException("Select at least one student.");
        var duplicates = batch.GroupBy(x => (x.StudentCode.ToUpperInvariant(), x.SectionCode.ToUpperInvariant())).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
        if (duplicates.Count > 0) throw new InvalidOperationException("The list has duplicate students/classes: " + string.Join(", ", duplicates.Select(x => $"{x.Item1}:{x.Item2}")));
        foreach (var enrollment in batch)
            if (items.Any(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.StudentCode.Equals(enrollment.StudentCode, StringComparison.OrdinalIgnoreCase) && x.SectionCode.Equals(enrollment.SectionCode, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"{enrollment.StudentCode} registered for class {enrollment.SectionCode}.");
        foreach (var group in batch.GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase))
        {
            if (!maximumBySection.TryGetValue(group.Key, out var maximum) || maximum <= 0)
                throw new InvalidOperationException($"Class {group.Key} has no valid capacity.");
            var current = items.Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            var limit = allowOverflow ? (int)Math.Ceiling(maximum * 1.1m) : maximum;
            if (current + group.Count() > limit)
                throw new InvalidOperationException($"Class {group.Key} only {Math.Max(0, limit - current)} seats within the limit {(allowOverflow ? "up to 10% over" : "maximum capacity")}.");
        }
        var nextId = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        foreach (var group in batch.GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase))
        {
            var current = items.Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            var maximum = maximumBySection[group.Key];
            foreach (var enrollment in group)
            {
                enrollment.Id = nextId++;
                enrollment.RegisteredAt = DateTime.Now;
                enrollment.Status = current++ >= maximum ? EnrollmentStatus.PendingApproval : EnrollmentStatus.Registered;
                items.Add(enrollment);
            }
        }
    }, token);
    public Task DeleteEnrollment(string studentCode, string sectionCode, CancellationToken token = default) => MutateAsync(items =>
    {
        var row = items.LastOrDefault(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase) &&
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase) &&
            (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval)) ?? throw new KeyNotFoundException();
        row.Status = EnrollmentStatus.Cancelled;
    }, token);
    public async Task<IReadOnlyList<Enrollment>> GetByStudent(string code, CancellationToken token = default) => (await GetAllAsync(token)).Where(x => x.StudentCode.Equals(code, StringComparison.OrdinalIgnoreCase)).ToList();
    public Task<IReadOnlyList<Enrollment>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task SeedAsync(IEnumerable<Enrollment> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
}

public interface IGradeContext
{
    Task AddGrade(GradeRecord grade, CancellationToken cancellationToken = default);
    Task UpdateGrade(GradeRecord grade, CancellationToken cancellationToken = default);
    Task SaveGrades(IReadOnlyList<GradeRecord> grades, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GradeRecord>> GetBySection(string sectionCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GradeRecord>> GetAll(CancellationToken cancellationToken = default);
    Task UnlockSection(IReadOnlyCollection<int> enrollmentIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<(GradeRecord? Before, GradeRecord After)>> Patch(IReadOnlyCollection<int> enrollmentIds,
        Func<int, GradeRecord?, GradeRecord?> patch, CancellationToken cancellationToken = default);
}
public sealed class GradeContextCsv(IWebHostEnvironment environment, IEnrollmentContext enrollments) : CsvRepository<GradeRecord>(environment, "graderecords.csv"), IGradeContext
{
    public Task UnlockSection(IReadOnlyCollection<int> enrollmentIds, CancellationToken token = default) => MutateAsync(items =>
    {
        var ids = enrollmentIds.ToHashSet();
        foreach (var grade in items.Where(x => ids.Contains(x.EnrollmentId))) grade.IsLocked = false;
    }, token);
    // Read-modify-write of selected rows inside ONE file lock: the patch receives a copy of the current row
    // (or null) and returns the full new row (or null = leave unchanged). Locked rows are never patched, and
    // rows are always rebuilt from the stored record, never replaced by a partial object.
    public async Task<IReadOnlyList<(GradeRecord? Before, GradeRecord After)>> Patch(IReadOnlyCollection<int> enrollmentIds,
        Func<int, GradeRecord?, GradeRecord?> patch, CancellationToken token = default)
    {
        var changes = new List<(GradeRecord? Before, GradeRecord After)>();
        await MutateAsync(items =>
        {
            changes.Clear();
            var nextId = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
            foreach (var enrollmentId in enrollmentIds.Distinct())
            {
                var index = items.FindIndex(x => x.EnrollmentId == enrollmentId);
                var before = index >= 0 ? items[index].Clone() : null;
                if (before?.IsLocked == true) throw new InvalidOperationException("The grade sheet is locked and cannot be edited.");
                var after = patch(enrollmentId, before?.Clone());
                if (after is null) continue;
                after.EnrollmentId = enrollmentId;
                after.IsLocked = false;
                if (index >= 0) { after.Id = items[index].Id; items[index] = after; }
                else { after.Id = nextId++; items.Add(after); }
                changes.Add((before, after));
            }
        }, token);
        return changes;
    }
    public Task AddGrade(GradeRecord grade, CancellationToken token = default) => AddAsync(grade, token);
    public Task UpdateGrade(GradeRecord grade, CancellationToken token = default) => UpdateAsync(grade, token);
    public Task SaveGrades(IReadOnlyList<GradeRecord> grades, CancellationToken token = default) => MutateAsync(items =>
    {
        var incomingEnrollmentIds = grades.Select(x => x.EnrollmentId).ToHashSet();
        if (items.Any(x => incomingEnrollmentIds.Contains(x.EnrollmentId) && x.IsLocked))
            throw new InvalidOperationException("The grade sheet is locked and cannot be edited.");

        var nextId = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        foreach (var grade in grades)
        {
            var index = items.FindIndex(x => x.EnrollmentId == grade.EnrollmentId);
            if (index >= 0) { grade.Id = items[index].Id; items[index] = grade; }
            else { grade.Id = nextId++; items.Add(grade); }
        }
    }, token);
    public async Task<IReadOnlyList<GradeRecord>> GetBySection(string code, CancellationToken token = default) { var ids = (await enrollments.GetAll(token)).Where(x => x.SectionCode.Equals(code, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet(); return (await GetAllAsync(token)).Where(x => ids.Contains(x.EnrollmentId)).ToList(); }
    public Task<IReadOnlyList<GradeRecord>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task SeedAsync(IEnumerable<GradeRecord> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
}

public interface IClassSectionContext
{
    Task<IReadOnlyList<ClassSection>> GetAll(CancellationToken token = default);
    Task<ClassSection?> GetByCode(string sectionCode, CancellationToken token = default);
}
public sealed class ClassSectionContextCsv(IWebHostEnvironment environment, ISemesterContext semesters)
    : CsvRepository<ClassSection>(environment, "classsections.csv"), IClassSectionContext
{
    // Every read attaches the semester's teaching dates, so a class ends with its semester everywhere
    // (timetables, statuses, curriculum) without each page looking the semester up itself.
    protected override async Task AfterReadAsync(IReadOnlyList<ClassSection> items)
    {
        if (items.Count == 0) return;
        var dates = (await semesters.GetAll(CancellationToken.None))
            .GroupBy(x => x.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var section in items)
        {
            if (!dates.TryGetValue(section.SemesterName.Trim(), out var semester) || semester.EndDate == default) continue;
            section.SemesterStart = semester.StartDate;
            section.SemesterEnd = semester.EndDate;
        }
    }

    public Task SeedAsync(IEnumerable<ClassSection> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
    public Task<IReadOnlyList<ClassSection>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public async Task<ClassSection?> GetByCode(string sectionCode, CancellationToken token = default) =>
        (await GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
}
public interface IFacultyContext
{
    Task<IReadOnlyList<Faculty>> GetAll(CancellationToken token = default);
    Task<Faculty?> GetByCode(string code, CancellationToken token = default);
    Task AddFaculty(Faculty faculty, CancellationToken token = default);
    Task UpdateFaculty(Faculty faculty, CancellationToken token = default);
    Task DeleteFaculty(int id, CancellationToken token = default);
}
public sealed class FacultyContextCsv(IWebHostEnvironment environment) : CsvRepository<Faculty>(environment, "faculties.csv"), IFacultyContext
{
    public Task SeedAsync(IEnumerable<Faculty> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
    public Task<IReadOnlyList<Faculty>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public async Task<Faculty?> GetByCode(string code, CancellationToken token = default) =>
        (await GetAllAsync(token)).FirstOrDefault(x => x.FacultyCode.Equals(code, StringComparison.OrdinalIgnoreCase));
    public Task AddFaculty(Faculty faculty, CancellationToken token = default) => AddAsync(faculty, token);
    public Task UpdateFaculty(Faculty faculty, CancellationToken token = default) => UpdateAsync(faculty, token);
    public Task DeleteFaculty(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
}
public sealed class AttendanceContextCsv(IWebHostEnvironment environment) : CsvRepository<AttendanceRecord>(environment, "attendancerecords.csv")
{
    public Task SeedAsync(IEnumerable<AttendanceRecord> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);

    public Task OverrideStatusAsync(int enrollmentId, int sessionNo, AttendanceStatus status, CancellationToken token = default)
        => MutateAsync(items =>
        {
            var record = items.FirstOrDefault(x => x.EnrollmentId == enrollmentId && x.SessionNo == sessionNo)
                ?? throw new KeyNotFoundException("No attendance record for this student in this session.");
            record.Status = status;
            record.Source = "Admin";
        }, token);

    public Task SaveSessionAsync(IReadOnlyList<AttendanceRecord> records, CancellationToken token = default) => MutateAsync(items =>
    {
        if (records.Count == 0) return;
        var enrollmentIds = records.Select(x => x.EnrollmentId).ToHashSet();
        var sessionNo = records[0].SessionNo;
        if (items.Any(x => x.SessionNo == sessionNo && enrollmentIds.Contains(x.EnrollmentId) && x.IsLocked))
            throw new InvalidOperationException("The session is finalized; attendance cannot be edited.");

        var nextId = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        foreach (var record in records)
        {
            var index = items.FindIndex(x => x.EnrollmentId == record.EnrollmentId && x.SessionNo == record.SessionNo);
            if (index >= 0) { record.Id = items[index].Id; items[index] = record; }
            else { record.Id = nextId++; items.Add(record); }
        }
    }, token);
}

public interface ISemesterContext
{
    Task<IReadOnlyList<Semester>> GetAll(CancellationToken token = default);
    Task Add(Semester semester, CancellationToken token = default);
    Task Update(Semester semester, CancellationToken token = default);
}

// semesters.csv is created by the first Add; there is no seed data.
public sealed class SemesterContextCsv(IWebHostEnvironment environment) : CsvRepository<Semester>(environment, "semesters.csv"), ISemesterContext
{
    public Task<IReadOnlyList<Semester>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task Update(Semester semester, CancellationToken token = default) => UpdateAsync(semester, token);
    // Id and name uniqueness are checked inside the file lock so two concurrent creates cannot collide.
    public Task Add(Semester semester, CancellationToken token = default) => MutateAsync(items =>
    {
        if (items.Any(x => x.Name.Trim().Equals(semester.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Semester {semester.Name} already exists.");
        semester.Id = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        items.Add(semester);
    }, token);
}

public interface IRegistrationPeriodContext
{
    Task<IReadOnlyList<RegistrationPeriod>> GetAll(CancellationToken token = default);
    Task Update(RegistrationPeriod period, CancellationToken token = default);
    Task Add(RegistrationPeriod period, CancellationToken token = default);
}

public sealed class RegistrationPeriodContextCsv(IWebHostEnvironment environment) : CsvRepository<RegistrationPeriod>(environment, "registrationperiods.csv"), IRegistrationPeriodContext
{
    public Task<IReadOnlyList<RegistrationPeriod>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task Update(RegistrationPeriod period, CancellationToken token = default) => UpdateAsync(period, token);
    // The Id is assigned inside the file lock so two concurrent creates cannot collide.
    public Task Add(RegistrationPeriod period, CancellationToken token = default) => MutateAsync(items =>
    {
        if (items.Any(x => x.SemesterName.Equals(period.SemesterName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Semester {period.SemesterName} already exists.");
        period.Id = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        items.Add(period);
    }, token);
    public Task SeedAsync(IEnumerable<RegistrationPeriod> rows, CancellationToken token = default) => EnsureSeededAsync(rows, token);
}
