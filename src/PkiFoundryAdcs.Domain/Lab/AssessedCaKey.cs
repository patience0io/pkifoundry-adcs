using System.Text.Json;

namespace PkiFoundryAdcs.Domain;

// A local snapshot is independent of Foundry lab configuration and ceremony history.
public sealed record AssessedCaKey(string Host, string Name, bool Root, string Thumbprint,
    string Configured, string? Provider, string Association, string? PublicKeyId, string? Algorithm,
    bool? MachineKey, uint? Implementation, uint? ExportMask, string? Platform, string? Tpm,
    DateTimeOffset ObservedAt)
{
    public bool ProviderMatches => Provider != null && string.Equals(Provider, Configured, StringComparison.OrdinalIgnoreCase);
    public bool Software => Association == "matched" && (LabKeyStorage.IsBuiltInSoftware(Provider) || (Implementation & 2) == 2);
    public bool Risk => Association == "mismatch" || MachineKey == false || Provider != null && !ProviderMatches
        || ExportMask is uint m && (m & 10) != 0;
    public bool Incomplete => Association != "matched" || !ProviderMatches || MachineKey != true
        || Implementation == null || CspKspCatalog.Classify(Provider) is "" or LabKeyStorage.Unrecognized
        || Provider?.Equals(LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase) == true && Tpm != "present"
        || ExportMask is not uint m || (m & ~15u) != 0;
    public string Status => Risk ? "Review required" : Incomplete ? "Incomplete" : Software ? "Software key" : "Observed";
    public string Title => $"{Name} · {Host} · {(Root ? "Root" : "Issuing")} CA";
    public string Summary => $"Certificate and key · {Association}\nKey provider · {Provider ?? "unknown"}"
        + (Provider == null ? "" : ProviderMatches ? " (matches configuration)" : " (configuration differs)")
        + $"\nMachine key · {MachineKey?.ToString() ?? "unknown"}"
        + (Software ? "\nSoftware implementation reported" : "")
        + (ExportMask is uint m ? $"\nPlaintext export · {Flag(m, 2)}   /   Plaintext archival · {Flag(m, 8)}"
            + $"\nExport · {Flag(m, 1)}   /   Archival · {Flag(m, 4)}" + ((m & ~15u) == 0 ? "" : " · unknown bits")
            : "\nExport and archival permissions · unknown")
        + "\nOriginal generation and prior archival · not established by this check";
    private static string Flag(uint mask, uint bit) => (mask & bit) == 0 ? "flag clear" : "allowed";
    public string Details => $"Observed {ObservedAt:u} · configured provider {(Configured.Length > 0 ? Configured : "unknown")}\nCertificate {(Thumbprint.Length > 0 ? Thumbprint : "unresolved")}\nSPKI SHA-256 {PublicKeyId ?? "unknown"}"
        + $"\nAlgorithm {Algorithm ?? "unknown"} · platform hint {Platform ?? "unknown"} · TPM {Tpm ?? "unknown"}"
        + $"\nImplementation {Mask(Implementation)} · export policy {Mask(ExportMask)}";
    private static string Mask(uint? value) => value is uint m ? $"0x{m:X8}" : "unknown";
}

public static partial class CaKeyEvidence
{
    internal static AssessedCaKey AssessmentObservation(JsonElement element, string host, string name, bool root,
        string thumb, string configured, DateTimeOffset collected)
    {
        if (!Label(host) || !Label(name) || configured.Length > 0 && !Label(configured) || collected == default)
            throw new JsonException("Missing CA identity or collection time.");
        if (element.ValueKind == JsonValueKind.Null)
            return new(host, name, root, "", configured, null, "unavailable", null, null, null, null, null, null, null, collected);
        var o = Read<Observation>(element.GetRawText());
        ValidateFacts(o);
        if (!Same(host, o.Host) || !Same(name, o.Ca.Name) || !Same(thumb, o.Ca.Thumbprint)
            || o.Ca.Tier != (root ? "root" : "issuing") || !Hex(thumb, 40) || !Hex(o.Certificate.PublicKeyId, 64)
            || !Oid(o.Certificate.PublicKeyOid) || o.ObservedAt - collected > TimeSpan.FromSeconds(1)
            || o.Key.LengthBits != null && o.Certificate.LengthBits != null && o.Key.LengthBits != o.Certificate.LengthBits)
            throw new JsonException("CA observation does not match the local certificate.");
        return new(host, name, root, thumb, configured, o.Key.Provider, o.Key.Association, o.Certificate.PublicKeyId,
            o.Key.Algorithm, o.Key.MachineKey, o.Key.ImplementationFlags, o.Key.ExportPolicy, o.Device.PlatformHint,
            o.Device.Tpm, o.ObservedAt);
    }
}
