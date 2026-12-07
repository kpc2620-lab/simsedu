using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

public sealed record AssignmentGradeOutcome(Submission Submission, decimal? PreviousScore, IReadOnlyList<GradeSyncChange> Changes);
public sealed record AssignmentChangeOutcome(Assignment Assignment, IReadOnlyList<GradeSyncChange> Changes);

// Assignment writes that can affect Grade Entry follow one pattern:
//   1) refuse when the assignment is linked to a grade component and the class grades are locked;
//   2) write the assignment/submission CSV;
//   3) AssignmentGradeSync patches only the linked component in graderecords.csv;
//   4) if step 3 fails, step 2 is rolled back and the error is reported (never a partial "success").
// Sync/rollback run with CancellationToken.None so an aborted request cannot stop half way.
public sealed class AssignmentService(
    IAssignmentContext assignments, ISubmissionContext submissions,
    IEnrollmentContext enrollments, IWebHostEnvironment environment, AssignmentGradeSync gradeSync)
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".docx", ".pptx", ".xlsx", ".zip", ".rar", ".txt", ".png", ".jpg" };
    // RAR is accepted as an opaque download; the server never extracts archive contents.
    public static IReadOnlyList<string> SubmissionFormats { get; } =
        Array.AsReadOnly(new[] { ".pdf", ".docx", ".pptx", ".xlsx", ".zip", ".rar", ".txt", ".png", ".jpg" });
    private readonly SemaphoreSlim gate = new(1, 1);
    private string UploadRoot => Path.Combine(environment.ContentRootPath, "App_Data", "uploads", "submissions");

    /// <summary>
    /// File extension used for checks and storage. Photos are very often ".jpeg" or ".jfif" (phones, browsers);
    /// they are the same JPEG format as ".jpg", so they are accepted wherever ".jpg" is and stored as ".jpg".
    /// </summary>
    public static string FileExtension(string fileName)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return extension is ".jpeg" or ".jfif" ? ".jpg" : extension;
    }

    /// <summary>Value for an &lt;input type="file" accept&gt;: lets the picker also show .jpeg/.jfif photos when .jpg is allowed.</summary>
    public static string AcceptAttribute(IEnumerable<string> formats)
    {
        var list = formats.SelectMany(x => x.Split(',')).Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToList();
        if (list.Contains(".jpg")) list.AddRange([".jpeg", ".jfif"]);
        return string.Join(',', list.Distinct());
    }

    public async Task<AssignmentChangeOutcome> Create(string sectionCode, string title, string description, DateTime dueAt,
        decimal maxScore, IFormFile? attachment, string teacher, CancellationToken token = default,
        IEnumerable<string>? allowedSubmissionExtensions = null, GradeComponent gradeComponent = GradeComponent.None)
    {
        ValidateAssignment(title, maxScore, attachment);
        ValidateComponent(gradeComponent);
        var formats = NormalizeSubmissionFormats(allowedSubmissionExtensions ?? SubmissionFormats);
        await gate.WaitAsync(token);
        string? stored = null;
        int? addedId = null;
        try
        {
            await EnsureLinkWritable(sectionCode, [gradeComponent], token);
            var all = await assignments.GetAll(token);
            var item = new Assignment
            {
                Id = all.Select(x => x.Id).DefaultIfEmpty().Max() + 1, SectionCode = sectionCode,
                Title = title.Trim(), Description = description.Trim(), DueAt = dueAt,
                MaxScore = maxScore, CreatedBy = teacher, CreatedAt = DateTime.Now,
                AllowedSubmissionExtensions = formats, GradeComponent = gradeComponent
            };
            if (attachment is not null)
            {
                stored = await Store(attachment, token);
                item.AttachmentPath = stored;
                item.AttachmentName = CleanName(attachment.FileName);
            }
            await assignments.Add(item, token);
            addedId = item.Id;
            if (await assignments.GetById(item.Id, token) is null) throw new IOException("Could not save the assignment.");
            // A new ungraded linked assignment makes that component "incomplete" for every student until graded.
            var changes = await SyncOrThrow(() => gradeSync.SyncSection(sectionCode, [gradeComponent], CancellationToken.None));
            return new AssignmentChangeOutcome(item, changes);
        }
        catch
        {
            if (addedId is { } createdId) await TryRun(() => assignments.Delete(createdId, CancellationToken.None));
            if (stored is not null) File.Delete(Resolve(stored));
            throw;
        }
        finally { gate.Release(); }
    }

    public async Task<AssignmentChangeOutcome> Edit(int id, string title, string description, DateTime dueAt,
        decimal maxScore, IFormFile? attachment, CancellationToken token = default,
        IEnumerable<string>? allowedSubmissionExtensions = null, GradeComponent? gradeComponent = null)
    {
        ValidateAssignment(title, maxScore, attachment);
        if (gradeComponent is not null) ValidateComponent(gradeComponent.Value);
        await gate.WaitAsync(token);
        string? stored = null;
        var committed = false;
        Assignment? original = null;
        try
        {
            var hasSubmissions = (await submissions.GetAll(token)).Any(x => x.AssignmentId == id);
            var item = await assignments.GetById(id, token) ?? throw new KeyNotFoundException("Assignment not found.");
            var snapshot = item.Clone();
            var newComponent = gradeComponent ?? item.GradeComponent;
            var formats = NormalizeSubmissionFormats(allowedSubmissionExtensions ?? item.AllowedSubmissionExtensions.Split(','));
            // Once students have submitted, only the details may change: title, description, due date and attachment.
            // Score scale, accepted formats and the grade link stay, so existing submissions and scores remain valid.
            if (hasSubmissions && (maxScore != item.MaxScore || newComponent != item.GradeComponent
                || !formats.Equals(item.AllowedSubmissionExtensions, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Students have already submitted: only the title, description, due date and attachment can change.");
            if (newComponent != item.GradeComponent || maxScore != item.MaxScore)
                await EnsureLinkWritable(item.SectionCode, [item.GradeComponent, newComponent], token);
            var oldPath = item.AttachmentPath;
            if (attachment is not null) stored = await Store(attachment, token);
            item.Title = title.Trim(); item.Description = description.Trim(); item.DueAt = dueAt; item.MaxScore = maxScore;
            item.AllowedSubmissionExtensions = formats; item.GradeComponent = newComponent;
            if (stored is not null) { item.AttachmentPath = stored; item.AttachmentName = CleanName(attachment!.FileName); }
            await assignments.Update(item, token);
            original = snapshot;
            var saved = await assignments.GetById(id, token);
            if (saved is null || saved.Title != item.Title || saved.AttachmentPath != item.AttachmentPath || saved.DueAt != item.DueAt
                || saved.AllowedSubmissionExtensions != formats || saved.GradeComponent != newComponent)
                throw new IOException("Could not update the assignment.");
            var changes = snapshot.GradeComponent == newComponent ? [] :
                await SyncOrThrow(() => gradeSync.SyncSection(item.SectionCode, [snapshot.GradeComponent, newComponent], CancellationToken.None));
            committed = true;
            if (stored is not null && !string.IsNullOrEmpty(oldPath)) TryDelete(oldPath);
            return new AssignmentChangeOutcome(item, changes);
        }
        catch
        {
            if (!committed && original is not null) await TryRun(() => assignments.Update(original, CancellationToken.None));
            if (!committed && stored is not null) File.Delete(Resolve(stored));
            throw;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Relink an assignment to another grade component. Allowed even after students submitted (unlike Edit),
    /// but never after the class grades are locked. Both the old and the new component are recomputed.
    /// </summary>
    public async Task<AssignmentChangeOutcome> ChangeComponent(int id, GradeComponent component, CancellationToken token = default)
    {
        ValidateComponent(component);
        await gate.WaitAsync(token);
        try
        {
            var item = await assignments.GetById(id, token) ?? throw new KeyNotFoundException("Assignment not found.");
            if (item.GradeComponent == component) return new AssignmentChangeOutcome(item, []);
            await EnsureLinkWritable(item.SectionCode, [item.GradeComponent, component], token);
            var original = item.Clone();
            item.GradeComponent = component;
            await assignments.Update(item, token);
            try
            {
                if ((await assignments.GetById(id, token))?.GradeComponent != component) throw new IOException("Could not update the assignment.");
                var changes = await SyncOrThrow(() => gradeSync.SyncSection(item.SectionCode, [original.GradeComponent, component], CancellationToken.None));
                return new AssignmentChangeOutcome(item, changes);
            }
            catch
            {
                await TryRun(() => assignments.Update(original, CancellationToken.None));
                throw;
            }
        }
        finally { gate.Release(); }
    }

    public async Task<AssignmentChangeOutcome> Delete(int id, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var item = await assignments.GetById(id, token) ?? throw new KeyNotFoundException("Assignment not found.");
            // Refused while the class grades are locked and the assignment counts toward the grade sheet.
            await EnsureLinkWritable(item.SectionCode, [item.GradeComponent], token);
            // Deleting an assignment also removes its submissions; scores are recalculated from the remaining work.
            var handed = (await submissions.GetAll(token)).Where(x => x.AssignmentId == id).Select(x => x.Clone()).ToList();
            var removed = new List<Submission>();
            try
            {
                foreach (var submission in handed) { await submissions.Delete(submission.Id, token); removed.Add(submission); }
                await assignments.Delete(id, token);
                if (await assignments.GetById(id, token) is not null) throw new IOException("Could not delete the assignment.");
            }
            catch
            {
                foreach (var submission in removed) await TryRun(() => submissions.Upsert(submission, CancellationToken.None));
                throw;
            }
            IReadOnlyList<GradeSyncChange> changes;
            try
            {
                // Removing the only ungraded assignment can complete a component; removing the last one unlinks it.
                changes = await SyncOrThrow(() => gradeSync.SyncSection(item.SectionCode, [item.GradeComponent], CancellationToken.None));
            }
            catch
            {
                await TryRun(() => assignments.Add(item, CancellationToken.None));
                foreach (var submission in removed) await TryRun(() => submissions.Upsert(submission, CancellationToken.None));
                throw;
            }
            if (!string.IsNullOrEmpty(item.AttachmentPath)) TryDelete(item.AttachmentPath);
            foreach (var submission in removed) if (!string.IsNullOrEmpty(submission.FilePath)) TryDelete(submission.FilePath);
            return new AssignmentChangeOutcome(item, changes);
        }
        finally { gate.Release(); }
    }

    public async Task<Submission> Submit(int assignmentId, string studentCode, IFormFile file,
        string? note, CancellationToken token = default)
    {
        ValidateFile(file);
        await gate.WaitAsync(token);
        string? stored = null;
        var committed = false;
        try
        {
            var assignment = await assignments.GetById(assignmentId, token) ?? throw new KeyNotFoundException("Assignment not found.");
            if (!(await enrollments.GetByStudent(studentCode, token)).Any(x => x.Status == EnrollmentStatus.Registered
                && x.SectionCode.Equals(assignment.SectionCode, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("You are not registered for this class section.");
            var formats = NormalizeSubmissionFormats(assignment.AllowedSubmissionExtensions.Split(','));
            if (!formats.Split(',').Contains(FileExtension(file.FileName), StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"This assignment only accepts the formats: {formats}. Please choose the correct file type.");
            var old = (await submissions.GetAll(token)).FirstOrDefault(x => x.AssignmentId == assignmentId
                && x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase));
            // Resubmitting clears the old score (existing rule), which would change a linked component -> not after lock.
            if (assignment.GradeComponent != GradeComponent.None && old?.Score is not null
                && await gradeSync.IsLocked(assignment.SectionCode, token))
                throw new InvalidOperationException("Grades for this class are locked; this graded assignment can no longer be resubmitted.");
            stored = await Store(file, token);
            var now = DateTime.Now;
            var submission = new Submission
            {
                Id = old?.Id ?? 0, AssignmentId = assignmentId, StudentCode = studentCode,
                FilePath = stored, OriginalFileName = CleanName(file.FileName), Note = note?.Trim() ?? "",
                SubmittedAt = now, IsLate = now > assignment.DueAt,
                Score = null, Feedback = "", GradedAt = null
            };
            await submissions.Upsert(submission, token);
            var saved = (await submissions.GetAll(token)).FirstOrDefault(x => x.AssignmentId == assignmentId
                && x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase));
            if (saved is null || saved.FilePath != stored) throw new IOException("Could not save the submission.");
            if (assignment.GradeComponent != GradeComponent.None && old?.Score is not null)
            {
                // The old score no longer counts: recompute so the component becomes incomplete instead of stale.
                try { await SyncOrThrow(() => gradeSync.SyncStudent(assignment.SectionCode, studentCode, CancellationToken.None)); }
                catch
                {
                    await TryRun(() => submissions.Upsert(old, CancellationToken.None));
                    throw;
                }
            }
            committed = true;
            if (old is not null && !string.IsNullOrEmpty(old.FilePath)) TryDelete(old.FilePath);
            return saved;
        }
        catch { if (!committed && stored is not null) File.Delete(Resolve(stored)); throw; }
        finally { gate.Release(); }
    }

    public async Task<AssignmentGradeOutcome> Grade(int submissionId, decimal score, string? feedback, CancellationToken token = default)
    {
        await gate.WaitAsync(token);
        try
        {
            var item = await submissions.GetById(submissionId, token) ?? throw new KeyNotFoundException("Submission not found.");
            var assignment = await assignments.GetById(item.AssignmentId, token) ?? throw new KeyNotFoundException("Assignment not found.");
            if (score < 0 || score > assignment.MaxScore) throw new InvalidOperationException($"Grades must be from 0 to {assignment.MaxScore:0.##}.");
            await EnsureLinkWritable(assignment.SectionCode, [assignment.GradeComponent], token);
            var before = item.Clone();
            item.Score = score; item.Feedback = feedback?.Trim() ?? ""; item.GradedAt = DateTime.Now;
            await submissions.Update(item, token);
            IReadOnlyList<GradeSyncChange> changes = [];
            try
            {
                var saved = await submissions.GetById(submissionId, CancellationToken.None);
                if (saved?.GradedAt != item.GradedAt || saved.Score != score) throw new IOException("Could not save the assignment score.");
                if (assignment.GradeComponent != GradeComponent.None)
                    changes = await SyncOrThrow(() => gradeSync.SyncStudent(assignment.SectionCode, item.StudentCode, CancellationToken.None));
            }
            catch
            {
                await TryRun(() => submissions.Update(before, CancellationToken.None));
                throw;
            }
            return new AssignmentGradeOutcome(item, before.Score, changes);
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Explicit 0 for a registered student who did not submit. Never automatic: the lecturer must confirm it, and
    /// it is stored as a graded submission without a file so the same aggregation/sync/audit path is used.
    /// If the student submits later, the existing resubmission rule clears the score again.
    /// </summary>
    public async Task<AssignmentGradeOutcome> MarkZero(int assignmentId, string studentCode, bool confirmed, string? feedback,
        CancellationToken token = default)
    {
        if (!confirmed) throw new InvalidOperationException("Tick the confirmation box to give 0 for a missing submission.");
        await gate.WaitAsync(token);
        try
        {
            var assignment = await assignments.GetById(assignmentId, token) ?? throw new KeyNotFoundException("Assignment not found.");
            if (!(await enrollments.GetByStudent(studentCode, token)).Any(x => x.Status == EnrollmentStatus.Registered
                && x.SectionCode.Equals(assignment.SectionCode, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The student is not registered in this class section.");
            if ((await submissions.GetAll(token)).Any(x => x.AssignmentId == assignmentId
                && x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The student already has a submission; grade it instead.");
            await EnsureLinkWritable(assignment.SectionCode, [assignment.GradeComponent], token);
            var now = DateTime.Now;
            await submissions.Upsert(new Submission
            {
                AssignmentId = assignmentId, StudentCode = studentCode, FilePath = "", OriginalFileName = "",
                Note = "No submission - 0 given by the lecturer", SubmittedAt = now, IsLate = false,
                Score = 0, Feedback = feedback?.Trim() ?? "", GradedAt = now
            }, token);
            var saved = (await submissions.GetAll(CancellationToken.None)).FirstOrDefault(x => x.AssignmentId == assignmentId
                && x.StudentCode.Equals(studentCode, StringComparison.OrdinalIgnoreCase));
            if (saved is null || saved.Score != 0) throw new IOException("Could not save the score.");
            try
            {
                var changes = assignment.GradeComponent == GradeComponent.None ? [] :
                    await SyncOrThrow(() => gradeSync.SyncStudent(assignment.SectionCode, studentCode, CancellationToken.None));
                return new AssignmentGradeOutcome(saved, null, changes);
            }
            catch
            {
                await TryRun(() => submissions.Delete(saved.Id, CancellationToken.None));
                throw;
            }
        }
        finally { gate.Release(); }
    }

    private async Task EnsureLinkWritable(string sectionCode, IEnumerable<GradeComponent> components, CancellationToken token)
    {
        if (components.All(c => c == GradeComponent.None)) return;
        if (await gradeSync.IsLocked(sectionCode, token))
            throw new InvalidOperationException("Grades for this class are locked; assignment scores and links that count toward the grade sheet can no longer change.");
    }

    private static void ValidateComponent(GradeComponent component)
    {
        if (!Enum.IsDefined(component)) throw new InvalidOperationException("Invalid grade component.");
    }

    // Grade-sheet sync failure is reported as a failure of the whole operation (the caller rolls back its own write).
    private static async Task<IReadOnlyList<GradeSyncChange>> SyncOrThrow(Func<Task<IReadOnlyList<GradeSyncChange>>> sync)
    {
        try { return await sync(); }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            throw new IOException("The grade sheet could not be updated, so the change was not saved.", ex);
        }
    }

    // Best-effort rollback. If it fails too, Grade Entry save/lock re-syncs linked components from submissions.
    private static async Task TryRun(Func<Task> rollback)
    {
        try { await rollback(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException) { }
    }

    public async Task<(Stream Stream, string Name, string ContentType)> OpenAttachment(int id, CancellationToken token = default)
    {
        var item = await assignments.GetById(id, token) ?? throw new FileNotFoundException();
        if (string.IsNullOrEmpty(item.AttachmentPath)) throw new FileNotFoundException();
        return OpenFile(item.AttachmentPath, item.AttachmentName);
    }
    public async Task<(Stream Stream, string Name, string ContentType)> OpenSubmission(int id, CancellationToken token = default)
    {
        var item = await submissions.GetById(id, token) ?? throw new FileNotFoundException();
        return OpenFile(item.FilePath, item.OriginalFileName);
    }

    private (Stream Stream, string Name, string ContentType) OpenFile(string stored, string original)
    {
        var extension = Path.GetExtension(stored).ToLowerInvariant();
        var contentType = extension switch
        {
            ".pdf" => "application/pdf", ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".zip" => "application/zip", ".rar" => "application/vnd.rar", ".txt" => "text/plain", ".png" => "image/png", ".jpg" => "image/jpeg",
            _ => "application/octet-stream"
        };
        // CSV rows travel with git but uploaded files stay on the machine that received them: a missing file (or a
        // missing uploads folder on a fresh clone) is "not found", not a server error.
        var path = Resolve(stored);
        if (!File.Exists(path)) throw new FileNotFoundException("The file is not on this computer.");
        return (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), CleanName(original), contentType);
    }

    private static string NormalizeSubmissionFormats(IEnumerable<string> values)
    {
        var formats = values.SelectMany(x => x.Split(',')).Select(x => x.Trim().ToLowerInvariant()).Distinct().ToArray();
        if (formats.Length == 0)
            throw new InvalidOperationException("Please choose at least one file type students may submit.");
        if (formats.Any(x => !AllowedExtensions.Contains(x)))
            throw new InvalidOperationException("Unsupported submission file type. Choose only the formats in the list.");
        return string.Join(',', SubmissionFormats.Where(x => formats.Contains(x)));
    }

    private static void ValidateAssignment(string title, decimal maxScore, IFormFile? attachment)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200)
            throw new InvalidOperationException("The title must be 1 to 200 characters.");
        if (maxScore <= 0 || maxScore > 100) throw new InvalidOperationException("Max score must be greater than 0 and at most 100.");
        if (attachment is not null) ValidateFile(attachment);
    }
    private static void ValidateFile(IFormFile file)
    {
        if (file.Length is <= 0 or > MaxFileBytes) throw new InvalidOperationException("The file must be larger than 0 and at most 10 MB.");
        if (!AllowedExtensions.Contains(FileExtension(file.FileName)))
            throw new InvalidOperationException("Unsupported file format.");
    }
    private async Task<string> Store(IFormFile file, CancellationToken token)
    {
        Directory.CreateDirectory(UploadRoot);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + FileExtension(file.FileName);
        var path = Resolve(name);
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await file.CopyToAsync(output, token);
            if (output.Length > MaxFileBytes) throw new InvalidOperationException("The file exceeds 10 MB.");
            return name;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }
    private string Resolve(string name)
    {
        if (!Regex.IsMatch(name, "^[A-F0-9]{32}\\.(pdf|docx|pptx|xlsx|zip|rar|txt|png|jpg)$", RegexOptions.IgnoreCase))
            throw new InvalidOperationException("Invalid file path.");
        var root = Path.GetFullPath(UploadRoot);
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid file path.");
        return path;
    }
    private static string CleanName(string name) => name.Replace('\\', '/').Split('/').Last();
    private void TryDelete(string name)
    {
        try { var path = Resolve(name); if (File.Exists(path)) File.Delete(path); }
        catch (InvalidOperationException) { /* Not a stored upload name: nothing to clean up. */ }
        catch (IOException) { /* Keep the new record usable if old file cleanup fails. */ }
        catch (UnauthorizedAccessException) { /* Cleanup can be retried later. */ }
    }
}
