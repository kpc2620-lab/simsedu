using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;

namespace MANAGERMENT_STUDENT_SIMS.Data;

// Seeds the academic CSV files only. Accounts, permissions and the audit log live in SQL Server and come from
// Database/SimsDb.sql (run at startup by SqlDatabaseInitializer).
public sealed class CsvDataSeeder(
    IUserRepository users,
    StudentContextCsv students,
    FacultyContextCsv faculties,
    CourseContextCsv courses,
    ClassSectionContextCsv sections,
    EnrollmentContextCsv enrollments,
    AttendanceContextCsv attendance,
    GradeContextCsv grades,
    RegistrationPeriodContextCsv registrationPeriods,
    IWebHostEnvironment environment)
{
    private bool HasData(string fileName)
    {
        var path = Path.Combine(environment.ContentRootPath, "App_Data", fileName);
        return File.Exists(path) && new FileInfo(path).Length > 0;
    }

    public async Task SeedAsync(CancellationToken token = default)
    {
        // Sample-data adjustments below apply only to files created by this startup, never to data
        // that already exists (and may have been edited by users).
        var freshSections = !HasData("classsections.csv");
        var freshEnrollments = !HasData("enrollments.csv");
        await students.SeedAsync(StudentRows, token); await faculties.SeedAsync(FacultyRows, token); await courses.SeedAsync(CourseRows, token); await sections.SeedAsync(SectionRows, token); await enrollments.SeedAsync(EnrollmentRows, token); await attendance.SeedAsync(AttendanceRows, token); await grades.SeedAsync(GradeRows, token);
        await registrationPeriods.SeedAsync([new RegistrationPeriod { Id = 1, SemesterName = "Học kỳ 1 - 2024-2025", StartAt = DateTime.Now.AddMonths(-1), EndAt = DateTime.Now.AddMonths(2), Status = RegistrationPeriodStatus.Open }], token);
        await NormalizeLegacySeedAsync(token);
        if (freshSections) await AdjustFreshSectionsAsync(token);
        if (freshEnrollments) await AdjustFreshEnrollmentsAsync(token);
    }

    /// <summary>
    /// Migrates rows still in the old sample format (student SE1841, section IT1010.H1).
    /// Every step is guarded by the old value, so it writes nothing once the data is migrated.
    /// </summary>
    private async Task NormalizeLegacySeedAsync(CancellationToken token)
    {
        var legacyStudent = await students.GetByCode("SE1841", token);
        if (legacyStudent is not null && await students.GetByCode("SV2024001", token) is null)
        {
            legacyStudent.StudentCode = "SV2024001"; legacyStudent.Username = "SV2024001"; legacyStudent.RelatedEntityId = "SV2024001";
            legacyStudent.ClassName = "K24-CNTT1"; legacyStudent.Cohort = "K24";
            await students.UpdateStudent("SE1841", legacyStudent, token);
            var account = (await users.GetAllAsync(token)).FirstOrDefault(x => x.RelatedEntityId == "SE1841");
            if (account is not null) { account.Username = "SV2024001"; account.RelatedEntityId = "SV2024001"; await users.UpdateAsync(account, token); }
        }

        var allSections = await sections.GetAllAsync(token);
        var legacySection = allSections.FirstOrDefault(x => x.SectionCode == "IT1010.H1");
        if (legacySection is not null) { legacySection.SectionCode = "IT1010.01"; await sections.UpdateAsync(legacySection, token); }

        var allEnrollments = await enrollments.GetAll(token);
        foreach (var enrollment in allEnrollments.Where(x => x.StudentCode == "SE1841" || x.SectionCode == "IT1010.H1"))
        {
            if (enrollment.StudentCode == "SE1841") enrollment.StudentCode = "SV2024001";
            if (enrollment.SectionCode == "IT1010.H1") enrollment.SectionCode = "IT1010.01";
            await enrollments.UpdateAsync(enrollment, token);
        }
    }

    // Only for a classsections.csv created by this startup: an Admin may set MinCapacity = 0 on purpose.
    private async Task AdjustFreshSectionsAsync(CancellationToken token)
    {
        foreach (var section in (await sections.GetAllAsync(token)).Where(x => x.MinCapacity == 0))
        {
            section.MinCapacity = section.Id == 3 ? 3 : 10;
            await sections.UpdateAsync(section, token);
        }
    }

    // Only for an enrollments.csv created by this startup; these steps address rows by Id and
    // would otherwise overwrite real registrations on every launch.
    private async Task AdjustFreshEnrollmentsAsync(CancellationToken token)
    {
        var allEnrollments = await enrollments.GetAll(token);
        var databasePrerequisite = allEnrollments.FirstOrDefault(x => x.Id == 2);
        if (databasePrerequisite is not null) { databasePrerequisite.Status = EnrollmentStatus.Completed; await enrollments.UpdateAsync(databasePrerequisite, token); }
        var conflictingSection = allEnrollments.FirstOrDefault(x => x.Id == 4);
        if (conflictingSection is not null) { conflictingSection.StudentCode = "SV2023005"; await enrollments.UpdateAsync(conflictingSection, token); }
        var invalidWebRegistration = allEnrollments.FirstOrDefault(x => x.Id == 8);
        if (invalidWebRegistration is not null) { invalidWebRegistration.Status = EnrollmentStatus.Cancelled; await enrollments.UpdateAsync(invalidWebRegistration, token); }

        allEnrollments = await enrollments.GetAll(token);
        var programmingPrerequisite = allEnrollments.FirstOrDefault(x => x.StudentCode == "SV2024001" && x.SectionCode == "IT1010.01");
        if (programmingPrerequisite is null)
        {
            programmingPrerequisite = new Enrollment { Id = allEnrollments.Select(x => x.Id).DefaultIfEmpty().Max() + 1, StudentCode = "SV2024001", SectionId = 4, SectionCode = "IT1010.01", RegisteredAt = DateTime.Now.AddMonths(-6), Status = EnrollmentStatus.Completed };
            await enrollments.AddEnrollment(programmingPrerequisite, token);
        }
        var allGrades = await grades.GetAll(token);
        foreach (var enrollment in new[] { databasePrerequisite, programmingPrerequisite }.Where(x => x is not null).Cast<Enrollment>())
        {
            if (allGrades.All(x => x.EnrollmentId != enrollment.Id))
                await grades.AddGrade(new GradeRecord { Id = allGrades.Select(x => x.Id).DefaultIfEmpty().Max() + 1, EnrollmentId = enrollment.Id, ScoreAttendance = 8, ScorePractical = 8, ScoreMidterm = 8, ScoreFinal = 8, ScoreTotal10 = 8, LetterGrade = "B+", ScoreGpa4 = 3.5m, IsLocked = true }, token);
            allGrades = await grades.GetAll(token);
        }
    }

    private static readonly Student[] StudentRows =
    [
        new() { Id=3, Username="SV2024001", FullName="Trần Gia Huy", Email="huytg@students.sims.edu.vn", Role="Student", DepartmentName="Công nghệ Thông tin", StudentCode="SV2024001", ClassName="K24-CNTT1", Major="Công nghệ Thông tin", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=42, Cpa=3.21m, DateOfBirth=new(2005,3,12), Gender="Nam", Phone="0901000001", Cohort="K24" },
        new() { Id=4, FullName="Trần Quốc Bảo", Email="quocbao@students.sims.edu.vn", Role="Student", DepartmentName="Công nghệ Thông tin", StudentCode="SV2023002", ClassName="K23-CNTT1", Major="Công nghệ Thông tin", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=38, Cpa=3.05m, DateOfBirth=new(2005,7,21), Gender="Nam", Phone="0901000002", Cohort="K23" },
        new() { Id=5, FullName="Lê Thu Hà", Email="thuha@students.sims.edu.vn", Role="Student", DepartmentName="Hệ thống Thông tin", StudentCode="SV2023003", ClassName="K23-HTTT1", Major="Hệ thống Thông tin", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=40, Cpa=3.35m, DateOfBirth=new(2005,10,5), Gender="Nữ", Phone="0901000003", Cohort="K23" },
        new() { Id=6, FullName="Phạm Gia Huy", Email="giahuy@students.sims.edu.vn", Role="Student", DepartmentName="Kỹ thuật Phần mềm", StudentCode="SV2022004", ClassName="K22-KTPM1", Major="Kỹ thuật Phần mềm", AcademicStatus=AcademicStatus.Reserved, CumulativeCredits=62, Cpa=2.88m, DateOfBirth=new(2004,2,18), Gender="Nam", Phone="0901000004", Cohort="K22" },
        new() { Id=7, FullName="Đỗ Khánh Linh", Email="khanhlinh@students.sims.edu.vn", Role="Student", DepartmentName="Công nghệ Thông tin", StudentCode="SV2023005", ClassName="K23-CNTT2", Major="Công nghệ Thông tin", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=36, Cpa=3.18m, DateOfBirth=new(2005,8,14), Gender="Nữ", Phone="0901000005", Cohort="K23" },
        new() { Id=8, FullName="Vũ Hoàng Nam", Email="hoangnam@students.sims.edu.vn", Role="Student", DepartmentName="Khoa học Máy tính", StudentCode="SV2022006", ClassName="K22-KHMT1", Major="Khoa học Máy tính", AcademicStatus=AcademicStatus.AcademicWarning, CumulativeCredits=58, Cpa=2.15m, DateOfBirth=new(2004,6,9), Gender="Nam", Phone="0901000006", Cohort="K22" },
        new() { Id=9, FullName="Nguyễn Ngọc Mai", Email="ngocmai@students.sims.edu.vn", Role="Student", DepartmentName="Hệ thống Thông tin", StudentCode="SV2024007", ClassName="K24-HTTT1", Major="Hệ thống Thông tin", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=18, Cpa=3.42m, DateOfBirth=new(2006,1,25), Gender="Nữ", Phone="0901000007", Cohort="K24" },
        new() { Id=10, FullName="Bùi Đức Anh", Email="ducanh@students.sims.edu.vn", Role="Student", DepartmentName="Kỹ thuật Phần mềm", StudentCode="SV2024008", ClassName="K24-KTPM1", Major="Kỹ thuật Phần mềm", AcademicStatus=AcademicStatus.Studying, CumulativeCredits=20, Cpa=3.10m, DateOfBirth=new(2006,11,2), Gender="Nam", Phone="0901000008", Cohort="K24" }
    ];
    private static readonly Faculty[] FacultyRows = [new(){Id=2,Role="Faculty",FacultyCode="GV001",FullName="ThS. Trần Minh Khang",Email="khang.tm@sims.edu.vn",Phone="0902000001",DepartmentName="Công nghệ Thông tin",AcademicDegree="Thạc sĩ"},new(){Id=11,Role="Faculty",FacultyCode="GV002",FullName="TS. Nguyễn Thu Hương",Email="huong.nt@sims.edu.vn",Phone="0902000002",DepartmentName="Công nghệ Thông tin",AcademicDegree="Tiến sĩ"}];
    private static readonly Course[] CourseRows = [new(){Id=1,CourseCode="IT1010",NameVi="Nhập môn lập trình",NameEn="Introduction to Programming",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.2m,WeightMidterm=.2m,WeightFinal=.5m},new(){Id=2,CourseCode="IT2125",NameVi="Cơ sở dữ liệu",NameEn="Database Systems",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.2m,WeightMidterm=.2m,WeightFinal=.5m,PrerequisiteCodes="IT1010"},new(){Id=3,CourseCode="IT3030",NameVi="Lập trình ứng dụng",NameEn="Application Programming",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.2m,WeightMidterm=.2m,WeightFinal=.5m,PrerequisiteCodes="IT2125"},new(){Id=4,CourseCode="CS2004",NameVi="Cấu trúc dữ liệu",NameEn="Data Structures",TotalCredits=4,WeightAttendance=.1m,WeightPractical=.2m,WeightMidterm=.2m,WeightFinal=.5m,PrerequisiteCodes="IT1010"},new(){Id=5,CourseCode="WEB3010",NameVi="Phát triển ứng dụng Web",NameEn="Web Application Development",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.3m,WeightMidterm=.2m,WeightFinal=.4m,PrerequisiteCodes="IT3030"},new(){Id=6,CourseCode="SE4001",NameVi="Công nghệ phần mềm",NameEn="Software Engineering",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.2m,WeightMidterm=.3m,WeightFinal=.4m,PrerequisiteCodes="IT2125"},new(){Id=7,CourseCode="INT3306",NameVi="Phát triển ứng dụng Web",NameEn="Web Application Development",TotalCredits=3,WeightAttendance=.1m,WeightPractical=.3m,WeightMidterm=.2m,WeightFinal=.4m,PrerequisiteCodes="CS2004"}];
    private static readonly ClassSection[] SectionRows = [new(){Id=1,SectionCode="IT3030.01",CourseCode="IT3030",FacultyCode="GV001",SemesterName="Học kỳ 1 - 2024-2025",Room="B302-02",DayOfWeek=3,StartPeriod=1,EndPeriod=3,MinCapacity=3,MaxCapacity=10},new(){Id=2,SectionCode="IT2125.02",CourseCode="IT2125",FacultyCode="GV001",SemesterName="Học kỳ 1 - 2024-2025",Room="P305-E3",DayOfWeek=5,StartPeriod=1,EndPeriod=4,MinCapacity=1,MaxCapacity=50},new(){Id=3,SectionCode="CS2004.01",CourseCode="CS2004",FacultyCode="GV002",SemesterName="Học kỳ 1 - 2024-2025",Room="A101",DayOfWeek=5,StartPeriod=2,EndPeriod=4,MinCapacity=2,MaxCapacity=2},new(){Id=4,SectionCode="IT1010.01",CourseCode="IT1010",FacultyCode="GV001",SemesterName="Học kỳ 2 - 2023-2024",Room="B201",DayOfWeek=2,StartPeriod=1,EndPeriod=3,MinCapacity=0,MaxCapacity=40,Status=SectionStatus.Completed},new(){Id=5,SectionCode="WEB3010.01",CourseCode="WEB3010",FacultyCode="GV002",SemesterName="Học kỳ 1 - 2024-2025",Room="LAB-03",DayOfWeek=6,StartPeriod=1,EndPeriod=4,MinCapacity=2,MaxCapacity=35},new(){Id=6,SectionCode="INT3306.01",CourseCode="INT3306",FacultyCode="GV001",SemesterName="Học kỳ 1 - 2024-2025",Room="G2-201",DayOfWeek=4,StartPeriod=1,EndPeriod=3,MinCapacity=2,MaxCapacity=45}];
    private static readonly Enrollment[] EnrollmentRows = [new(){Id=1,StudentCode="SV2024001",SectionId=1,SectionCode="IT3030.01",RegisteredAt=DateTime.Now},new(){Id=2,StudentCode="SV2024001",SectionId=2,SectionCode="IT2125.02",RegisteredAt=DateTime.Now,Status=EnrollmentStatus.Completed},new(){Id=3,StudentCode="SV2023002",SectionId=2,SectionCode="IT2125.02",RegisteredAt=DateTime.Now},new(){Id=4,StudentCode="SV2024001",SectionId=3,SectionCode="CS2004.01",RegisteredAt=DateTime.Now},new(){Id=5,StudentCode="SV2022004",SectionId=3,SectionCode="CS2004.01",RegisteredAt=DateTime.Now},new(){Id=6,StudentCode="SV2023002",SectionId=4,SectionCode="IT1010.01",RegisteredAt=DateTime.Now,Status=EnrollmentStatus.Completed},new(){Id=7,StudentCode="SV2023005",SectionId=4,SectionCode="IT1010.01",RegisteredAt=DateTime.Now,Status=EnrollmentStatus.Completed},new(){Id=8,StudentCode="SV2024007",SectionId=5,SectionCode="WEB3010.01",RegisteredAt=DateTime.Now},new(){Id=9,StudentCode="SV2024001",SectionId=6,SectionCode="INT3306.01",RegisteredAt=DateTime.Now},new(){Id=10,StudentCode="SV2024001",SectionId=4,SectionCode="IT1010.01",RegisteredAt=DateTime.Now,Status=EnrollmentStatus.Completed}];
    private static readonly AttendanceRecord[] AttendanceRows = [new(){Id=1,EnrollmentId=1,SessionNo=1,Status=AttendanceStatus.Present},new(){Id=2,EnrollmentId=1,SessionNo=2,Status=AttendanceStatus.Late},new(){Id=3,EnrollmentId=2,SessionNo=1,Status=AttendanceStatus.Present},new(){Id=4,EnrollmentId=3,SessionNo=1,Status=AttendanceStatus.Absent,Note="Vắng không phép"}];
    private static readonly GradeRecord[] GradeRows = [new(){Id=1,EnrollmentId=1,ScoreAttendance=9,ScorePractical=8,ScoreMidterm=7.5m,ScoreFinal=8,ScoreTotal10=8,LetterGrade="B",ScoreGpa4=3},new(){Id=2,EnrollmentId=6,ScoreAttendance=8,ScorePractical=8,ScoreMidterm=7,ScoreFinal=8,ScoreTotal10=7.8m,LetterGrade="B",ScoreGpa4=3,IsLocked=true},new(){Id=3,EnrollmentId=7,ScoreAttendance=9,ScorePractical=8.5m,ScoreMidterm=8,ScoreFinal=8.5m,ScoreTotal10=8.5m,LetterGrade="A",ScoreGpa4=4,IsLocked=true},new(){Id=4,EnrollmentId=10,ScoreAttendance=9,ScorePractical=8,ScoreMidterm=8,ScoreFinal=8,ScoreTotal10=8.1m,LetterGrade="B+",ScoreGpa4=3.5m,IsLocked=true},new(){Id=5,EnrollmentId=2,ScoreAttendance=8,ScorePractical=8,ScoreMidterm=8,ScoreFinal=8,ScoreTotal10=8,LetterGrade="B+",ScoreGpa4=3.5m,IsLocked=true}];
}
