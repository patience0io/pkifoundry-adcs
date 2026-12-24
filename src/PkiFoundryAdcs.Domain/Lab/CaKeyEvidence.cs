using System.Text.Json;
using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

public sealed record KeyWitness(string Operator, string Witness);
public sealed record KeyChain(string GenerationHash, string? ApprovalHash, string? CompletionHash, string? ParentInstallationId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KeyWitness? WitnessedBy { get; init; }
}
public sealed record CaKeyFacts(string? MachineInstance, string PlatformHint, string Tpm, string Association,
    bool? MachineKey, uint? ImplementationFlags, uint? ExportPolicy, DateTimeOffset CertificateExpiry, KeyChain? Chain);

// The reviewer verifies the referenced material externally. Foundry does not verify attestation signatures.
public enum KeyProofKind { Boundary, ProviderCreation, DeviceAudit, Attestation, ExportHistory, Contrary }
public sealed record KeyProof([property: JsonRequired] KeyProofKind Kind, string ArtifactRef,
    bool KeyAndDeviceMatched = false, bool CreationAndNoImportVerified = false, bool ApprovedConfiguration = false,
    bool HistoricalExportAndArchiveChecked = false, bool ProtectedTransferReviewed = false,
    string? SoloApprovalRef = null, string? IssuerContinuityRef = null);

public static partial class CaKeyEvidence
{
    internal const string Method = "ca-key-correlation.v1";
    private static readonly HardenedControl[] Controls = [HardenedControl.Custody, HardenedControl.Generation, HardenedControl.Export];
    internal static bool Applies(HardenedControl control) => Controls.Contains(control);
    private static CaEvidence? Latest(LabProject project, CaConfiguration c, HardenedControl control) =>
        project.Hardened!.Evidence.LastOrDefault(e => e.Method == Method && e.Control == control &&
            e.Configuration.Identity.Target == c.Identity.Target);

    internal static bool Valid(CaEvidence e)
    {
        if (e.KeyFacts is not { } f) return e.Method != Method && e.Workload != Method;
        var chain = f.Chain;
        return e.Method == Method && e.Workload == Method && Applies(e.Control) && e.Source == EvidenceSource.Observation
            && Hex(e.ObservationHash, 64) && Hex(e.Configuration.CertificateId, 40) && Hex(e.Configuration.PublicKeyId, 64)
            && e.Configuration is { InstallationId: not null, Identity.Provider: not null } && f.CertificateExpiry > e.CollectedAt
            && (e.ReportedProvider == null || Label(e.ReportedProvider))
            && (f.MachineInstance == null || Instance(f.MachineInstance))
            && f.PlatformHint is "hyperV" or "vmware" or "unknown" && f.Tpm is "present" or "absent" or "unknown"
            && (f.Association == "matched" || f.Association is "unavailable" or "denied" && e.ReportedProvider == null
                && f.MachineKey == null && f.ImplementationFlags == null && f.ExportPolicy == null)
            && (chain?.WitnessedBy is not { } people || e.Configuration.Identity.Target.Tier == CaTier.Root
                && Label(people.Operator) && Label(people.Witness) && !Same(people.Operator.Trim(), people.Witness.Trim()))
            && (chain == null || Hex(chain.GenerationHash, 64) && (e.Configuration.Identity.Target.Tier == CaTier.Root
                ? chain.ApprovalHash == null && chain.CompletionHash == null && chain.ParentInstallationId == null
                : Hex(chain.ApprovalHash, 64) && Hex(chain.CompletionHash, 64) && HardenedLab.SafeRef(chain.ParentInstallationId)));
    }

    internal static bool Current(LabProject project, string module, CaEvidence e, DateTimeOffset now)
    {
        if (!Valid(e) || e.KeyFacts is not { } f || e.Configuration != HardenedLab.Configuration(project, module)
            || LabCa.Installed(project, module) is not { } mark || e.CollectedAt < mark.InstalledAt
            || e.CollectedAt > now || f.CertificateExpiry <= now || now - e.CollectedAt >= HardenedDesigner.DiscoveryAge
            || Latest(project, e.Configuration, e.Control)?.Id != e.Id) return false;
        var expected = Machine(project, module, e.Configuration.Identity);
        if (expected != null && f.MachineInstance != null && !Same(expected, f.MachineInstance)) return false;
        return e.Control != HardenedControl.Generation || f.Chain?.ParentInstallationId is not { } parent
            || LabCa.Installed(project, LabCa.RootOf(module))?.InstallationId == parent;
    }

    private static bool? Technical(CaEvidence e)
    {
        var f = e.KeyFacts!;
        var provider = e.Configuration.Identity.Provider!;
        if (e.Control == HardenedControl.Export)
        {
            if (f.ExportPolicy is not uint mask) return null;
            if ((mask & 10) != 0 || e.Configuration.Requirements.ProhibitWrappedExport && (mask & 5) != 0) return false;
            return (mask & ~15u) != 0 ? null : true;
        }
        if (f.MachineKey == false || e.ReportedProvider != null && (!Same(provider.Name, e.ReportedProvider)
            || LabKeyStorage.IsBuiltInSoftware(e.ReportedProvider)) || (f.ImplementationFlags & 2) == 2)
            return e.Control == HardenedControl.Custody ? false : null;
        if (provider.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm)
        {
            if (!Same(provider.Name, LabKeyStorage.TpmName) || f.Tpm == "absent"
                || provider.Device == KeyDevice.PhysicalTpm && f.PlatformHint != "unknown")
                return e.Control == HardenedControl.Custody ? false : null;
            if (f.Tpm != "present" || provider.Device == KeyDevice.VirtualTpm && f.PlatformHint == "unknown") return null;
        }
        if (f.Association != "matched" || f.MachineKey != true || e.ReportedProvider == null || provider.Api != "ksp") return null;
        return true;
    }

    internal static bool ValidReview(CaReview review, CaEvidence e)
    {
        if (review.KeyProof is not { } proof) return e.KeyFacts == null;
        if (e.KeyFacts == null || review.EvidenceIds.Count != 1 || !HardenedLab.SafeRef(proof.ArtifactRef)
            || proof.SoloApprovalRef != null && !HardenedLab.SafeRef(proof.SoloApprovalRef)
            || proof.IssuerContinuityRef != null && !HardenedLab.SafeRef(proof.IssuerContinuityRef)
            || !Label(review.Reviewer) || review.Witness != null && (!Label(review.Witness) || Same(review.Witness.Trim(), review.Reviewer.Trim())))
            return false;
        if (proof.Kind == KeyProofKind.Contrary) return review.Outcome == ControlState.Failed;
        if (review.Outcome != ControlState.Verified || !proof.KeyAndDeviceMatched || Technical(e) != true) return false;
        var c = e.Configuration;
        return e.Control switch
        {
            HardenedControl.Custody => proof.Kind == KeyProofKind.Boundary,
            HardenedControl.Export => proof.Kind == KeyProofKind.ExportHistory && proof.HistoricalExportAndArchiveChecked
                && ((e.KeyFacts.ExportPolicy & 5) == 0 || proof.ProtectedTransferReviewed),
            HardenedControl.Generation => proof.CreationAndNoImportVerified
                && (c.CeremonyMode == LabCeremony.ModeSingleOperator ? proof.SoloApprovalRef != null : review.Witness != null)
                && (c.Identity.Target.Tier == CaTier.Root || e.KeyFacts.Chain != null || proof.IssuerContinuityRef != null)
                && (c.Requirements.MinimumLevel == 0 && c.Profile == HardenedProfile.Hardened || proof.ApprovedConfiguration)
                && (c.Profile != HardenedProfile.HighAssurance || c.Identity.Provider?.Device != KeyDevice.VirtualTpm)
                && (proof.Kind is KeyProofKind.Attestation or KeyProofKind.DeviceAudit ||
                    proof.Kind == KeyProofKind.ProviderCreation && c.Profile != HardenedProfile.HighAssurance && e.KeyFacts.Chain != null),
            _ => false
        };
    }

    // Offer only actions that can be recorded for this version of the observation.
    public static (CaEvidence? Evidence, KeyProofKind[] Choices) ReviewOptions(LabProject project, string module,
        HardenedControl control, DateTimeOffset now)
    {
        if (!Applies(control) || HardenedLab.Configuration(project, module) is not { } c
            || Latest(project, c, control) is not { KeyFacts: { } facts } e || !Current(project, module, e, now)
            || project.Hardened!.Reviews.Any(r => r.EvidenceIds.Contains(e.Id))) return (null, []);
        var choices = new List<KeyProofKind>();
        if (Technical(e) == true && Bound(project, module, e))
        {
            if (control == HardenedControl.Custody) choices.Add(KeyProofKind.Boundary);
            else if (control == HardenedControl.Export) choices.Add(KeyProofKind.ExportHistory);
            else if (c.Profile != HardenedProfile.HighAssurance || c.Identity.Provider?.Device != KeyDevice.VirtualTpm)
            {
                choices.Add(KeyProofKind.Attestation);
                choices.Add(KeyProofKind.DeviceAudit);
                if (facts.Chain != null && c.Profile != HardenedProfile.HighAssurance)
                    choices.Add(KeyProofKind.ProviderCreation);
            }
        }
        choices.Add(KeyProofKind.Contrary);
        return (e, choices.ToArray());
    }

    public static string? Review(LabProject project, string evidenceId, DateTimeOffset now, string reviewer, KeyProof proof,
        string? witness = null, DateTimeOffset? expiresAt = null)
    {
        if (project.Hardened is not { } lab || lab.Evidence.SingleOrDefault(x => x.Id == evidenceId) is not { KeyFacts: not null } e
            || HardenedLab.ModuleFor(project, e.Configuration.Identity.Target) is not { } module || !Current(project, module, e, now)
            || lab.Reviews.Any(r => r.EvidenceIds.Contains(e.Id)) || proof == null)
            return "Collect current key evidence before a new review.";
        var review = new CaReview(Guid.NewGuid().ToString("N"), [e.Id], reviewer, now,
            proof.Kind == KeyProofKind.Contrary ? ControlState.Failed : ControlState.Verified, expiresAt,
            "Recollect after device, installation, key or provider change", Witness: witness) { KeyProof = proof };
        if (!ValidReview(review, e) || review.Outcome == ControlState.Verified && !Bound(project, module, e))
            return "Match machine, provider and key. Supply the required independent technical proof and ceremony approval.";
        lab.Reviews.Add(review);
        try { HardenedLab.Validate(project); }
        catch (JsonException ex) { lab.Reviews.Remove(review); return ex.Message; }
        return null;
    }

    internal static bool Bound(LabProject project, string module, CaEvidence e) =>
        e.KeyFacts is { MachineInstance: not null, Association: "matched", MachineKey: true } f
        && Same(f.MachineInstance, Machine(project, module, e.Configuration.Identity))
        && e.Configuration.Identity.Provider is { Api: "ksp" } provider && Same(provider.Name, e.ReportedProvider);

    internal static (bool? Met, bool? Wrapped, string Detail) Evaluate(LabProject project, string module, CaConfiguration c,
        HardenedControl control, DateTimeOffset now, bool ready)
    {
        var e = Latest(project, c, control);
        if (e?.KeyFacts is not { } facts) return (null, null, "Collect local CA key evidence and review independent technical proof.");
        if (!Current(project, module, e, now)) return (null, null, $"CA observation {e.ArtifactRef} · {e.CollectedAt:u} is stale or unmatched. Recollect.");
        var until = e.CollectedAt + HardenedDesigner.DiscoveryAge;
        if (facts.CertificateExpiry < until) until = facts.CertificateExpiry;
        var detail = $"CA observation {e.ArtifactRef} · {e.CollectedAt:u} · association {facts.Association}";
        if (control == HardenedControl.Custody)
        {
            var implementation = facts.ImplementationFlags is uint flags ? $"0x{flags:X8}" : "unknown";
            detail += $"\nObserved provider {HardenedAssessment.Name(e.ReportedProvider)} · machine key {facts.MachineKey?.ToString() ?? "unknown"} · implementation {implementation}"
                + $"\nMachine {facts.MachineInstance ?? "unknown"} · platform hint {facts.PlatformHint} · TPM {facts.Tpm}"
                + $"\nCertificate {c.CertificateId} · SPKI SHA-256 {c.PublicKeyId}\nObservation SHA-256 {e.ObservationHash}";
        }
        if (control == HardenedControl.Export)
        {
            var flags = Flags.From(facts.ExportPolicy);
            detail += facts.ExportPolicy is uint mask ? $" · export mask 0x{mask:X8} · export {flags.ExportAllowed}"
                + $" · plaintext {flags.PlaintextExport} · archive {flags.ArchiveAllowed} · plaintext archive {flags.PlaintextArchive}"
                + $" · unknown bits 0x{flags.UnknownBits:X8}" : " · export policy unavailable";
        }
        if (control == HardenedControl.Generation)
            detail += facts.Chain is not { } chain ? " · no installation chain" :
                $" · matched installation chain · new key requested\nGeneration SHA-256 {chain.GenerationHash}"
                + (chain.WitnessedBy is not { } people ? "" : $"\nWitnessed generation · {HardenedAssessment.Name(people.Operator)} · witness {HardenedAssessment.Name(people.Witness)}")
                + "\nInstallation and ceremony records alone do not prove device origin."
                + (chain.ApprovalHash == null ? "" : $"\nApproval SHA-256 {chain.ApprovalHash}\nCompletion SHA-256 {chain.CompletionHash}");
        var result = Technical(e);
        var review = project.Hardened!.Reviews.LastOrDefault(r => r.EvidenceIds.Contains(e.Id));
        if (review != null && ValidReview(review, e) && HardenedLab.IsCurrent(project, review, now))
        {
            var proof = review.KeyProof!;
            if (review.ExpiresAt is { } expiry && expiry < until) until = expiry;
            detail += $"\nExternal review · {proof.Kind} {proof.ArtifactRef} · {HardenedAssessment.Name(review.Reviewer)} {review.ReviewedAt:u}"
                + (review.Witness == null ? "" : " · witness " + HardenedAssessment.Name(review.Witness))
                + (proof.SoloApprovalRef == null ? "" : " · solo approval " + proof.SoloApprovalRef)
                + (proof.IssuerContinuityRef == null ? "" : " · issuer continuity " + proof.IssuerContinuityRef)
                + (proof.Kind == KeyProofKind.Attestation ? " · signature verified externally" : "")
                + (proof.ApprovedConfiguration ? " · approved configuration reviewed" : "")
                + (proof.HistoricalExportAndArchiveChecked ? " · export and archival history reviewed" : "")
                + (proof.ProtectedTransferReviewed ? " · protected transfers reviewed" : "")
                + $"\nRecheck by {until:u} or on relevant change.";
            if (review.Outcome == ControlState.Failed) return (false, null, detail);
            if (ready) return (true, true, detail);
        }
        if (result != false)
        {
            var reason = review != null ? "Review expired or no longer applicable. Recollect and review."
                : !Bound(project, module, e) ? "Match the machine instance, machine key and provider before review."
                : result == null ? "Required properties are missing or unknown. Recollect after investigation."
                : "Independent technical review required.";
            return (null, null, detail + "\n" + reason);
        }
        detail += " · conflicts with key requirements";
        if (control == HardenedControl.Export && facts.ExportPolicy is uint policy)
            return ((policy & 10) != 0 ? false : null, (policy & 5) != 0 ? false : null, detail);
        return (false, null, detail);
    }
}
