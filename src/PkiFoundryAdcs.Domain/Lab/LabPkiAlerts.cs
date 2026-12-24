namespace PkiFoundryAdcs.Domain;

/// <summary>Structured metadata for one configurable PKI alert delivery architecture.</summary>
public sealed record AlertDeliveryOption(
    string Id,
    string Title,
    string Badge,
    string Summary,
    string NetworkPrerequisite,
    string AuthPrerequisite,
    string SecurityTradeoff,
    string OfflineCaNote,
    bool NeedsSmtpHost,
    bool NeedsRelayOutboundHttps,
    bool NeedsCaDirectEgress,
    string? ThirdPartyAttribution = null,
    string? ThirdPartyUrl = null);

/// <summary>
/// Configurable PKI alert delivery architectures for pending approvals, CRL expiry, and CA certificate expiry.
/// Preserves strict offline Root/Policy CA air-gap in every mode and never embeds credentials in generated scripts.
/// </summary>
public static class LabPkiAlerts
{
    public const string QuestionDelivery = "lab-pki-alert-delivery";

    /// <summary>Private IP-restricted lab SMTP capture relay (or existing corporate SMTP relay). Default.</summary>
    public const string PrivateSmtp = "private-smtp";

    /// <summary>Optional third-party SMTP2Graph relay on SMTP01 translating internal TCP 25 to Microsoft Graph HTTPS 443.</summary>
    public const string Smtp2Graph = "smtp2graph";

    /// <summary>Pull-based monitoring executed centrally on Tier 0 PKIJMP01 (zero outbound alerting traffic from individual CAs).</summary>
    public const string PullPkijmp = "pull-pkijmp";

    /// <summary>Direct delivery from each Issuing CA to external SMTP (STARTTLS/587) or provider API (HTTPS/443).</summary>
    public const string DirectDelivery = "direct-delivery";

    public const string Smtp2GraphRepoUrl = "https://github.com/SMTP2Graph/SMTP2Graph";

    public const string LegacyIisSmtpNote =
        "Legacy IIS 6.0 SMTP Server (SMTP-Server) is deprecated and was removed in Windows Server 2025. "
        + "Do not rely on IIS 6.0 SMTP for new deployments: it lacks modern OAuth2/TLS 1.3 support and expands the attack surface. "
        + "Use pull-based monitoring from PKIJMP01, an existing hardened corporate relay, or SMTP2Graph for Microsoft 365.";

    public const string PkijmpOutboundDisclaimer =
        "Tier 0 egress disclaimer: the preferred path is routing alerts from PKIJMP01 internally to an existing private SMTP relay or SIEM over a controlled network path. Avoid opening direct outbound Internet access from a Tier 0 jump server. If cloud mail delivery (such as Microsoft Graph) is required, terminate egress on a dedicated relay outside Tier 0 (such as SMTP2Graph on SMTP01).";

    public static readonly IReadOnlyList<AlertDeliveryOption> AllOptions =
    [
        new(
            Id: PullPkijmp,
            Title: "Pull-Based Monitoring (Tier 0 PKIJMP)",
            Badge: "Recommended (Default)",
            Summary: "Runs centrally on Tier 0 PKIJMP01 (no extra SMTP01 VM required), querying online Issuing CAs over read-only RPC/HTTP. Wire alerts to a local log/SIEM, an existing internal SMTP relay, or Microsoft Graph / external provider.",
            NetworkPrerequisite: "Internal RPC/DCOM (TCP 135 + CA RPC port) and HTTP 80 from PKIJMP01 to online Issuing CAs / PKIWEB. Zero outbound alerting traffic from individual CAs. Preferred: route alerts internally rather than opening outbound Internet on PKIJMP01.",
            AuthPrerequisite: "Read-only CA Auditor / monitoring context on PKIJMP01 (never Domain Admin). Zero mail credentials or alert scripts on Issuing CAs.",
            SecurityTradeoff: "Eliminates an extra lab VM and removes alert scripts + outbound SMTP rules from every Issuing CA. " + PkijmpOutboundDisclaimer,
            OfflineCaNote: "Offline Root and Policy CAs remain strictly disconnected; Root CRL expiration is verified passively from the published HTTP CDP.",
            NeedsSmtpHost: false,
            NeedsRelayOutboundHttps: false,
            NeedsCaDirectEgress: false),
        new(
            Id: PrivateSmtp,
            Title: "Lab Private SMTP Relay (SMTP01 VM)",
            Badge: "Isolated Capture",
            Summary: "Adds an extra SMTP01 VM running a private, IP-restricted TCP 25 capture relay. Captures alerts as .eml files in SmtpDrop with zero Internet egress.",
            NetworkPrerequisite: "TCP 25 from the issuing CAs to SMTP01. No Internet access needed.",
            AuthPrerequisite: "Strict source-IP allowlisting (Windows Firewall + socket accept loop). No credentials stored on CAs.",
            SecurityTradeoff: "Strong Tier 0 isolation with a dedicated lab capture server. In production, point to an authenticated/TLS-enforced internal relay rather than legacy IIS 6.0 SMTP (removed in Windows Server 2025).",
            OfflineCaNote: "Offline Root and Policy CAs remain strictly disconnected; Root CRL expiry is monitored passively from published CRLs on online Issuing CAs / PKIWEB.",
            NeedsSmtpHost: true,
            NeedsRelayOutboundHttps: false,
            NeedsCaDirectEgress: false),
        new(
            Id: Smtp2Graph,
            Title: "SMTP2Graph Relay (Microsoft Graph)",
            Badge: "Centralized M365",
            Summary: "Adds an SMTP01 VM running the optional third-party SMTP2Graph relay so Issuing CAs send internal TCP 25 only to SMTP01 while SMTP01 handles OAuth2 and HTTPS 443 to Microsoft Graph.",
            NetworkPrerequisite: "TCP 25 from the issuing CAs to SMTP01, and HTTPS 443 from SMTP01 only, to login.microsoftonline.com and graph.microsoft.com.",
            AuthPrerequisite: "Entra ID app registration with Application Mail.Send (scoped via Exchange RBAC for Applications to one alert mailbox). Client secret stored with Windows DPAPI on SMTP01, never in a script.",
            SecurityTradeoff: "Centralizes OAuth2 secrets and Internet egress on a dedicated relay outside Tier 0 CA and jump hosts, keeping CAs locked under deny-outbound firewall rules.",
            OfflineCaNote: "Offline Root and Policy CAs remain strictly air-gapped with no network adapter.",
            NeedsSmtpHost: true,
            NeedsRelayOutboundHttps: true,
            NeedsCaDirectEgress: false,
            ThirdPartyAttribution: "SMTP2Graph (optional open-source third-party relay that you download and check yourself)",
            ThirdPartyUrl: Smtp2GraphRepoUrl),
        new(
            Id: DirectDelivery,
            Title: "Direct Delivery (SMTP / Provider API)",
            Badge: "Tier 0 Risk",
            Summary: "Scripts run on each Issuing CA and transmit directly to an external SMTP server (STARTTLS/587) or provider API (HTTPS/443) using DPAPI-protected credentials.",
            NetworkPrerequisite: "Direct outbound TCP 587 (STARTTLS) or HTTPS 443 from every online Issuing CA to the mail provider. Each CA needs an outbound firewall rule.",
            AuthPrerequisite: "SMTP AUTH / OAuth2 credentials stored locally per CA via Export-Clixml (DPAPI), never in a script. You rotate it on every CA.",
            SecurityTradeoff: "Simplest single-hop setup, but breaks strict Tier 0 network isolation by granting Issuing CAs direct outbound connectivity and placing mail credentials on CA hosts. Prefer pull-based monitoring or a centralized relay.",
            OfflineCaNote: "Offline Root and Policy CAs remain strictly disconnected.",
            NeedsSmtpHost: false,
            NeedsRelayOutboundHttps: false,
            NeedsCaDirectEgress: true)
    ];

    public static string Delivery(IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(QuestionDelivery, out var raw) && !string.IsNullOrWhiteSpace(raw))
        {
            var trimmed = raw.Trim();
            if (AllOptions.Any(o => string.Equals(o.Id, trimmed, StringComparison.OrdinalIgnoreCase)))
                return AllOptions.First(o => string.Equals(o.Id, trimmed, StringComparison.OrdinalIgnoreCase)).Id;
        }
        return PullPkijmp;
    }

    public static AlertDeliveryOption Option(IReadOnlyDictionary<string, string> answers) =>
        Option(Delivery(answers));

    public static AlertDeliveryOption Option(string id) =>
        AllOptions.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase)) ?? AllOptions[0];

    /// <summary>True when the lab should provision SMTP01 for centralized alert relay.</summary>
    public static bool NeedsSmtpRelayHost(IReadOnlyDictionary<string, string> answers) =>
        LabDesigner.Has(LabDesigner.PkiAlerts, answers) && Option(answers).NeedsSmtpHost;
}
