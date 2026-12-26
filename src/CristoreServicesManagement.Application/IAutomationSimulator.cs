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
}

/// <summary>RealRun: never in Production; default on only in Development. Databases: names allowed for real test runs (empty by default).</summary>
public sealed record SimulatorOptions(bool RealRun, IReadOnlyList<string> Databases);
