using System.Text.Json;
using System.Text.Json.Serialization;
using PortalBrowserProbe.Contracts;
using PortalBrowserProbe.Portal;

namespace PortalBrowserProbe.Validation;

/// <summary>
/// Last gate before anything leaves the probe. Two independent checks:
///  1. Every JSON string value must be an allow-listed token (enum name, verified label, schema version).
///     Free text therefore cannot pass even if a bug places it in a field.
///  2. Canary check: no raw captured string (or the search term) may appear in the serialised output.
/// JSON shape validation is not privacy protection on its own; it only enforces the allow-list.
/// </summary>
public static class OutputValidator
{
    public const string ProbeSchemaVersion = "portal-probe-0.1";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static readonly HashSet<string> AllowedStrings = BuildAllowedStrings();

    private static HashSet<string> BuildAllowedStrings()
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { ProbeSchemaVersion };
        foreach (var label in VerifiedSelectors.TicketLabelAllowList) set.Add(label);
        foreach (var t in new[] { typeof(PortalLookupStatus), typeof(ProbeStep), typeof(LengthBucket), typeof(VisibilityStatus),
                                  typeof(CrossCustomerReuse), typeof(FreeTextRelease), typeof(NameDetection), typeof(DescriptionExtraction) })
            foreach (var n in Enum.GetNames(t)) set.Add(n);
        return set;
    }

    /// <summary>Returns the serialised result if it passes; otherwise a PrivacyBlocked result with no evidence.</summary>
    public static (PortalEvidenceResult Result, string Json) Validate(PortalEvidenceResult candidate, IEnumerable<string> canaries)
    {
        var json = JsonSerializer.Serialize(candidate, JsonOptions);
        if (OnlyAllowedStrings(json) && NoCanaryPresent(json, canaries))
            return (candidate, json);

        var blocked = new PortalEvidenceResult(ProbeSchemaVersion, PortalLookupStatus.PrivacyBlocked, ProbeStep.OutputValidation, null);
        return (blocked, JsonSerializer.Serialize(blocked, JsonOptions));
    }

    internal static bool OnlyAllowedStrings(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Walk(doc.RootElement);

        static bool Walk(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.String => AllowedStrings.Contains(e.GetString()!),
            JsonValueKind.Object => e.EnumerateObject().All(p => Walk(p.Value)),
            JsonValueKind.Array => e.EnumerateArray().All(Walk),
            _ => true // numbers, booleans, null
        };
    }

    internal static bool NoCanaryPresent(string json, IEnumerable<string> canaries)
    {
        // String values in the output (property names are fixed by the contract types).
        using var doc = JsonDocument.Parse(json);
        var values = new List<string>();
        Collect(doc.RootElement, values);

        foreach (var raw in canaries)
        {
            var c = raw.Trim();
            if (c.Length < 4) continue;                // too short to be meaningful
            if (AllowedStrings.Contains(c)) continue;  // e.g. a verified label legitimately present

            // Long canaries (comment HTML, etc.) are checked against the whole document;
            // short ones (e.g. the search term) only against values, so they cannot collide with property names.
            var leaked = c.Length >= 20
                ? json.Contains(c, StringComparison.OrdinalIgnoreCase)
                : values.Any(v => v.Contains(c, StringComparison.OrdinalIgnoreCase));
            if (leaked) return false;
        }
        return true;

        static void Collect(JsonElement e, List<string> into)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String: into.Add(e.GetString()!); break;
                case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) Collect(p.Value, into); break;
                case JsonValueKind.Array: foreach (var i in e.EnumerateArray()) Collect(i, into); break;
            }
        }
    }
}
