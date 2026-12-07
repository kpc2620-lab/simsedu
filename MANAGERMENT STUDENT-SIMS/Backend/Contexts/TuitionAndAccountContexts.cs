using MANAGERMENT_STUDENT_SIMS.Models;

namespace MANAGERMENT_STUDENT_SIMS.Contexts;

// Stored in SQL Server (SimsDb): see Repositories/SqlRepositories.cs for the implementations.

public interface IPasswordResetContext
{
    Task<IReadOnlyList<PasswordResetToken>> GetAll(CancellationToken token = default);
    Task Add(PasswordResetToken row, CancellationToken token = default);
    /// <summary>Atomically marks a valid (unused, unexpired) token as used and returns its user id, or null.</summary>
    Task<int?> Consume(string tokenHash, DateTime now, CancellationToken token = default);
}

public interface IPaymentContext
{
    Task<IReadOnlyList<Payment>> GetAll(CancellationToken token = default);
    Task<Payment?> GetById(int id, CancellationToken token = default);
    Task Add(Payment payment, CancellationToken token = default);
    Task Update(Payment payment, CancellationToken token = default);
    Task Delete(int id, CancellationToken token = default);
}

public interface IFeeChargeContext
{
    Task<IReadOnlyList<FeeCharge>> GetAll(CancellationToken token = default);
    /// <summary>Adds the charge and sets its new Id.</summary>
    Task Add(FeeCharge charge, CancellationToken token = default);
}

public interface IPaymentOrderContext
{
    Task<IReadOnlyList<PaymentOrder>> GetAll(CancellationToken token = default);
    Task<PaymentOrder?> GetByTxnRef(string txnRef, CancellationToken token = default);
    /// <summary>Adds the order; assigns Id and a unique TxnRef.</summary>
    Task Add(PaymentOrder order, CancellationToken token = default);
    /// <summary>
    /// Moves a Pending order to its final state exactly once. Returns the order and whether this call made the
    /// change (false when it was already completed, e.g. Return URL and IPN both arrived).
    /// </summary>
    Task<(PaymentOrder? Order, bool Changed)> Complete(string txnRef, Action<PaymentOrder> apply, CancellationToken token = default);
    Task Update(PaymentOrder order, CancellationToken token = default);
}
