namespace PkiFoundryAdcs.Domain;

/// <summary>One port the lab report lists. The network script is what opens it, and only when the engineer runs that script.</summary>
public sealed record LabPort(string Protocol, string Port, string Purpose);

/// <summary>The ports one part of the lab needs, such as Active Directory or CRL publishing.</summary>
public sealed record LabPortGroup(string Id, string Title, IReadOnlyList<LabPort> Ports);

/// <summary>
/// The network choices the design records, and the port groups a later report would print from them.
/// The well-known ports follow the Microsoft lists for Active Directory and AD CS.
/// A static domain controller choice uses the recorded RPC range. A static CA choice uses one RPC port.
/// The network script the engineer runs is the thing that writes a firewall rule. Foundry does not run it.
/// </summary>
public static class LabFirewall
{
    public const string QuestionMode = "lab-address-mode";

    public const string Auto = "auto";

    public const string Manual = "manual";

    /// <summary>The person's own network gives the addresses, by DHCP or by hand. Foundry assigns none (LabAddressing).</summary>
    public const string Own = "own";

    public const string QuestionPosture = "lab-firewall";

    /// <summary>Leave the firewall as each role's installation does.</summary>
    public const string RoleDefaults = "role-defaults";

    /// <summary>Inbound closed except the ports the lab's roles need. Outbound remains open.</summary>
    public const string DenyInbound = "deny-inbound";

    /// <summary>Inbound AND outbound closed except explicit known lab endpoints per role.</summary>
    public const string DenyInboundOutbound = "deny-inbound-outbound";

    public static bool IsDenyInbound(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionPosture, out var posture) && posture is DenyInbound or DenyInboundOutbound;

    public static bool IsDenyOutbound(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionPosture, out var posture) && posture == DenyInboundOutbound;

    public const string QuestionCaRpc = "lab-rpc-ca";

    public const string QuestionDcRpc = "lab-rpc-dc";

    /// <summary>The proposed domain controller RPC range, used when <see cref="QuestionDcRpc"/> is static.</summary>
    public const string QuestionDcRange = "lab-rpc-dc-range";

    /// <summary>The proposed CA RPC port, used when <see cref="QuestionCaRpc"/> is static.</summary>
    public const string QuestionCaPort = "lab-rpc-ca-port";

    public const string Dynamic = "dynamic";

    public const string Static = "static";

    /// <summary>Proposed domain controller RPC range. Editable on the Network page.</summary>
    public const string DefaultDcRange = "40000-42000";

    /// <summary>Proposed CA static RPC port, just above <see cref="DefaultDcRange"/>.</summary>
    public const string DefaultCaPort = "42001";

    /// <summary>The Windows default dynamic port range, from Vista onward.</summary>
    public const string DynamicRange = "49152-65535";

    /// <summary>Foundry writes no firewall rules: the person chose the range by hand, or the domain was theirs already.</summary>
    public static bool PersonOwnsRules(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionMode, out var mode) && (mode == Manual || mode == Own && LabSetup.Existing(answers));

    /// <summary>A domain controller is planned. A standalone hierarchy and "no AD" have none.</summary>
    public static bool HasDomainController(IReadOnlyDictionary<string, string> answers) =>
        !DesignSections.DirectorySkipped(answers);

    /// <summary>
    /// The groups this design would report. Manual networking prescribes none: the person owns the rules.
    /// An auto design still lists the groups, whether the posture is role defaults or deny inbound.
    /// </summary>
    public static IReadOnlyList<LabPortGroup> Groups(IReadOnlyDictionary<string, string> answers)
    {
        if (PersonOwnsRules(answers))
            return [];

        var groups = new List<LabPortGroup>();
        if (HasDomainController(answers))
            groups.Add(new LabPortGroup("ad", "Active Directory", DirectoryPorts(StaticRpc(answers, QuestionDcRpc), DcRange(answers))));

        groups.Add(new LabPortGroup("adcs", "AD CS enrollment", EnrollmentPorts(StaticRpc(answers, QuestionCaRpc), CaPort(answers))));

        var revocation = answers.TryGetValue(DesignAnswers.QuestionRevocation, out var published) ? published : null;
        if (revocation is "crl" or "crl-ocsp")
            groups.Add(new LabPortGroup("crl", "CRL and AIA", [new LabPort("TCP", "80", "HTTP for CRLs and CA certificates")]));
        if (revocation == "crl-ocsp")
            groups.Add(new LabPortGroup("ocsp", "OCSP", [new LabPort("TCP", "80", "HTTP for the Online Responder")]));
        if (LabDesigner.Has(LabDesigner.Ndes, answers))
            groups.Add(new LabPortGroup("ndes", "NDES / SCEP", [new LabPort("TCP", "80", "HTTP for MSCEP")]));
        if (LabDesigner.Has(LabDesigner.Cep, answers))
            groups.Add(new LabPortGroup("cep", "CEP and CES", [new LabPort("TCP", "443", "HTTPS for enrollment web services")]));
        if (LabDesigner.Has(LabDesigner.ServerTls, answers))
            groups.Add(new LabPortGroup("tls", "IIS site", [new LabPort("TCP", "443", "HTTPS for the lab site on the member server")]));
        if (LabDesigner.Has(LabDesigner.Nps, answers))
            groups.Add(new LabPortGroup("nps", "NPS and VPN",
            [
                new LabPort("UDP", "1812", "RADIUS authentication, for a switch or access point you add"),
                new LabPort("UDP", "1813", "RADIUS accounting"),
                new LabPort("UDP", "500", "IKEv2"),
                new LabPort("UDP", "4500", "IKEv2 NAT traversal")
            ]));
        if (LabDesigner.Has(LabDesigner.Tier0Jump, answers))
            groups.Add(new LabPortGroup("tier0-jump", "Tier 0 management (from PKI jump server only)",
            [
                new LabPort("TCP", "3389", "RDP to Tier 0 PKI servers, source-restricted to the jump server IP"),
                new LabPort("TCP", "5985", "WinRM / WSMan HTTP to Tier 0 PKI servers, source-restricted to the jump server IP"),
                new LabPort("TCP", "5986", "WinRM / WSMan HTTPS to Tier 0 PKI servers, source-restricted to the jump server IP"),
                new LabPort("TCP", "135", "RPC endpoint mapper for RSAT / MMC (certsrv.msc, pkiview.msc, dsa.msc), from jump server"),
                new LabPort("TCP", "445", "SMB / remote MMC management (Event Viewer, Computer Management, Services), from jump server")
            ]));
        if (LabPkiAlerts.NeedsSmtpRelayHost(answers))
        {
            groups.Add(new LabPortGroup("smtp-relay", "PKI alert relay (SMTP01, source-restricted)",
            [
                new LabPort("TCP", "25", "Private internal SMTP relay on SMTP01, only from the issuing CAs and PKIJMP")
            ]));
        }
        if (IsDenyOutbound(answers))
        {
            var outPorts = new List<LabPort>
            {
                new("TCP/UDP", "53, 88, 123, 389, 445, 464, 636, 3268-3269", "Outbound AD, DNS, Kerberos, LDAP and SMB, only to the lab domain controllers"),
                new("TCP", "135, " + (StaticRpc(answers, QuestionDcRpc) ? DcRange(answers) : DynamicRange), "Outbound AD RPC, only to the lab domain controllers"),
                new("TCP", "445, 80", "Outbound CRL/AIA publish (SMB) and verification (HTTP) only to PKIWEB and OCSP")
            };
            if (LabDesigner.Has(LabDesigner.PkiAlerts, answers))
            {
                var delivery = LabPkiAlerts.Delivery(answers);
                if (delivery == LabPkiAlerts.Smtp2Graph)
                {
                    outPorts.Add(new LabPort("TCP", "25", "Outbound SMTP strictly from Issuing CAs / PKIJMP to SMTP01 IP"));
                    outPorts.Add(new LabPort("TCP", "443", "Outbound HTTPS ONLY from SMTP01 to login.microsoftonline.com and graph.microsoft.com (never from CAs)"));
                }
                else if (delivery == LabPkiAlerts.DirectDelivery)
                {
                    outPorts.Add(new LabPort("TCP", "587 / 443", "Outbound SMTP STARTTLS or API HTTPS directly from Issuing CAs (elevated Tier 0 risk)"));
                }
                else if (delivery == LabPkiAlerts.PullPkijmp)
                {
                    outPorts.Add(new LabPort("TCP", "135, " + (StaticRpc(answers, QuestionCaRpc) ? CaPort(answers) : DynamicRange) + ", 80", "Pull-based monitoring from PKIJMP01 to online Issuing CAs / PKIWEB (zero CA alert egress; route alerts internally, and avoid direct Internet on PKIJMP01)"));
                }
                else
                {
                    outPorts.Add(new LabPort("TCP", "25", "Outbound SMTP strictly from Issuing CAs to private SMTP01 IP (zero Internet egress)"));
                }
            }
            if (LabHsm.IsOn(answers))
                outPorts.Add(new LabPort("TCP", LabHsm.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "Outbound HSM simulator strictly from online CAs to HSM01 IP"));
            groups.Add(new LabPortGroup("outbound-allowlist", "Outbound default-deny allowlist (known lab endpoints only)", outPorts));
        }
        return groups;
    }

    /// <summary>True when auto networking has a static RPC choice or a deny-inbound posture for the script to apply.</summary>
    public static bool NeedsScript(IReadOnlyDictionary<string, string> answers)
    {
        if (PersonOwnsRules(answers))
            return false;
        var deny = IsDenyInbound(answers);
        return deny || StaticRpc(answers, QuestionDcRpc) || StaticRpc(answers, QuestionCaRpc);
    }

    /// <summary>The domain controller range the design recorded, or the proposal when it is blank.</summary>
    public static string DcRange(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionDcRange, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : DefaultDcRange;

    /// <summary>The CA port the design recorded, or the proposal when it is blank.</summary>
    public static string CaPort(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionCaPort, out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : DefaultCaPort;

    /// <summary>Why a static range or port cannot be recorded, or empty when the visible answers are usable.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, string> answers)
    {
        if (PersonOwnsRules(answers))
            return [];

        var problems = new List<string>();
        int start = 0, end = 0, port = 0;
        var dcStatic = StaticRpc(answers, QuestionDcRpc) && HasDomainController(answers);
        var caStatic = StaticRpc(answers, QuestionCaRpc);
        if (dcStatic && !TryRange(DcRange(answers), out start, out end))
            problems.Add("The domain controller RPC range must be two ports from 1024 to 65535, low port first, such as " + DefaultDcRange + ".");
        if (caStatic && !TryPort(CaPort(answers), out port))
            problems.Add("The CA RPC port must be a single port from 1024 to 65535, such as " + DefaultCaPort + ".");
        if (dcStatic && caStatic && TryRange(DcRange(answers), out start, out end) && TryPort(CaPort(answers), out port) && port >= start && port <= end)
            problems.Add("The CA RPC port " + port + " sits inside the domain controller range " + start + "-" + end + ". Pick a port outside that range.");
        return problems;
    }

    public static bool TryRange(string text, out int start, out int end)
    {
        start = 0;
        end = 0;
        var parts = text.Trim().Split('-');
        return parts.Length == 2
            && int.TryParse(parts[0], out start)
            && int.TryParse(parts[1], out end)
            && start >= 1024 && end <= 65535 && start < end;
    }

    public static bool TryPort(string text, out int port) =>
        int.TryParse(text.Trim(), out port) && port is >= 1024 and <= 65535;

    private static bool StaticRpc(IReadOnlyDictionary<string, string> answers, string question) =>
        answers.TryGetValue(question, out var value) && value == Static;

    private static LabPort Rpc(bool staticRange, string who, string chosen) => staticRange
        ? new LabPort("TCP", chosen, "RPC for " + who + ", instead of the dynamic range " + DynamicRange)
        : new LabPort("TCP", DynamicRange, "Dynamic RPC for " + who);

    private static IReadOnlyList<LabPort> DirectoryPorts(bool staticRange, string range) =>
    [
        new("TCP", "53", "DNS"),
        new("UDP", "53", "DNS"),
        new("TCP", "88", "Kerberos"),
        new("UDP", "88", "Kerberos"),
        new("UDP", "123", "NTP"),
        new("TCP", "135", "RPC endpoint mapper"),
        new("TCP", "389", "LDAP"),
        new("UDP", "389", "LDAP"),
        new("TCP", "445", "SMB"),
        new("TCP", "464", "Kerberos password change"),
        new("UDP", "464", "Kerberos password change"),
        new("TCP", "636", "LDAPS"),
        new("TCP", "3268", "Global catalog"),
        new("TCP", "3269", "Global catalog over SSL"),
        Rpc(staticRange, "the domain controller", range)
    ];

    private static IReadOnlyList<LabPort> EnrollmentPorts(bool staticRange, string port) =>
    [
        new("TCP", "135", "RPC endpoint mapper"),
        Rpc(staticRange, "certificate enrollment", port)
    ];
}
