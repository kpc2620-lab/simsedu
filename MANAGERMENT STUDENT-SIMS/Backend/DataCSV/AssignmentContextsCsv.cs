using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface IAssignmentContext
{
    Task<IReadOnlyList<Assignment>> GetAll(CancellationToken token = default);
    Task<Assignment?> GetById(int id, CancellationToken token = default);
    Task Add(Assignment item, CancellationToken token = default);
    Task Update(Assignment item, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
}

public sealed class AssignmentContextCsv(IWebHostEnvironment environment)
    : CsvRepository<Assignment>(environment, "assignments.csv"), IAssignmentContext
{
    public Task<IReadOnlyList<Assignment>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task<Assignment?> GetById(int id, CancellationToken token = default) => GetByIdAsync(id.ToString(), token);
    public Task Add(Assignment item, CancellationToken token = default) => AddAsync(item, token);
    public Task Update(Assignment item, CancellationToken token = default) => UpdateAsync(item, token);
    public Task Delete(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
}

public interface ISubmissionContext
{
    Task<IReadOnlyList<Submission>> GetAll(CancellationToken token = default);
    Task<Submission?> GetById(int id, CancellationToken token = default);
    Task Upsert(Submission item, CancellationToken token = default);
    Task Update(Submission item, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
}

public sealed class SubmissionContextCsv(IWebHostEnvironment environment)
    : CsvRepository<Submission>(environment, "submissions.csv"), ISubmissionContext
{
    public Task<IReadOnlyList<Submission>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task<Submission?> GetById(int id, CancellationToken token = default) => GetByIdAsync(id.ToString(), token);
    public Task Upsert(Submission item, CancellationToken token = default) => MutateAsync(items =>
    {
        var existing = items.FirstOrDefault(x => x.AssignmentId == item.AssignmentId &&
            x.StudentCode.Equals(item.StudentCode, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            item.Id = items.Select(x => x.Id).DefaultIfEmpty().Max() + 1;
            items.Add(item);
        }
        else
        {
            item.Id = existing.Id;
            items[items.IndexOf(existing)] = item;
        }
    }, token);
    public Task Update(Submission item, CancellationToken token = default) => UpdateAsync(item, token);
    public Task Delete(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
}
