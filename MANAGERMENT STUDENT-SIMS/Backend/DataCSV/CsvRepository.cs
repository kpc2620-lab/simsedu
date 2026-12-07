using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Data;

namespace MANAGERMENT_STUDENT_SIMS.Repositories;

public abstract class CsvRepository<T> : ICsvRepository<T> where T : class, new()
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProcessLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _filePath;
    private readonly PropertyInfo _idProperty;
    private readonly SemaphoreSlim _processLock;

    protected CsvRepository(IWebHostEnvironment environment, string fileName)
    {
        var dataDirectory = Path.Combine(environment.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDirectory);
        _filePath = Path.Combine(dataDirectory, fileName);
        _processLock = ProcessLocks.GetOrAdd(_filePath, _ => new SemaphoreSlim(1, 1));
        _idProperty = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} must contain an Id property.");
    }

    public async Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<T> items;
        await _processLock.WaitAsync(CancellationToken.None);
        try
        {
            if (!File.Exists(_filePath)) return [];
            // Not cancellable on purpose: CSV files are small, and cancelling here when the browser aborts a request only
            // raised TaskCanceledException (Visual Studio broke on it while debugging) without saving any work.
            var csv = await File.ReadAllTextAsync(_filePath, Encoding.UTF8, CancellationToken.None);
            items = CsvCodec.Deserialize<T>(csv);
        }
        finally
        {
            _processLock.Release();
        }
        // Runs after this file's lock is released, so filling in data from another file cannot deadlock.
        await AfterReadAsync(items);
        return items;
    }

    /// <summary>Hook for repositories that fill runtime-only ([CsvIgnore]) values on every read.</summary>
    protected virtual Task AfterReadAsync(IReadOnlyList<T> items) => Task.CompletedTask;

    public async Task<T?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        var items = await GetAllAsync(cancellationToken);
        return items.FirstOrDefault(item => string.Equals(GetId(item), id, StringComparison.OrdinalIgnoreCase));
    }

    public Task AddAsync(T entity, CancellationToken cancellationToken = default) => MutateAsync(items =>
    {
        var id = GetId(entity);
        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidOperationException("Id is required.");
        if (items.Any(item => string.Equals(GetId(item), id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"An item with Id '{id}' already exists.");
        items.Add(entity);
    }, cancellationToken);

    public Task UpdateAsync(T entity, CancellationToken cancellationToken = default) => MutateAsync(items =>
    {
        var id = GetId(entity);
        var index = items.FindIndex(item => string.Equals(GetId(item), id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) throw new KeyNotFoundException($"No item with Id '{id}' was found.");
        items[index] = entity;
    }, cancellationToken);

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => MutateAsync(items =>
    {
        var removed = items.RemoveAll(item => string.Equals(GetId(item), id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) throw new KeyNotFoundException($"No item with Id '{id}' was found.");
    }, cancellationToken);

    protected async Task MutateAsync(Action<List<T>> mutation, CancellationToken cancellationToken)
    {
        await _processLock.WaitAsync(CancellationToken.None);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken);
            var items = File.Exists(_filePath)
                ? CsvCodec.Deserialize<T>(await File.ReadAllTextAsync(_filePath, Encoding.UTF8, cancellationToken)).ToList()
                : [];

            mutation(items);
            await WriteAtomicallyAsync(items, cancellationToken);
        }
        finally
        {
            _processLock.Release();
        }
    }

    protected async Task EnsureSeededAsync(IEnumerable<T> seed, CancellationToken cancellationToken = default)
    {
        // Existing CSV files are already seeded; avoid creating a lock file or rewriting data on startup.
        // This also lets read-only deployments start without write access to App_Data.
        if (File.Exists(_filePath) && new FileInfo(_filePath).Length > 0) return;

        await _processLock.WaitAsync(CancellationToken.None);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken);
            if (File.Exists(_filePath) && new FileInfo(_filePath).Length > 0) return;
            await WriteAtomicallyAsync(seed.ToList(), cancellationToken);
        }
        finally
        {
            _processLock.Release();
        }
    }

    private string GetId(T entity) => _idProperty.GetValue(entity)?.ToString() ?? string.Empty;

    private async Task<FileStream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        var lockPath = _filePath + ".lock";
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (attempt < 99)
            {
                await Task.Delay(50, cancellationToken);
            }
        }

        throw new IOException($"Could not acquire file lock for '{_filePath}'.");
    }

    private async Task WriteAtomicallyAsync(IReadOnlyList<T> items, CancellationToken cancellationToken)
    {
        var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(CsvCodec.Serialize(items));
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
