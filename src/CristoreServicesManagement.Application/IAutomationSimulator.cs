using CristoreServicesManagement.Contracts;

namespace CristoreServicesManagement.Application;

/// <summary>M26: previews what the automatic jobs would do (always rolled back) and, on allow-listed test databases, real test runs.</summary>
public interface IAutomationSimulator
{
    Task<PaymentSimulation> PreviewPayment(SimulatedPaymentInput input, CancellationToken ct);
}
