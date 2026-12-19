namespace PkiFoundryAdcs.Domain;

/// <summary>One row in the Template Publishing Matrix showing exact template CN, target CA, chain, and subject key.</summary>
public sealed record TemplatePublicationRow(
    string TemplateName,
    string TargetCa,
    string CaChain,
    string SubjectKey,
    string Provider,
    string Purpose);

/// <summary>
/// Names of the certificate template duplicates. Each name pairs the lab's organization prefix with an explicit
/// algorithm/chain suffix (such as "P0 Lab - Kerberos Authentication (RSA-3072)" or
/// "P0 Lab - Web Server Approval (ECDSA-P384)") so operators can tell in certtmpl.msc and certsrv.msc which CA
/// and key family each template belongs to. The common name stays within AD's 64-character limit.
/// </summary>
public static class LabTemplates
{
    public const string Kerberos = "Kerberos Authentication (RSA-3072)";
    public const string Smartcard = "Smartcard Logon (RSA-2048)";
    public const string User = "User (RSA-2048)";
    public const string Machine = "Machine (RSA-2048)";
    public const string WebServer = "Web Server (RSA-2048)";
    public const string Ocsp = "OCSP Response Signing (RSA-2048)";
    public const string Scep = "SCEP (RSA-2048)";
    public const string CodeSigning = "Code Signing (RSA-2048)";
    public const string VirtualSmartCard = "Virtual Smart Card";
    public const string RemoteDesktop = "Remote Desktop";
    public const string WebApproval = "Web Server Approval";
    public const string KeyRecoveryAgent = "Key Recovery Agent (RSA-2048)";
    public const string SecureEmail = "Secure Email (RSA-2048)";
    public const string RasIas = "RAS and IAS Server (RSA-2048)";

    /// <summary>Base labels without algorithm suffix for extra-hierarchy duplicates.</summary>
    public const string UserBase = "User";
    public const string MachineBase = "Machine";
    public const string WebServerBase = "Web Server";

    public static string Name(string? organization, string template)
    {
        var prefix = string.IsNullOrWhiteSpace(organization) ? "Lab" : Clean(organization);
        if (prefix.Length == 0)
            prefix = "Lab";
        var suffix = " - " + template;
        if (prefix.Length + suffix.Length <= 64)
            return prefix + suffix;
        var room = 64 - suffix.Length;
        if (room < 1)
            return template.Length <= 64 ? template : template[..64];
        return prefix[..room].TrimEnd() + suffix;
    }

    public static string KerberosName(LabProject project) => Name(project.Organization, Kerberos);

    public static string SmartcardName(LabProject project) => Name(project.Organization, Smartcard);

    public static string UserName(LabProject project) => Name(project.Organization, User);

    public static string MachineName(LabProject project) => Name(project.Organization, Machine);

    public static string WebServerName(LabProject project) => Name(project.Organization, WebServer);

    public static string OcspName(LabProject project) => Name(project.Organization, Ocsp);

    public static string ScepName(LabProject project) => Name(project.Organization, Scep);

    public static string CodeSigningName(LabProject project) => Name(project.Organization, CodeSigning);

    /// <summary>The ML-DSA hierarchy's own pure-ML-DSA leaf templates (ML-DSA-44 per Microsoft's Pure ML-DSA pilot).</summary>
    public const string MlDsaWebServer = "Web Server (ML-DSA-44)";

    public const string MlDsaCodeSigning = "Code Signing (ML-DSA-44)";

    public static string MlDsaWebServerName(LabProject project) => Name(project.Organization, MlDsaWebServer);

    public static string MlDsaCodeSigningName(LabProject project) => Name(project.Organization, MlDsaCodeSigning);

    /// <summary>Converts a key algorithm like ML-DSA-65 or ML-DSA-44 into the CNG template parameter set ML-DSA:65 / ML-DSA:44.</summary>
    public static string MlDsaParameterSet(string? algorithm) => algorithm switch
    {
        "ML-DSA-44" or "ML-DSA:44" => "ML-DSA:44",
        "ML-DSA-87" or "ML-DSA:87" => "ML-DSA:87",
        _ => "ML-DSA:65"
    };

    /// <summary>ML-DSA OCSP Response Signing template matching Microsoft's PQC OCSP guidance (clean hyphenated CN).</summary>
    public static string MlDsaOcspName(LabProject project, string? ocspKeyAlgorithm)
    {
        var label = ocspKeyAlgorithm switch
        {
            "ML-DSA-44" or "ML-DSA:44" => "ML-DSA-44",
            "ML-DSA-87" or "ML-DSA:87" => "ML-DSA-87",
            _ => "ML-DSA-65"
        };
        return Name(project.Organization, "OCSP Response Signing (" + label + ")");
    }

    /// <summary>A copy published only on an extra classical hierarchy, such as "P0 Lab - User (ECDSA)".</summary>
    public static string Extra(LabProject project, string template, string familyTitle) =>
        Name(project.Organization, template + " (" + familyTitle + ")");

    /// <summary>Remote Desktop server authentication. Reflects ECDSA-P384 when an ECDSA hierarchy is present, otherwise RSA-2048.</summary>
    public static string RemoteDesktopName(LabProject project) =>
        Name(project.Organization, RemoteDesktop + (LabHierarchies.Ecdsa(project) is not null ? " (ECDSA-P384)" : " (RSA-2048)"));

    /// <summary>Web Server with manager approval. Reflects ECDSA-P384 when an ECDSA hierarchy is present, otherwise RSA-2048.</summary>
    public static string WebApprovalName(LabProject project) =>
        Name(project.Organization, WebApproval + (LabHierarchies.Ecdsa(project) is not null ? " (ECDSA-P384)" : " (RSA-2048)"));

    public static string KeyRecoveryAgentName(LabProject project) => Name(project.Organization, KeyRecoveryAgent);

    /// <summary>User certificates for S/MIME, with the private key archived on the CA.</summary>
    public static string SecureEmailName(LabProject project) => Name(project.Organization, SecureEmail);

    /// <summary>The NPS and VPN server certificate, auto-enrolled by the RAS and IAS Servers group.</summary>
    public static string RasIasName(LabProject project) => Name(project.Organization, RasIas);

    /// <summary>The name tpmvscmgr gives the lab's virtual smart card, such as "P0 Lab - Virtual Smart Card".</summary>
    public static string VirtualSmartCardName(LabProject project) => Name(project.Organization, VirtualSmartCard);

    /// <summary>
    /// Computes the exact Template Publishing Matrix for a template step (lab-certificate-templates, lab-templates-2,
    /// lab-templates-3) or for the entire lab when moduleId is null.
    /// </summary>
    public static IReadOnlyList<TemplatePublicationRow> Plan(LabProject project, LabInventoryPlan plan, string? moduleId = null)
    {
        var rows = new List<TemplatePublicationRow>();
        var hierarchies = LabHierarchies.All(project);
        var signing = LabHierarchies.Signing(project);
        var ecc = LabHierarchies.Ecdsa(project);
        var hasOcsp = plan.ToBuild.Any(m => m.Key is LabNames.Ocsp or LabNames.OcspPqc)
            || DesignAnswers.Value(project, DesignAnswers.QuestionRevocation) == "crl-ocsp";

        void AddFullFor(LabHierarchy h, LabMachine ca)
        {
            var chain = h.ChainLabel;
            rows.Add(new(KerberosName(project), ca.Name, chain, "RSA-3072", "Microsoft RSA SChannel CSP", "Domain controller & Kerberos auth"));
            rows.Add(new(SmartcardName(project), ca.Name, chain, "RSA-2048", "Microsoft Smart Card KSP", "Smart card / VSC logon"));
            rows.Add(new(UserName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "User auth & VPN"));
            rows.Add(new(MachineName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "Computer auth"));
            rows.Add(new(WebServerName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "Internal HTTPS / web"));
            if (h.IsMlDsa)
                rows.Add(new(MlDsaOcspName(project, h.OcspKeyAlgorithm), ca.Name, chain, h.OcspKeyAlgorithm, "Microsoft Software KSP", "PQC Online Responder (ML-DSA OCSP, NoHash)"));
            else
                rows.Add(new(OcspName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "Online Responder (OCSP)"));
            if (LabDesigner.Has(LabDesigner.Ndes, project))
                rows.Add(new(ScepName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "NDES / SCEP devices"));
            if (LabDesigner.Has(LabDesigner.CodeSigning, project))
                rows.Add(new(CodeSigningName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "Code signing"));
            var onEcc = ecc is not null && ca.Key == ecc.IssuingKey;
            if (LabDesigner.Has(LabDesigner.ServerTls, project) && (ecc is null || onEcc))
            {
                var tlsAlg = onEcc ? "ECDSA-P384" : "RSA-2048";
                rows.Add(new(RemoteDesktopName(project), ca.Name, chain, tlsAlg, "Microsoft Software KSP", "RDP auto-enrollment"));
                rows.Add(new(WebApprovalName(project), ca.Name, chain, tlsAlg, "Microsoft Software KSP", "Manager-approved HTTPS"));
            }

            if (LabDesigner.Has(LabDesigner.KeyArchival, project))
            {
                rows.Add(new(KeyRecoveryAgentName(project), ca.Name, chain, "RSA-2048", "Microsoft Enhanced RSA/AES CSP", "Key Recovery Agent"));
                rows.Add(new(SecureEmailName(project), ca.Name, chain, "RSA-2048", "Microsoft Enhanced RSA/AES CSP", "S/MIME with key archival"));
            }

            if (LabDesigner.Has(LabDesigner.Nps, project))
                rows.Add(new(RasIasName(project), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", "NPS / 802.1X / VPN"));
        }

        void AddMlDsaFor(LabHierarchy h, LabMachine ca)
        {
            var chain = h.ChainLabel;
            var pqcOcspMachine = plan.Machines.FirstOrDefault(m => m.Key == LabNames.OcspPqc)?.Name
                ?? plan.Machines.FirstOrDefault(m => m.Key == LabNames.Ocsp)?.Name
                ?? "OCSP02";
            rows.Add(new(MlDsaWebServerName(project), ca.Name, chain, h.LeafKeyAlgorithm, "Microsoft Software KSP", "Pure ML-DSA signature-only TLS / member auth"));
            rows.Add(new(MlDsaCodeSigningName(project), ca.Name, chain, h.LeafKeyAlgorithm, "Microsoft Software KSP", "Pure ML-DSA code signing (pilot publisher)"));
            if (hasOcsp)
            {
                rows.Add(new(MlDsaOcspName(project, h.OcspKeyAlgorithm), ca.Name, chain, h.OcspKeyAlgorithm, "Microsoft Software KSP", "Dedicated PQC Online Responder (" + pqcOcspMachine + ", NoHash)"));
            }
        }

        void AddExtraClassicalFor(LabHierarchy h, LabMachine ca)
        {
            var chain = h.KeyAlgorithm;
            rows.Add(new(Extra(project, UserBase, h.FamilyTitle), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", h.FamilyTitle + " hierarchy user"));
            rows.Add(new(Extra(project, MachineBase, h.FamilyTitle), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", h.FamilyTitle + " hierarchy computer"));
            rows.Add(new(Extra(project, WebServerBase, h.FamilyTitle), ca.Name, chain, "RSA-2048", "Microsoft Software KSP", h.FamilyTitle + " hierarchy web"));
            if (h.Family == "ecc" && LabDesigner.Has(LabDesigner.ServerTls, project))
            {
                rows.Add(new(RemoteDesktopName(project), ca.Name, chain, "ECDSA-P384", "Microsoft Software KSP", "RDP auto-enrollment"));
                rows.Add(new(WebApprovalName(project), ca.Name, chain, "ECDSA-P384", "Microsoft Software KSP", "Manager-approved HTTPS"));
            }
        }

        var targetNumber = moduleId is null ? (int?)null : LabCa.Hierarchy(moduleId);
        foreach (var h in hierarchies)
        {
            if (targetNumber is not null && h.Number != targetNumber.Value)
                continue;
            var ca = plan.Machines.FirstOrDefault(m => m.Key == h.IssuingKey);
            if (ca is null)
                continue;

            if (h.Number == 1)
            {
                if (h.IsMlDsa && signing is { IsClassical: true, Number: > 1 })
                    AddMlDsaFor(h, ca);
                else
                    AddFullFor(h, ca);
            }
            else if (signing is { IsClassical: true } && signing.Number == h.Number)
            {
                AddFullFor(h, ca);
            }
            else if (h.IsMlDsa)
            {
                AddMlDsaFor(h, ca);
            }
            else
            {
                AddExtraClassicalFor(h, ca);
            }
        }

        return rows;
    }

    /// <summary>Drops characters that would break an LDAP common name or a command.</summary>
    private static string Clean(string name)
    {
        var kept = new string(name.Select(character => character is '"' or '\r' or '\n' or '\t' or ',' or '+' or '=' or '/' or '\\' ? ' ' : character).ToArray()).Trim();
        while (kept.Contains("  ", StringComparison.Ordinal))
            kept = kept.Replace("  ", " ", StringComparison.Ordinal);
        return kept;
    }
}
