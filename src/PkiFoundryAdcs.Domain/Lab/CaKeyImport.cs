using System.Text.Json;
using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

public static partial class CaKeyEvidence
{
    private sealed record Device(string? MachineInstance, string PlatformHint, string Tpm, uint? ManufacturerId, string? ManufacturerVersion);
    private sealed record Authority(string Name, string Tier, string Thumbprint);
    private sealed record Certificate(int? LengthBits, string Serial, string PublicKeyId, string PublicKeyOid,
        string? Curve, string SignatureOid, DateTimeOffset NotBefore, DateTimeOffset NotAfter);
    private sealed record Key(string Association, string? Provider, string? Algorithm, uint? LengthBits, bool? MachineKey,
        uint? ImplementationFlags, string? ContainerSha256, uint? ExportPolicy);
    private sealed record Flags(bool? ExportAllowed, bool? PlaintextExport, bool? ArchiveAllowed, bool? PlaintextArchive, uint? UnknownBits)
    {
        public static Flags From(uint? mask) => mask is uint m
            ? new((m & 1) != 0, (m & 2) != 0, (m & 4) != 0, (m & 8) != 0, m & ~15u)
            : new(null, null, null, null, null);
    }
    private sealed record Observation(string SchemaVersion, string ModuleVersion, bool Synthetic, DateTimeOffset ObservedAt,
        string Host, Device Device, Authority Ca, Certificate Certificate, Key Key, Flags Export);
    private sealed record Event(string SchemaVersion, string EventId, string PreflightId, string Stage, DateTimeOffset StartedAt,
        DateTimeOffset CompletedAt, string Host, string? MachineInstance, string CaName, string SubjectCaName,
        string Provider, string Api, string Algorithm, string ScriptSha256, bool NewKeyRequested, bool PriorCaConfigured,
        string? RequestSha256, string PublicKeyId, string? CertificateId, string? RequestEventId);

    private static readonly JsonSerializerOptions Strict = new(JsonSettings.Strict)
    {
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        MaxDepth = 6
    };

    private static T Read<T>(string json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 65536) throw new JsonException();
        return JsonSerializer.Deserialize<T>(json, Strict) ?? throw new JsonException();
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Hex(string? s, int length) => s?.Length == length && s.All(char.IsAsciiHexDigit);
    private static bool Label(string? s) => s is { Length: > 0 and <= 128 } && !string.IsNullOrWhiteSpace(s) && !s.Any(char.IsControl);
    private static bool Instance(string? s) => Guid.TryParseExact(s, "D", out var id) && id != Guid.Empty && id != Guid.AllBitsSet;
    private static bool Oid(string s) => s.Length <= 128 && Regex.IsMatch(s, @"\A[0-9]+(\.[0-9]+)+\z");

    private static string? Machine(LabProject project, string module, CaIdentity identity)
    {
        var machine = LabCa.Machine(LabInventory.Plan(project), module)!;
        var readiness = ObservationStore.ExactReadinessFor(project, machine);
        return identity.MachineInstance ?? (readiness is { Synthetic: false }
            ? readiness.KeyReadiness?.Capabilities?.MachineInstance : null);
    }

    private static bool Parameters(Certificate cert, string algorithm) => algorithm switch
    {
        "RSA-2048" or "RSA-3072" or "RSA-4096" or "RSA-8192" =>
            cert.PublicKeyOid == "1.2.840.113549.1.1.1" && cert.Curve == null && algorithm == $"RSA-{cert.LengthBits}",
        "ECDSA-P256" or "ECDSA-P384" or "ECDSA-P521" =>
            cert.PublicKeyOid == "1.2.840.10045.2.1" && cert.Curve == $"P-{cert.LengthBits}" && algorithm == $"ECDSA-P{cert.LengthBits}",
        "ML-DSA-44" or "ML-DSA-65" or "ML-DSA-87" => cert.Curve == null && cert.PublicKeyOid ==
            "2.16.840.1.101.3.4.3." + (algorithm == "ML-DSA-44" ? 17 : algorithm == "ML-DSA-65" ? 18 : 19),
        _ => false
    };

    private static void ValidateFacts(Observation o)
    {
        var device = o.Device;
        var cert = o.Certificate;
        var key = o.Key;
        if (o.SchemaVersion != "discovery.ca-key-evidence.v1" || o.ModuleVersion != "1" || o.Synthetic
            || o.ObservedAt == default || cert.NotBefore == default || cert.NotAfter <= cert.NotBefore || !Oid(cert.SignatureOid)
            || !Label(cert.Serial) || !cert.Serial.All(char.IsAsciiHexDigit)
            || device.PlatformHint is not ("hyperV" or "vmware" or "unknown") || device.Tpm is not ("present" or "absent" or "unknown")
            || device.ManufacturerVersion is { } v && !Regex.IsMatch(v, @"\A[0-9.]{1,64}\z")
            || device.MachineInstance != null && !Instance(device.MachineInstance)
            || key.Association is not ("matched" or "unavailable" or "denied" or "mismatch")
            || key.Association != "matched" && key != new Key(key.Association, null, null, null, null, null, null, null)
            || key.Provider != null && !Label(key.Provider) || key.Algorithm != null && !Label(key.Algorithm)
            || key.ContainerSha256 != null && !Hex(key.ContainerSha256, 64) || o.Export != Flags.From(key.ExportPolicy))
            throw new JsonException("Use a real, internally consistent CA observation.");
    }

    private static void Match(LabProject project, string module, CaConfiguration c, CaInstall mark, Observation o, DateTimeOffset now)
    {
        var ca = c.Identity;
        var device = o.Device;
        var cert = o.Certificate;
        var key = o.Key;
        var instance = Machine(project, module, ca);
        ValidateFacts(o);
        if (o.ObservedAt < mark.InstalledAt || o.ObservedAt > now
            || cert.NotBefore > o.ObservedAt || cert.NotAfter <= o.ObservedAt
            || !Same(o.Host, ca.Host) || !Same(o.Ca.Name, LabCa.CaName(project, module))
            || o.Ca.Tier != (ca.Target.Tier == CaTier.Root ? "root" : "issuing")
            || instance != null && device.MachineInstance != null && !Same(instance, device.MachineInstance)
            || !Hex(o.Ca.Thumbprint, 40) || !Same(o.Ca.Thumbprint, c.CertificateId)
            || !Hex(cert.PublicKeyId, 64) || !Same(cert.PublicKeyId, c.PublicKeyId)
            || !Parameters(cert, ca.Algorithm) || key.Association == "mismatch"
            || key.LengthBits != null && cert.LengthBits != null && key.LengthBits != cert.LengthBits
            || key.Algorithm != null && !Same(key.Algorithm, ca.Algorithm.Replace('-', '_'))
                && !(key.Algorithm == "RSA" && ca.Algorithm.StartsWith("RSA-"))
                && !(key.Algorithm == "ECDSA" && ca.Algorithm.StartsWith("ECDSA-"))
                && !Same(key.Algorithm, ca.Algorithm))
            throw new JsonException("CA host, machine, tier, certificate, parameters or public key mismatch.");
    }

    // Only completed events enter the chain. Preserve their digests, never the original JSON or paths.
    private static KeyChain? Chain(LabProject project, string module, CaInstall mark, Observation o, string[] events)
    {
        if (events.Length == 0) return null;
        var issuer = LabCa.IsEnterprise(module);
        if (events.Length != (issuer ? 3 : 1)) throw new JsonException("Supply one root event or request, approval and completion together.");
        var entries = events.Select(s => (Data: Read<Event>(s), Hash: Hashing.TextSha256(s))).ToArray();
        if (entries.Select(x => x.Data.EventId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != events.Length)
            throw new JsonException("Repeated event ID.");
        (Event Data, string Hash) Stage(string stage, string owner, CaInstall install)
        {
            var item = entries.FirstOrDefault(x => x.Data.Stage == stage);
            var e = item.Data;
            var identity = install.Identity!;
            var preflight = project.Hardened!.Preflights.SingleOrDefault(p => p.Id == install.PreflightId);
            var generation = stage is "root" or "request";
            if (e == null || e.SchemaVersion != "ca-key-event.v1" || !Hex(e.EventId, 32) || !Hex(e.ScriptSha256, 64)
                || preflight == null || e.PreflightId != preflight.Id || e.StartedAt < preflight.ReviewedAt
                || e.CompletedAt < e.StartedAt || e.CompletedAt > mark.InstalledAt
                || stage == "approval" && e.StartedAt < install.InstalledAt
                || !Same(e.Host, identity.Host) || !Same(e.CaName, LabCa.CaName(project, owner))
                || !Same(e.SubjectCaName, o.Ca.Name) || !Instance(e.MachineInstance)
                || !Same(e.MachineInstance, Machine(project, owner, identity))
                || stage != "approval" && !Same(e.MachineInstance, o.Device.MachineInstance)
                || !Same(e.Provider, identity.Provider?.Name) || e.Api != identity.Provider?.Api || e.Algorithm != identity.Algorithm
                || e.NewKeyRequested != generation || e.PriorCaConfigured == generation
                || !Same(e.PublicKeyId, o.Certificate.PublicKeyId) || !Same(e.CertificateId, stage == "request" ? null : o.Ca.Thumbprint)
                || (issuer ? !Hex(e.RequestSha256, 64) : e.RequestSha256 != null)
                || stage != "completion" && e.RequestEventId != null)
                throw new JsonException($"Unmatched or incomplete {stage} event.");
            return item;
        }
        if (!issuer) return new(Stage("root", module, mark).Hash, null, null, null);
        var parent = LabCa.RootOf(module);
        var root = LabCa.Installed(project, parent) ?? throw new JsonException("Match the signing root installation.");
        var request = Stage("request", module, mark);
        var approval = Stage("approval", parent, root);
        var completion = Stage("completion", module, mark);
        if (request.Data.CompletedAt > approval.Data.StartedAt || approval.Data.CompletedAt > completion.Data.StartedAt
            || request.Data.RequestSha256 != approval.Data.RequestSha256 || request.Data.RequestSha256 != completion.Data.RequestSha256
            || request.Data.EventId != completion.Data.RequestEventId)
            throw new JsonException("The request digest, order or generation reference changed.");
        return new(request.Hash, approval.Hash, completion.Hash, root.InstallationId);
    }

    // Obtain public identifiers from the completed event only after matching it to a separate installed-key observation.
    public static string? VerifyRoot(LabProject project, string module, string observation, string completedEvent,
        DateTimeOffset now, KeyWitness? witnessedBy = null)
    {
        if (!LabCa.IsRoot(module) || !CaPreflight.Applies(project) || project.Hardened == null ||
            LabCa.Installed(project, module) is not { InstallationId: not null } mark)
            return "Mark this Hardened root installed before checking it.";
        Event entry;
        try { entry = Read<Event>(completedEvent); }
        catch (JsonException) { return "Choose the completed root installation event."; }
        if (!Hex(entry.CertificateId, 40) || !Hex(entry.PublicKeyId, 64)
            || mark.CertificateId != null && !Same(entry.CertificateId, mark.CertificateId)
            || mark.PublicKeyId != null && !Same(entry.PublicKeyId, mark.PublicKeyId))
            return "The installation identifiers are missing or conflict with the recorded root.";
        if (witnessedBy != null && (!Label(witnessedBy.Operator) || !Label(witnessedBy.Witness)
            || Same(witnessedBy.Operator.Trim(), witnessedBy.Witness.Trim())))
            return "Name a distinct operator and witness.";
        var prior = (mark.CertificateId, mark.PublicKeyId);
        var saved = false;
        try
        {
            mark.CertificateId ??= entry.CertificateId;
            mark.PublicKeyId ??= entry.PublicKeyId;
            var error = ImportCore(project, module, observation, "root-" + entry.EventId, now, [completedEvent], witnessedBy);
            saved = error == null;
            return error;
        }
        finally
        {
            if (!saved) (mark.CertificateId, mark.PublicKeyId) = prior;
        }
    }

    public static string? Import(LabProject project, string module, string json, string artifactRef, DateTimeOffset now,
        params string[] completedEvents) => ImportCore(project, module, json, artifactRef, now, completedEvents, null);

    private static string? ImportCore(LabProject project, string module, string json, string artifactRef,
        DateTimeOffset now, string[] completedEvents, KeyWitness? witnessedBy)
    {
        if (project.Hardened is not { } lab || LabCa.Installed(project, module) is not { InstallationId: not null } mark
            || HardenedLab.Configuration(project, module) is not { Identity.Provider: not null } c)
            return "Select a current Hardened CA installation.";
        var start = lab.Evidence.Count;
        try
        {
            var o = Read<Observation>(json);
            Match(project, module, c, mark, o, now);
            var chain = Chain(project, module, mark, o, completedEvents);
            if (chain != null && witnessedBy != null) chain = chain with { WitnessedBy = witnessedBy };
            var facts = new CaKeyFacts(o.Device.MachineInstance, o.Device.PlatformHint, o.Device.Tpm, o.Key.Association,
                o.Key.MachineKey, o.Key.ImplementationFlags, o.Key.ExportPolicy, o.Certificate.NotAfter, chain);
            foreach (var control in Controls)
            {
                var prior = Latest(project, c, control);
                if (prior?.CollectedAt > o.ObservedAt) throw new JsonException("A newer CA observation is already recorded.");
                lab.Evidence.Add(new(CaEvidence.Version, Guid.NewGuid().ToString("N"), project.Id, c, control,
                    EvidenceSource.Observation, o.ObservedAt, Method, artifactRef, Method, Hashing.TextSha256(json),
                    prior?.Id, o.Key.Provider) { KeyFacts = facts });
            }
            HardenedLab.Validate(project);
            return null;
        }
        catch (JsonException ex)
        {
            lab.Evidence.RemoveRange(start, lab.Evidence.Count - start);
            return ex.Path == null ? ex.Message : "Invalid CA observation or event format.";
        }
    }
}
