using System.Security.Claims;
using System.Text;
using System.Globalization;
using MANAGERMENT_STUDENT_SIMS.Models;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Areas.Student.Controllers;

[Area("Student"), Authorize(Roles = "Student")]
public sealed class TuitionController(TuitionService tuition, OnlinePaymentService onlinePayments, BankTransferService bankTransfer) : Controller
{
    public async Task<IActionResult> Index(CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        var summary = await tuition.GetStudent(code, token);
        ViewBag.PaymentEnabled = onlinePayments.IsEnabled;
        ViewBag.BankTransfer = bankTransfer.IsConfigured ? bankTransfer : null;
        return summary is null ? Forbid() : View(summary);
    }

    /// <summary>The student opened the QR popup: start waiting for the transfer of this semester.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartTransfer(string semesterName, CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        if (!bankTransfer.IsConfigured) return NotFound();
        var semester = (await tuition.GetStudent(code, token))?.Semesters.FirstOrDefault(x => x.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase));
        if (semester is null || semester.Balance <= 0) return Json(new { status = "nothing" });
        bankTransfer.Start(code, semester.SemesterName, DateTime.UtcNow);
        return Json(new { status = "waiting" });
    }

    /// <summary>
    /// Polled by the QR popup. Demo: there is no bank connection, so once the waiting time has passed the whole
    /// outstanding balance is recorded as paid (amount computed on the server, never sent by the browser).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> TransferStatus(string semesterName, CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        var summary = await tuition.GetStudent(code, token);
        var semester = summary?.Semesters.FirstOrDefault(x => x.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase));
        if (summary is null || semester is null) return NotFound();
        if (semester.Balance <= 0) return Json(new { status = "paid" });
        if (!bankTransfer.IsWaiting(code, semester.SemesterName)) return Json(new { status = "idle" });
        if (!bankTransfer.TryReceive(code, semester.SemesterName, DateTime.UtcNow)) return Json(new { status = "waiting" });
        try
        {
            var content = BankTransferService.TransferContent(summary.Student.StudentCode, summary.Student.FullName, semester.SemesterName);
            await tuition.Record(code, semester.SemesterName, semester.Balance, DateTime.Now, BankTransferService.Method, content, User.Identity?.Name ?? code, token);
            TempData["Success"] = $"Payment of {semester.Balance.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} ₫ for {semester.SemesterName} was received.";
            return Json(new { status = "paid" });
        }
        catch (InvalidOperationException ex)
        {
            return Json(new { status = "error", message = ex.Message });
        }
    }

    /// <summary>Starts a VNPay payment for the whole remaining balance of one semester (amount computed on the server).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Pay(string semesterName, CancellationToken token)
    {
        var code = User.FindFirstValue("related_entity_id");
        if (string.IsNullOrWhiteSpace(code)) return Forbid();
        try
        {
            var ip = HttpContext.Connection.RemoteIpAddress;
            var clientIp = ip is null ? "127.0.0.1" : ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : System.Net.IPAddress.IsLoopback(ip) ? "127.0.0.1" : ip.ToString();
            var returnUrl = Url.Action("VnPayReturn", "Payments", new { area = "" }, Request.Scheme)!;
            var url = await onlinePayments.CreatePaymentUrlAsync(code, semesterName, clientIp, returnUrl, token);
            return Redirect(url);
        }
        catch (InvalidOperationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    // Student không được xuất CSV học phí (chỉ Lecturer and Administrator); action Export đã remove.
}
