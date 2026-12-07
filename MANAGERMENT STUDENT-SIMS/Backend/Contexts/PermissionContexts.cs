using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

// Stored in SQL Server (dbo.Roles, dbo.Permissions): see Repositories/SqlRepositories.cs.
public interface IRoleContext { Task<IReadOnlyList<Role>> GetAll(CancellationToken token = default); Task SeedIfMissing(CancellationToken token = default); }
public interface IPermissionContext
{
    Task<IReadOnlyList<Permission>> GetAll(CancellationToken token = default);
    Task SeedIfMissing(CancellationToken token = default);
    Task ReplaceForRole(string role, IReadOnlyList<Permission> permissions, CancellationToken token = default);
}
