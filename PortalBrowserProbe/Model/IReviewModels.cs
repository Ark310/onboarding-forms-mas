using PortalBrowserProbe.Contracts.V11;

namespace PortalBrowserProbe.Model;

/// <summary>
/// The two model stages, abstracted so the pipeline is identical for the synthetic fixture model and
/// the (currently policy-blocked) Codex-backed model. Implementations receive already-built request
/// envelopes and return the raw JSON string the model produced; the pipeline validates that JSON with
/// ContractValidatorV11 before trusting any field.
/// </summary>
public interface IPiiReviewModel
{
    /// <returns>Raw JSON (to be schema-validated by the caller), or null with an error code.</returns>
    Task<(string? Json, string Error)> ReviewAsync(Envelope<PiiReviewRequestPayload> request, ModelPolicyGate.Status gate, CancellationToken ct);
}

public interface ITicketCheckModel
{
    Task<(string? Json, string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> request, ModelPolicyGate.Status gate, CancellationToken ct);
}
