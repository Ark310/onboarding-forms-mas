namespace PortalBrowserProbe.Model;

/// <summary>
/// Hard gate controlling whether REAL (live portal) text may be sent to an external model.
///
/// An administrator-level instruction in this environment prohibits sending customer PII to external
/// services. The approved design deliberately sends pre-filtered text that may still contain residual
/// identifiers to the PII Review model. Those two things conflict, so live text is BLOCKED here until
/// the administrator policy is changed. Synthetic/fixture text is always allowed, so the full pipeline
/// can be implemented and tested end to end.
///
/// There is intentionally no runtime flag, environment variable or config switch that flips this to
/// allow live text, because that decision belongs in the administrator policy, not in this probe.
/// </summary>
public static class ModelPolicyGate
{
    public sealed record Status(bool LiveTextAllowed, string Reason);

    public const string BlockReasonText =
        "Administrator policy prohibits sending customer PII to external services. " +
        "Live pre-filtered ticket text to the PII Review model is blocked until that policy is changed. " +
        "Synthetic fixtures run the full pipeline.";

    /// <summary>Live model processing of real portal text is disabled in this build.</summary>
    public static Status ForLiveText() => new(false, BlockReasonText);

    /// <summary>Synthetic fixtures are always permitted through the model stages.</summary>
    public static Status ForSyntheticFixtures() => new(true, "synthetic fixtures");
}
