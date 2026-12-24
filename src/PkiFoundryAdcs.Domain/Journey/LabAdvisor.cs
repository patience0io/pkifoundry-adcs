namespace PkiFoundryAdcs.Domain;

/// <summary>How much of a use case the lab generates.</summary>
public enum UseCaseSupport
{
    /// <summary>The scripts and guides build what the use case needs.</summary>
    Generated,

    /// <summary>The lab issues the certificates, but a service the use case also needs is not built.</summary>
    Partial,

    /// <summary>It works in the lab, but Windows support is a pilot.</summary>
    Experimental
}

/// <summary>What kind of reason a recommendation note gives, so a preference is never presented as a rule.</summary>
public enum AdviceKind
{
    /// <summary>The use case does not work without it.</summary>
    Requirement,

    /// <summary>The usual way to do it. Another choice can also work.</summary>
    Practice,

    /// <summary>Makes the lab easier to build or to learn from. Not something production needs.</summary>
    Convenience,

    /// <summary>Works in the lab, with limited or unverified Windows support.</summary>
    Experimental,

    /// <summary>Something the use case also needs that this version does not build.</summary>
    NotGenerated,

    /// <summary>Read this before choosing, such as a vendor recommending a different approach.</summary>
    Notice
}

/// <summary>A certificate use case the person can choose on the discovery screen.</summary>
/// <param name="Gap">What the lab does not build for this use case, or null.</param>
public sealed record LabUseCase(string Id, string Title, string Group, string Summary, UseCaseSupport Support, string? Gap)
{
    /// <summary>What to read before choosing it, shown as a Notice on the tile and first in the reasons; or null.</summary>
    public string? Notice { get; init; }
}

/// <summary>Reasons of one kind, in the order the recommendation shows them.</summary>
public sealed record AdviceGroup(AdviceKind Kind, IReadOnlyList<AdviceNote> Notes);

public sealed record AdviceNote(AdviceKind Kind, string Text);

/// <summary>A recommended starting design and why.</summary>
/// <param name="Capabilities">The capabilities the use cases need, on top of the architecture's own recommendations.</param>
/// <param name="TestMachines">The test machines to build, or null to keep the design's answer.</param>
public sealed record LabRecommendation(
    IReadOnlyList<string> UseCases,
    string Architecture,
    string Crypto,
    IReadOnlyList<string> Capabilities,
    string? TestMachines,
    IReadOnlyList<AdviceNote> Notes,
    string ArchitectureWhy,
    string CryptoWhy,
    IReadOnlyList<string>? Parallel = null);

/// <summary>A design choice that differs from what the use cases recommend. It is information, never a block.</summary>
public sealed record DesignDeviation(string What, string Text);

/// <summary>
/// A small, deterministic PKI advisor. The person chooses what the lab should let them do; the advisor recommends an
/// architecture, a key family and capabilities, and says why, using the lab designer's own answers. Each rule is
/// written here so it can be read and tested; there is no model and no scoring. The use cases are stored as one answer,
/// so the designer can keep recommending their capabilities after the person changes the architecture.
/// </summary>
public static class LabAdvisor
{
    /// <summary>The use cases chosen on the discovery screen, such as "smart-card-logon,server-tls".</summary>
    public const string Question = "lab-use-cases";

    public const string DcCertificates = "dc-certificates";
    public const string SmartCardLogon = "smart-card-logon";
    public const string HelloForBusiness = "whfb";
    public const string NetworkAccess = "network-access";
    public const string NetworkDevices = "network-devices";
    public const string LegacyDevices = "legacy-devices";
    public const string ServerTls = "server-tls";
    public const string ForwardSecrecy = "forward-secrecy";
    public const string EnrollmentWeb = "enrollment-web";
    public const string CodeSigning = "code-signing";
    public const string Smime = "smime";
    public const string PostQuantum = "pqc";
    public const string CaOperations = "ca-operations";
    public const string HsmSimulator = "hsm-simulator";
    public const string Basics = "pki-basics";
    public const string RootCeremony = "root-ceremony";

    public static readonly IReadOnlyList<string> Groups =
        ["Sign-in and directory", "Network access", "Servers and services", "Signing and email", "Cryptography and operations"];

    public static readonly IReadOnlyList<LabUseCase> UseCases =
    [
        new(DcCertificates, "Domain controller certificates", Groups[0],
            "LDAPS and Kerberos certificates the domain controllers enroll for themselves.", UseCaseSupport.Generated, null),
        new(SmartCardLogon, "Smart card logon", Groups[0],
            "Sign in to Windows with a certificate and a PIN, on a TPM virtual smart card.", UseCaseSupport.Generated,
            "No physical cards or readers: a TPM virtual smart card stands in for both."),
        new(HelloForBusiness, "Passwordless sign-in", Groups[0],
            "Windows Hello for Business, FIDO2 and passkeys: the KDC certificates they need.", UseCaseSupport.Partial,
            "Foundry builds and checks the domain controller certificates that Windows Hello for Business key trust and certificate trust need, not Hello itself: no AD FS for device registration, no Microsoft Entra ID, and no Hello enrollment templates. FIDO2 security keys and passkeys sign in to Active Directory only through Microsoft Entra ID, so this lab cannot try them.")
        {
            Notice = "Microsoft recommends cloud Kerberos trust for Windows Hello for Business. It needs Microsoft Entra ID and no PKI, and it is also how FIDO2 security keys and passkeys reach on-premises resources. Key trust and certificate trust are the on-premises models; both rely on the domain controller certificates this lab builds."
        },
        new(NetworkAccess, "802.1X, Wi-Fi and VPN", Groups[1],
            "NPS and an IKEv2 VPN check a user certificate over EAP-TLS.", UseCaseSupport.Generated,
            "No switch or wireless access point: a Hyper-V switch does not do 802.1X, so NPS authenticates the VPN, and the wired policy waits for a switch. The NPS network policy is made in its console, following the guide."),
        new(NetworkDevices, "Network devices (SCEP)", Groups[1],
            "Routers, switches and appliances enroll through NDES.", UseCaseSupport.Generated, null),
        new(LegacyDevices, "Legacy IoT and network appliances", Groups[1],
            "Older devices that cannot validate ECDSA, so the lab keeps an RSA hierarchy.", UseCaseSupport.Generated, null),
        new(ServerTls, "Server TLS (IIS, RDP)", Groups[2],
            "An IIS site with an approved certificate, and auto-enrolled RDP certificates.", UseCaseSupport.Generated, null),
        new(EnrollmentWeb, "Enrollment over HTTPS (CEP/CES)", Groups[2],
            "Domain computers request certificates over HTTPS instead of RPC.", UseCaseSupport.Generated,
            "In-forest Kerberos only: no key-based renewal and no cross-forest enrollment."),
        new(CodeSigning, "Code signing", Groups[3],
            "Sign scripts and binaries with a lab Code Signing certificate.", UseCaseSupport.Generated, null),
        new(Smime, "S/MIME email", Groups[3],
            "A Secure Email certificate whose key the CA archives, and its recovery.", UseCaseSupport.Generated,
            "No mail server or mail client: you see the S/MIME certificate and recover its key, but no mail is signed or sent."),
        new(PostQuantum, "Post-quantum (ML-DSA)", Groups[4],
            "One standalone CA, or a separate chain in AD when you add an enterprise use.", UseCaseSupport.Experimental, null),
        new(ForwardSecrecy, "Forward secrecy", Groups[4],
            "An ECDSA P-384 hierarchy for ECDHE. An RSA certificate can negotiate ECDHE too.", UseCaseSupport.Generated, null),
        new(CaOperations, "CA operations and hardening", Groups[4],
            "Auditing, a witnessed key ceremony, role separation, backups and Tier 0.", UseCaseSupport.Generated,
            "A lab key is held in software or a virtual TPM, not in an HSM. Add the HSM simulator to keep the classical CA keys in a simulated HSM."),
        new(HsmSimulator, "HSM simulator", Groups[4],
            "Keep classical CA keys in a simulated HSM. ML-DSA CA keys stay in software.", UseCaseSupport.Experimental,
            "The simulator is software with no physical protection, so the lab scores its keys as software. You download it from Utimaco's support portal, which needs an account. Utimaco's Windows key storage provider holds no ML-DSA keys, so ML-DSA CA keys stay in software."),
        new(Basics, "Issue certificates by hand", Groups[4],
            "One standalone CA with no Active Directory: submit, issue and read a request.", UseCaseSupport.Generated, null),
        new(RootCeremony, "Rehearse a root key ceremony", Groups[4],
            "One offline root, from charter to closeout, alone or with a team.", UseCaseSupport.Generated,
            "The rehearsal root signs a sample request, not a real issuing CA, and publishes its CRL nowhere.")
    ];

    /// <summary>Use cases that need an enterprise CA in Active Directory: templates, auto-enrollment and NTAuth.</summary>
    private static readonly HashSet<string> NeedsDirectory =
        [DcCertificates, SmartCardLogon, HelloForBusiness, NetworkAccess, NetworkDevices, LegacyDevices, ServerTls, ForwardSecrecy, EnrollmentWeb, CodeSigning, Smime, CaOperations, HsmSimulator];

    /// <summary>Foundry retains RSA for directory, certificate sign-in and device compatibility.</summary>
    private static bool NeedsRsa(string id) => id is DcCertificates or HelloForBusiness or SmartCardLogon or NetworkAccess or NetworkDevices or LegacyDevices;

    /// <summary>Internal web, Remote Desktop, and forward secrecy. They ask for an ECDSA P-384 hierarchy.</summary>
    private static bool WantsEcc(string id) => id is ServerTls or ForwardSecrecy;

    /// <summary>Post-quantum, with only code signing, issuing by hand, or CA operations beside it. No classical hierarchy.</summary>
    private static bool PostQuantumAlone(IReadOnlyList<string> chosen) =>
        chosen.Contains(PostQuantum) && chosen.All(id => id is PostQuantum or CodeSigning or Basics or CaOperations or RootCeremony);

    /// <summary>Sign-in, smart card, KDC, S/MIME, NPS and server TLS. They say so when every hierarchy is ML-DSA.</summary>
    public static readonly IReadOnlyList<string> NeedsClassicalChain =
        [DcCertificates, SmartCardLogon, HelloForBusiness, NetworkAccess, ServerTls, Smime];

    /// <summary>Use cases that check revocation when they authenticate, so a reachable CRL is part of making them work.</summary>
    private static readonly HashSet<string> ChecksRevocation = [SmartCardLogon, HelloForBusiness, NetworkAccess];

    /// <summary>Use cases a person tries on a domain-joined client.</summary>
    private static readonly HashSet<string> OnClient = [SmartCardLogon, NetworkAccess, Smime, CodeSigning];

    /// <summary>Use cases that need the Windows 11 client: a card to sign in with, a VPN to connect, a user to enroll.</summary>
    private static readonly HashSet<string> NeedsClient = [SmartCardLogon, NetworkAccess, Smime];

    /// <summary>Use cases whose relying party is a domain controller's KDC certificate.</summary>
    private static readonly HashSet<string> UsesKdc = [DcCertificates, SmartCardLogon, HelloForBusiness];

    /// <summary>CA operations practices that do not depend on the architecture.</summary>
    private static readonly string[] Operations = [LabDesigner.CaAudit, LabDesigner.KeyCeremony, LabDesigner.Roles, LabDesigner.Backup];

    public static LabUseCase UseCase(string id) => UseCases.Single(item => item.Id == id);

    /// <summary>Whether the chosen uses light the RSA card.</summary>
    public static bool LightsRsa(IEnumerable<string> useCases) => useCases.Any(NeedsRsa);

    /// <summary>Whether the chosen uses light the ECDSA card: internal web, Remote Desktop, or forward secrecy.</summary>
    public static bool LightsEcc(IEnumerable<string> useCases) => useCases.Any(WantsEcc);

    /// <summary>Whether the chosen uses light the ML-DSA card.</summary>
    public static bool LightsPqc(IEnumerable<string> useCases) => useCases.Contains(PostQuantum);

    /// <summary>The chosen use cases, in the screen's order. Unknown ids, such as one a later version added, are dropped.</summary>
    public static IReadOnlyList<string> Chosen(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(Question, out var text) ? Parse(text) : [];

    public static IReadOnlyList<string> Parse(string? text)
    {
        var ids = (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        return UseCases.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToList();
    }

    public static string Format(IEnumerable<string> useCases) => string.Join(",", Parse(string.Join(",", useCases)));

    /// <summary>"A, B and C", for a sentence.</summary>
    public static string Titles(IEnumerable<string> useCases)
    {
        var titles = Parse(string.Join(",", useCases)).Select(id => UseCase(id).Title).ToList();
        return titles.Count switch
        {
            0 => "",
            1 => titles[0],
            _ => string.Join(", ", titles.Take(titles.Count - 1)) + " and " + titles[^1]
        };
    }

    /// <summary>The use cases by name, or by count when a list would be longer than the reason.</summary>
    private static string Subject(IReadOnlyList<string> useCases) =>
        useCases.Count <= 3 ? Titles(useCases) : "These " + useCases.Count + " use cases";

    /// <summary>The capabilities the use cases need. The designer turns them on unless the person turned one off.</summary>
    public static IReadOnlyList<string> CapabilitiesFor(IReadOnlyList<string> useCases)
    {
        var on = new List<string>();
        if (useCases.Any(NeedsDirectory.Contains))
            on.Add(LabDesigner.Crl);
        if (useCases.Any(UsesKdc.Contains))
            on.Add(LabDesigner.KdcCheck);
        if (useCases.Contains(SmartCardLogon))
            on.Add(LabDesigner.VirtualSmartCard);
        if (useCases.Contains(ServerTls))
            on.Add(LabDesigner.ServerTls);
        if (useCases.Contains(Smime))
            on.Add(LabDesigner.KeyArchival);
        if (useCases.Contains(NetworkAccess))
            on.Add(LabDesigner.Nps);
        if (useCases.Contains(NetworkDevices))
            on.Add(LabDesigner.Ndes);
        if (useCases.Contains(EnrollmentWeb))
            on.Add(LabDesigner.Cep);
        if (useCases.Contains(CodeSigning))
            on.Add(LabDesigner.CodeSigning);
        if (useCases.Contains(CaOperations))
            on.AddRange(Operations);
        if (useCases.Contains(RootCeremony))
            on.AddRange([LabDesigner.KeyCeremony, LabDesigner.Backup]);
        if (useCases.Contains(HsmSimulator) && !useCases.Contains(CaOperations))
            on.Add(LabDesigner.HsmSimulator);
        return LabDesigner.Capabilities.Select(item => item.Id).Where(on.Contains).ToList();
    }

    /// <summary>The chosen use cases that recommend a capability, as "A and B"; null when none does.</summary>
    public static string? RecommendedFor(string capability, IReadOnlyDictionary<string, string> answers)
    {
        var chosen = Chosen(answers);
        var why = chosen.Where(id => CapabilitiesFor([id]).Contains(capability)).ToList();
        return why.Count == 0 ? null : Titles(why);
    }

    /// <summary>The recommendation for these use cases, or null when none is chosen.</summary>
    public static LabRecommendation? Recommend(IEnumerable<string> useCases)
    {
        var chosen = Parse(string.Join(",", useCases));
        if (chosen.Count == 0)
            return null;

        bool Has(string id) => chosen.Contains(id);
        var notes = new List<AdviceNote>();
        var directory = chosen.Where(NeedsDirectory.Contains).ToList();

        // Architecture.
        string architecture;
        string architectureWhy;
        if (directory.Count > 0)
        {
            architecture = Has(CaOperations) ? LabPresets.Hardened : LabPresets.Standard;
            notes.Add(new(AdviceKind.Requirement, Subject(directory) + (directory.Count == 1 ? " needs" : " need")
                + " an enterprise CA in Active Directory: it publishes the certificate templates, lets the domain enroll automatically, and is trusted for sign-in through NTAuth."));
            if (Has(CaOperations))
            {
                architectureWhy = "CA operations and hardening are what Hardened 2-tier adds";
                notes.Add(new(AdviceKind.Practice, "Hardened 2-tier keeps the root offline and adds the operations practice: CA auditing, a witnessed root key ceremony, role separation, a backup drill, Tier 0 controls and the Windows security baseline."));
            }
            else
            {
                architectureWhy = "an offline root with one enterprise issuing CA is the usual AD CS shape";
                notes.Add(new(AdviceKind.Practice, "Standard 2-tier keeps the root offline and issues from one enterprise CA, the usual AD CS shape. A one-tier enterprise root also works for a small lab; choose Custom hierarchy for it."));
            }
        }
        else if (Has(RootCeremony))
        {
            architecture = LabPresets.Ceremony;
            architectureWhy = "a ceremony rehearsal needs one offline root and nothing else";
            notes.Add(new(AdviceKind.Practice, "One offline machine is enough to rehearse the people and the procedure: charter, root key, signing, CRL, backup and closeout. The key is destroyed at the end and is never trusted anywhere."));
        }
        else
        {
            architecture = LabPresets.SingleTier;
            architectureWhy = "issuing by hand needs no Active Directory";
            notes.Add(new(AdviceKind.Convenience, "Issuing by hand needs no Active Directory, so Single-tier is one online standalone root: the smallest lab. A production root stays offline."));
        }

        // Cryptography. Keep RSA for directory, sign-in and device compatibility. Web and forward secrecy
        // add an ECDSA hierarchy beside that RSA one. Post-quantum adds ML-DSA beside the classical hierarchy.
        // Catalog order makes ML-DSA hierarchy 2 and ECDSA hierarchy 3 when both are extras.
        string crypto;
        string cryptoWhy;
        var rsaUses = chosen.Where(NeedsRsa).ToList();
        var eccUses = chosen.Where(WantsEcc).ToList();
        if (PostQuantumAlone(chosen))
        {
            crypto = "pqc";
            cryptoWhy = "you chose post-quantum experimentation";
            if (architecture is LabPresets.SingleTier or LabPresets.Ceremony)
                notes.Add(new(AdviceKind.Experimental, architecture == LabPresets.Ceremony
                    ? "Use Windows Server 2025 with " + LabTransfer.MlDsaUpdate + " or later for an ML-DSA root. The sample request it signs has an ECDSA key."
                    : "Use Windows Server 2025 with " + LabTransfer.MlDsaUpdate
                    + " or later. Issue a test certificate with an ECDSA P-256 public key and inspect its ML-DSA issuer signature. No domain, extra client or template enrollment is needed."));
            else notes.Add(new(AdviceKind.Experimental, "ML-DSA in AD CS is a pilot. Every CA needs Windows Server 2025 with the 2026-05 update (" + LabTransfer.MlDsaUpdate
                + "), and enrolling clients need Windows 11 24H2 or 25H2 with the 2025-10 update (KB5067036) or later. Microsoft documents ML-DSA certificates for signing, such as code signing, and for TLS; Windows sign-in over an ML-DSA chain is not documented, and other TLS clients may not accept one."));
        }
        else if (architecture == LabPresets.Ceremony)
        {
            crypto = "rsa";
            cryptoWhy = "RSA 4096 is the usual root key";
            notes.Add(new(AdviceKind.Practice, "Rehearse with the algorithm and key protection you intend for production. RSA 4096 in software is only the starting point."));
        }
        else if (rsaUses.Count > 0)
        {
            crypto = "rsa";
            cryptoWhy = "Foundry favors RSA for " + Titles(rsaUses);
            notes.Add(new(AdviceKind.Practice, "Foundry recommends an RSA path for " + Titles(rsaUses)
                + ". Test the certificate chain and actual operation on representative clients."));
        }
        else
        {
            crypto = "ecc";
            cryptoWhy = "ECDSA P-384 is the classical hierarchy when nothing needs RSA";
            notes.Add(new(AdviceKind.Practice, "ECDSA P-384 with SHA-384 is the classical hierarchy. The selected uses have no RSA preference."));
        }

        var parallel = LabHierarchies.FamilyOrder.Where(id => id != crypto && id switch
        {
            "pqc" => Has(PostQuantum) && crypto != "pqc",
            "ecc" => eccUses.Count > 0 && crypto != "ecc",
            _ => false
        }).ToList();

        if (directory.Count > 1)
            notes.Add(new(AdviceKind.Practice, parallel.Count > 0
                ? "One hierarchy per algorithm family. Uses that share a family differ by certificate template, not by CA."
                : "One issuing CA serves all of these: they differ by certificate template, not by CA. Foundry does not add a CA for each use case."));

        if (eccUses.Count > 0 && crypto != "ecc")
            notes.Add(new(AdviceKind.Practice, "Internal web and Remote Desktop get an ECDSA P-384 hierarchy beside the RSA one. ADWS and SCEP stay on the RSA issuing CA."));
        else if (eccUses.Count > 0)
            notes.Add(new(AdviceKind.Practice, "Internal web and Remote Desktop use ECDSA P-384 and SHA-384."));
        if (parallel.Contains("pqc"))
        {
            var hosts = " The lab adds LAB-ROOTCA02 and LAB-ISSCA02 for it.";
            notes.Add(new(AdviceKind.Practice, "Post-quantum adds a separate ML-DSA issuing CA beside the classical one." + hosts + " Sign-in stays classical."));
            notes.Add(new(AdviceKind.Experimental, "The ML-DSA CAs need Windows Server 2025 with the 2026-05 update (" + LabTransfer.MlDsaUpdate
                + "), and a client needs a current Windows 11 update to build the chain. The lab tests code signing over it; TLS over an ML-DSA chain is not tested."));
        }

        if (Has(NetworkDevices) && crypto == "rsa")
            notes.Add(new(AdviceKind.Practice, "Many network devices enroll only RSA keys over SCEP."));
        if (Has(Smime) && Has(PostQuantum))
            notes.Add(new(AdviceKind.Requirement, "S/MIME encryption needs a key that can encrypt. ML-DSA only signs, so email stays on the classical hierarchy."));

        // Revocation.
        var checks = chosen.Where(ChecksRevocation.Contains).ToList();
        if (checks.Count > 0)
            notes.Add(new(AdviceKind.Requirement, Titles(checks) + (checks.Count == 1 ? " checks" : " check")
                + " revocation while authenticating, so the CRL must be published and reachable. Windows refuses the sign-in when it cannot check."));
        else if (directory.Count > 0)
            notes.Add(new(AdviceKind.Practice, "CRLs over HTTP for every certificate the lab issues, so a client that checks revocation can."));

        // What the use cases add.
        if (Has(SmartCardLogon))
        {
            notes.Add(new(AdviceKind.Requirement, "Smart card logon needs a computer to sign in to and a card: the lab adds a TPM virtual smart card on its test client, enrolled for the lab Smartcard Logon template."));
            notes.Add(new(AdviceKind.Practice, "Microsoft's documentation says: \"Customers using virtual smart cards are encouraged to move to Windows Hello for Business or FIDO2.\" The lab uses one to test smart card logon without a reader."));
        }

        foreach (var id in chosen)
        {
            if (UseCase(id).Notice is { } notice)
                notes.Add(new(AdviceKind.Notice, notice));
        }
        var kdc = chosen.Where(UsesKdc.Contains).ToList();
        if (kdc.Count > 0)
            notes.Add(new(AdviceKind.Practice, Titles(kdc) + (kdc.Count == 1 ? " fails" : " fail")
                + " when a domain controller's certificate is missing, lacks KDC Authentication, or cannot be checked, so the lab adds a read-only check on each domain controller."));
        if (Has(ServerTls))
            notes.Add(new(AdviceKind.Requirement, "Server TLS adds LAB-MEM01 with an IIS site at a lab name such as web.corp.local. The server supplies that name in its request, so the request waits for a CA manager to approve it. Remote Desktop uses a template every domain computer enrolls for automatically, through Group Policy."));
        if (Has(ForwardSecrecy))
            notes.Add(new(AdviceKind.Practice, "Forward secrecy is the TLS key exchange (ECDHE). An RSA certificate can negotiate ECDHE too. This choice still builds the ECDSA hierarchy."
                + (Has(ServerTls) ? "" : " It does not add the IIS server.")));
        if (Has(Smime))
        {
            notes.Add(new(AdviceKind.Requirement, "S/MIME adds a test user, labuser, with a mail address, a Key Recovery Agent, and a Secure Email template that requires key archival. You enroll on LAB-CL01 and recover the key on the CA."));
            notes.Add(new(AdviceKind.Practice, "Archive encryption keys only. Keep the Key Recovery Agent certificate long-lived, and keep its old keys after renewal: an archived key can only be recovered with the KRA key it was encrypted to."));
        }
        if (Has(NetworkAccess))
            notes.Add(new(AdviceKind.Requirement, "802.1X and VPN adds LAB-NPS01 with NPS and an IKEv2 VPN. LAB-CL01 connects with the test user's certificate over EAP-TLS, which NPS checks. NPS needs the Desktop Experience."));
        if (Has(NetworkAccess) && architecture == LabPresets.Hardened)
            notes.Add(new(AdviceKind.NotGenerated, "This version installs every lab server the same way, so NPS brings the Desktop Experience to the CAs too. The Hardened checklist shows Server Core as open; choose Server Core and turn NPS off to close it."));
        if (Has(NetworkDevices))
            notes.Add(new(AdviceKind.Requirement, "Network devices enroll over SCEP, so the lab adds NDES on LAB-NDES01."));
        if (Has(HsmSimulator) && architecture == LabPresets.Hardened)
            notes.Add(new(AdviceKind.NotGenerated, "Hardened requires keys generated in a real device. Use a separate Standard lab for simulator practice."));
        else if (Has(HsmSimulator))
        {
            notes.Add(new(AdviceKind.Requirement, "The HSM simulator adds LAB-HSM01 running Utimaco's SecurityServer simulator. The online CAs connect to it through the Utimaco CryptoServer Key Storage Provider; an offline root gets its own simulator so it stays off the network."));
            if (Has(PostQuantum))
                notes.Add(new(AdviceKind.Experimental, "Utimaco's Windows key storage provider holds RSA and ECDSA keys, not ML-DSA. The ML-DSA CA keys stay in the Microsoft Software Key Storage Provider, and a test step makes ML-DSA keys in the Quantum Protect simulator over PKCS#11 instead."));
        }
        if (Has(LegacyDevices))
            notes.Add(new(AdviceKind.Requirement, "Legacy IoT and network appliances need RSA: those devices cannot validate ECDSA. This does not add NDES. Network devices (SCEP) still does."));
        if (Has(EnrollmentWeb))
            notes.Add(new(AdviceKind.Requirement, "Enrollment over HTTPS needs the policy and enrollment web services, so the lab adds CEP and CES on LAB-CES01."));
        if (Has(CodeSigning))
            notes.Add(new(AdviceKind.Requirement, "Code signing needs a template with the Code Signing EKU, so the lab publishes one and its guide signs a test script."));
        if (Has(CodeSigning) && crypto == "pqc")
            notes.Add(new(AdviceKind.Experimental, "The lab Code Signing template keeps an RSA key under the ML-DSA CA. An ML-DSA key on the certificate itself is a manual exercise, following Microsoft's ML-DSA template guide."));

        string? tests = null;
        var onClient = chosen.Where(OnClient.Contains).ToList();
        if (onClient.Count > 0)
            notes.Add(new(AdviceKind.Convenience, "LAB-CL01, a Windows 11 client in the domain, is where you try " + Titles(onClient) + "."));
        var client = chosen.Any(NeedsClient.Contains);
        var member = Has(ServerTls);
        tests = client && member ? "both" : client ? "client" : member ? "member" : null;

        if (Has(NetworkAccess))
            notes.Add(new(AdviceKind.Convenience, "An Online Responder is optional: turn it on under Customize lab to answer revocation checks with OCSP."));

        foreach (var id in chosen)
        {
            if (UseCase(id).Gap is { } gap)
                notes.Add(new(AdviceKind.NotGenerated, gap));
        }

        if (directory.Count > 0)
            notes.Add(new(AdviceKind.Convenience, "None of these needs a second domain, so the lab builds one. The forest root and child domain stay optional."));

        return new LabRecommendation(chosen, architecture, crypto, CapabilitiesFor(chosen), tests, notes, architectureWhy, cryptoWhy, parallel);
    }

    /// <summary>
    /// Applies a recommendation to a design through the lab designer: the architecture, then the key family, then the
    /// capabilities. The person's earlier capability choices are cleared, because this is a new starting point.
    /// </summary>
    public static Dictionary<string, string> Apply(Catalog catalog, IReadOnlyDictionary<string, string> answers, IEnumerable<string> useCases)
    {
        var recommendation = Recommend(useCases) ?? throw new ArgumentException("Choose at least one use case.", nameof(useCases));
        var result = new Dictionary<string, string>(answers, StringComparer.Ordinal)
        {
            [Question] = Format(recommendation.UseCases),
            [LabDesigner.QuestionChoices] = "none"
        };
        // A scenario names a set of use cases. Its own Apply records it again after this.
        result.Remove(LabScenarios.Question);
        result = LabDesigner.ChooseArchitecture(catalog, result, recommendation.Architecture);
        // NPS needs the Desktop Experience, and every lab server is installed the same way.
        if (recommendation.Capabilities.Contains(LabDesigner.Nps) && result.GetValueOrDefault(DesignAnswers.QuestionOsInstall) == "core")
            result[DesignAnswers.QuestionOsInstall] = "desktop";
        // Smart card logon, S/MIME and the VPN need the client; the IIS site needs the member server. Keep what the
        // design already builds and add what is missing.
        if (recommendation.TestMachines is { } needed)
            result[DesignAnswers.QuestionTestMachines] = MergeTestMachines(result.GetValueOrDefault(DesignAnswers.QuestionTestMachines), needed);
        result = LabDesigner.ChooseCrypto(catalog, result, recommendation.Crypto);
        // After the primary family is set, so the extra list does not drop the family that is about to become primary.
        var parallel = recommendation.Parallel ?? [];
        return LabDesigner.SetParallel(catalog, result, parallel.Count > 0, parallel);
    }

    /// <summary>Where the design differs from what its use cases recommend, and why the recommendation was made.</summary>
    public static IReadOnlyList<DesignDeviation> Deviations(IReadOnlyDictionary<string, string> answers)
    {
        if (Recommend(Chosen(answers)) is not { } recommendation)
            return [];
        var result = new List<DesignDeviation>();
        var architecture = LabDesigner.Architecture(answers);
        if (architecture != recommendation.Architecture)
            result.Add(new("architecture", LabDesigner.Title(architecture) + " instead of " + LabDesigner.Title(recommendation.Architecture)
                + ", recommended because " + recommendation.ArchitectureWhy + "."));
        var crypto = LabDesigner.Crypto(answers);
        if (crypto != recommendation.Crypto)
            result.Add(new("crypto", FamilyTitle(crypto) + " instead of " + FamilyTitle(recommendation.Crypto)
                + ", recommended because " + recommendation.CryptoWhy + "."));
        var wanted = recommendation.Parallel ?? [];
        if (!wanted.SequenceEqual(LabHierarchies.Extras(answers)))
        {
            var names = string.Join(" and ", wanted.Select(id => FamilyTitle(id)));
            result.Add(new("parallel", wanted.Count == 0
                ? "Parallel hierarchies are on. The recommendation builds one hierarchy."
                : "Parallel hierarchies differ from the recommendation, which builds " + names + " beside the primary."));
        }

        foreach (var capability in recommendation.Capabilities)
        {
            if (LabDesigner.Has(capability, answers))
                continue;
            var title = LabDesigner.Capability(capability).Title;
            var why = RecommendedFor(capability, answers);
            result.Add(LabDesigner.Unavailable(capability, answers) is { } unavailable
                ? new(capability, title + " is not available: " + unavailable)
                : new(capability, title + " is off, recommended for " + why + "."));
        }

        return result;
    }

    /// <summary>The order the reasons are shown in: what to read first, then what is missing, then the rest.</summary>
    public static readonly IReadOnlyList<AdviceKind> GroupOrder =
        [AdviceKind.Notice, AdviceKind.NotGenerated, AdviceKind.Experimental, AdviceKind.Requirement, AdviceKind.Practice, AdviceKind.Convenience];

    /// <summary>The reasons by kind, in <see cref="GroupOrder"/>, each group in the order the rules wrote it. Empty groups are left out.</summary>
    public static IReadOnlyList<AdviceGroup> Grouped(IEnumerable<AdviceNote> notes)
    {
        var list = notes.ToList();
        return GroupOrder
            .Select(kind => new AdviceGroup(kind, list.Where(note => note.Kind == kind).ToList()))
            .Where(group => group.Notes.Count > 0)
            .ToList();
    }

    /// <summary>The test machines that cover both answers: none, client, member or both.</summary>
    public static string MergeTestMachines(string? current, string needed)
    {
        bool Client(string? value) => value is "client" or "both";
        bool Member(string? value) => value is "member" or "both";
        var client = Client(current) || Client(needed);
        var member = Member(current) || Member(needed);
        return client && member ? "both" : client ? "client" : member ? "member" : "none";
    }

    private static string FamilyTitle(string? family) =>
        LabDesigner.CryptoFamilies.FirstOrDefault(item => item.Id == family)?.Title ?? "No key family";

    /// <summary>
    /// Sign-in, smart card, KDC, S/MIME, NPS and server TLS need RSA or ECDSA. Null when a hierarchy provides one,
    /// or when none of those use cases is chosen.
    /// </summary>
    public static string? ClassicalChainNote(IReadOnlyDictionary<string, string> answers)
    {
        var chosen = Chosen(answers).Where(NeedsClassicalChain.Contains).ToList();
        if (chosen.Count == 0 || LabHierarchies.All(answers).Count == 0 || LabHierarchies.All(answers).Any(item => item.IsClassical))
            return null;
        return Titles(chosen) + (chosen.Count == 1 ? " needs" : " need")
            + " an RSA or ECDSA hierarchy. Every hierarchy in this lab is ML-DSA, so Windows sign-in and TLS do not use these certificates.";
    }
}
