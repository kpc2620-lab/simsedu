using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using System.Globalization;
using System.Text;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class StudentService(IStudentContext studentContext, IUserRepository userRepository, IPasswordHasherService passwordHasher,
    IEnrollmentContext enrollmentContext, IPaymentContext paymentContext, ISubmissionContext submissionContext)
{
    /// <summary>
    /// Tables that point at a student by StudentCode. Grade and attendance records hang off enrollments,
    /// so they are covered by the enrollment check.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetCodeReferences(Student student, CancellationToken token = default)
    {
        bool Same(string value) => value.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase);
        var references = new List<string>();
        if ((await userRepository.GetAllAsync(token)).Any(x => x.Role.Equals("Student", StringComparison.OrdinalIgnoreCase) && (Same(x.RelatedEntityId) || x.Id == student.Id)))
            references.Add("login account");
        var enrollments = (await enrollmentContext.GetByStudent(student.StudentCode, token)).Count;
        if (enrollments > 0) references.Add($"{enrollments} course registrations (with grades and attendance)");
        var paid = (await paymentContext.GetAll(token)).Count(x => Same(x.StudentCode));
        if (paid > 0) references.Add($"{paid} tuition items");
        var submitted = (await submissionContext.GetAll(token)).Count(x => Same(x.StudentCode));
        if (submitted > 0) references.Add($"{submitted} submissions");
        return references;
    }

    public Task AddStudent(Student student, CancellationToken token = default) => studentContext.AddStudent(student, token);
    public async Task AddStudentWithUser(Student student, string username, string initialPassword, CancellationToken token = default)
    {
        var users = await userRepository.GetAllAsync(token);
        username = username.Trim();
        if (users.Any(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Username {username} already exists.");

        var students = await studentContext.GetAll(token);
        if (students.Any(x => x.StudentCode.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Student ID {student.StudentCode} already exists. Reload the list to generate a new code.");
        student.Id = Math.Max(users.Select(x => x.Id).DefaultIfEmpty().Max(), students.Select(x => x.Id).DefaultIfEmpty().Max()) + 1;
        student.Username = username;
        student.Role = "Student";
        student.RelatedEntityId = student.StudentCode;
        student.DepartmentName = string.IsNullOrWhiteSpace(student.DepartmentName) ? student.Major : student.DepartmentName;

        await studentContext.AddStudent(student, token);
        try
        {
            await userRepository.AddAsync(new Student
            {
                Id = student.Id,
                Username = username,
                FullName = student.FullName,
                Email = student.Email,
                PasswordHash = passwordHasher.Hash(initialPassword),
                Role = "Student",
                DepartmentName = student.DepartmentName,
                RelatedEntityId = student.StudentCode,
                StudentCode = student.StudentCode
            }, token);
        }
        catch
        {
            await studentContext.DeleteStudent(student.StudentCode, token);
            throw;
        }
    }
    public Task UpdateStudent(string code, Student student, CancellationToken token = default) => studentContext.UpdateStudent(code, student, token);
    public Task<IReadOnlyList<Student>> GetStudents(int page, int size, CancellationToken token = default) => studentContext.GetPage(page, size, token);
    public async Task DeleteStudent(string code, CancellationToken token = default)
    {
        var student = await studentContext.GetByCode(code, token)
            ?? throw new KeyNotFoundException($"Student not found {code}.");
        var linkedUsers = (await userRepository.GetAllAsync(token))
            .Where(user => user.Role.Equals("Student", StringComparison.OrdinalIgnoreCase)
                && (user.RelatedEntityId.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase)
                    || user.Id == student.Id))
            .ToList();
        var deletedUsers = new List<User>();

        try
        {
            foreach (var user in linkedUsers)
            {
                await userRepository.DeleteAsync(user.Id, token);
                deletedUsers.Add(user);
            }

            await studentContext.DeleteStudent(student.StudentCode, token);
        }
        catch
        {
            foreach (var user in deletedUsers)
            {
                try { await userRepository.AddAsync(user, CancellationToken.None); }
                catch { /* Preserve the original failure; a later consistency check can repair this row. */ }
            }
            throw;
        }
    }
    public Task<IReadOnlyList<Student>> GetAll(CancellationToken token = default) => studentContext.GetAll(token);
    public Task<Student?> GetByCode(string code, CancellationToken token = default) => studentContext.GetByCode(code, token);
}

public sealed class CourseService(ICourseContext courseContext, ClassSectionContextCsv sectionContext, ICurriculumContext curriculumContext)
{
    public async Task AddCourse(Course course, CancellationToken token = default)
    {
        await EnsureAcyclicPrerequisites(course, null, token);
        await courseContext.AddCourse(course, token);
    }


    public async Task UpdateCourse(string code, Course course, CancellationToken token = default)
    {
        if (!code.Equals(course.CourseCode, StringComparison.OrdinalIgnoreCase))
            await EnsureNotReferenced(code, token);
        await EnsureAcyclicPrerequisites(course, code, token);
        await courseContext.UpdateCourse(code, course, token);
    }
    public Task<IReadOnlyList<Course>> GetCourses(CancellationToken token = default) => courseContext.GetAll(token);
    public Task<Course?> GetByCode(string code, CancellationToken token = default) => courseContext.GetByCode(code, token);
    public async Task DeleteCourse(string code, CancellationToken token = default)
    {
        await EnsureNotReferenced(code, token);
        await courseContext.DeleteCourse(code, token);
    }

    private async Task EnsureNotReferenced(string code, CancellationToken token)
    {
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x =>
            x.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (section is not null)
            throw new InvalidOperationException($"Course {code} is used by class {section.SectionCode}. Cannot change the code or delete course; keep the link to the course catalog.");
        var dependent = (await courseContext.GetAll(token)).FirstOrDefault(x =>
            SplitPrerequisites(x.PrerequisiteCodes).Contains(code, StringComparer.OrdinalIgnoreCase));
        if (dependent is not null)
            throw new InvalidOperationException($"Course {code} is a prerequisite of {dependent.CourseCode}. Cannot change the code or delete course.");
        var inCurriculum = (await curriculumContext.GetAll(token)).FirstOrDefault(x =>
            x.CourseCode.Equals(code, StringComparison.OrdinalIgnoreCase) ||
            SplitPrerequisites(x.PrerequisiteCodes).Contains(code, StringComparer.OrdinalIgnoreCase));
        if (inCurriculum is not null)
            throw new InvalidOperationException($"Course {code} is in a major program {inCurriculum.MajorCode}. Cannot change the code or delete course.");
    }

    private async Task EnsureAcyclicPrerequisites(Course candidate, string? originalCode, CancellationToken token)
    {
        if (SplitPrerequisites(candidate.PrerequisiteCodes).Any(code => code.Equals(candidate.CourseCode.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A course cannot be its own prerequisite.");
        var courses = (await courseContext.GetAll(token))
            .Where(x => originalCode is null || !x.CourseCode.Equals(originalCode, StringComparison.OrdinalIgnoreCase))
            .Append(candidate)
            .ToDictionary(x => x.CourseCode.Trim(), StringComparer.OrdinalIgnoreCase);
        // Chỉ kiểm tra chuỗi tiên quyết của môn đang lưu. Một vòng lặp cũ ở
        // nhánh không liên quan không được chặn thao tác thêm/sửa môn khác.
        var cycle = FindCycle(candidate.CourseCode.Trim(),
            code => courses.TryGetValue(code, out var course) ? SplitPrerequisites(course.PrerequisiteCodes) : []);
        if (cycle is not null)
            throw new InvalidOperationException($"Cannot select: creates a prerequisite cycle {string.Join(" → ", cycle)}.");
    }

    /// <summary>
    /// Follows prerequisite links from <paramref name="start"/> and returns the first cycle found
    /// (e.g. A → B → A), or null. Shared by the course catalog and the per-major curriculum.
    /// </summary>
    public static IReadOnlyList<string>? FindCycle(string start, Func<string, IEnumerable<string>> prerequisitesOf)
    {
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();
        IReadOnlyList<string>? Visit(string code)
        {
            if (visiting.Contains(code))
            {
                var index = path.FindIndex(x => x.Equals(code, StringComparison.OrdinalIgnoreCase));
                return path.Skip(Math.Max(0, index)).Append(code).ToList();
            }
            if (!visited.Add(code)) return null;
            visiting.Add(code);
            path.Add(code);
            foreach (var prerequisite in prerequisitesOf(code))
                if (Visit(prerequisite) is { } found) return found;
            path.RemoveAt(path.Count - 1);
            visiting.Remove(code);
            return null;
        }
        return Visit(start);
    }

    public static IEnumerable<string> SplitPrerequisites(string value) =>
        value.Split([';', ',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class ClassSectionService(ClassSectionContextCsv sections, FacultyContextCsv faculties, IEnrollmentContext enrollments,
    IAttendanceSessionContext attendanceSessions, ICourseMaterialContext materials, IAssignmentContext assignments,
    ISemesterContext semesters)
{
    public const int FirstPeriod = 1;
    public const int LastPeriod = 15;

    public async Task<RuleResult> CreateSection(ClassSection section, ICourseContext courses, CancellationToken token = default)
    {
        var all = await sections.GetAllAsync(token);
        section.CourseCode = (section.CourseCode ?? string.Empty).Trim().ToUpperInvariant();
        section.Room = (section.Room ?? string.Empty).Trim();
        section.SectionCode = $"{section.CourseCode}.{(all.Where(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)).Select(x => int.TryParse(x.SectionCode.Split('.').LastOrDefault(), out var number) ? number : 0).DefaultIfEmpty().Max() + 1):D2}";
        if (section.SectionCode.Split('.').Last().Length > 2)
            return RuleResult.Failure("Class code: the course has used up all two-digit numbers.");
        if (all.Any(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("Class code: this class section code already exists.");
        if (await courses.GetByCode(section.CourseCode, token) is null)
            return RuleResult.Failure("Course: the course does not exist.");
        if (!(await faculties.GetAllAsync(token)).Any(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("Lecturer: the lecturer does not exist.");
        // Semester must exist in Semester Management (or already be used by a class); the room is typed freely.
        section.SemesterName = (section.SemesterName ?? string.Empty).Trim();
        var knownSemester = (await semesters.GetAll(token)).Any(x => x.Name.Trim().Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase))
            || all.Any(x => x.SemesterName.Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(section.SemesterName) || !knownSemester)
            return RuleResult.Failure("Semester: choose a semester from Semester Management.");
        if (string.IsNullOrWhiteSpace(section.Room))
            return RuleResult.Failure("Room: enter a room.");
        if (section.Room.Length > 50)
            return RuleResult.Failure("Room: max 50 characters.");
        if (section.DayOfWeek is < 2 or > 8) return RuleResult.Failure("Day: invalid day.");
        if (section.StartPeriod is < FirstPeriod or > LastPeriod) return RuleResult.Failure($"Start period: only periods {FirstPeriod}–{LastPeriod}.");
        if (section.EndPeriod is < FirstPeriod or > LastPeriod || section.EndPeriod < section.StartPeriod)
            return RuleResult.Failure($"End period: must be from the start period to period {LastPeriod}.");
        if (section.MinCapacity < 0) return RuleResult.Failure("Minimum: cannot be less than 0.");
        if (section.MaxCapacity < 1) return RuleResult.Failure("Maximum: must be at least 1.");
        if (section.MinCapacity > section.MaxCapacity) return RuleResult.Failure("Minimum: cannot exceed the maximum capacity.");
        var overlap = all.Where(x => x.Status == SectionStatus.Open && x.SemesterName.Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase)
            && x.DayOfWeek == section.DayOfWeek && x.StartPeriod <= section.EndPeriod && section.StartPeriod <= x.EndPeriod).ToList();
        var roomConflict = overlap.FirstOrDefault(x => x.Room.Equals(section.Room, StringComparison.OrdinalIgnoreCase));
        if (roomConflict is not null) return RuleResult.Failure($"Room: clashes with class {roomConflict.SectionCode}, periods {roomConflict.StartPeriod}–{roomConflict.EndPeriod}.");
        var facultyConflict = overlap.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase));
        if (facultyConflict is not null) return RuleResult.Failure($"Lecturer: teaching clash with class {facultyConflict.SectionCode}, periods {facultyConflict.StartPeriod}–{facultyConflict.EndPeriod}.");
        section.Id = all.Count == 0 ? 1 : all.Max(x => x.Id) + 1;
        section.Status = SectionStatus.Open;
        await sections.AddAsync(section, token);
        return RuleResult.Success("New class section opened for student registration.");
    }

    public async Task<RuleResult> DeleteSection(string sectionCode, CancellationToken token = default)
    {
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x =>
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        if ((await enrollments.GetAll(token)).Any(x => x.SectionId == section.Id ||
            x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("A class with student registration history cannot be deleted. Keep the class to preserve the data.");
        if ((await attendanceSessions.GetAll(token)).Any(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("A class with attendance sessions cannot be deleted.");
        if ((await materials.GetAll(token)).Any(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("A class with learning materials cannot be deleted.");
        if ((await assignments.GetAll(token)).Any(x => x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))
            return RuleResult.Failure("A class with assignments cannot be deleted.");
        await sections.DeleteAsync(section.Id.ToString(), token);
        return RuleResult.Success($"Class deleted {section.SectionCode}.");
    }

    public async Task<RuleResult> AssignFaculty(string sectionCode, string facultyCode, bool confirmConflict = false, CancellationToken token = default)
    {
        var allSections = await sections.GetAllAsync(token);
        var section = allSections.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        if (!(await faculties.GetAllAsync(token)).Any(x => x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase))) return RuleResult.Failure("Lecturer not found.");
        var conflict = allSections.FirstOrDefault(x => x.Id != section.Id && x.FacultyCode.Equals(facultyCode, StringComparison.OrdinalIgnoreCase)
            && x.SemesterName.Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase) && x.DayOfWeek == section.DayOfWeek
            && x.StartPeriod <= section.EndPeriod && section.StartPeriod <= x.EndPeriod);
        if (conflict is not null && !confirmConflict) return RuleResult.Failure($"The lecturer has a clash with class {conflict.SectionCode} (day {conflict.DayOfWeek}, periods {conflict.StartPeriod}-{conflict.EndPeriod}). Tick to confirm and save anyway.");
        section.FacultyCode = facultyCode;
        await sections.UpdateAsync(section, token);
        return RuleResult.Success(conflict is null ? "Lecturer assigned." : $"Assignment confirmed despite a clash with {conflict.SectionCode}.");
    }

    public async Task<RuleResult> UpdateCapacity(string sectionCode, int minCapacity, int maxCapacity, CancellationToken token = default)
    {
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        var current = (await enrollments.GetAll(token)).Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (minCapacity < 0 || maxCapacity <= 0 || minCapacity > maxCapacity) return RuleResult.Failure("Invalid minimum/maximum capacity.");
        if (maxCapacity < current) return RuleResult.Failure($"Max capacity cannot be lower than {current} registered students.");
        section.MinCapacity = minCapacity; section.MaxCapacity = maxCapacity;
        await sections.UpdateAsync(section, token);
        return RuleResult.Success("Capacity limits updated.");
    }

    public async Task<RuleResult> UpdateStatus(string sectionCode, SectionStatus status, CancellationToken token = default)
    {
        if (status is not (SectionStatus.Open or SectionStatus.Closed or SectionStatus.Cancelled))
            return RuleResult.Failure("Invalid class status.");
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        if (status == SectionStatus.Open && section.StartedAt is not null)
            return RuleResult.Failure("The class has launched; registration cannot be reopened.");
        if (section.HasFinished && status is SectionStatus.Open or SectionStatus.Closed)
            return RuleResult.Failure("The class ended after 3 months and cannot be reopened or relaunched.");
        if (status == SectionStatus.Cancelled)
        {
            var count = (await enrollments.GetAll(token)).Count(x => x.Status == EnrollmentStatus.Registered &&
                (x.SectionId == section.Id || x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)));
            if (count > 0) return RuleResult.Failure($"Cannot cancel the class because it has {count} students registered.");
        }
        if (status == SectionStatus.Closed && section.StartedAt is null)
            section.StartedAt = DateTime.Now;
        section.Status = status;
        await sections.UpdateAsync(section, token);
        return RuleResult.Success(status == SectionStatus.Closed
            ? "Class launched and closed to new registrations. Registered students start the 3-month term."
            : "Class status updated.");
    }

    public async Task<RuleResult> ApproveSection(string sectionCode, string? reason, CancellationToken token = default)
    {
        var section = (await sections.GetAllAsync(token)).FirstOrDefault(x =>
            x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        if (section.Status != SectionStatus.Open) return RuleResult.Failure("Only classes open for registration can be approved.");
        var count = (await enrollments.GetAll(token)).Count(x => x.Status == EnrollmentStatus.Registered &&
            (x.SectionId == section.Id || x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)));
        if (count < section.MinCapacity && string.IsNullOrWhiteSpace(reason))
            return RuleResult.Failure($"New class has {count}/{section.MinCapacity} minimum students. A reason is required to approve.");
        return await UpdateStatus(sectionCode, SectionStatus.Closed, token);
    }

    public async Task<RuleResult> UpdateSchedule(string sectionCode, int dayOfWeek, int startPeriod, int endPeriod, string room, bool confirmStudentConflict, CancellationToken token = default)
    {
        var all = await sections.GetAllAsync(token);
        var section = all.FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (section is null) return RuleResult.Failure("Class section not found.");
        room = (room ?? string.Empty).Trim();
        if (dayOfWeek is < 2 or > 8 || startPeriod is < FirstPeriod or > LastPeriod || endPeriod is < FirstPeriod or > LastPeriod || startPeriod > endPeriod)
            return RuleResult.Failure("Invalid day or period. Periods must be 1–15 and the start period cannot be after the end period.");
        if (string.IsNullOrWhiteSpace(room)) return RuleResult.Failure("Choose a room.");
        var changed = new ClassSection { Id = section.Id, SectionCode = section.SectionCode, CourseCode = section.CourseCode,
            FacultyCode = section.FacultyCode, SemesterName = section.SemesterName, Room = room, DayOfWeek = dayOfWeek,
            StartPeriod = startPeriod, EndPeriod = endPeriod, MinCapacity = section.MinCapacity, MaxCapacity = section.MaxCapacity, Status = section.Status };
        var overlaps = all.Where(x => x.Id != section.Id && x.SemesterName.Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase)
            && x.DayOfWeek == dayOfWeek && x.StartPeriod <= endPeriod && startPeriod <= x.EndPeriod).ToList();
        var faculty = overlaps.FirstOrDefault(x => x.FacultyCode.Equals(section.FacultyCode, StringComparison.OrdinalIgnoreCase));
        if (faculty is not null) return RuleResult.Failure($"The lecturer clashes with class {faculty.SectionCode} (periods {faculty.StartPeriod}–{faculty.EndPeriod}).");
        var occupied = overlaps.FirstOrDefault(x => x.Room.Equals(room, StringComparison.OrdinalIgnoreCase));
        if (occupied is not null) return RuleResult.Failure($"Room {room} clashes with class {occupied.SectionCode} (periods {occupied.StartPeriod}–{occupied.EndPeriod}).");
        var registrations = (await enrollments.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered).ToList();
        var members = registrations.Where(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)).Select(x => x.StudentCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rule = new ScheduleConflictRule();
        var affected = members.Where(code => !rule.Check(new Student { StudentCode = code }, changed,
            all.Where(other => other.Id != section.Id && other.SemesterName.Equals(section.SemesterName, StringComparison.OrdinalIgnoreCase) && registrations.Any(e => e.StudentCode.Equals(code, StringComparison.OrdinalIgnoreCase)
                && e.SectionCode.Equals(other.SectionCode, StringComparison.OrdinalIgnoreCase))).ToList()).IsSuccess).ToList();
        if (affected.Count > 0 && !confirmStudentConflict)
            return RuleResult.Failure($"WARNING: {affected.Count} students have clashes: {string.Join(", ", affected)}. Confirm to save.");
        section.DayOfWeek = dayOfWeek; section.StartPeriod = startPeriod; section.EndPeriod = endPeriod; section.Room = room;
        await sections.UpdateAsync(section, token);
        return RuleResult.Success(affected.Count == 0 ? "Class section rescheduled." : $"Rescheduled; {affected.Count} students have clashes: {string.Join(", ", affected)}.");
    }
}

public sealed class EnrollmentService(
    IEnrollmentContext enrollmentContext,
    IStudentContext studentContext,
    ClassSectionContextCsv sectionContext,
    IEnumerable<IRegistrationRule> rules)
{
    public async Task<IReadOnlyList<RuleResult>> CheckAssignmentEligibility(string studentCode, string sectionCode, bool allowCapacityOverflow = false, CancellationToken token = default)
    {
        var student = await studentContext.GetByCode(studentCode, token);
        var target = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (student is null || target is null) return [RuleResult.Failure("Student or class section not found.")];
        if (target.Status != SectionStatus.Open) return [RuleResult.Failure("The class section is not open for assigning students.")];
        var registrations = await enrollmentContext.GetByStudent(studentCode, token);
        if (registrations.Any(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)))
            return [RuleResult.Failure("The student is already registered for this class.")];
        var registeredCodes = registrations.Where(x => x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval)
            .Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registeredSections = (await sectionContext.GetAllAsync(token)).Where(x => registeredCodes.Contains(x.SectionCode)).ToList();
        var occupied = (await enrollmentContext.GetAll(token)).Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var overflowLimit = (int)Math.Ceiling(target.MaxCapacity * 1.1m);
        return rules.Where(rule => rule is not RegistrationPeriodRule).Select(rule => rule is CapacityRule && allowCapacityOverflow && occupied < overflowLimit
            ? RuleResult.Success("Capacity may be exceeded; the extra (max 10%) awaits approval.")
            : rule.Check(student, target, registeredSections)).ToList();
    }

    public async Task<RuleResult> RegisterBatch(IReadOnlyList<(string StudentCode, string SectionCode)> requests, bool allowCapacityOverflow, CancellationToken token = default)
    {
        if (requests.Count == 0) return RuleResult.Failure("Select at least one student.");
        var sections = (await sectionContext.GetAllAsync(token)).ToDictionary(x => x.SectionCode, StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var request in requests)
        {
            var checks = await CheckAssignmentEligibility(request.StudentCode, request.SectionCode, allowCapacityOverflow, token);
            errors.AddRange(checks.Where(x => !x.IsSuccess).Select(x => $"{request.StudentCode}/{request.SectionCode}: {x.Message}"));
        }
        foreach (var studentGroup in requests.GroupBy(x => x.StudentCode, StringComparer.OrdinalIgnoreCase))
        {
            var existing = await enrollmentContext.GetByStudent(studentGroup.Key, token);
            var activeCodes = existing.Where(x => x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval)
                .Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var planned = sections.Values.Where(x => activeCodes.Contains(x.SectionCode)).ToList();
            foreach (var request in studentGroup)
            {
                if (!sections.TryGetValue(request.SectionCode, out var target)) continue;
                if (planned.Any(x => x.SectionCode.Equals(target.SectionCode, StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add($"{studentGroup.Key}/{target.SectionCode}: duplicate row or already registered in this class.");
                    continue;
                }
                foreach (var rule in rules.Where(x => x is CreditLimitRule or ScheduleConflictRule))
                {
                    var check = rule.Check(new Student { StudentCode = studentGroup.Key }, target, planned);
                    if (!check.IsSuccess) errors.Add($"{studentGroup.Key}/{target.SectionCode}: {check.Message}");
                }
                planned.Add(target);
            }
        }
        if (errors.Count > 0) return RuleResult.Failure(string.Join(" | ", errors));
        var maximum = requests.Select(x => x.SectionCode).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(code => code, code => sections[code].MaxCapacity, StringComparer.OrdinalIgnoreCase);
        var current = await enrollmentContext.GetAll(token);
        var pendingCount = 0;
        foreach (var group in requests.GroupBy(x => x.SectionCode, StringComparer.OrdinalIgnoreCase))
        {
            var occupied = current.Count(x => (x.Status is EnrollmentStatus.Registered or EnrollmentStatus.PendingApproval) && x.SectionCode.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            var limit = allowCapacityOverflow ? (int)Math.Ceiling(maximum[group.Key] * 1.1m) : maximum[group.Key];
            if (occupied + group.Count() > limit)
                errors.Add($"Class {group.Key}: remaining {Math.Max(0, limit - occupied)} seats, selected {group.Count()} students.");
            pendingCount += Math.Max(0, occupied + group.Count() - maximum[group.Key]);
        }
        if (errors.Count > 0) return RuleResult.Failure(string.Join(" | ", errors));
        try
        {
            await enrollmentContext.AddBatchEnrollment(requests.Select(x => new Enrollment
            {
                StudentCode = x.StudentCode, SectionCode = x.SectionCode, SectionId = sections[x.SectionCode].Id
            }).ToList(), maximum, allowCapacityOverflow, token);
        }
        catch (InvalidOperationException ex) { return RuleResult.Failure(ex.Message); }
        return RuleResult.Success(pendingCount == 0 ? $"Saved {requests.Count} students to the class." :
            $"Saved {requests.Count} students; {pendingCount} over-capacity cases awaiting approval.");
    }

    public async Task<RuleResult> ApproveOverflow(string studentCode, string sectionCode, CancellationToken token = default)
    {
        try { await enrollmentContext.ApprovePending(studentCode, sectionCode, token); }
        catch (InvalidOperationException ex) { return RuleResult.Failure(ex.Message); }
        return RuleResult.Success($"Over-capacity approved for {studentCode} in class {sectionCode}.");
    }

    public async Task<IReadOnlyList<RuleResult>> CheckEligibility(string studentCode, string sectionCode, bool allowCapacityOverflow = false, CancellationToken token = default)
    {
        var student = await studentContext.GetByCode(studentCode, token);
        var target = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (student is null || target is null) return [RuleResult.Failure("Student or class section not found.")];
        if (target.Status != SectionStatus.Open) return [RuleResult.Failure(target.Status == SectionStatus.Cancelled
            ? "The class section was cancelled; registration is not possible." : "The class section is closed; registration is not possible.")];
        var registrations = await enrollmentContext.GetByStudent(studentCode, token);
        if (registrations.Any(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase)))
            return [RuleResult.Failure("The student is already assigned to this class section.")];
        var sectionCodes = registrations.Where(x => x.Status == EnrollmentStatus.Registered).Select(x => x.SectionCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var registeredSections = (await sectionContext.GetAllAsync(token)).Where(x => sectionCodes.Contains(x.SectionCode)).ToList();
        var allEnrollments = await enrollmentContext.GetAll(token);
        var currentCapacity = allEnrollments.Count(x => x.Status == EnrollmentStatus.Registered && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var overflowCapacity = (int)Math.Ceiling(target.MaxCapacity * 1.1m);
        return rules.Select(rule => rule is CapacityRule && allowCapacityOverflow && currentCapacity < overflowCapacity
            ? RuleResult.Success("Allow up to 10% over capacity.")
            : rule.Check(student, target, registeredSections)).ToList();
    }

    public async Task<RuleResult> Register(string studentCode, string sectionCode, bool allowCapacityOverflow = false, CancellationToken token = default)
    {
        var results = await CheckEligibility(studentCode, sectionCode, allowCapacityOverflow, token);
        var failure = results.FirstOrDefault(result => !result.IsSuccess);
        if (failure is not null) return failure;
        var all = await enrollmentContext.GetAll(token);
        var target = (await sectionContext.GetAllAsync(token)).First(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        var enrollment = new Enrollment { Id = all.Count == 0 ? 1 : all.Max(x => x.Id) + 1, StudentCode = studentCode, SectionId = target.Id, SectionCode = sectionCode, RegisteredAt = DateTime.Now };
        await enrollmentContext.AddEnrollment(enrollment, token);
        // The enrollment is stored as Registered right away; what still waits for the Admin is the class
        // itself (Open → approved), which decides when it appears on the timetable.
        return RuleResult.Success($"Registered — status: {StatusText(enrollment.Status)}. Class {target.SectionCode} will appear on the timetable after Admin approves the class.");
    }

    /// <summary>Display text for the stored enrollment status (CSV values are unchanged).</summary>
    public static string StatusText(EnrollmentStatus status) => status switch
    {
        EnrollmentStatus.Registered => "Registered",
        EnrollmentStatus.PendingApproval => "Over-capacity pending",
        EnrollmentStatus.Cancelled => "Cancelled",
        EnrollmentStatus.Completed => "Completed",
        _ => status.ToString()
    };
    public async Task<RuleResult> ForceRegister(string studentCode, string sectionCode, CancellationToken token = default)
    {
        var student = await studentContext.GetByCode(studentCode, token);
        var target = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase));
        if (student is null || target is null) return RuleResult.Failure("Student or class section not found.");
        var all = await enrollmentContext.GetAll(token);
        if (all.Any(x => x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase) && x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase) && x.Status == EnrollmentStatus.Registered))
            return RuleResult.Failure("The student is already registered for this class.");
        await enrollmentContext.AddEnrollment(new Enrollment { Id = all.Count == 0 ? 1 : all.Max(x => x.Id) + 1, StudentCode = studentCode, SectionId = target.Id, SectionCode = sectionCode, RegisteredAt = DateTime.Now }, token);
        return RuleResult.Success($"Forced registration succeeded — status: {StatusText(EnrollmentStatus.Registered)}.");
    }
    public async Task<RuleResult> Cancel(string studentCode, string sectionCode, CancellationToken token = default)
    {
        try { await enrollmentContext.DeleteEnrollment(studentCode, sectionCode, token); return RuleResult.Success($"Registration cancelled — status: {StatusText(EnrollmentStatus.Cancelled)}."); }
        catch (KeyNotFoundException) { return RuleResult.Failure("Registration not found."); }
    }
}

public sealed class GradeService(
    IGradeContext gradeContext,
    IEnrollmentContext enrollmentContext,
    IStudentContext studentContext,
    ClassSectionContextCsv sectionContext,
    ICourseContext courseContext,
    IMajorContext majorContext,
    ICurriculumContext curriculumContext,
    AssignmentGradeSync gradeSync)
{
    public async Task<StudentResultsViewModel?> GetLockedTranscript(string studentCode, CancellationToken token = default)
    {
        var result = await GetStudentResults(studentCode, token);
        return result is null ? null : result with
        {
            Semesters = result.Semesters.Select(semester => semester with
            {
                Courses = semester.Courses.Where(course => course.LockedGrade is not null).ToList()
            }).Where(semester => semester.Courses.Count > 0).ToList()
        };
    }

    public async Task<IReadOnlyList<(Course Course, string Status, string MissingPrerequisites)>> GetCurriculum(
        string studentCode, CancellationToken token = default)
    {
        var courses = await courseContext.GetAll(token);
        // When the student's major has a curriculum, show only its courses with the major's prerequisites;
        // otherwise keep the full catalog with catalog prerequisites.
        var majorName = (await studentContext.GetByCode(studentCode, token))?.Major.Trim() ?? string.Empty;
        var major = (await majorContext.GetAll(token)).FirstOrDefault(x => x.Name.Trim().Equals(majorName, StringComparison.OrdinalIgnoreCase));
        IReadOnlyList<CurriculumCourse> plan = major is null ? [] : await curriculumContext.GetByMajor(major.Code, token);
        if (plan.Count > 0)
        {
            var byCode = plan.ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
            courses = courses.Where(x => byCode.ContainsKey(x.CourseCode)).Select(x => new Course
            {
                Id = x.Id, CourseCode = x.CourseCode, NameVi = x.NameVi, NameEn = x.NameEn, TotalCredits = x.TotalCredits,
                WeightAttendance = x.WeightAttendance, WeightPractical = x.WeightPractical, WeightMidterm = x.WeightMidterm,
                // Prerequisites = môn tiên quyết của danh mục môn học ∪ môn tiên quyết trong chương trình ngành.
                // Trùng với cách PrerequisiteRule kiểm tra khi đăng ký and trang Course Registration hiển thị.
                // Previous đây chỉ lấy phần của ngành nên MKS0202 (tiên quyết MKT02034 ở danh mục) hiện "None".
                WeightFinal = x.WeightFinal,
                PrerequisiteCodes = string.Join(", ", CourseService.SplitPrerequisites(x.PrerequisiteCodes)
                    .Concat(CourseService.SplitPrerequisites(byCode[x.CourseCode].PrerequisiteCodes))
                    .Distinct(StringComparer.OrdinalIgnoreCase))
            }).ToList();
        }
        var enrollments = (await enrollmentContext.GetByStudent(studentCode, token))
            .Where(x => x.Status != EnrollmentStatus.Cancelled).ToList();
        var sections = (await sectionContext.GetAllAsync(token))
            .ToDictionary(x => x.SectionCode, StringComparer.OrdinalIgnoreCase);
        var grades = (await gradeContext.GetAll(token)).Where(x => x.IsLocked)
            .GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.First());
        var passed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var studying = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var enrollment in enrollments)
        {
            if (!sections.TryGetValue(enrollment.SectionCode, out var section)) continue;
            if (grades.TryGetValue(enrollment.Id, out var grade))
            {
                if (grade.ScoreGpa4 >= 1m) passed.Add(section.CourseCode);
            }
            else if (enrollment.Status == EnrollmentStatus.Registered && section.IsStudying) studying.Add(section.CourseCode);
            else if (enrollment.Status == EnrollmentStatus.Registered && section.HasFinished) finished.Add(section.CourseCode);
        }
        return courses.OrderBy(x => x.CourseCode).Select(course =>
        {
            var required = course.PrerequisiteCodes.Split([';', ',', '|'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var missing = required.Where(code => !passed.Contains(code)).ToList();
            var status = passed.Contains(course.CourseCode) ? "Passed" :
                studying.Contains(course.CourseCode) ? "Studying" :
                finished.Contains(course.CourseCode) ? "Completed, awaiting grade" :
                missing.Count > 0 ? "Not yet eligible" : "Not taken";
            return (Course: course, Status: status, MissingPrerequisites: string.Join(", ", missing));
        }).ToList();
    }

    public async Task<StudentResultsViewModel?> GetStudentResults(string studentCode, CancellationToken token = default)
    {
        var student = await studentContext.GetByCode(studentCode, token);
        if (student is null) return null;
        var enrollments = await enrollmentContext.GetByStudent(studentCode, token);
        var locked = (await gradeContext.GetAll(token)).Where(x => x.IsLocked)
            .GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.First());
        var sections = (await sectionContext.GetAllAsync(token)).ToDictionary(x => x.SectionCode, StringComparer.OrdinalIgnoreCase);
        var courses = (await courseContext.GetAll(token)).ToDictionary(x => x.CourseCode, StringComparer.OrdinalIgnoreCase);
        var rows = new List<(string Semester, StudentResultsViewModel.CourseResult Course)>();
        foreach (var enrollment in enrollments.Where(x => x.Status != EnrollmentStatus.Cancelled))
        {
            if (!sections.TryGetValue(enrollment.SectionCode, out var section) ||
                !courses.TryGetValue(section.CourseCode, out var course)) continue;
            locked.TryGetValue(enrollment.Id, out var grade);
            rows.Add((section.SemesterName, new(section.SectionCode, course.CourseCode, course.NameVi,
                course.TotalCredits, grade)));
        }
        var semesters = rows.GroupBy(x => x.Semester).OrderByDescending(x => x.Key)
            .Select(group =>
            {
                var items = group.Select(x => x.Course).ToList();
                var graded = items.Where(x => x.LockedGrade is not null).ToList();
                var credits = graded.Sum(x => x.Credits);
                var gpa = credits == 0 ? 0 : Math.Round(graded.Sum(x => x.Credits * x.LockedGrade!.ScoreGpa4) / credits, 2);
                return new StudentResultsViewModel.Semester(group.Key, items, gpa,
                    graded.Where(x => x.LockedGrade!.ScoreGpa4 >= 1m).Sum(x => x.Credits));
            }).ToList();
        var allGraded = rows.Select(x => x.Course).Where(x => x.LockedGrade is not null).ToList();
        var allCredits = allGraded.Sum(x => x.Credits);
        var calculated = allCredits == 0 ? 0 : Math.Round(allGraded.Sum(x => x.Credits * x.LockedGrade!.ScoreGpa4) / allCredits, 2);
        return new StudentResultsViewModel(student, semesters, calculated, allCredits,
            allGraded.Where(x => x.LockedGrade!.ScoreGpa4 >= 1m).Sum(x => x.Credits),
            calculated != student.Cpa);
    }

    public Task<IReadOnlyList<GradeRecord>> GetBySection(string sectionCode, CancellationToken token = default) =>
        gradeContext.GetBySection(sectionCode, token);

    public async Task<bool> IsLocked(string sectionCode, CancellationToken token = default)
    {
        var grades = await gradeContext.GetBySection(sectionCode, token);
        return grades.Count > 0 && grades.All(x => x.IsLocked);
    }

    /// <summary>
    /// Draft save from Grade Entry. Draft rows are real data but NOT official: the transcript, GPA/CPA and credits
    /// only read locked rows. Components linked to assignments are always taken from assignment scores on the
    /// server; values posted for them are ignored. A blank unlinked column stays "pending" (no TOTAL).
    /// </summary>
    public async Task<IReadOnlyList<GradeSyncChange>> SaveGrades(string sectionCode, IReadOnlyList<GradeEntryInput> entries, CancellationToken token = default)
    {
        if (await IsLocked(sectionCode, token))
            throw new InvalidOperationException("The grade sheet is locked and cannot be edited.");
        return await gradeSync.SaveEntries(sectionCode, entries, token);
    }

    public async Task<GradeImportResult> ImportCsv(string sectionCode, string csvText, CancellationToken token = default)
    {
        var data = await gradeSync.GetSection(sectionCode, token);
        var registrations = data.Registrations;
        var progress = await gradeSync.GetProgress(data, token);
        var registrationByStudent = registrations.ToDictionary(x => x.StudentCode, StringComparer.OrdinalIgnoreCase);
        var lines = csvText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var errors = new List<string>();
        var imported = new List<GradeEntryInput>();
        if (lines.Length == 0 || !ParseCsvLine(lines[0]).Take(5).SequenceEqual(["MSSV", "CC", "TH", "GK", "CK"], StringComparer.OrdinalIgnoreCase))
            return new GradeImportResult(0, ["The header row must be: MSSV,CC,TH,GK,CK."]);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var lineIndex = 1; lineIndex < lines.Length; lineIndex++)
        {
            var columns = ParseCsvLine(lines[lineIndex]);
            var lineNo = lineIndex + 1;
            if (columns.Count != 5) { errors.Add($"Row {lineNo}: must have exactly 5 columns."); continue; }
            var studentCode = columns[0].Trim();
            if (!seen.Add(studentCode)) { errors.Add($"Row {lineNo}: MSSV {studentCode} duplicated."); continue; }
            if (!registrationByStudent.TryGetValue(studentCode, out var enrollment)) { errors.Add($"Row {lineNo}: MSSV {studentCode} is not in the class."); continue; }
            var scores = new decimal?[4];
            var valid = true;
            var linked = progress[enrollment.Id];
            for (var i = 0; i < 4; i++)
            {
                var component = GradeComponents.All[i];
                var raw = columns[i + 1].Trim();
                if (linked.TryGetValue(component, out var p))
                {
                    // Linked columns come only from assignment scores: blank or the same value is accepted, anything else
                    // is rejected so an import never silently overwrites them.
                    if (raw.Length == 0) continue;
                    if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var given) || p.Value is null || Math.Abs(given - p.Value.Value) > 0.01m)
                    { errors.Add($"Row {lineNo}: {GradeComponents.Code(component)} is linked to assignments ({p.Graded}/{p.Total} graded) and cannot be imported; leave it blank."); valid = false; }
                    continue;
                }
                if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 10)
                { errors.Add(raw.Length == 0
                    ? $"Row {lineNo}: {GradeComponents.Code(component)} is empty (enter a score from 0 to 10)."
                    : $"Row {lineNo}: {GradeComponents.Code(component)} score \"{raw}\" is invalid (must be from 0 to 10)."); valid = false; }
                else scores[i] = value;
            }
            if (valid) imported.Add(new GradeEntryInput { EnrollmentId = enrollment.Id, ScoreAttendance = scores[0], ScorePractical = scores[1], ScoreMidterm = scores[2], ScoreFinal = scores[3] });
        }
        if (errors.Count > 0) return new GradeImportResult(0, errors);
        // Import keeps each student's existing note (the CSV has no note column).
        var notes = (await gradeContext.GetAll(token)).ToDictionary(x => x.EnrollmentId, x => x.Note);
        foreach (var entry in imported) entry.Note = notes.GetValueOrDefault(entry.EnrollmentId, string.Empty);
        await SaveGrades(sectionCode, imported, token);
        return new GradeImportResult(imported.Count, []);
    }

    /// <summary>
    /// "Lock &amp; submit" is the official publish in this app (there is no separate approval step): locked rows are
    /// what the transcript, GPA/CPA and cumulative credits read. Refused while any weighted component is missing or
    /// incomplete. CPA/credits are recomputed from ALL locked rows from scratch, so lock/unlock never double-counts.
    /// </summary>
    public async Task<IReadOnlyList<Student>> LockGrades(string sectionCode, CancellationToken token = default, bool allowIncomplete = false)
    {
        var data = await gradeSync.GetSection(sectionCode, token);
        await gradeSync.LockSection(sectionCode, allowIncomplete, token);
        return await RefreshStudentSummaries(data.Registrations.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase), token);
    }

    /// <summary>Unlock (existing admin feature): rows become drafts again and CPA/credits are recomputed without them.</summary>
    public async Task<IReadOnlyList<Student>> UnlockGrades(string sectionCode, CancellationToken token = default)
    {
        var (_, _, registrations) = await GetSectionData(sectionCode, token);
        var ids = registrations.Select(x => x.Id).ToHashSet();
        var grades = (await gradeContext.GetAll(token)).Where(x => ids.Contains(x.EnrollmentId)).ToList();
        if (!grades.Any(x => x.IsLocked)) throw new InvalidOperationException("The class has no locked grades.");
        await gradeContext.UnlockSection(registrations.Select(x => x.Id).ToArray(), token);
        return await RefreshStudentSummaries(registrations.Select(x => x.StudentCode).ToHashSet(StringComparer.OrdinalIgnoreCase), token);
    }

    private async Task<IReadOnlyList<Student>> RefreshStudentSummaries(HashSet<string> affectedCodes, CancellationToken token)
    {
        var students = (await studentContext.GetAll(token)).Where(x => affectedCodes.Contains(x.StudentCode)).ToList();
        var enrollments = await enrollmentContext.GetAll(token); var grades = await gradeContext.GetAll(token); var sections = await sectionContext.GetAllAsync(token); var courses = await courseContext.GetAll(token);
        foreach (var student in students)
        {
            var studentEnrollments = enrollments.Where(x => x.StudentCode.Equals(student.StudentCode, StringComparison.OrdinalIgnoreCase)).ToList();
            var locked = grades.Where(g => g.IsLocked && studentEnrollments.Any(e => e.Id == g.EnrollmentId)).ToList();
            var weighted = new List<(int Credits, decimal Gpa)>();
            foreach (var grade in locked) { var enrollment = studentEnrollments.First(e => e.Id == grade.EnrollmentId); var section = sections.FirstOrDefault(x => x.SectionCode.Equals(enrollment.SectionCode, StringComparison.OrdinalIgnoreCase)); var course = section is null ? null : courses.FirstOrDefault(x => x.CourseCode.Equals(section.CourseCode, StringComparison.OrdinalIgnoreCase)); if (course is not null) weighted.Add((course.TotalCredits, grade.ScoreGpa4)); }
            var creditSum = weighted.Sum(x => x.Credits);
            student.CumulativeCredits = creditSum; student.Cpa = creditSum == 0 ? 0 : Math.Round(weighted.Sum(x => x.Credits * x.Gpa) / creditSum, 2);
            await studentContext.UpdateStudent(student.StudentCode, student, token);
        }
        return students;
    }

    private async Task<(ClassSection Section, Course Course, IReadOnlyList<Enrollment> Registrations)> GetSectionData(string sectionCode, CancellationToken token)
    {
        var section = (await sectionContext.GetAllAsync(token)).FirstOrDefault(x => x.SectionCode.Equals(sectionCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Class not found {sectionCode}.");
        var course = await courseContext.GetByCode(section.CourseCode, token) ?? throw new KeyNotFoundException($"Course not found {section.CourseCode}.");
        var registrations = (await enrollmentContext.GetAll(token)).Where(x => x.Status == EnrollmentStatus.Registered &&
            (x.SectionId == section.Id || (x.SectionId == 0 && x.SectionCode.Equals(section.SectionCode, StringComparison.OrdinalIgnoreCase)))).ToList();
        return (section, course, registrations);
    }

    private static void ValidateScores(GradeRecord grade)
    {
        if (new[] { grade.ScoreAttendance, grade.ScorePractical, grade.ScoreMidterm, grade.ScoreFinal }.Any(x => x is < 0 or > 10))
            throw new InvalidOperationException("Grades must be between 0 and 10.");
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>(); var value = new StringBuilder(); var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"' && quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
            else if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { result.Add(value.ToString()); value.Clear(); }
            else value.Append(c);
        }
        result.Add(value.ToString()); return result;
    }
}

public interface IAuditLogService { Task AddAsync(AuditLog log, CancellationToken token = default); }
public sealed class AuditLogService(IAuditLogRepository repository) : IAuditLogService
{ public Task AddAsync(AuditLog log, CancellationToken token = default) => repository.AddAsync(log, token); }
