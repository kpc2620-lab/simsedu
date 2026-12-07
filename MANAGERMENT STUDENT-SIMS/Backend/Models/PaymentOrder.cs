namespace MANAGERMENT_STUDENT_SIMS.Models;

public enum PaymentOrderStatus { Pending, Paid, Failed, NeedsReview }

/// <summary>
/// One online payment attempt sent to VNPay, stored in SQL Server (dbo.PaymentOrders). When VNPay confirms it, a normal
/// <see cref="Payment"/> row is written to dbo.Payments and linked through <see cref="PaymentId"/>.
/// </summary>
public sealed class PaymentOrder
{
    public int Id { get; set; }
    /// <summary>vnp_TxnRef sent to VNPay; unique per order.</summary>
    public string TxnRef { get; set; } = string.Empty;
    public string StudentCode { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public PaymentOrderStatus Status { get; set; } = PaymentOrderStatus.Pending;
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string ResponseCode { get; set; } = string.Empty;
    public string TransactionNo { get; set; } = string.Empty;
    public string BankCode { get; set; } = string.Empty;
    public int? PaymentId { get; set; }
    public string Note { get; set; } = string.Empty;
}
