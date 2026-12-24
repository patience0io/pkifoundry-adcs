using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private sealed record CardHelp(string Section, string Title, string Icon, string Lead,
        (string Kind, string Title, string Text)[] Points, string Tip);

    // The help button is a sibling, so it works even when the choice is disabled.
    // Its hit area never selects a card or toggles the expander behind it.
    private Grid WithHelp(Control card, CardHelp help)
    {
        var panel = new Grid { Margin = card.Margin };
        card.Margin = new Thickness(0);
        panel.Children.Add(card);
        var label = "Explain " + help.Title;
        var button = new Button
        {
            Style = (Style)FindResource("DesignerHelp"),
            ToolTip = label,
            Margin = card is Button ? new Thickness(0, 7, 36, 0)
                : new Thickness(0, card.Padding.Top - 2, card.Padding.Right, 0)
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, "Explain-" + AutomationProperties.GetAutomationId(card));
        AutomationProperties.SetHelpText(button, help.Lead);
        button.Click += (_, _) =>
        {
            var dialog = new SummaryDialog(this, "DesignerHelp", help.Section, help.Title, help.Lead,
                SummaryDialog.Symbol(help.Icon));
            foreach (var point in help.Points)
                dialog.AddPoint(point.Kind, point.Title, point.Text);
            if (!card.IsEnabled && card.ToolTip is string reason)
                dialog.AddPoint("policy", "Why this choice is unavailable", reason);
            dialog.AddTip(help.Tip);
            dialog.Show("Press Esc to return to your design. Your choices stay the same.");
        };
        panel.Children.Add(button);
        return panel;
    }

    private static CardHelp ArchitectureHelp(LabArchitecture item, string builds) => item.Id switch
    {
        LabPresets.SingleTier => new("Architecture", item.Title, "certificate",
            "One online certificate authority (CA) acts as both the root of trust and the issuer.",
            [("vm", "Lab footprint", builds),
             ("certificate", "Practice the certificate lifecycle", "Submit a request, issue the certificate by hand and inspect the chain on a client.")],
            "Choose a two-tier lab to practice domain enrollment or keep the root offline."),
        LabPresets.Ceremony => new("Architecture", item.Title, "policy",
            "Rehearse a root key ceremony on its own, from charter to closeout, before you run a real one.",
            [("vm", "Lab footprint", builds),
             ("key", "Use the root key", "Create it, sign a sample issuing CA request, revoke that certificate, sign a CRL, then back the key up and restore it."),
             ("check", "Alone or with a team", "One person can do a dry run. A team runs the same steps with each one witnessed and sealed.")],
            "Destroy the key when the ceremony closes. A rehearsal root must never be trusted in production."),
        LabPresets.Standard => new("Architecture", item.Title, "directory",
            "An offline root signs the enterprise issuing CA. The issuer handles everyday requests from the domain.",
            [("vm", "Lab footprint", builds),
             ("directory", "Practice enrollment", "Issue certificates with Active Directory templates. Publish revocation lists over HTTP so clients can check certificate status.")],
            "Software keys are the default. You can choose hardware independently for the root and issuer under CA keys and validity."),
        LabPresets.Hardened => new("Architecture", item.Title, "policy",
            "Practice running a two-tier PKI with hardware keys, a witnessed root ceremony and stricter access controls.",
            [("vm", "Lab footprint", builds),
             ("key", "Plan each CA key", "Choose a security profile, then select the device and Windows provider for each CA."),
             ("check", "Before installation", "Foundry checks readiness and the reviewed key test for each CA before releasing its install command.")],
            "You can design this lab before the hardware is available. The lab plan alone cannot verify where a key was generated."),
        _ => throw new ArgumentOutOfRangeException(nameof(item))
    };

    private static CardHelp CryptoHelp(LabCryptoFamily family, string key, string architecture) => family.Id switch
    {
        "rsa" => new("Cryptography", family.Title, "key",
            "RSA is the starting choice for labs that need to support a mix of modern and older clients.",
            [("certificate", "CA key", key + " is the setting on this card. Check that your Windows provider supports this size."),
             ("directory", "Test the actual workload", "Try an LDAPS connection or smart card sign-in with a representative client. Check the certificate chain it used.")],
            architecture == LabPresets.Custom ? "Review the RSA provider and chain with each client you plan to support." : "Open Compatibility to see which workloads call for an RSA path."),
        "ecc" => new("Cryptography", family.Title, "key",
            "ECDSA uses elliptic curves for digital signatures. Choose it to test certificate chains with smaller signing keys.",
            [("certificate", "CA key", key + " is the setting on this card. Foundry uses a modern Windows key storage provider (KSP)."),
             ("network", "Check the whole chain", "An RSA server certificate can still carry an ECDSA signature from its issuer. Test the full chain on the clients you plan to support.")],
            architecture == LabPresets.SingleTier ? "For clients that also need RSA, use a separate lab or choose a two-tier design with parallel hierarchies."
                : "Parallel hierarchies let you keep RSA for older clients while testing ECDSA on modern services."),
        "pqc" => new("Cryptography", family.Title, "key",
            "ML-DSA is a post-quantum signature algorithm. Use this experimental path to learn how issuance and client validation work.",
            [("vm", "CA platform", family.Requires + "."),
             ("key", "Key storage", architecture == LabPresets.Hardened
                ? "Choose a hardware security module (HSM) and key storage provider (KSP) that support ML-DSA. Foundry leaves the provider unset when the default is a TPM."
                : "Check that the Windows provider supports the selected ML-DSA parameters. A provider that supports RSA may still lack ML-DSA support.")],
            architecture == LabPresets.SingleTier ? "Check that your test client can validate ML-DSA certificates before relying on this root."
                : "Keep a separate classical hierarchy for services that still need RSA or ECDSA."),
        _ => throw new ArgumentOutOfRangeException(nameof(family))
    };

    private static CardHelp ProfileHelp(HardenedProfile profile)
    {
        var title = ProfileTitle(profile);
        return profile switch
        {
            HardenedProfile.Hardened => new("Security profile", title, "policy",
                "The default Hardened profile requires each CA to generate its signing key inside an eligible hardware device.",
                [("key", "Choose a device", "A physical TPM, virtual TPM or hardware security module (HSM) can qualify. Check support for the chosen algorithm."),
                 ("check", "Verify the result", "Review the provider before installation. Afterward, check the key against the CA certificate and review export protection.")],
                "Plan how to recover or rebuild the CA if the device is lost. A virtual TPM also depends on its host."),
            HardenedProfile.Fips => new("Security profile", title, "certificate",
                "This profile adds a FIPS 140-3 module review to the Hardened checks for each CA.",
                [("certificate", "Match the module", "Compare the validation certificate and security policy with the deployed module version, environment and dependencies."),
                 ("check", "Confirm approved operation", "Check that the approved mode covers key generation and signing with the selected algorithm."),
                 ("schedule", "Recovery and review", "Foundry requires restoration by default. Review the module every 12 months.")],
                "The profile tells Foundry which evidence to request. A provider name or key size alone cannot establish compliance."),
            HardenedProfile.HighAssurance => new("Security profile", title, "policy",
                "Choose this profile to rehearse a ceremony with dedicated physical HSMs and the strictest recovery requirements in Foundry.",
                [("key", "Separate the devices", "Plan separate hardware for the offline root and online issuer. Each needs a FIPS 140-3 module rated Level 3 or higher."),
                 ("check", "Demonstrate restoration", "Record how the key can be restored and review the restore test. A rebuild-only plan does not qualify."),
                 ("schedule", "Review every six months", "Recheck the module, its approved mode and the deployed configuration.")],
                "If a CA already uses a TPM, select a dedicated HSM for that CA and review the device evidence before installation."),
            _ => throw new ArgumentOutOfRangeException(nameof(profile))
        };
    }

    private static CardHelp CaHelp(string algorithms, CaTerm term, IReadOnlyList<CaIdentity> cas,
        IReadOnlyList<(string Label, string? Needed)> devices, bool hardened)
    {
        var points = new List<(string, string, string)>();
        foreach (var ca in cas.OrderBy(c => c.Target.Tier))
        {
            var tier = ca.Target.Tier;
            var years = term.Years(tier);
            var role = tier == CaTier.Root ? "Root CA" : "Issuing CA";
            var device = devices[points.Count];
            var storage = device.Needed is { } needed ? $"Select a compatible {needed} for this CA."
                : $"{device.Label} · {ca.Provider?.Name}";
            points.Add(("key", $"{role} · {ca.Host}", $"{ca.Algorithm} · {years} {(years == 1 ? "year" : "years")}\n{storage}"));
        }
        var root = cas.Single(c => c.Target.Tier == CaTier.Root);
        var timing = term.IssuingYears == null
            ? "This root issues certificates directly. Its remaining lifetime limits how long they can be valid."
            : "Plan a shorter lifetime for the issuer so its certificate expires before the root.";
        if (CaTerm.Cutoff(root.Algorithm, hardened) is { } cutoff)
            timing += $" Foundry caps this root’s planned expiry at {cutoff:dd MMMM yyyy}.";
        points.Add(("schedule", "Certificate lifetimes", timing));
        return new("CA keys and validity", algorithms, "certificate",
            "These are the planned signing keys and certificate lifetimes for this hierarchy.", points.ToArray(),
            "Expand the card to edit storage for each CA. Select the algorithm or a year value to review key parameters and lifetimes together.");
    }

    private static CardHelp EnvironmentHelp(HostingOption host, ConnectivityOption network) =>
        new("Design a lab", "Environment", "network",
            "Hosting determines how you build the machines. Connectivity determines when the lab can reach the Internet.",
            [("vm", host.Title, host.Summary), ("network", network.Title, network.Summary)],
            "Expand Environment to change either choice. An offline root stays disconnected in every mode.");

    private static CardHelp HostingHelp(HostingOption host) =>
        new("Hosting environment", host.Title, "vm", host.Summary,
            [("configure", "What to prepare", host.PrepFocus)],
            host.Id switch
            {
                LabEnvironment.HostingHyperV => "Review the planned virtual TPMs before creating the VMs. Direct USB passthrough to a Hyper-V guest is unavailable.",
                LabEnvironment.HostingVmware => "If a CA uses a USB device, plan which VM will have exclusive access during the ceremony.",
                _ => "You provide the machines. For a hardware key, choose a physical TPM on a physical CA, or a vTPM on a VM."
            });

    private static CardHelp DiskHelp(bool own, bool vmware, int gb) => own
        ? new("VM disks", "Independent disks", "vm",
            vmware ? "Workstation makes a full clone of the template for each VM." : "Hyper-V copies the template to a new dynamic disk for each VM.",
            [("vm", "Space and time", "About " + gb + " GB for this lab, templates included. Each copy can take several minutes. The script checks the free space before it creates a VM."),
             ("check", "Afterwards", "No VM needs the template. You can patch it for later VMs, move it or delete it.")],
            "Choose this unless the host is short of space.")
        : new("VM disks", "Space-saving disks", "vm",
            vmware ? "Workstation makes a linked clone of the template's snapshot for each VM." : "Hyper-V makes a differencing disk on the template for each VM.",
            [("vm", "Space and time", "About " + gb + " GB for this lab, templates included. Each VM is ready in moments and grows as it changes."),
             ("policy", "What can break", vmware
                ? "Keep the template VM and its snapshot unchanged and in place. Every linked clone reads from them."
                : "Keep the template VHDX read-only and in place. Every differencing disk reads from it."),
             ("certificate", "Machines that still get their own disk", vmware
                ? "Servers with a vTPM, CAs in a Hardened lab and VMs installed from an ISO."
                : "CAs in a Hardened lab and VMs installed from an ISO.")],
            "This suits a short-lived lab on a small disk.");

    private static CardHelp ConnectivityHelp(ConnectivityOption option) =>
        new("Connectivity", option.Title, "network", option.Summary,
            [("files", "Preparing the lab", option.PrepGuidance)], option.OperationalBoundary);

    private static CardHelp ProtectionHelp(KeyProtectionModeInfo mode) =>
        new("Key protection", mode.ShortTitle, "key", mode.Summary,
            [("configure", "What you need", mode.HardwareRequirement), ("key", "Algorithm support", mode.PqcSupport)],
            mode.OnlineCaRiskNote);
}
