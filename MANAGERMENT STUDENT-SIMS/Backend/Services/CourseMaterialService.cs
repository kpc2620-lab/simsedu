using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed class CourseMaterialService(ICourseMaterialContext context, IWebHostEnvironment environment)
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".docx", ".pptx", ".xlsx", ".zip", ".txt", ".png", ".jpg" };
    private readonly SemaphoreSlim gate = new(1, 1);
    private string UploadRoot => Path.Combine(environment.ContentRootPath, "App_Data", "uploads", "materials");

    public async Task<CourseMaterial> Create(string sectionCode, string title, string description, string type,
        string? url, IFormFile? file, int weekNo, string uploadedBy, CancellationToken token = default)
    {
        Validate(title, type, url, file, weekNo);
        await gate.WaitAsync(token);
        string? storedName = null;
        try
        {
            var all = await context.GetAll(token);
            var material = new CourseMaterial
            {
                Id = all.Select(x => x.Id).DefaultIfEmpty().Max() + 1,
                SectionCode = sectionCode, Title = title.Trim(), Description = description.Trim(),
                Type = type, Url = type == "Link" ? url!.Trim() : string.Empty,
                OriginalFileName = type == "File" ? CleanOriginalName(file!.FileName) : string.Empty,
                UploadedBy = uploadedBy, UploadedAt = DateTime.Now, WeekNo = weekNo
            };
            if (type == "File") { storedName = await Store(file!, token); material.FilePath = storedName; }
            await context.Add(material, token);
            if (await context.GetById(material.Id, token) is null)
                throw new IOException("Could not write the material record to CSV.");
            return material;
        }
        catch { if (storedName is not null) File.Delete(ResolveFile(storedName)); throw; }
        finally { gate.Release(); }
    }

    public async Task<CourseMaterial> Update(int id, string title, string description, string type,
        string? url, IFormFile? file, int weekNo, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        string? storedName = null;
        var committed = false;
        try
        {
            var material = await context.GetById(id) ?? throw new KeyNotFoundException("Material not found.");
            if (type == "File" && file is null && material.Type != "File")
                throw new InvalidOperationException("Please choose a file when switching to a File material.");
            Validate(title, type, url, file, weekNo, type == "File" && material.Type == "File");
            var oldFile = material.Type == "File" ? material.FilePath : null;
            if (type == "File" && file is not null) storedName = await Store(file, token);
            material.Title = title.Trim(); material.Description = description.Trim(); material.Type = type;
            material.Url = type == "Link" ? url!.Trim() : string.Empty;
            material.FilePath = type == "File" ? storedName ?? material.FilePath : string.Empty;
            material.OriginalFileName = type == "File" ? (file is null ? material.OriginalFileName : CleanOriginalName(file.FileName)) : string.Empty;
            material.WeekNo = weekNo;
            await context.Update(material, token);
            var persisted = await context.GetById(id, token);
            if (persisted is null || persisted.FilePath != material.FilePath || persisted.Title != material.Title || persisted.Url != material.Url)
                throw new IOException("Could not update the material record in CSV.");
            committed = true;
            if (!string.IsNullOrWhiteSpace(oldFile) && oldFile != material.FilePath)
            {
                try { var stale = ResolveFile(oldFile); if (File.Exists(stale)) File.Delete(stale); }
                catch (IOException) { /* Metadata is saved; the old file can be cleaned up later. */ }
                catch (UnauthorizedAccessException) { /* Keep the new file referenced by CSV. */ }
            }
            return material;
        }
        catch { if (!committed && storedName is not null) File.Delete(ResolveFile(storedName)); throw; }
        finally { gate.Release(); }
    }

    public async Task Delete(int id, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var material = await context.GetById(id) ?? throw new KeyNotFoundException("Material not found.");
            await context.Delete(id, token);
            if (await context.GetById(id, token) is not null)
                throw new IOException("Could not delete the material record in CSV.");
            // The file may be missing on this machine (uploads are not shared through git): the record is gone either way.
            if (material.Type == "File" && !string.IsNullOrWhiteSpace(material.FilePath) && ResolveFile(material.FilePath) is var stored
                && File.Exists(stored)) File.Delete(stored);
        }
        finally { gate.Release(); }
    }

    public async Task<(Stream Stream, string FileName, string ContentType)> OpenDownload(int id, CancellationToken token = default)
    {
        var material = await context.GetById(id) ?? throw new FileNotFoundException("Material not found.");
        if (material.Type != "File") throw new FileNotFoundException("This material is a link.");
        var extension = Path.GetExtension(material.FilePath).ToLowerInvariant();
        var contentType = extension switch
        {
            ".pdf" => "application/pdf", ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".zip" => "application/zip", ".txt" => "text/plain", ".png" => "image/png", ".jpg" => "image/jpeg",
            _ => "application/octet-stream"
        };
        var path = ResolveFile(material.FilePath);
        if (!File.Exists(path)) throw new FileNotFoundException("The file is not on this computer.");
        return (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read),
            CleanOriginalName(material.OriginalFileName), contentType);
    }

    private static void Validate(string title, string type, string? url, IFormFile? file, int weekNo, bool existingFile = false)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) throw new InvalidOperationException("The title must be 1 to 200 characters.");
        if (weekNo is < 1 or > 30) throw new InvalidOperationException("The study week must be 1 to 30.");
        if (type is not ("File" or "Link")) throw new InvalidOperationException("Invalid material type.");
        if (type == "Link" && (!Uri.TryCreate(url, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https"))) throw new InvalidOperationException("The link must start with http:// or https://.");
        if (type == "File" && file is null && !existingFile) throw new InvalidOperationException("Please choose a material file.");
        if (file is not null)
        {
            if (type != "File") throw new InvalidOperationException("Do not upload a file when the Link type is selected.");
            if (file.Length is <= 0 or > MaxFileBytes) throw new InvalidOperationException("The file must be larger than 0 and at most 10 MB.");
            if (!AllowedExtensions.Contains(AssignmentService.FileExtension(file.FileName))) throw new InvalidOperationException("Unsupported file format.");
        }
    }

    private async Task<string> Store(IFormFile file, CancellationToken token)
    {
        Directory.CreateDirectory(UploadRoot);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + AssignmentService.FileExtension(file.FileName);
        var path = ResolveFile(name);
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await file.CopyToAsync(output, token);
            if (output.Length > MaxFileBytes) throw new InvalidOperationException("The file exceeds 10 MB.");
            return name;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }

    private string ResolveFile(string name)
    {
        if (!Regex.IsMatch(name, "^[A-F0-9]{32}\\.(pdf|docx|pptx|xlsx|zip|txt|png|jpg)$", RegexOptions.IgnoreCase))
            throw new InvalidOperationException("Invalid material link.");
        var root = Path.GetFullPath(UploadRoot);
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid material link.");
        return path;
    }

    private static string CleanOriginalName(string name)
        => Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
}
