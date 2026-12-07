using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public interface IAccountAuthenticationService
{
    Task<User?> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken = default);
}

public sealed class AuthenticationService(IUserRepository users, IPasswordHasherService passwordHasher) : IAccountAuthenticationService
{
    public async Task<User?> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByUsernameAsync(username.Trim(), cancellationToken);
        return user is { Status: AccountStatus.Active } && passwordHasher.Verify(password, user.PasswordHash) ? user : null;
    }
}
