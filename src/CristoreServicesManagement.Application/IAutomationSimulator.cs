using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

/// <summary>M26: previews what the automatic jobs would do (always rolled back) and, on allow-listed test databases, real test runs.</summary>
public interface IAutomationSimulator
{
    Task<PaymentSimulation> PreviewPayment(SimulatedPaymentInput input, CancellationToken ct);
    /// <summary>Picks random active customers billed this year and previews 5 payments for them (exact, more, less, another way, no match).</summary>
    Task<ScenarioRun> PreviewScenarios(ScenarioInput input, CancellationToken ct);
    /// <summary>Allowed only when real runs are on for this server and the company's database is in the allowlist.</summary>
    Task<RealRunStatus> RealRunStatus(CancellationToken ct);
    /// <summary>Puts a made-up payment in the inbox exactly as the C2B callback does (the company's real settings apply; overrides ignored).</summary>
    Task<TestPaymentQueued> QueueTestPayment(SimulatedPaymentInput input, Actor actor, CancellationToken ct);
    Task AuditReminderRun(string outcome, Actor actor, CancellationToken ct);
    /// <summary>Saves the random scenarios for real (the company's own mode); every SMS for them goes to input.SmsTo.</summary>
    Task<ScenarioQueued> QueueScenarios(ScenarioInput input, Actor actor, CancellationToken ct);
    Task<IReadOnlyList<SimulatedPaymentStatus>> Status(IReadOnlyList<string> transactionIds, CancellationToken ct);
    /// <summary>Simulated payments saved for real and not yet undone, with what Undo has to do for each.</summary>
    Task<IReadOnlyList<SimulatedToUndo>> OpenSimulated(CancellationToken ct);
    Task MarkUndone(string transactionId, string note, CancellationToken ct);
}

/// <summary>Stage: pending (still in the inbox) | none (nothing was recorded) | matched (PaymentId to reverse) | unmatched.</summary>
public sealed record SimulatedToUndo(string TransactionId, string Stage, int? MpesaId, int? PaymentId);

/// <summary>Enabled: the simulator exists (Development only; Simulator:Enabled may switch it on elsewhere, never in Production).
/// Databases: allow-list for Run reminders now, which texts every debtor (empty by default).</summary>
public sealed record SimulatorOptions(bool Enabled, IReadOnlyList<string> Databases);

/// <summary>Undo simulated payments: matched ones are reversed (which releases the M-Pesa row), then the M-Pesa rows are deleted.</summary>
public static class SimulatorUndo
{
    public const string Reason = "Simulated payment undone";

    public static async Task<UndoResult> Run(IAutomationSimulator simulator, IBillingStore billing, IMpesaStore mpesa, Actor actor, CancellationToken ct)
    {
        int undone = 0, pending = 0;
        var failed = new List<UndoFailure>();
        foreach (var item in await simulator.OpenSimulated(ct))
        {
            if (item.Stage == "pending") { pending++; continue; }
            try
            {
                if (item.PaymentId is { } paymentId) await billing.ReversePayment(paymentId, new RegularPaymentReverseInput(Reason), actor, ct);
                if (item.MpesaId is { } mpesaId) await mpesa.DeletePayment(mpesaId, new MpesaDeleteRequest(Reason), actor, ct);
                await simulator.MarkUndone(item.TransactionId, item.Stage == "none" ? "Nothing was recorded" : Reason, ct);
                undone++;
            }
            catch (Exception e) when (e is ArgumentException or ConcurrencyConflictException) { failed.Add(new(item.TransactionId, e.Message)); }
        }
        return new(undone, failed, pending);
    }
}
