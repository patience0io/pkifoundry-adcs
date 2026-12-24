namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Command lines for the lab exercises. Foundry only formats them. It does not run the scripts.
/// </summary>
public static class LabExercises
{
    private const string Folder = LabWorkspace.SystemDriveFolder;

    /// <summary>The lab test user the S/MIME and VPN steps sign in as. Its mail and sign-in name are this at the lab domain.</summary>
    public const string TestUser = "labuser";

    /// <summary>The host part of the VPN client address pool, at the top of the lab network, clear of the planned machines.</summary>
    public const int VpnPoolStart = 55;
    public const int VpnPoolEnd = 60;

    public static LabCommandSet? For(string moduleId, LabProject project, LabInventoryPlan plan)
    {
        // Commands without an address would close a firewall on, or never reach, the server they leave out.
        if (LabAddressing.Missing(moduleId, project, plan) is { Count: > 0 } missing)
            return new(LabAddressing.MissingNote(missing), [], "");
        var domain = DirectoryTarget.Domain(project);
        var netbios = string.IsNullOrWhiteSpace(DirectoryTarget.Netbios(project)) ? "CORP" : DirectoryTarget.Netbios(project)!;
        var result = moduleId switch
        {
            "lab-tier0-hardening" => Hardening(project),
            "lab-pki-jump" => PkiJump(plan, project),
            "lab-adcs-roles" => Roles(plan, project),
            "lab-ca-backup" => Backup(plan, project),
            "lab-auto-backup" => AutoBackup(plan, project),
            "lab-crl-automation" => CrlAutomation(plan, domain, project),
            "lab-pki-alerts" => PkiAlerts(plan, domain, project),
            "lab-disaster-resiliency" => DisasterResiliency(plan, domain, project),
            "lab-ndes" => Ndes(plan, domain, project),
            "lab-cep-ces" => Cep(plan, domain, project),
            "lab-certificate-templates" => Templates(plan, project),
            "lab-security-baseline" => Baseline(plan, project),
            "lab-network-ports" => Ports(plan, project),
            "lab-ksp" => KeyStorage(plan, project),
            "lab-hw-key-protection" => HardwareKeyProtection(plan, project),
            "lab-virtual-smart-card" => SmartCard(plan, project),
            "lab-server-tls" => ServerTls(plan, domain, project),
            "lab-key-archival" => KeyArchival(plan, domain, project),
            "lab-nps" => Nps(plan, domain, project),
            "lab-kdc-check" => KdcCheck(plan, project),
            "lab-templates-2" => ExtraTemplates(plan, project, 2),
            "lab-templates-3" => ExtraTemplates(plan, project, 3),
            "lab-pqc-test" => MlDsaTest(plan, project),
            LabRootCeremony.SignStep => LabRootCeremony.SignCommands(project, plan),
            LabRootCeremony.CrlStep => LabRootCeremony.CrlCommands(project, plan),
            LabHsm.Module => LabHsm.Commands(project, plan),
            LabHsm.PqcModule => LabHsm.PqcCommands(project, plan),
            _ => null
        };
        if (result is null)
            return null;
        var workDir = LabWorkspace.Folder(project);
        if (string.Equals(workDir, Folder, StringComparison.OrdinalIgnoreCase))
            return result;
        var prefix = LabHost.Location(Folder) + "; ";
        var replacement = LabHost.Location(workDir) + "; ";
        var lines = result.Lines.Select(line => line.Command is { } cmd && cmd.StartsWith(prefix, StringComparison.Ordinal)
            ? line with { Command = replacement + cmd[prefix.Length..] }
            : line).ToList();
        return result with { Lines = lines };
    }

    private static LabCommandSet Hardening(LabProject project)
    {
        var folder = LabWorkspace.Folder(project);
        return new(
            "On the domain controller, in " + folder + ", after the Tier 0 baseline. The Tier 0 admin stays in Domain Admins so the lab can still install an enterprise CA.",
            [Line(project, "Domain controller", "Exercise-tier0", ".\\New-LabTier0Hardening.ps1 -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json"))],
            "New-LabTier0Hardening.ps1 -Lab");
    }

    private static LabCommandSet? PkiJump(LabInventoryPlan plan, LabProject project)
    {
        var jump = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.JumpServer && machine.Source == MachineSource.Build);
        if (jump is null)
            return null;
        var targets = plan.Machines
            .Where(machine => machine.Source == MachineSource.Build && !machine.Offline && machine.DomainJoined && machine.Key != LabNames.JumpServer
                && machine.ReadinessRole is "domain-controller" or "child-domain-controller" or "enterprise-ca" or "publication" or "ocsp" or "ndes" or "enrollment")
            .Select(machine => machine.Name)
            .ToList();
        var managedArg = targets.Count > 0 ? " -ManagedServer " + string.Join(",", targets) : "";
        return new(
            "On " + jump.Name + " (Desktop Experience), elevated, after it joins the domain. Installs AD CS and AD GUI/RSAT management tools (certsrv.msc, certtmpl.msc, pkiview.msc, dsa.msc, gpmc.msc, dnsmgmt.msc) and configures NLA/WinRM client hygiene. Offline Root and Policy CAs remain strictly disconnected (console only).",
            [Line(jump.Name, "PkiJump", ".\\New-LabPkiJumpServer.ps1 -Lab" + managedArg, RunOn: jump.Name)],
            "New-LabPkiJumpServer.ps1 -Lab");
    }

    private static LabCommandSet? Roles(LabInventoryPlan plan, LabProject project)
    {
        var ca = SigningCa(plan, project);
        if (ca is null)
            return null;
        var templateArgs = RoleTemplateArgs(project);
        return new(
            "On " + ca.Name + ", after the enterprise CA and templates are installed. Implements Microsoft Appendix C AD PKI delegation and Common Criteria 5-role separation (T0-PKI-CA-Admins, T0-PKI-Cert-Managers, T0-PKI-Enrollment-Agents, T0-PKI-Auditors, T0-PKI-CA-Backup) with 5 isolated lab test accounts (one per role). Never place one account in multiple PKI role groups.",
            [
                Line(project, ca.Name + " (configure 5-role separation, Appendix C AD delegation & test accounts)", "Exercise-roles",
                    ".\\Set-LabAdcsRoleSeparation.ps1 -Lab -CreateRoleAccounts" + templateArgs,
                    "Creates the 5 Tier 0 PKI RBAC groups, delegates Public Key Services + local Backup Operators/Event Log Readers/SeSecurityPrivilege, enables RoleSeparationEnabled=1, and creates 5 non-overlapping lab role accounts.", RunOn: ca.Name),
                Line(project, ca.Name + " (verify role separation, zero overlaps & Appendix C delegation)", "Exercise-roles-verify",
                    ".\\Set-LabAdcsRoleSeparation.ps1 -Lab -Verify" + templateArgs,
                    "Read-only check confirming RoleSeparationEnabled=1, zero CA DACL or user overlaps across the 5 groups, Appendix C delegation, and printing live runas separation-of-duties test commands.", RunOn: ca.Name)
            ],
            "Set-LabAdcsRoleSeparation.ps1 -Lab");
    }

    private static string RoleTemplateArgs(LabProject project)
    {
        var extras = new List<string>
        {
            LabTemplates.KerberosName(project),
            LabTemplates.SmartcardName(project),
            LabTemplates.OcspName(project),
            LabTemplates.WebApprovalName(project)
        };
        if (LabDesigner.Has(LabDesigner.Ndes, project))
            extras.Add(LabTemplates.ScepName(project));
        if (LabDesigner.Has(LabDesigner.CodeSigning, project))
            extras.Add(LabTemplates.CodeSigningName(project));
        if (LabDesigner.Has(LabDesigner.ServerTls, project))
            extras.Add(LabTemplates.RemoteDesktopName(project));
        if (LabDesigner.Has(LabDesigner.KeyArchival, project))
        {
            extras.Add(LabTemplates.KeyRecoveryAgentName(project));
            extras.Add(LabTemplates.SecureEmailName(project));
        }
        if (LabDesigner.Has(LabDesigner.Nps, project))
            extras.Add(LabTemplates.RasIasName(project));
        foreach (var hierarchy in LabHierarchies.All(project))
        {
            if (hierarchy.Number <= 1)
                continue;
            if (hierarchy.IsMlDsa)
            {
                extras.Add(LabTemplates.MlDsaWebServerName(project));
                extras.Add(LabTemplates.MlDsaCodeSigningName(project));
            }
            else
            {
                extras.Add(LabTemplates.Extra(project, LabTemplates.UserBase, hierarchy.FamilyTitle));
                extras.Add(LabTemplates.Extra(project, LabTemplates.MachineBase, hierarchy.FamilyTitle));
                extras.Add(LabTemplates.Extra(project, LabTemplates.WebServerBase, hierarchy.FamilyTitle));
            }
        }

        return " -UserTemplate \"" + LabTemplates.UserName(project) + "\""
            + " -MachineTemplate \"" + LabTemplates.MachineName(project) + "\""
            + " -WebTemplate \"" + LabTemplates.WebServerName(project) + "\""
            + " -ExtraTemplate " + string.Join(",", extras.Select(name => "\"" + name + "\""));
    }

    private static LabCommandSet Backup(LabInventoryPlan plan, LabProject project)
    {
        var offline = plan.Machines.Any(machine => machine.Offline && machine.ReadinessRole is "root-ca" or "policy-ca");
        var note = "Run both lines on every CA this lab builds. Type the backup password when the script asks; it is not stored. "
            + "This restores the backup onto that same lab CA. It is a lab drill, not a production disaster-recovery procedure.";
        if (offline)
            note += " Copy the offline root's backup folder onto the transfer disk. The root has no network.";
        if (LabDesigner.Has(LabDesigner.KeyCeremony, project))
        {
            var mode = LabCeremony.DesignMode(project);
            if (mode == LabCeremony.ModeSplitKnowledge)
            {
                note += " Split-knowledge drill: Backup-CA accepts one SecureString prompt, so custodians can practice N-of-N password-component concatenation at the console (each enters only their own segment, then seals it in a separate envelope in a distinct location). Concatenation is N-of-N and not native AD CS secret sharing.";
            }
            else if (mode == LabCeremony.ModeQuorum)
            {
                note += " M-of-N quorum note: Windows Backup-CA accepts a single passphrase and does not natively enforce M-of-N quorum. Rehearsing 2-of-3 recovery requires an external cryptographic threshold secret-sharing tool (such as Shamir's Secret Sharing) outside Foundry, or an HSM with native quorum cards.";
            }
            else if (mode == LabCeremony.ModeDualControl)
            {
                note += " Dual-control drill: both authorized controllers remain present for backup, media sealing, and restore, and record the seal ID and custody transfers on the ceremony sheet.";
            }
        }

        var backupDir = LabWorkspace.BackupFolder(project);
        return new(note,
        [
            Line(project, "Back up", "Exercise-backup", ".\\Backup-LabCa.ps1 -Lab -BackupFolder " + LabHost.PathArg(backupDir)),
            Line(project, "Restore drill", "Exercise-restore", ".\\Backup-LabCa.ps1 -Lab -Restore -BackupFolder " + LabHost.Quote(backupDir + "\\<the folder the backup created>"))
        ],
        "Backup-LabCa.ps1 -Lab");
    }

    private static LabCommandSet? Ndes(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var machine = plan.Machines.FirstOrDefault(item => item.Key == LabNames.Ndes);
        var config = CaConfig(plan, domain, project);
        if (machine is null || config is null)
            return null;
        var dc = DomainController(plan);
        var dcName = dc?.Name ?? "the domain controller";
        return new(
            "Create the gMSA on " + dcName + ", then install NDES on " + machine.Name + ". No password is typed or stored. HTTP 80 is an isolated-lab choice for MSCEP; this script does not change the firewall.",
            [
                Line(dcName, "Exercise-ndes-gmsa",
                    ".\\New-LabNdes.ps1 -Lab -SetupGmsa -GmsaName gMSA-Ndes -AllowedNdesServer " + machine.Name, RunOn: dcName),
                Line(machine.Name, "Exercise-ndes",
                    ".\\New-LabNdes.ps1 -Lab -Install -CAConfig \"" + config + "\" -TemplateName \"" + LabTemplates.ScepName(project) + "\" -GmsaName gMSA-Ndes", RunOn: machine.Name)
            ],
            "New-LabNdes.ps1 -Lab");
    }

    private static LabCommandSet? Cep(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var machine = plan.Machines.FirstOrDefault(item => item.Key == LabNames.Enrollment);
        var config = CaConfig(plan, domain, project);
        if (machine is null || config is null)
            return null;
        var dns = string.IsNullOrWhiteSpace(domain) ? machine.Name : "ces." + domain.Trim();
        return new(
            "On " + machine.Name + ", which is separate from the PKI web server and from NDES. " + dns
            + " must resolve to this server: add that host record, or pass this computer's own DNS name. In-forest Kerberos only. TCP 443 is recorded; this script does not change the firewall.",
            [Line(machine.Name, "Exercise-cep",
                ".\\New-LabEnrollmentWeb.ps1 -Lab -CAConfig \"" + config + "\" -DnsName " + dns + " -TemplateName \"" + LabTemplates.WebServerName(project) + "\"", RunOn: machine.Name)],
            "New-LabEnrollmentWeb.ps1 -Lab");
    }

    private static LabCommandLine Line(string label, string id, string command, string? RunOn = null) =>
        new(label, id, LabHost.Location(Folder) + "; " + command, RunOn: RunOn);

    private static LabCommandLine Line(LabProject project, string label, string id, string command, string? note = null, string? RunOn = null) =>
        new(label, id, LabHost.Location(LabWorkspace.Folder(project)) + "; " + command, note, RunOn);

    private static LabCommandSet? Templates(LabInventoryPlan plan, LabProject project)
    {
        var signing = LabHierarchies.Signing(project);
        var primary = LabHierarchies.First(project);
        // The primary keeps today's template step. When it is ML-DSA and a classical hierarchy exists, sign-in is published there instead.
        if (primary is { IsMlDsa: true } && signing is { IsClassical: true, Number: > 1 })
        {
            var mlDsa = plan.Machines.FirstOrDefault(machine => machine.Key == primary.IssuingKey);
            var hasOcsp = plan.ToBuild.Any(m => m.Key is LabNames.Ocsp or LabNames.OcspPqc)
                || DesignAnswers.Value(project, DesignAnswers.QuestionRevocation) == "crl-ocsp";
            var leafParam = LabTemplates.MlDsaParameterSet(primary.LeafKeyAlgorithm);
            var ocspParam = LabTemplates.MlDsaParameterSet(primary.OcspKeyAlgorithm);
            var ocspArgs = hasOcsp
                ? " -OcspTemplate \"" + LabTemplates.MlDsaOcspName(project, primary.OcspKeyAlgorithm) + "\" -OcspMlDsaAlgorithm " + ocspParam
                : "";
            return mlDsa is null ? null : new(
                "On " + mlDsa.Name + ", as an Enterprise Admin, after its CRL is published. Follows Microsoft's Pure ML-DSA pilot (" + primary.RootKeyAlgorithm + " root → " + primary.IssuingKeyAlgorithm + " issuing CA → " + primary.LeafKeyAlgorithm + " leaf" + (hasOcsp ? " and " + primary.OcspKeyAlgorithm + " OCSP" : "") + "). Sign-in, auto-enrollment and the domain controller certificate stay on the classical issuing CA.",
                [Line(project, mlDsa.Name, "Templates", ".\\New-LabMlDsaTemplates.ps1 -Lab"
                    + " -WebTemplate \"" + LabTemplates.MlDsaWebServerName(project) + "\""
                    + " -CodeSigningTemplate \"" + LabTemplates.MlDsaCodeSigningName(project) + "\""
                    + " -LeafMlDsaAlgorithm " + leafParam + ocspArgs, RunOn: mlDsa.Name)],
                "New-LabMlDsaTemplates.ps1 -Lab");
        }

        var ca = SigningCa(plan, project);
        return ca is null ? null : FullTemplates(plan, project, ca, "Templates");
    }

    private static bool ShortTemplates(LabProject project, LabMachine ca) => (CaPreflight.Applies(project) || LabCaChoices.Applies(DesignAnswers.Latest(project.Answers)))
        && LabHierarchies.All(project).Any(h => (h.IssuingKey == ca.Key || h.RootKey == ca.Key && !LabHierarchies.IsTwoTier(DesignAnswers.Latest(project.Answers)))
            && !h.IsMlDsa && CaTerm.For(project, new(h.Family, CaTier.Root)).LimitLeafValidity);

    private static LabCommandSet FullTemplates(LabInventoryPlan plan, LabProject project, LabMachine ca, string lineId)
    {
        var scep = LabDesigner.Has(LabDesigner.Ndes, project)
            ? " -ScepTemplate \"" + LabTemplates.ScepName(project) + "\""
            : "";
        var signing = LabDesigner.Has(LabDesigner.CodeSigning, project);
        var codeSigning = signing ? " -CodeSigningTemplate \"" + LabTemplates.CodeSigningName(project) + "\"" : "";
        var smartCard = LabDesigner.Has(LabDesigner.VirtualSmartCard, project)
            ? " -SmartcardEnrollGroup \"" + Netbios(project) + "\\Domain Users\""
            : "";
        // Web and Remote Desktop are published on the ECDSA hierarchy when the design has one.
        // On an RSA-only lab they stay on this CA, with RSA keys.
        var ecc = LabHierarchies.Ecdsa(project);
        var onEcc = ecc is not null && ca.Key == ecc.IssuingKey;
        var publishWeb = LabDesigner.Has(LabDesigner.ServerTls, project) && (ecc is null || onEcc);
        var serverTls = publishWeb
            ? " -RdpTemplate \"" + LabTemplates.RemoteDesktopName(project) + "\""
                + " -RdpAutoenrollGroup \"" + Netbios(project) + "\\Domain Computers\""
                + (onEcc ? " -EcdsaP384" : "")
            : "";
        var archival = LabDesigner.Has(LabDesigner.KeyArchival, project)
            ? " -KraTemplate \"" + LabTemplates.KeyRecoveryAgentName(project) + "\""
                + " -SecureEmailTemplate \"" + LabTemplates.SecureEmailName(project) + "\""
            : "";
        var nps = LabDesigner.Has(LabDesigner.Nps, project)
            ? " -NpsTemplate \"" + LabTemplates.RasIasName(project) + "\""
            : "";
        var lines = new List<LabCommandLine>
        {
            Line(project, ca.Name, lineId, ".\\New-LabCertificateTemplates.ps1 -Lab"
                + " -KerberosTemplate \"" + LabTemplates.KerberosName(project) + "\""
                + " -SmartcardTemplate \"" + LabTemplates.SmartcardName(project) + "\""
                + " -UserTemplate \"" + LabTemplates.UserName(project) + "\""
                + " -MachineTemplate \"" + LabTemplates.MachineName(project) + "\""
                + " -WebTemplate \"" + LabTemplates.WebServerName(project) + "\""
                + " -OcspTemplate \"" + LabTemplates.OcspName(project) + "\""
                + (ecc is null || onEcc ? " -WebApprovalTemplate \"" + LabTemplates.WebApprovalName(project) + "\"" : "")
                + scep + codeSigning + smartCard + serverTls + archival + nps
                + (ShortTemplates(project, ca) ? " -LimitLeafValidity" : ""), RunOn: ca.Name)
        };
        var note = "On " + ca.Name + ", as an Enterprise Admin, after the CA is installed. It duplicates the templates, publishes only those copies, and then creates the Group Policy PKI - Certificate Auto-Enrollment.";
        if (ShortTemplates(project, ca))
            note += " New workload templates are capped at 365 days. Check existing templates and remaining issuer validity.";
        if (signing)
        {
            var signer = plan.Machines.FirstOrDefault(machine => machine.IsClient)?.Name ?? ca.Name;
            note += " Then, on " + signer + " as a Domain Admin (the Code Signing template keeps its inbox Enroll rights), request a code signing certificate and sign a test script with it.";
            if (LabHierarchies.First(project) is { IsMlDsa: true } primary && ca.Key == primary.IssuingKey)
                note += " The template keeps an RSA key under the ML-DSA CA. To try an ML-DSA key on the certificate itself, change a copy's Cryptography tab to ML-DSA:44 by hand, as Microsoft's ML-DSA template guide shows.";
            var signedFile = LabHost.PathArg(LabWorkspace.Folder(project) + "\\Signed.ps1");
            lines.Add(Line(project, signer, "Templates-sign",
                "New-Item " + signedFile + " -Force -Value 'Write-Host signed'; "
                + "$cert = Get-Certificate -Url ldap: -Template \"" + LabTemplates.CodeSigningName(project) + "\" -CertStoreLocation Cert:\\CurrentUser\\My; "
                + "Set-AuthenticodeSignature " + signedFile + " -Certificate $cert.Certificate; Get-AuthenticodeSignature " + signedFile, RunOn: signer));
        }

        return new(note, lines, "New-LabCertificateTemplates.ps1 -Lab");
    }

    private static string Netbios(LabProject project) =>
        string.IsNullOrWhiteSpace(DirectoryTarget.Netbios(project)) ? "CORP" : DirectoryTarget.Netbios(project)!;

    /// <summary>
    /// The virtual smart card: on each test computer with a virtual TPM, create the card elevated, then enroll as the
    /// test user. Smart card logon checks revocation, so the publishing step comes first.
    /// </summary>
    private static LabCommandSet? SmartCard(LabInventoryPlan plan, LabProject project)
    {
        var holders = plan.Machines.Where(machine => machine.NeedsTpm && machine.Source == MachineSource.Build && machine.Key is LabNames.Client or LabNames.Member).ToList();
        if (holders.Count == 0 || SigningCa(plan, project) is null)
            return null;
        var card = LabTemplates.VirtualSmartCardName(project).Replace("\"", "", StringComparison.Ordinal);
        var template = LabTemplates.SmartcardName(project);
        var lines = new List<LabCommandLine>();
        foreach (var machine in holders)
        {
            lines.Add(Line(machine.Name + " · create the card, elevated", "Smartcard-create-" + machine.Key,
                ".\\New-LabVirtualSmartCard.ps1 -Lab -Create -CardName \"" + card + "\"", RunOn: machine.Name));
            lines.Add(Line(machine.Name + " · enroll, as the test user", "Smartcard-enroll-" + machine.Key,
                ".\\New-LabVirtualSmartCard.ps1 -Lab -Enroll -TemplateName \"" + template + "\"", RunOn: machine.Name));
        }

        return new(
            "On " + string.Join(" and ", holders.Select(machine => machine.Name)) + ", after it joins the domain, the templates are published with -SmartcardEnrollGroup. Domain Users can request a smart-card logon certificate. The subject comes from Active Directory. The CRL is published: "
            + "smart card logon checks revocation on the client and on the domain controller. Create the card in an elevated session; tpmvscmgr asks for a PIN of at least eight characters, which is not stored. "
            + "Then sign in as a test user who is not an admin, enroll in a normal window, sign out, and sign in with the smart card. "
            + "Microsoft encourages moving from virtual smart cards to Windows Hello for Business or FIDO2; the lab uses one to test smart card logon without a reader.",
            lines,
            "New-LabVirtualSmartCard.ps1 -Lab");
    }

    private static LabMachine? DomainController(LabInventoryPlan plan) =>
        plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "domain-controller");

    private static string Fqdn(LabMachine machine, string? domain) =>
        string.IsNullOrWhiteSpace(domain) ? machine.Name : machine.Name + "." + domain.Trim();

    /// <summary>
    /// Server TLS: the Remote Desktop policy on the domain controller, then an IIS site on the member server whose
    /// certificate names a lab alias and waits for a CA manager.
    /// </summary>
    private static LabCommandSet? ServerTls(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var dc = DomainController(plan);
        var member = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Member && machine.Source == MachineSource.Build);
        var ca = WebCa(plan, project);
        var config = ConfigFor(plan, domain, project, ca);
        if (dc is null || member is null || ca is null || config is null)
            return null;
        var web = string.IsNullOrWhiteSpace(domain) ? "web" : "web." + domain.Trim();
        var rdp = LabTemplates.RemoteDesktopName(project);
        var client = plan.Machines.FirstOrDefault(machine => machine.IsClient && machine.Source == MachineSource.Build) ?? member;
        var memberFqdn = Fqdn(member, domain);
        return new(
            "After the templates are published with -RdpTemplate and -WebApprovalTemplate, and the CRL is published. "
            + "The policy points Remote Desktop on domain servers at " + rdp + ", which " + member.Name + " enrolls for automatically. "
            + member.Name + " asks for " + web + ", a name it does not own, so the request waits until a CA manager approves it on " + ca.Name + ". "
            + "Put the request ID the request line prints into the approve and bind lines. Then verify the RDP certificate on " + member.Name
            + ", and from " + client.Name + " open https://" + web + "/web/ in the browser and connect via Remote Desktop to " + memberFqdn
            + ": neither shows a certificate warning. TCP 443 is recorded for " + member.Name + ".",
            [
                Line(dc.Name + " · Remote Desktop policy and the web name", "Tls-policy",
                    ".\\New-LabServerTls.ps1 -Lab -Policy -RdpTemplate \"" + rdp + "\" -WebName " + web + " -WebHost " + memberFqdn, RunOn: dc.Name),
                Line(member.Name + " · IIS and the request", "Tls-request",
                    ".\\New-LabServerTls.ps1 -Lab -Request -WebName " + web + " -TemplateName \"" + LabTemplates.WebApprovalName(project) + "\" -CAConfig \"" + config + "\"", RunOn: member.Name),
                Line(ca.Name + " · approve, as a CA manager", "Tls-approve",
                    ".\\New-LabServerTls.ps1 -Lab -Approve -RequestId <request ID>", RunOn: ca.Name),
                Line(member.Name + " · retrieve and bind", "Tls-bind",
                    ".\\New-LabServerTls.ps1 -Lab -Bind -WebName " + web + " -CAConfig \"" + config + "\" -RequestId <request ID>", RunOn: member.Name),
                new LabCommandLine(
                    member.Name + " · enable Remote Desktop (NLA) and trigger RDP certificate auto-enrollment",
                    "Tls-rdp-enroll",
                    "Set-ItemProperty -Path 'HKLM:\\System\\CurrentControlSet\\Control\\Terminal Server' -Name 'fDenyTSConnections' -Value 0; "
                    + "Set-ItemProperty -Path 'HKLM:\\System\\CurrentControlSet\\Control\\Terminal Server\\WinStations\\RDP-Tcp' -Name 'UserAuthentication' -Value 1; "
                    + "Enable-NetFirewallRule -DisplayGroup 'Remote Desktop'; "
                    + "gpupdate /target:computer /force; certutil -pulse",
                    "Turns on Remote Desktop with NLA and its firewall rule on " + member.Name + ", applies the RDP certificate GPO, and triggers Windows Autoenrollment for " + rdp + ".", RunOn: member.Name),
                Line(member.Name + " · verify Remote Desktop certificate", "Tls-rdp",
                    ".\\New-LabServerTls.ps1 -Lab -CheckRdp -RdpTemplate \"" + rdp + "\"", RunOn: member.Name),
                new LabCommandLine(
                    client.Name + " · verify HTTPS in browser",
                    "Tls-verify-web",
                    "gpupdate /target:computer /force; Start-Process \"https://" + web + "/web/\"",
                    "Refreshes trusted roots on " + client.Name + " and opens https://" + web + "/web/. Click the browser padlock to confirm the certificate chains to your lab Root CA with no warning.", RunOn: client.Name),
                new LabCommandLine(
                    client.Name + " · verify Remote Desktop connection",
                    "Tls-verify-rdp",
                    "mstsc /v:" + memberFqdn,
                    "Connects to " + memberFqdn + " over RDP from " + client.Name + ". Confirm there is no untrusted-certificate warning and the padlock shows " + member.Name + "'s lab RDP certificate.", RunOn: client.Name)
            ],
            "New-LabServerTls.ps1 -Lab");
    }

    /// <summary>
    /// S/MIME: a test user with a mail address, a Key Recovery Agent on the CA, archival turned on, a Secure Email
    /// certificate whose key the CA keeps, and its recovery.
    /// </summary>
    private static LabCommandSet? KeyArchival(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var dc = DomainController(plan);
        var ca = SigningCa(plan, project);
        var config = CaConfig(plan, domain, project);
        var holder = plan.Machines.FirstOrDefault(machine => machine.IsClient && machine.Source == MachineSource.Build)
            ?? plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Member && machine.Source == MachineSource.Build);
        if (dc is null || ca is null || config is null || holder is null)
            return null;
        var address = string.IsNullOrWhiteSpace(domain) ? TestUser : TestUser + "@" + domain.Trim();
        return new(
            "After the templates are published with -KraTemplate and -SecureEmailTemplate. Type " + TestUser + "'s password when the script asks; it is not stored. "
            + "Run the CA lines as the administrator who will hold the KRA key, and put the KRA request ID into the approve and install lines. "
            + "Add the KRA certificate on the CA's Recovery Agents tab when the install line says how. The CA archives only keys requested after that. "
            + "Sign in to " + holder.Name + " as " + address + " to enroll. The lab has no mail server: you see the Secure Email certificate, then recover its key on " + ca.Name + ". "
            + "The KRA template asks for five years, and the CA caps it at its own validity settings.",
            [
                Line(dc.Name + " · test user", "Archive-user", ".\\New-LabKeyArchival.ps1 -Lab -User -UserName " + TestUser, RunOn: dc.Name),
                Line(ca.Name + " · KRA request", "Archive-kra",
                    ".\\New-LabKeyArchival.ps1 -Lab -RequestKra -TemplateName \"" + LabTemplates.KeyRecoveryAgentName(project) + "\" -CAConfig \"" + config + "\"", RunOn: ca.Name),
                Line(ca.Name + " · approve the KRA", "Archive-approve", ".\\New-LabKeyArchival.ps1 -Lab -Approve -RequestId <KRA request ID>", RunOn: ca.Name),
                Line(ca.Name + " · install the KRA", "Archive-install",
                    ".\\New-LabKeyArchival.ps1 -Lab -InstallKra -CAConfig \"" + config + "\" -RequestId <KRA request ID>", RunOn: ca.Name),
                Line(ca.Name + " · check archival", "Archive-check", ".\\New-LabKeyArchival.ps1 -Lab -CheckArchival", RunOn: ca.Name),
                Line(holder.Name + " · enroll, as " + TestUser, "Archive-enroll",
                    ".\\New-LabKeyArchival.ps1 -Lab -Enroll -TemplateName \"" + LabTemplates.SecureEmailName(project) + "\"", RunOn: holder.Name),
                Line(ca.Name + " · recover the key", "Archive-recover",
                    ".\\New-LabKeyArchival.ps1 -Lab -Recover -UserName " + address + " -CAConfig \"" + config + "\"", RunOn: ca.Name)
            ],
            "New-LabKeyArchival.ps1 -Lab");
    }

    /// <summary>
    /// 802.1X and VPN: NPS and an IKEv2 VPN on LAB-NPS01, a VPN connection on the client with the test user's
    /// certificate, and a staged wired 802.1X policy.
    /// </summary>
    private static LabCommandSet? Nps(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var server = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Nps && machine.Source == MachineSource.Build);
        var client = plan.Machines.FirstOrDefault(machine => machine.IsClient && machine.Source == MachineSource.Build);
        var dc = DomainController(plan);
        if (server is null || client is null || dc is null || SigningCa(plan, project) is null)
            return null;
        var start = plan.Subnet?.Address(VpnPoolStart) ?? "<first VPN address>";
        var end = plan.Subnet?.Address(VpnPoolEnd) ?? "<last VPN address>";
        return new(
            (plan.OwnNetwork ? "Replace the two VPN addresses with the ends of a free range on your network. " : "")
            + "On " + server.Name + " as a domain administrator, after it joins the domain and the templates are published with -NpsTemplate. "
            + "VPN clients get " + start + " to " + end + ". Create the network policy in the NPS console when the server line says how, then run the check. "
            + "Sign in to " + client.Name + " as a test user who is not an admin, such as " + TestUser + ", add the VPN, and connect it. The check on " + server.Name + " then shows NPS granting access. "
            + "A Hyper-V switch does not do 802.1X, so the wired policy is staged for a switch you add; it only starts Wired AutoConfig. UDP 1812, 1813, 500 and 4500 are recorded.",
            [
                Line(server.Name + " · NPS and the VPN", "Nps-server",
                    ".\\New-LabNps.ps1 -Lab -Server -PoolStart " + start + " -PoolEnd " + end, RunOn: server.Name),
                Line(server.Name + " · check", "Nps-check", ".\\New-LabNps.ps1 -Lab -Check", RunOn: server.Name),
                Line(client.Name + " · VPN, as the test user", "Nps-client",
                    ".\\New-LabNps.ps1 -Lab -Client -ServerName " + Fqdn(server, domain) + " -TemplateName \"" + LabTemplates.UserName(project) + "\"", RunOn: client.Name),
                Line(dc.Name + " · wired 802.1X policy, staged", "Nps-wired", ".\\New-LabNps.ps1 -Lab -WiredPolicy", RunOn: dc.Name)
            ],
            "New-LabNps.ps1 -Lab");
    }

    /// <summary>An extra hierarchy publishes only its own templates, on its own issuing CA.</summary>
    private static LabCommandSet? ExtraTemplates(LabInventoryPlan plan, LabProject project, int number)
    {
        if (LabHierarchies.ByNumber(project, number) is not { } hierarchy)
            return null;
        if (plan.Machines.FirstOrDefault(machine => machine.Key == hierarchy.IssuingKey) is not { } ca)
            return null;
        var signing = LabHierarchies.Signing(project);
        if (signing is { IsClassical: true } && signing.Number == number)
            return FullTemplates(plan, project, ca, "Templates" + number);
        if (hierarchy.IsMlDsa)
        {
            var hasOcsp = plan.ToBuild.Any(m => m.Key is LabNames.Ocsp or LabNames.OcspPqc)
                || DesignAnswers.Value(project, DesignAnswers.QuestionRevocation) == "crl-ocsp";
            var leafParam = LabTemplates.MlDsaParameterSet(hierarchy.LeafKeyAlgorithm);
            var ocspParam = LabTemplates.MlDsaParameterSet(hierarchy.OcspKeyAlgorithm);
            var ocspArgs = hasOcsp
                ? " -OcspTemplate \"" + LabTemplates.MlDsaOcspName(project, hierarchy.OcspKeyAlgorithm) + "\" -OcspMlDsaAlgorithm " + ocspParam
                : "";
            return new(
                "On " + ca.Name + ", as an Enterprise Admin, after its CRL is published. Follows Microsoft's Pure ML-DSA pilot (" + hierarchy.RootKeyAlgorithm + " root → " + hierarchy.IssuingKeyAlgorithm + " issuing CA → " + hierarchy.LeafKeyAlgorithm + " leaf" + (hasOcsp ? " and " + hierarchy.OcspKeyAlgorithm + " OCSP" : "") + "). "
                + "Publishes signature-only pure ML-DSA templates on " + ca.Name + " only, with no auto-enrollment and no domain controller template.",
                [Line(project, ca.Name, "Templates" + number, ".\\New-LabMlDsaTemplates.ps1 -Lab"
                    + " -WebTemplate \"" + LabTemplates.MlDsaWebServerName(project) + "\""
                    + " -CodeSigningTemplate \"" + LabTemplates.MlDsaCodeSigningName(project) + "\""
                    + " -LeafMlDsaAlgorithm " + leafParam + ocspArgs, RunOn: ca.Name)],
                "New-LabMlDsaTemplates.ps1 -Lab");
        }

        var web = " -WebApprovalTemplate \"" + LabTemplates.WebApprovalName(project) + "\""
            + (hierarchy.Family == "ecc" && LabDesigner.Has(LabDesigner.ServerTls, project)
                ? " -RdpTemplate \"" + LabTemplates.RemoteDesktopName(project) + "\""
                    + " -RdpAutoenrollGroup \"" + Netbios(project) + "\\Domain Computers\""
                : "");
        var webNote = hierarchy.Family == "ecc" && LabDesigner.Has(LabDesigner.ServerTls, project)
            ? " Remote Desktop and the approved web template are published here, with ECDSA P-384 keys."
            : " The approved web template is published here.";
        return new(
            "On " + ca.Name + ", as an Enterprise Admin, after its CRL is published. It publishes " + hierarchy.FamilyTitle
            + " copies of User, Machine and Web Server on " + ca.Name + " only. It does not publish a domain controller template and it does not create the auto-enrollment Group Policy."
            + webNote,
            [Line(project, ca.Name, "Templates" + number, ".\\New-LabMlDsaTemplates.ps1 -Lab"
                + " -UserTemplate \"" + LabTemplates.Extra(project, LabTemplates.UserBase, hierarchy.FamilyTitle) + "\""
                + " -MachineTemplate \"" + LabTemplates.Extra(project, LabTemplates.MachineBase, hierarchy.FamilyTitle) + "\""
                + " -WebTemplate \"" + LabTemplates.Extra(project, LabTemplates.WebServerBase, hierarchy.FamilyTitle) + "\""
                + web + (ShortTemplates(project, ca) ? " -LimitLeafValidity" : ""), RunOn: ca.Name)],
            "New-LabMlDsaTemplates.ps1 -Lab");
    }

    /// <summary>
    /// The ML-DSA chain test on a test computer: enroll from the ML-DSA hierarchy, read the chain, check it, sign.
    /// Without a test computer it runs on that issuing CA itself.
    /// </summary>
    private static LabCommandSet? MlDsaTest(LabInventoryPlan plan, LabProject project)
    {
        var hierarchy = LabHierarchies.All(project).FirstOrDefault(item => item.Number > 1 && item.IsMlDsa);
        if (hierarchy is null || plan.Machines.FirstOrDefault(machine => machine.Key == hierarchy.IssuingKey) is not { } ca)
            return null;
        var tester = plan.Machines.FirstOrDefault(machine => machine.IsClient && machine.Source == MachineSource.Build)
            ?? plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Member && machine.Source == MachineSource.Build)
            ?? ca;
        var tpl = LabTemplates.MlDsaCodeSigningName(project);
        return new(
            "On " + tester.Name + ", signed in as a Domain Admin, after the ML-DSA hierarchy's templates are published. " + tester.Name + " needs " + LabTransfer.MlDsaUpdate
            + " (Windows Server 2025) or the matching Windows 11 update to build an ML-DSA chain; without it the chain line says FAIL, which is the result. "
            + "Run enroll & chain verification first, then verify by signing a test script and inspecting the ML-DSA Authenticode signature.",
            [
                Line(tester.Name + " · enroll ML-DSA code-signing certificate & verify chain", "MlDsaTest",
                    ".\\Test-LabMlDsaChain.ps1 -Lab -TemplateName \"" + tpl + "\" -EnrollOnly", RunOn: tester.Name),
                Line(tester.Name + " · sign test script & inspect ML-DSA Authenticode signature", "MlDsaTest-sign",
                    ".\\Test-LabMlDsaChain.ps1 -Lab -TemplateName \"" + tpl + "\" -SignVerify", RunOn: tester.Name)
            ],
            "Test-LabMlDsaChain.ps1 -Lab");
    }

    private static LabCommandSet? KdcCheck(LabInventoryPlan plan, LabProject project)
    {
        var controllers = plan.Machines
            .Where(machine => machine.Source == MachineSource.Build && machine.ReadinessRole is "domain-controller" or "child-domain-controller")
            .ToList();
        if (controllers.Count == 0 || SigningCa(plan, project) is null)
            return null;
        return new(
            "On " + string.Join(" and ", controllers.Select(machine => machine.Name)) + ", after the templates and the CRL are published. It changes nothing. "
            + "Smart card logon and Windows Hello for Business key trust or certificate trust need each one to pass. "
            + "Microsoft recommends cloud Kerberos trust for Windows Hello for Business and FIDO2 security keys, which needs Microsoft Entra ID and no PKI; this lab has no Entra ID.",
            controllers.Select(machine => Line(machine.Name, "Kdc-" + machine.Key, ".\\Test-LabKdcCertificate.ps1 -Lab", RunOn: machine.Name)).ToList(),
            "Test-LabKdcCertificate.ps1 -Lab");
    }

    private static LabCommandSet? Baseline(LabInventoryPlan plan, LabProject project)
    {
        var dc = plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "domain-controller");
        if (dc is null)
            return null;
        var version = DesignAnswers.Value(project, DesignAnswers.QuestionOsVersion) == "2022" ? "2022" : "2025";
        return new(
            "On " + dc.Name + ". The script writes MSCT - Domain Security, MSCT - Domain Controller, and MSCT - Member Server. It cites the Windows Server 2025 Security Baseline v2602 and does not import those backups. NTLMv2 is required. The eight server Attack Surface Reduction rules are set to Block. On Windows Server 2025, sudo is disabled.",
            [Line(dc.Name, "Baseline", ".\\New-LabSecurityBaseline.ps1 -Lab -ServerVersion " + version, RunOn: dc.Name)],
            "New-LabSecurityBaseline.ps1 -Lab");
    }

    private static LabCommandSet? KeyStorage(LabInventoryPlan plan, LabProject project)
    {
        var machineScoped = CaPreflight.Applies(project) && plan.Machines.Any(m => m.KeyProvider != null);
        var next = machineScoped ? " Review device capability and service access separately." : " Nothing to confirm; the test below is optional.";
        var testLabel = machineScoped ? " · only when safe, create" : " · optional: create";
        var answers = DesignAnswers.Latest(project.Answers);
        var lines = new List<LabCommandLine>();
        foreach (var machine in plan.Machines.Where(item => item.Source == MachineSource.Build && item.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca"))
        {
            var algorithm = AlgorithmFor(answers, machine.Key);
            var provider = algorithm is null ? null : HardenedLab.ProviderNameForMachine(project, machine.Key, algorithm);
            // A Microsoft software provider ships with Windows Server: there is nothing to confirm.
            if (string.IsNullOrWhiteSpace(provider) || LabKeyStorage.IsBuiltInSoftware(provider))
                continue;
            if (machine.KeyProvider is { } assigned)
                lines.Add(new LabCommandLine(machine.Name + " · " + HardenedDesigner.Guidance(assigned),
                    "KspSetup-" + machine.Key, null));
            var quoted = provider.Replace("\"", "", StringComparison.Ordinal);
            var confirm = ".\\Confirm-LabKeyStorageProvider.ps1 -Lab -Provider \"" + quoted + "\"";
            if (machine.KeyProvider is { } selected)
                confirm += " -ExpectedHost " + machine.Name + " -ExpectedApi " + selected.Api;
            var testCommand = confirm + " -TestKey -KeyAlgorithm " + algorithm;
            var canTest = !algorithm!.StartsWith("ML-DSA", StringComparison.Ordinal);
            var read = project.Hardened == null ? ObservationStore.CurrentReadinessFor(project, machine, plan.Machines)
                : ObservationStore.ExactReadinessFor(project, machine);
            CapabilityResult? matched = null;
            if (machineScoped && LabHierarchies.All(answers).FirstOrDefault(h => h.RootKey == machine.Key || h.IssuingKey == machine.Key) is { } path)
            {
                var module = (machine.Key == path.RootKey ? LabCa.Root : LabCa.Enterprise) + path.Suffix;
                matched = KeyReadiness.Evaluate(project, module, DateTimeOffset.UtcNow, HardenedDesigner.DiscoveryAge);
                if (matched.ObservedAt == null) read = null;
            }
            var seenOn = read is null ? "" : " (read " + read.ObservedAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ")";

            if (string.Equals(provider, LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase))
            {
                // Windows always lists the TPM provider, so the listing proves nothing. What matters is the TPM itself.
                var exact = machineScoped ? read : ObservationStore.ExactReadinessFor(project, machine);
                var support = LabKeyStorage.TpmSupport(algorithm, exact?.Tpm);
                if (support == false)
                {
                    lines.Add(new LabCommandLine(LabKeyStorage.TpmMismatch(machine.Name, algorithm, exact?.Tpm), "KspTpmNo-" + machine.Key, null));
                    continue;
                }
                if (support == true && exact?.Tpm is { } fits)
                    lines.Add(new LabCommandLine(machine.Name + " · readiness" + seenOn + " saw a TPM that holds " + LabKeyStorage.TpmLimits(fits)
                        + ", so " + algorithm + " fits." + next, "KspSeen-" + machine.Key, null));
                lines.Add(Line(machine.Name + (support == true ? testLabel + ", use and delete a test key in the TPM" : " · TPM compatibility pending for " + algorithm + ". Check readiness or create, use and delete a test key in the TPM"),
                    "KspTest-" + machine.Key, testCommand, RunOn: machine.Name));
                continue;
            }

            if (machineScoped ? matched?.ProviderRegistered == true
                : read?.KeyProviders is { } seen && seen.Contains(provider, StringComparer.OrdinalIgnoreCase))
                lines.Add(new LabCommandLine(machine.Name + " · readiness" + seenOn + " saw " + provider + " registered." + next, "KspSeen-" + machine.Key, null));
            else
                lines.Add(Line(machine.Name, "Ksp-" + machine.Key, confirm, RunOn: machine.Name));
            // Optional: show the provider can make the CA's kind of key, not only that it is listed.
            if (canTest)
                lines.Add(Line(machine.Name + testLabel + ", use and delete a test key", "KspTest-" + machine.Key, testCommand, RunOn: machine.Name));
        }

        return lines.Count == 0
            ? null
            : new(machineScoped ? CaPreflight.Setup + " When safe, run the disposable test and retain the creation, signing, verification and cleanup results. For limited slots, nondeletable keys or ML-DSA, document an equivalent device-specific test on the CA step."
                : "On each CA, after you install the provider yourself. RSA can use a CSP. ECDSA uses a KSP. ML-DSA uses the KSP you name only when you mark that it holds ML-DSA keys; otherwise those CAs stay on the Microsoft Software Key Storage Provider and get no line here. "
                + "A Microsoft software provider ships with Windows, so it needs no check. When readiness already saw the provider on a CA, that CA has nothing to confirm. "
                + "With the Microsoft Platform Crypto Provider, Windows always lists the provider, so the check is the TPM itself: readiness reports what it holds (a TPM 2.0 usually holds RSA up to 2048 bits), or the test key line shows it. Foundry does not download a provider. "
                + "The optional -TestKey line creates a machine key of the CA's algorithm in the provider, signs and verifies a test value, and deletes it. An HSM or smart card may ask for a PIN or an operator card. Skip it on a device that cannot delete keys, has few key slots, or already holds a CA key. Windows PowerShell cannot create ML-DSA keys, so ML-DSA CAs get no test line.",
                lines, "Confirm-LabKeyStorageProvider.ps1 -Lab");
    }

    private static string? AlgorithmFor(IReadOnlyDictionary<string, string> answers, string machineKey) =>
        LabKeyStorage.AlgorithmFor(answers, machineKey);

    private static LabCommandSet? HardwareKeyProtection(LabInventoryPlan plan, LabProject project)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        if (CaPreflight.Applies(project) || LabKeyStorage.Choice(answers) != LabKeyStorage.QuasiHardware)
            return null;
        var hierarchies = LabHierarchies.All(answers);
        var classicalHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hierarchies.Where(item => item.IsClassical))
        {
            classicalHosts.Add(h.RootHost);
            classicalHosts.Add(h.IssuingHost);
        }

        var lines = new List<LabCommandLine>();
        foreach (var machine in plan.Machines.Where(m => m.Source == MachineSource.Build && m.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca"))
        {
            var matchesClassical = classicalHosts.Count == 0
                || classicalHosts.Any(h => machine.Key.Contains(h, StringComparison.OrdinalIgnoreCase)
                    || machine.Name.EndsWith("-" + h, StringComparison.OrdinalIgnoreCase)
                    || machine.Key is LabNames.RootCa or LabNames.IssuingCa or LabNames.PolicyCa or LabNames.IssuingCaDr);
            // Skip dedicated ML-DSA secondary CA hosts (e.g. ROOTCA02 / ISSCA02 when Hierarchy 2 is ML-DSA)
            var h2 = hierarchies.FirstOrDefault(h => h.Number == 2);
            if (h2 is { IsMlDsa: true } && (machine.Key == LabNames.RootCa2 || machine.Key == LabNames.IssuingCa2))
                continue;
            var h3 = hierarchies.FirstOrDefault(h => h.Number == 3);
            if (h3 is { IsMlDsa: true } && (machine.Key == LabNames.RootCa3 || machine.Key == LabNames.IssuingCa3))
                continue;
            if (!matchesClassical)
                continue;

            var isOnline = machine.ReadinessRole is "enterprise-ca" or "standalone-ca";
            lines.Add(Line(
                machine.Name,
                "HwProtect-PathA-" + machine.Key,
                ".\\Protect-LabCaKeyInHardware.ps1 -Lab -Mode SmartCardRepairStore -ArchiveFolder " + LabHost.PathArg(LabWorkspace.Folder(project) + "\\ceremony-backup"), RunOn: machine.Name));
            if (isOnline)
            {
                lines.Add(Line(
                    machine.Name,
                    "HwProtect-PathB-" + machine.Key,
                    ".\\Protect-LabCaKeyInHardware.ps1 -Lab -Mode NativeVtpmVerify", RunOn: machine.Name));
            }
        }

        return lines.Count == 0
            ? null
            : new(
                "Run Path A (-Mode SmartCardRepairStore) on each classical CA to archive the ceremony backup offline, move the private key onto a TPM Virtual Smart Card or YubiKey PIV via certutil -repairstore, and purge the software key container. For disposable online Issuing CAs (relying on Offline Root re-issuance instead of PFX key backups), you may use Path B (-Mode NativeVtpmVerify) to verify native Hyper-V vTPM (Microsoft Platform Crypto Provider) readiness. Parallel ML-DSA CAs stay on Microsoft Software KSP.",
                lines,
                "Protect-LabCaKeyInHardware.ps1 -Lab");
    }

    private static LabCommandSet? Ports(LabInventoryPlan plan, LabProject project)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        if (!LabFirewall.NeedsScript(answers))
            return null;
        var deny = LabFirewall.IsDenyInbound(answers);
        var denyOutbound = LabFirewall.IsDenyOutbound(answers);
        var domainFirewall = deny && LabFirewall.HasDomainController(answers);
        var dcStatic = answers.TryGetValue(LabFirewall.QuestionDcRpc, out var dcRpc) && dcRpc == LabFirewall.Static;
        var caStatic = answers.TryGetValue(LabFirewall.QuestionCaRpc, out var caRpc) && caRpc == LabFirewall.Static;
        var child = domainFirewall
            && answers.TryGetValue(DirectoryTarget.QuestionLayout, out var layout)
            && layout == DirectoryTarget.LayoutChild;
        var lines = new List<LabCommandLine>();
        foreach (var machine in plan.Machines.Where(item => item.Source == MachineSource.Build || (domainFirewall && item.Key == LabNames.DomainController)))
        {
            var role = ScriptRole(machine.ReadinessRole);
            if (role is null && domainFirewall && machine.Key == LabNames.DomainController)
                role = "DomainController";
            if (role is null || (machine.Source != MachineSource.Build && role != "DomainController"))
                continue;
            var parts = new List<string> { "-Lab", "-Role " + role };
            if (role == "DomainController" && dcStatic && LabFirewall.HasDomainController(answers) && machine.Source == MachineSource.Build)
                parts.Add("-RpcRange " + LabFirewall.DcRange(answers));
            if (role == "CertificationAuthority" && caStatic)
                parts.Add("-CaPort " + LabFirewall.CaPort(answers));
            if (deny && !(domainFirewall && machine.DomainJoined))
            {
                foreach (var token in FirewallTokens(machine.ReadinessRole, answers))
                    parts.Add("-FirewallPort " + token);
                parts.Add("-FirewallPort TCP:3389");
                parts.Add("-FirewallPort TCP:5985");
                if (denyOutbound)
                    parts.Add("-BlockOutbound");
            }

            if (domainFirewall && role == "DomainController")
            {
                foreach (var spec in FirewallPolicies(plan, answers, machine, child, denyOutbound))
                    parts.Add("-FirewallPolicy \"" + spec + "\"");
            }

            if (parts.Count == 2)
                continue;
            lines.Add(Line(machine.Name, "Ports-" + machine.Key, ".\\Set-LabNetworkPorts.ps1 " + string.Join(" ", parts), RunOn: machine.Name));
        }

        var jumpServer = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.JumpServer && !string.IsNullOrWhiteSpace(machine.KnownAddress));
        var note = domainFirewall
            ? "On each computer named below, elevated. The domain controller command writes one Group Policy per role: the firewall stays on, inbound"
                + (denyOutbound ? " AND outbound are blocked by default" : " is blocked")
                + ", dropped packets and successful connections are logged, and only that role's known lab endpoints are allowed"
                + (jumpServer is not null
                    ? ". Inbound RDP (3389), WinRM/WSMan (5985, 5986), and RSAT/MMC administration on Tier 0 PKI infrastructure are restricted to " + jumpServer.Name + " (" + jumpServer.KnownAddress + ")."
                    : ", including TCP 3389 and TCP 5985.")
                + (denyOutbound ? " Offline Root and Policy CAs remain strictly disconnected with no network adapter." : "")
                + " A computer that is not in the domain still gets local allow rules. A domain controller range applies after you reboot that computer. This script does not reboot it, and it does not turn the firewall off."
            : "On each computer named below, elevated. A domain controller range applies after you reboot that computer. This script does not reboot it, and it does not turn the firewall off.";
        return lines.Count == 0
            ? null
            : new(note, lines, "Set-LabNetworkPorts.ps1 -Lab");
    }

    /// <summary>
    /// One Group Policy for each role whose computers are in the same domain as <paramref name="writer"/>.
    /// A child-domain lab writes the root controller's policy on the root, and every other role on the child controller.
    /// When a Tier 0 PKI jump server is present, RDP/WinRM/RSAT management ports on Tier 0 PKI roles are source-scoped to its IP.
    /// </summary>
    private static IEnumerable<string> FirewallPolicies(
        LabInventoryPlan plan, IReadOnlyDictionary<string, string> answers, LabMachine writer, bool child, bool denyOutbound)
    {
        var selected = plan.Machines
            .Where(machine => machine.DomainJoined && HostName(machine.Name) && InWriterDomain(machine, writer, child))
            .ToList();
        var site = LabDesigner.Has(LabDesigner.ServerTls, answers);
        var jumpIp = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.JumpServer && !string.IsNullOrWhiteSpace(machine.KnownAddress))?.KnownAddress;
        var alertDelivery = LabDesigner.Has(LabDesigner.PkiAlerts, answers) ? LabPkiAlerts.Delivery(answers) : null;
        foreach (var kind in new[] { "ad", "adcs", "crl", "ocsp", "ndes", "cep", "nps", "tls", "jump", "smtp", "remote" })
        {
            var members = selected.Where(machine => PolicyKind(machine.ReadinessRole, site) == kind).ToList();
            var role = members.Count == 0 ? null : PolicyFor(kind);
            if (role is null)
                continue;
            var ports = new List<string>();
            if (kind == "smtp")
            {
                var senders = alertDelivery == LabPkiAlerts.PullPkijmp && jumpIp is not null
                    ? [jumpIp]
                    : plan.Machines.Where(m => m.ReadinessRole == "enterprise-ca" && !string.IsNullOrWhiteSpace(m.KnownAddress)).Select(m => m.KnownAddress!).ToList();
                if (senders.Count > 0)
                {
                    foreach (var ip in senders)
                        ports.Add("TCP:25@" + ip);
                }
                else
                {
                    ports.Add("TCP:25");
                }
            }
            else if (kind is not ("remote" or "jump"))
            {
                ports.AddRange(FirewallTokens(members[0].ReadinessRole, answers));
            }

            var isTier0Infra = kind is "ad" or "adcs" or "crl" or "ocsp" or "ndes" or "cep" or "smtp";
            if (isTier0Infra && jumpIp is not null)
            {
                ports.Add("TCP:3389@" + jumpIp);
                ports.Add("TCP:5985@" + jumpIp);
                ports.Add("TCP:5986@" + jumpIp);
                if (kind != "ad")
                {
                    if (kind != "adcs")
                        ports.Add("TCP:135@" + jumpIp);
                    ports.Add("TCP:445@" + jumpIp);
                    if (kind != "adcs")
                        ports.Add("TCP:" + LabFirewall.DynamicRange + "@" + jumpIp);
                }
            }
            else
            {
                ports.Add("TCP:3389");
                ports.Add("TCP:5985");
            }

            var scoped = kind == "adcs" && denyOutbound && members.Any(m => m.KeyProvider?.Setup?.Connector != null);
            foreach (var group in members.GroupBy(m => scoped ? m.Name : ""))
            {
                var suffix = scoped ? " - " + group.Key : "";
                var spec = role.Value.Policy + suffix + "|" + role.Value.Group + suffix + "|" + role.Value.Link + "|"
                    + string.Join(",", group.Select(machine => machine.Name)) + "|"
                    + string.Join(",", ports);
                if (denyOutbound)
                {
                    var outPorts = OutboundFirewallTokens(kind, plan, answers);
                    if (scoped && group.First() is { Offline: false, KeyProvider.Setup.Connector: { } endpoint }
                        && HardenedDesigner.Endpoint(endpoint) is { } token)
                        outPorts.Add(token);
                    spec += "|" + string.Join(",", outPorts);
                }
                yield return spec;
            }
        }
    }

    /// <summary>
    /// Explicit per-role outbound allowlist endpoints when DefaultOutboundAction is set to Block.
    /// Scopes every rule to known peer IPs in the lab inventory; never grants CAs direct Internet egress
    /// unless the operator explicitly selects DirectDelivery.
    /// </summary>
    private static List<string> OutboundFirewallTokens(string kind, LabInventoryPlan plan, IReadOnlyDictionary<string, string> answers)
    {
        var tokens = new List<string>();
        void AddUnique(string token)
        {
            if (!tokens.Contains(token, StringComparer.OrdinalIgnoreCase))
                tokens.Add(token);
        }

        var dcIps = plan.Machines
            .Where(m => m.ReadinessRole is "domain-controller" or "child-domain-controller" && !string.IsNullOrWhiteSpace(m.KnownAddress))
            .Select(m => m.KnownAddress!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var caIps = plan.Machines
            .Where(m => m.ReadinessRole == "enterprise-ca" && !string.IsNullOrWhiteSpace(m.KnownAddress))
            .Select(m => m.KnownAddress!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var webIps = plan.Machines
            .Where(m => m.ReadinessRole == "publication" && !string.IsNullOrWhiteSpace(m.KnownAddress))
            .Select(m => m.KnownAddress!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ocspIps = plan.Machines
            .Where(m => m.ReadinessRole == "ocsp" && !string.IsNullOrWhiteSpace(m.KnownAddress))
            .Select(m => m.KnownAddress!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var smtpIp = plan.Machines.FirstOrDefault(m => m.Key == LabNames.SmtpRelay && !string.IsNullOrWhiteSpace(m.KnownAddress))?.KnownAddress;
        var hsmIp = plan.Machines.FirstOrDefault(m => m.Key == LabNames.HsmSimulator && !string.IsNullOrWhiteSpace(m.KnownAddress))?.KnownAddress;
        var dcRpc = answers.TryGetValue(LabFirewall.QuestionDcRpc, out var dr) && dr == LabFirewall.Static
            ? LabFirewall.DcRange(answers) : LabFirewall.DynamicRange;
        var caRpc = answers.TryGetValue(LabFirewall.QuestionCaRpc, out var cr) && cr == LabFirewall.Static
            ? LabFirewall.CaPort(answers) : LabFirewall.DynamicRange;
        var hasAlerts = LabDesigner.Has(LabDesigner.PkiAlerts, answers);
        var alertDelivery = hasAlerts ? LabPkiAlerts.Delivery(answers) : null;

        void AddAdClientTo(string dcIp)
        {
            foreach (var p in new[] { "TCP:53", "UDP:53", "TCP:88", "UDP:88", "UDP:123", "TCP:135", "TCP:389", "UDP:389", "TCP:445", "TCP:464", "UDP:464", "TCP:636", "TCP:3268", "TCP:3269", "TCP:" + dcRpc })
                AddUnique(p + "@" + dcIp);
        }

        if (kind == "ad")
        {
            foreach (var ip in dcIps)
                AddAdClientTo(ip);
            foreach (var ip in webIps)
                AddUnique("TCP:80@" + ip);
            foreach (var ip in ocspIps)
                AddUnique("TCP:80@" + ip);
            foreach (var ip in caIps)
            {
                AddUnique("TCP:135@" + ip);
                AddUnique("TCP:" + caRpc + "@" + ip);
            }
            return tokens;
        }

        // Every domain-joined role needs outbound AD/DNS/Kerberos/LDAP/RPC to its lab DC(s).
        foreach (var ip in dcIps)
            AddAdClientTo(ip);

        switch (kind)
        {
            case "adcs":
                foreach (var ip in webIps)
                {
                    AddUnique("TCP:445@" + ip);
                    AddUnique("TCP:80@" + ip);
                }
                foreach (var ip in ocspIps)
                    AddUnique("TCP:80@" + ip);
                if (hsmIp is not null && !plan.Machines.Any(m => m.KeyProvider != null))
                    AddUnique("TCP:" + LabHsm.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "@" + hsmIp);
                if (hasAlerts)
                {
                    if (alertDelivery is LabPkiAlerts.PrivateSmtp or LabPkiAlerts.Smtp2Graph && smtpIp is not null)
                        AddUnique("TCP:25@" + smtpIp);
                    else if (alertDelivery == LabPkiAlerts.DirectDelivery)
                    {
                        AddUnique("TCP:587");
                        AddUnique("TCP:443");
                    }
                    // PullPkijmp intentionally adds ZERO outbound alert rules on Issuing CAs!
                }
                break;

            case "crl":
                // PKIWEB only needs AD/DNS (already added).
                break;

            case "ocsp":
                foreach (var ip in caIps)
                {
                    AddUnique("TCP:135@" + ip);
                    AddUnique("TCP:" + caRpc + "@" + ip);
                }
                foreach (var ip in webIps)
                    AddUnique("TCP:80@" + ip);
                break;

            case "ndes":
            case "cep":
            case "nps":
            case "tls":
            case "remote":
                foreach (var ip in caIps)
                {
                    AddUnique("TCP:135@" + ip);
                    AddUnique("TCP:" + caRpc + "@" + ip);
                }
                foreach (var ip in webIps)
                    AddUnique("TCP:80@" + ip);
                foreach (var ip in ocspIps)
                    AddUnique("TCP:80@" + ip);
                break;

            case "jump":
                var tier0Targets = plan.Machines
                    .Where(m => m.DomainJoined && !m.Offline && m.Key != LabNames.JumpServer && !string.IsNullOrWhiteSpace(m.KnownAddress))
                    .Select(m => m.KnownAddress!).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var ip in tier0Targets)
                {
                    AddUnique("TCP:3389@" + ip);
                    AddUnique("TCP:5985@" + ip);
                    AddUnique("TCP:5986@" + ip);
                    AddUnique("TCP:135@" + ip);
                    AddUnique("TCP:445@" + ip);
                }
                foreach (var ip in caIps)
                    AddUnique("TCP:" + caRpc + "@" + ip);
                foreach (var ip in webIps)
                    AddUnique("TCP:80@" + ip);
                foreach (var ip in ocspIps)
                    AddUnique("TCP:80@" + ip);
                // Pull-based monitoring sends alerts from PKIJMP01 strictly to SMTP01 (never direct Internet egress).
                if (hasAlerts && alertDelivery == LabPkiAlerts.PullPkijmp && smtpIp is not null)
                    AddUnique("TCP:25@" + smtpIp);
                break;

            case "smtp":
                // Only SMTP2Graph requires outbound HTTPS 443 from SMTP01 (centralized egress boundary for Microsoft Graph).
                if (hasAlerts && alertDelivery == LabPkiAlerts.Smtp2Graph)
                    AddUnique("TCP:443");
                break;
        }

        return tokens;
    }

    private static bool InWriterDomain(LabMachine machine, LabMachine writer, bool child)
    {
        if (!child)
            return true;
        return (writer.Key == LabNames.DomainController) == (machine.Key == LabNames.DomainController);
    }

    private static bool HostName(string name) =>
        name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    /// <summary>The firewall policy a role belongs to. The member server has its own while it hosts the IIS site.</summary>
    private static string? PolicyKind(string? readiness, bool site) => readiness switch
    {
        "member" when site => "tls",
        "nps" => "nps",
        "domain-controller" or "child-domain-controller" => "ad",
        "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca" => "adcs",
        "publication" => "crl",
        "ocsp" => "ocsp",
        "ndes" => "ndes",
        "enrollment" => "cep",
        "jump-server" => "jump",
        "smtp-relay" => "smtp",
        "member" or "client" or "dns" => "remote",
        _ => null
    };

    private static (string Policy, string Group, string Link)? PolicyFor(string kind) => kind switch
    {
        "ad" => ("AD - Firewall Domain Controllers", "Lab Firewall Domain Controllers", "DomainControllers"),
        "adcs" => ("PKI - Firewall Certification Authority", "Lab Firewall Certification Authority", "Domain"),
        "crl" => ("PKI - Firewall Web", "Lab Firewall Web", "Domain"),
        "ocsp" => ("PKI - Firewall OCSP", "Lab Firewall OCSP", "Domain"),
        "ndes" => ("PKI - Firewall NDES", "Lab Firewall NDES", "Domain"),
        "cep" => ("PKI - Firewall Enrollment", "Lab Firewall Enrollment", "Domain"),
        "nps" => ("NET - Firewall NPS and VPN", "Lab Firewall NPS and VPN", "Domain"),
        "tls" => ("PKI - Firewall TLS Site", "Lab Firewall TLS Site", "Domain"),
        "jump" => ("PKI - Firewall Tier 0 Jump Server", "Lab Firewall Tier 0 Jump Server", "Domain"),
        "smtp" => ("PKI - Firewall SMTP Relay", "Lab Firewall SMTP Relay", "Domain"),
        "remote" => ("AD - Firewall Clients and members", "Lab Firewall Clients and members", "Domain"),
        _ => null
    };

    private static string? ScriptRole(string? readiness) => readiness switch
    {
        "domain-controller" or "child-domain-controller" => "DomainController",
        "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca" => "CertificationAuthority",
        "publication" or "ocsp" or "ndes" or "enrollment" or "nps" or "jump-server" or "smtp-relay" or "member" or "client" or "dns" => "Server",
        _ => null
    };

    private static IEnumerable<string> FirewallTokens(string? readiness, IReadOnlyDictionary<string, string> answers)
    {
        var groups = LabFirewall.Groups(answers);
        IEnumerable<LabPort> ports = readiness switch
        {
            "domain-controller" or "child-domain-controller" => groups.Where(group => group.Id == "ad").SelectMany(group => group.Ports),
            "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca" => groups.Where(group => group.Id == "adcs").SelectMany(group => group.Ports),
            "publication" => groups.Where(group => group.Id == "crl").SelectMany(group => group.Ports),
            "ocsp" => groups.Where(group => group.Id == "ocsp").SelectMany(group => group.Ports),
            "ndes" => groups.Where(group => group.Id == "ndes").SelectMany(group => group.Ports),
            "enrollment" => groups.Where(group => group.Id == "cep").SelectMany(group => group.Ports),
            "nps" => groups.Where(group => group.Id == "nps").SelectMany(group => group.Ports),
            // Only while the member server hosts the IIS site: the group is there only then.
            "member" => groups.Where(group => group.Id == "tls").SelectMany(group => group.Ports),
            _ => []
        };
        foreach (var port in ports)
            yield return port.Protocol + ":" + port.Port;
    }

    /// <summary>The issuing CA that sign-in, OCSP, NDES and CEP use. An extra classical CA when the primary is ML-DSA.</summary>
    private static LabMachine? SigningCa(LabInventoryPlan plan, LabProject project)
    {
        var signing = LabHierarchies.Signing(project);
        if (signing is { Number: > 1 })
            return plan.Machines.FirstOrDefault(machine => machine.Key == signing.IssuingKey && machine.Source == MachineSource.Build);
        return plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "enterprise-ca" && machine.Source == MachineSource.Build);
    }

    /// <summary>The ECDSA issuing CA when the design has one, otherwise the signing CA. Server TLS approves there.</summary>
    private static LabMachine? WebCa(LabInventoryPlan plan, LabProject project)
    {
        var ecc = LabHierarchies.Ecdsa(project);
        if (ecc is not null)
        {
            var machine = plan.Machines.FirstOrDefault(item => item.Key == ecc.IssuingKey && item.Source == MachineSource.Build);
            if (machine is not null)
                return machine;
        }

        return SigningCa(plan, project);
    }

    private static string? CaConfig(LabInventoryPlan plan, string? domain, LabProject project) =>
        ConfigFor(plan, domain, project, SigningCa(plan, project));

    private static LabCommandSet? AutoBackup(LabInventoryPlan plan, LabProject project)
    {
        var dc = plan.Machines.FirstOrDefault(m => m.Key == LabNames.DomainController && m.Source == MachineSource.Build);
        var cas = plan.Machines.Where(m => m.ReadinessRole == "enterprise-ca" && m.Source == MachineSource.Build).ToList();
        if (cas.Count == 0)
            return null;
        var folder = LabWorkspace.Folder(project);
        var caNames = string.Join(",", cas.Select(m => m.Name));
        var lines = new List<LabCommandLine>();
        if (dc is not null)
        {
            lines.Add(Line(project, dc.Name + " (create gMSA)", "AutoBackup-gmsa",
                ".\\New-LabAutomatedCaBackup.ps1 -Lab -SetupGmsa -GmsaName gMSA-PkiBackup -AllowedCaServer " + caNames,
                "Creates the KDS Root Key (if absent) and gMSA-PkiBackup$ for your online issuing CAs only.", RunOn: dc.Name));
        }

        foreach (var ca in cas)
        {
            lines.Add(Line(project, ca.Name + " (register nightly task)", "AutoBackup-" + ca.Key,
                ".\\New-LabAutomatedCaBackup.ps1 -Lab -RegisterTask -GmsaName gMSA-PkiBackup -BackupRoot " + LabHost.PathArg(folder + "\\Backups\\Daily") + " -RetentionDays 14",
                "Installs the gMSA and registers ADCS-Automated-DB-Backup (certutil -backupDB + registry export; never stores CA private key passwords).", RunOn: ca.Name));
        }

        return new(
            "Creates a gMSA on the Domain Controller and registers a nightly CA DB + registry backup Scheduled Task on each online Issuing CA. Private key backup passwords remain manual.",
            lines,
            "New-LabAutomatedCaBackup.ps1 -Lab");
    }

    private static LabCommandSet? CrlAutomation(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var cas = plan.Machines.Where(m => m.ReadinessRole == "enterprise-ca" && m.Source == MachineSource.Build).ToList();
        var webs = plan.Machines.Where(m => m.ReadinessRole == "publication" && m.Source == MachineSource.Build).ToList();
        if (cas.Count == 0 || webs.Count == 0)
            return null;
        var suffix = string.IsNullOrWhiteSpace(domain) ? "" : "." + domain.Trim();
        var shares = string.Join(",", webs.Select(w => "\\\\" + w.Name + suffix + "\\PKI"));
        var httpBase = LabUrls.Http(project);
        var lines = new List<LabCommandLine>();
        foreach (var ca in cas)
        {
            lines.Add(Line(project, ca.Name + " (resilient CRL schedule & Robocopy sync)", "CrlAuto-" + ca.Key,
                ".\\New-LabCrlPublishingTask.ps1 -Lab -PublishShare " + shares + " -HttpBaseUrl " + httpBase,
                "Sets 7-day Base CRL (24h overlap) + 1-day Delta CRL (12h overlap), writes crl-signing-schedule.txt, and registers CertSvc Event 64/65/72 + hourly Robocopy mirroring.", RunOn: ca.Name));
        }

        return new(
            "Applies Microsoft Practical PKI Part 2 Base/Delta CRL intervals and registers an Event-driven + hourly Robocopy Scheduled Task mirroring CertEnroll to every PKI web share.",
            lines,
            "New-LabCrlPublishingTask.ps1 -Lab");
    }

    private static LabCommandSet? PkiAlerts(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        var delivery = LabPkiAlerts.Option(answers);
        var smtp = plan.Machines.FirstOrDefault(m => m.Key == LabNames.SmtpRelay && m.Source == MachineSource.Build);
        var jump = plan.Machines.FirstOrDefault(m => m.Key == LabNames.JumpServer && m.Source == MachineSource.Build);
        var cas = plan.Machines.Where(m => m.ReadinessRole == "enterprise-ca" && m.Source == MachineSource.Build).ToList();
        if (cas.Count == 0)
            return null;
        if (delivery.NeedsSmtpHost && smtp is null)
            return null;

        var suffix = string.IsNullOrWhiteSpace(domain) ? "" : "." + domain.Trim();
        var mailDomain = string.IsNullOrWhiteSpace(domain) ? "lab.local" : domain.Trim();
        var caIps = string.Join(",", cas.Select(c => c.KnownAddress).Where(a => !string.IsNullOrWhiteSpace(a)));
        if (string.IsNullOrWhiteSpace(caIps))
            caIps = "127.0.0.1";
        var smtpHost = smtp is not null ? smtp.Name + suffix : "smtp.example.com";
        var httpBase = LabUrls.Http(project);
        var lines = new List<LabCommandLine>();

        if (delivery.Id == LabPkiAlerts.PullPkijmp)
        {
            var monitorHost = jump ?? cas[0];
            var caConfigs = string.Join(",", cas.Select(c =>
            {
                var cfg = ConfigFor(plan, domain, project, c) ?? (c.Name + suffix + "\\" + c.Name);
                return "\"" + cfg + "\"";
            }));

            // Each Online Responder is read too: a configuration that is not Working, a signing certificate that has not renewed,
            // or one that does not check issued serial numbers.
            var responders = plan.Machines.Where(m => m.ReadinessRole == "ocsp" && m.Source == MachineSource.Build).Select(m => m.Name + suffix).ToList();
            var responderArg = responders.Count == 0 ? "" : " -TargetOcspResponder " + string.Join(",", responders);
            lines.Add(Line(project, monitorHost.Name + " (monitor PKI health and CRLs, to a local log)", "PkiAlerts-pull",
                ".\\New-LabPkiAlerting.ps1 -Lab -Mode PullMonitor -TargetCaConfig " + caConfigs + responderArg + " -HttpBaseUrl " + httpBase + " -LocalOnly",
                "Runs centrally on " + monitorHost.Name + " over read-only RPC/HTTP with NO extra SMTP01 VM (zero outbound alerting rules on Issuing CAs)."
                + (responders.Count == 0 ? "" : " To read " + string.Join(" and ", responders) + ", give " + monitorHost.Name + "$ Read in Online Responder Management, Responder Properties, Security; until then the alert says it could not read them.")
                + " Logs findings to pki-alerts.log and Windows Application Event Log (Source: PKI-Foundry-Alerts). To forward email internally, replace -LocalOnly with: -SmtpServer <internal-relay.corp.local> -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain + ".", RunOn: monitorHost.Name));
            lines.Add(Line(project, monitorHost.Name + " (verify: run pull-based test alert)", "PkiAlerts-test",
                ".\\New-LabPkiAlerting.ps1 -Lab -Mode PullMonitor -LocalOnly -SendTestAlert",
                "Writes a live test alert to pki-alerts.log and Event Viewer (Application → PKI-Foundry-Alerts) on " + monitorHost.Name + ". " + LabPkiAlerts.PkijmpOutboundDisclaimer, RunOn: monitorHost.Name));

            return new(
                "Pull-Based Monitoring on " + monitorHost.Name + " (default, with no extra VM). Queries online Issuing CAs remotely over read-only RPC/HTTP so individual CAs need zero outbound alerting egress. " + LabPkiAlerts.PkijmpOutboundDisclaimer,
                lines,
                "New-LabPkiAlerting.ps1 -Lab");
        }

        if (delivery.Id == LabPkiAlerts.Smtp2Graph)
        {
            lines.Add(Line(project, smtp!.Name + " (prepare optional SMTP2Graph relay boundary)", "Smtp2Graph-setup",
                ".\\New-LabSmtp2GraphRelay.ps1 -Lab -AllowedClientIp " + caIps + " -SenderMailbox pki-alerts@" + mailDomain,
                "Optional third-party SMTP2Graph (" + LabPkiAlerts.Smtp2GraphRepoUrl + ") helper: restricts inbound TCP 25 to CA IPs (" + caIps + "), opens outbound HTTPS 443 ONLY on " + smtp.Name + ", and stores the Entra ID client secret via DPAPI (never in plaintext).", RunOn: smtp!.Name));
            foreach (var ca in cas)
            {
                lines.Add(Line(project, ca.Name + " (register alerts → SMTP2Graph relay)", "PkiAlerts-" + ca.Key,
                    ".\\New-LabPkiAlerting.ps1 -Lab -Mode PushSmtp -SmtpServer " + smtpHost + " -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain,
                    "Sends internal TCP 25 alerts strictly to " + smtpHost + " so " + ca.Name + " needs zero direct Internet egress or OAuth2 secrets.", RunOn: ca.Name));
            }
            lines.Add(Line(project, cas[0].Name + " (verify: send test alert through SMTP2Graph)", "PkiAlerts-test",
                ".\\New-LabPkiAlerting.ps1 -Lab -Mode PushSmtp -SmtpServer " + smtpHost + " -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain + " -SendTestAlert",
                "Sends a live test alert through " + smtpHost + " to confirm end-to-end Microsoft Graph delivery.", RunOn: cas[0].Name));

            return new(
                "Centralized SMTP2Graph Relay on " + smtp.Name + " (" + LabPkiAlerts.Smtp2GraphRepoUrl + "). Only " + smtp.Name + " holds DPAPI-protected OAuth2 credentials and outbound HTTPS 443; Issuing CAs stay restricted to internal TCP 25.",
                lines,
                "New-LabPkiAlerting.ps1 -Lab");
        }

        if (delivery.Id == LabPkiAlerts.DirectDelivery)
        {
            var workDir = LabWorkspace.Folder(project);
            var credFile = workDir.TrimEnd('\\') + "\\smtp-cred.xml";
            foreach (var ca in cas)
            {
                lines.Add(Line(project, ca.Name + " (save the SMTP credential with DPAPI)", "PkiAlerts-cred-" + ca.Key,
                    "Get-Credential | Export-Clixml -Path '" + credFile + "'",
                    "Encrypts SMTP AUTH credentials locally on " + ca.Name + " using Windows DPAPI so no password is ever written into generated scripts.", RunOn: ca.Name));
                lines.Add(Line(project, ca.Name + " (register alerts sent from the CA)", "PkiAlerts-" + ca.Key,
                    ".\\New-LabPkiAlerting.ps1 -Lab -Mode DirectSmtp -SmtpServer smtp.example.com -SmtpPort 587 -UseSsl -CredentialPath '" + credFile + "' -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain,
                    "TIER 0 WARNING: Direct delivery requires outbound TCP 587/443 from " + ca.Name + ". Replace smtp.example.com with your provider endpoint, or switch to a centralized relay.", RunOn: ca.Name));
            }
            lines.Add(Line(project, cas[0].Name + " (verify: send direct test alert)", "PkiAlerts-test",
                ".\\New-LabPkiAlerting.ps1 -Lab -Mode DirectSmtp -SmtpServer smtp.example.com -SmtpPort 587 -UseSsl -CredentialPath '" + credFile + "' -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain + " -SendTestAlert",
                "Sends a live STARTTLS test alert directly from " + cas[0].Name + ".", RunOn: cas[0].Name));

            return new(
                "Direct Delivery from each online Issuing CA (STARTTLS/587 with DPAPI-encrypted credentials). Warning: direct CA outbound egress weakens Tier 0 isolation; prefer SMTP01 or Pull-Based Monitoring on PKIJMP01.",
                lines,
                "New-LabPkiAlerting.ps1 -Lab");
        }

        // Default: Private / Traditional SMTP Relay on SMTP01
        lines.Add(Line(project, smtp!.Name + " (deploy private IP-restricted SMTP relay)", "SmtpRelay-setup",
            ".\\New-LabSmtpRelay.ps1 -Lab -AllowedClientIp " + caIps,
            "Starts a private TCP 25 capture relay on " + smtp.Name + " that accepts mail only from the issuing CAs (" + caIps + "). Captured emails appear in SmtpDrop. (Legacy IIS 6.0 SMTP was removed in Windows Server 2025.)", RunOn: smtp!.Name));

        foreach (var ca in cas)
        {
            lines.Add(Line(project, ca.Name + " (register pending-approval & CRL expiry alerts)", "PkiAlerts-" + ca.Key,
                ".\\New-LabPkiAlerting.ps1 -Lab -SmtpServer " + smtpHost + " -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain,
                "Registers hourly ADCS-PKI-Health-Alerts Scheduled Task checking pending approval requests, Issuing/Root CRL expiry, and CA cert expiry.", RunOn: ca.Name));
        }

        var primaryCa = cas[0];
        lines.Add(Line(project, primaryCa.Name + " (verify: send test alert)", "PkiAlerts-test",
            ".\\New-LabPkiAlerting.ps1 -Lab -SmtpServer " + smtpHost + " -FromAddress pki-alerts@" + mailDomain + " -ToAddress pki-admins@" + mailDomain + " -SendTestAlert",
            "Sends a live test alert to " + smtpHost + ". Look for the .eml file in SmtpDrop on " + smtp.Name + ".", RunOn: primaryCa.Name));

        return new(
            "Deploys an IP-restricted private lab SMTP capture relay on " + smtp.Name + " and configures hourly pending-approval & CRL-expiration alerting on each online Issuing CA. " + LabPkiAlerts.LegacyIisSmtpNote,
            lines,
            "New-LabPkiAlerting.ps1 -Lab");
    }

    private static LabCommandSet? DisasterResiliency(LabInventoryPlan plan, string? domain, LabProject project)
    {
        var siteACa = SigningCa(plan, project);
        var siteBCa = plan.Machines.FirstOrDefault(m => m.Key == LabNames.IssuingCaDr && m.Source == MachineSource.Build);
        var siteAWeb = plan.Machines.FirstOrDefault(m => m.Key == LabNames.PkiWeb && m.Source == MachineSource.Build);
        var siteBWeb = plan.Machines.FirstOrDefault(m => m.Key == LabNames.PkiWebDr && m.Source == MachineSource.Build);
        if (siteACa is null || siteBCa is null || siteAWeb is null || siteBWeb is null)
            return null;
        var suffix = string.IsNullOrWhiteSpace(domain) ? "" : "." + domain.Trim();
        var siteAOcsp = plan.Machines.FirstOrDefault(m => m.Key == LabNames.Ocsp && m.Source == MachineSource.Build);
        var siteBOcsp = plan.Machines.FirstOrDefault(m => m.Key == LabNames.OcspDr && m.Source == MachineSource.Build);
        var runner = plan.Machines.FirstOrDefault(m => m.Key == LabNames.Member && m.Source == MachineSource.Build)
            ?? plan.Machines.FirstOrDefault(m => m.Key == LabNames.JumpServer && m.Source == MachineSource.Build)
            ?? siteACa;
        var siteAConfig = ConfigFor(plan, domain, project, siteACa) ?? (siteACa.Name + suffix + "\\" + LabCaNames.Issuing(project));
        var siteBConfig = siteBCa.Name + suffix + "\\" + LabCaNames.Issuing(project) + " Site B";
        var templateName = LabTemplates.MachineName(project);
        var pkiHost = Uri.TryCreate(LabUrls.Http(project), UriKind.Absolute, out var uri) ? uri.Host : ("pki" + suffix);

        var cmd = ".\\Test-LabDisasterResiliency.ps1 -Lab"
            + " -SiteACaConfig \"" + siteAConfig + "\""
            + " -SiteBCaConfig \"" + siteBConfig + "\""
            + " -TemplateName \"" + templateName + "\""
            + " -SiteAWebHost " + siteAWeb.Name + suffix
            + " -SiteBWebHost " + siteBWeb.Name + suffix
            + " -PkiDnsHost " + pkiHost;
        if (siteAOcsp is not null && siteBOcsp is not null)
            cmd += " -SiteAOcspHost " + siteAOcsp.Name + suffix + " -SiteBOcspHost " + siteBOcsp.Name + suffix;

        var lines = new List<LabCommandLine>
        {
            Line(project, runner.Name + " (A/B common-template issuance & HTTP CRL/OCSP failover test)", "DrTest-run", cmd,
                "Tests DNS round-robin for " + pkiHost + ", HTTP /pki availability on both " + siteAWeb.Name + " and " + siteBWeb.Name
                    + ", and enrolls from '" + templateName + "' against BOTH Site A (" + siteACa.Name + ") and Site B (" + siteBCa.Name + ").", RunOn: runner.Name)
        };

        return new(
            "After standing up Site B (" + siteBCa.Name + ", " + siteBWeb.Name + (siteBOcsp is not null ? ", " + siteBOcsp.Name : "") + ") under the shared Offline Root CA, publishing '" + templateName + "' on both CAs, and adding Site B A-records for " + pkiHost + ", run this A/B resiliency test on " + runner.Name + ".",
            lines,
            "Test-LabDisasterResiliency.ps1 -Lab");
    }

    private static string? ConfigFor(LabInventoryPlan plan, string? domain, LabProject project, LabMachine? ca)
    {
        if (ca is null)
            return null;
        var number = ca.Key == LabNames.IssuingCa ? 1
            : ca.Key.StartsWith("issuing-ca-", StringComparison.Ordinal) && int.TryParse(ca.Key["issuing-ca-".Length..], out var parsed) ? parsed
            : 0;
        var name = number > 0 ? LabCaNames.Issuing(project, number) : LabCaNames.Root(project);
        var host = string.IsNullOrWhiteSpace(domain) ? ca.Name : ca.Name + "." + domain.Trim();
        return host + "\\" + name;
    }
}
