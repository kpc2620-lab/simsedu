using System.Globalization;
using System.Text;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>Result of handling a VNPay Return URL / IPN call. <see cref="RspCode"/> is the code VNPay expects from the IPN.</summary>
public sealed record VnPayOutcome(string RspCode, string Message, PaymentOrder? Order, bool Success);

/// <summary>
/// Online tuition payment through VNPay. The amount is always the student's current balance computed on the server,
/// and a payment is written to dbo.Payments only after VNPay's signed confirmation, exactly once per order.
/// </summary>
public sealed class OnlinePaymentService(
    VnPayService vnPay, IPaymentOrderContext orders, TuitionService tuition, IAuditLogService audit)
{
    public const decimal MinAmount = 5_000m;
    public const decimal MaxAmount = 1_000_000_000m;

    public bool IsEnabled => vnPay.IsConfigured;

    /// <summary>Plain-language meaning of the vnp_ResponseCode values a student is most likely to see.</summary>
    public static string ResponseCodeText(string code) => code switch
    {
        "00" => "Transaction successful.",
        "07" => "Money was deducted but the transaction is flagged as suspicious; the Academic Office will check it.",
        "09" => "Your card or account is not registered for Internet Banking.",
        "10" => "Card or account authentication failed more than 3 times.",
        "11" => "The payment session expired. Please try again.",
        "12" => "Your card or account is locked.",
        "13" => "Wrong one-time password (OTP). Please try again.",
        "24" => "You cancelled the payment.",
        "51" => "Insufficient balance in the account.",
        "65" => "The account exceeded its daily transaction limit.",
        "75" => "The bank is under maintenance.",
        "79" => "Wrong payment password too many times. Please try again.",
        _ => string.IsNullOrEmpty(code) ? string.Empty : $"Declined by the bank or VNPay (code {code})."
    };

    public async Task<string> CreatePaymentUrlAsync(string studentCode, string semesterName, string clientIp, string returnUrl, CancellationToken token = default)
    {
        if (!vnPay.IsConfigured) throw new InvalidOperationException("Waiting for the payment gateway connection.");
        var summary = await tuition.GetStudent(studentCode, token) ?? throw new InvalidOperationException("Student not found.");
        var semester = summary.Semesters.FirstOrDefault(x => x.SemesterName.Equals(semesterName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("No semester to pay was found.");
        if (semester.Balance <= 0) throw new InvalidOperationException("Nothing is owed for this semester.");
        // VNPay only accepts amounts from 5,000 ₫ up to (but not including) 1,000,000,000 ₫ per transaction.
        if (semester.Balance < MinAmount) throw new InvalidOperationException($"VNPay requires at least {MinAmount:N0} ₫; please pay this balance at the Academic Office.");
        if (semester.Balance >= MaxAmount) throw new InvalidOperationException("The balance is above VNPay's per-transaction limit; please pay at the Academic Office.");
        var order = new PaymentOrder
        {
            StudentCode = summary.Student.StudentCode, SemesterName = semester.SemesterName,
            Amount = semester.Balance, CreatedAt = DateTime.Now, Status = PaymentOrderStatus.Pending
        };
        await orders.Add(order, token);
        var info = Ascii($"Thanh toan hoc phi {order.StudentCode} {order.SemesterName}");
        return vnPay.BuildPaymentUrl(order.TxnRef, order.Amount, info, clientIp, returnUrl, DateTime.UtcNow);
    }

    /// <summary>Verifies and applies a VNPay callback. Safe to call for both the Return URL and the IPN, in any order.</summary>
    public async Task<VnPayOutcome> HandleCallbackAsync(IEnumerable<KeyValuePair<string, string>> query, string source, CancellationToken token = default)
    {
        var parameters = query.ToList();
        string Get(string key) => parameters.FirstOrDefault(x => x.Key == key).Value ?? string.Empty;
        if (!vnPay.IsValidSignature(parameters)) return new("97", "Invalid signature", null, false);

        var txnRef = Get("vnp_TxnRef");
        var order = await orders.GetByTxnRef(txnRef, token);
        if (order is null) return new("01", "Order not found", null, false);
        if (!long.TryParse(Get("vnp_Amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var rawAmount) || rawAmount != (long)decimal.Round(order.Amount * 100, 0))
            return new("04", "Invalid amount", order, false);
        if (order.Status != PaymentOrderStatus.Pending)
            return new("02", "Order already confirmed", order, order.Status == PaymentOrderStatus.Paid);

        var success = Get("vnp_ResponseCode") == "00" && Get("vnp_TransactionStatus") == "00";
        var (completed, changed) = await orders.Complete(txnRef, o =>
        {
            o.Status = success ? PaymentOrderStatus.Paid : PaymentOrderStatus.Failed;
            o.CompletedAt = DateTime.Now;
            o.ResponseCode = Get("vnp_ResponseCode");
            o.TransactionNo = Get("vnp_TransactionNo");
            o.BankCode = Get("vnp_BankCode");
        }, token);
        if (completed is null) return new("01", "Order not found", null, false);
        if (!changed) return new("02", "Order already confirmed", completed, completed.Status == PaymentOrderStatus.Paid);

        if (success)
        {
            try
            {
                var payment = await tuition.Record(completed.StudentCode, completed.SemesterName, completed.Amount, completed.CompletedAt ?? DateTime.Now,
                    "VNPay", $"VNPay transaction ID {completed.TransactionNo} · request {completed.TxnRef}", "VNPay", token);
                completed.PaymentId = payment.Id;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                // Money was taken but the balance changed meanwhile (e.g. a manual payment): keep it for staff to review.
                completed.Status = PaymentOrderStatus.NeedsReview;
                completed.Note = ex.Message;
            }
            await orders.Update(completed, token);
        }
        await audit.AddAsync(new AuditLog
        {
            Id = Guid.NewGuid().ToString("N"), Timestamp = DateTime.Now, Username = completed.StudentCode, Role = "Student",
            Action = completed.Status switch { PaymentOrderStatus.Paid => "VNPay payment successful", PaymentOrderStatus.NeedsReview => "VNPay payment needs review", _ => "VNPay payment failed" },
            EntityType = "PaymentOrder", EntityId = completed.TxnRef,
            Details = $"{completed.SemesterName}: {completed.Amount:N0} ₫; response code {completed.ResponseCode}; GD {completed.TransactionNo}; source {source}" + (completed.Note.Length > 0 ? $"; {completed.Note}" : ""),
            Severity = completed.Status == PaymentOrderStatus.Paid ? "INFO" : "HIGH", IpAddress = source
        }, token);
        return new("00", "Confirm Success", completed, completed.Status == PaymentOrderStatus.Paid);
    }

    // VNPay recommends vnp_OrderInfo without Vietnamese diacritics or special characters.
    private static string Ascii(string value)
    {
        var plain = new string(value.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var clean = new string(plain.Select(c => char.IsLetterOrDigit(c) || c == ' ' ? c : ' ').ToArray());
        return string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
