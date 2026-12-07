using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface ICourseMaterialContext
{
    Task<IReadOnlyList<CourseMaterial>> GetAll(CancellationToken token = default);
    Task<CourseMaterial?> GetById(int id, CancellationToken token = default);
    Task Add(CourseMaterial material, CancellationToken token = default);
    Task Update(CourseMaterial material, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
}

public sealed class CourseMaterialContextCsv(IWebHostEnvironment environment)
    : CsvRepository<CourseMaterial>(environment, "coursematerials.csv"), ICourseMaterialContext
{
    public Task<IReadOnlyList<CourseMaterial>> GetAll(CancellationToken token = default) => GetAllAsync(token);
    public Task<CourseMaterial?> GetById(int id, CancellationToken token = default) => GetByIdAsync(id.ToString(), token);
    public Task Add(CourseMaterial material, CancellationToken token = default) => AddAsync(material, token);
    public Task Update(CourseMaterial material, CancellationToken token = default) => UpdateAsync(material, token);
    public Task Delete(int id, CancellationToken token = default) => DeleteAsync(id.ToString(), token);
}
