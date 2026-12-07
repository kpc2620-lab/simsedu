using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface IMajorContext
{
    Task<IReadOnlyList<Major>> GetAll(CancellationToken token = default);
    Task Add(Major major, CancellationToken token = default);
    Task Update(Major major, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
}

// majors.csv is created by the first Add; there is no seed data.
public sealed class MajorContextCsv(IWebHostEnvironment environment) : CsvRepository<Major>(environment, "majors.csv"), IMajorContext
{
    public Task<IReadOnlyList<Major>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task Update(Major major, CancellationToken token = default) => UpdateAsync(major, token);
    public Task Delete(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
    // Id and uniqueness are checked inside the file lock so two concurrent creates cannot collide.
    public Task Add(Major major, CancellationToken token = default) => MutateAsync(items =>
    {
        if (items.Any(x => x.Code.Equals(major.Code, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Major code {major.Code} already exists.");
        if (items.Any(x => x.Name.Trim().Equals(major.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Major name {major.Name} already exists.");
        major.Id = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        items.Add(major);
    }, token);
}

public interface ICurriculumContext
{
    Task<IReadOnlyList<CurriculumCourse>> GetAll(CancellationToken token = default);
    Task<IReadOnlyList<CurriculumCourse>> GetByMajor(string majorCode, CancellationToken token = default);
    Task Add(CurriculumCourse row, CancellationToken token = default);
    Task AddMany(IReadOnlyList<CurriculumCourse> rows, CancellationToken token = default);
    Task Update(CurriculumCourse row, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
    Task DeleteByMajor(string majorCode, CancellationToken token = default);
    Task RenameMajor(string oldCode, string newCode, CancellationToken token = default);
}

// curriculum.csv is created by the first Add; there is no seed data.
public sealed class CurriculumContextCsv(IWebHostEnvironment environment) : CsvRepository<CurriculumCourse>(environment, "curriculum.csv"), ICurriculumContext
{
    public Task<IReadOnlyList<CurriculumCourse>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public async Task<IReadOnlyList<CurriculumCourse>> GetByMajor(string majorCode, CancellationToken token = default) =>
        (await GetAllAsync(token)).Where(x => x.MajorCode.Equals(majorCode, StringComparison.OrdinalIgnoreCase)).ToList();
    public Task Update(CurriculumCourse row, CancellationToken token = default) => UpdateAsync(row, token);
    public Task Delete(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
    public Task DeleteByMajor(string majorCode, CancellationToken token = default) => MutateAsync(items =>
        items.RemoveAll(x => x.MajorCode.Equals(majorCode, StringComparison.OrdinalIgnoreCase)), token);
    public Task RenameMajor(string oldCode, string newCode, CancellationToken token = default) => MutateAsync(items =>
    {
        foreach (var row in items.Where(x => x.MajorCode.Equals(oldCode, StringComparison.OrdinalIgnoreCase))) row.MajorCode = newCode;
    }, token);
    public Task Add(CurriculumCourse row, CancellationToken token = default) => MutateAsync(items =>
    {
        if (items.Any(x => x.MajorCode.Equals(row.MajorCode, StringComparison.OrdinalIgnoreCase) && x.CourseCode.Equals(row.CourseCode, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Course {row.CourseCode} is already in the major {row.MajorCode}.");
        row.Id = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        items.Add(row);
    }, token);
    // All rows are checked first and written in one atomic save: either every course is added or none.
    public Task AddMany(IReadOnlyList<CurriculumCourse> rows, CancellationToken token = default) => MutateAsync(items =>
    {
        foreach (var row in rows)
            if (items.Any(x => x.MajorCode.Equals(row.MajorCode, StringComparison.OrdinalIgnoreCase) && x.CourseCode.Equals(row.CourseCode, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Course {row.CourseCode} is already in the major {row.MajorCode}.");
        var nextId = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
        foreach (var row in rows) { row.Id = nextId++; items.Add(row); }
    }, token);
}
