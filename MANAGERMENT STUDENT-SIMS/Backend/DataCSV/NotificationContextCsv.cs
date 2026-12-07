using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Repositories;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

public interface INotificationContext
{
    Task<IReadOnlyList<Notification>> GetByUser(int userId, CancellationToken token = default);
    Task Add(Notification notification, CancellationToken token = default);
    Task MarkRead(int userId, string id, CancellationToken token = default);
    Task MarkAllRead(int userId, CancellationToken token = default);
    Task SeedIfMissing(CancellationToken token = default);
}

public sealed class NotificationContextCsv(IWebHostEnvironment environment)
    : CsvRepository<Notification>(environment, "notifications.csv"), INotificationContext
{
    public async Task<IReadOnlyList<Notification>> GetByUser(int userId, CancellationToken token = default) =>
        (await GetAllAsync(token)).Where(x => x.UserId == userId).OrderByDescending(x => x.CreatedAt).ToList();

    public Task Add(Notification notification, CancellationToken token = default) => AddAsync(notification, token);

    public Task MarkRead(int userId, string id, CancellationToken token = default) => MutateAsync(rows =>
    {
        var item = rows.FirstOrDefault(x => x.UserId == userId && x.Id == id);
        if (item is not null) item.IsRead = true;
    }, token);

    public Task MarkAllRead(int userId, CancellationToken token = default) => MutateAsync(rows =>
    {
        foreach (var item in rows.Where(x => x.UserId == userId)) item.IsRead = true;
    }, token);

    public Task SeedIfMissing(CancellationToken token = default) => EnsureSeededAsync([], token);
}
