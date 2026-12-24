namespace PkiFoundryAdcs.Domain;

public enum GuideKind { Run, Check, Collection, Transfer, Support, Instruction, Input, Restart }

/// <summary>Run location is independent of the machine being changed. Never derive a path from the UI label.</summary>
public sealed record GuideAction(string Destination, string Operation, GuideKind Kind = GuideKind.Run,
    string? Affects = null, bool Optional = false)
{
    public string? Input => Operation switch
    {
        "Approve-TestRequest" or "Install-TestCertificate" or "Approve-WebCertificate" or "Set-WebCertificate"
            or "Approve-KRARequest" or "Install-KRA" => "Enter the request ID from the preceding request on this CA.",
        "Install-HsmSimulator" or "Connect-HsmProvider" => "Supply the verified SecurityServer installer path.",
        "Restore-CA" => "Select the folder created by the backup on this CA.",
        "Test-InstallationMedia" when Destination == "SOURCE" => "Enter the ISO path and compare its SHA-256 with the publisher’s checksum.",
        "Set-UsbPassthrough" => "Enter the device VID:PID when prompted. Verify the device in Device Manager.",
        "Set-TransferLabel" => "Skip if already labeled PKITRANSFER. Otherwise verify the USB drive and its letter before relabeling.",
        "New-ServerBuilder" or "New-DesktopBuilder" or "New-ClientBuilder" => "Supply the verified installation ISO path.",
        _ => null
    };

    public bool AsTestUser => Operation is "Request-SmartCardCertificate" or "Request-ArchiveCertificate" or "Connect-TestVPN";

    public string Status => (Optional ? "Optional · " : "") + (Kind switch
    {
        GuideKind.Check => "Read-only",
        GuideKind.Collection => "Collects evidence",
        GuideKind.Support => "Supporting file",
        GuideKind.Instruction => "Manual step",
        GuideKind.Input => "Input required",
        GuideKind.Transfer => "Transfer",
        GuideKind.Restart => "Restarts computer",
        _ => "Deployment"
    });
}

/// <summary>Original bytes are preserved, including the encoding and any signature.</summary>
public sealed record GuideSupport(string FileName, byte[] Bytes, string WorkFolder, IReadOnlyList<string> Destinations, string? ReceiveOn = null);

public static class GuideActions
{
    public static string Destination(LabMachine machine) =>
        (machine.Offline ? "OFFLINE-" : "SERVER-") + LabGuideExport.Segment(machine.Name);

    public static GuideAction On(LabMachine machine, string operation, GuideKind kind = GuideKind.Run, bool optional = false) =>
        new(Destination(machine), operation, kind, machine.Name, optional);

    public static GuideAction Host(string operation, GuideKind kind = GuideKind.Run, string? affects = null, bool optional = false) =>
        new("HOST", operation, kind, affects, optional);

    public static GuideAction Console(LabMachine machine) => Host("Open-Console", GuideKind.Instruction, machine.Name);
    public static GuideAction Create(LabMachine machine) => Host("New-" + machine.Name, affects: machine.Name);
    public static GuideAction Guest(LabMachine machine, bool check = false) =>
        new("GUEST-" + machine.Name, check ? "Test-MLDSA" : machine.Address is null ? "Set-ComputerName" : "Set-NetworkAndComputerName",
            check ? GuideKind.Check : GuideKind.Restart, machine.Name);

    public static GuideAction Support(params string[] destinations) =>
        new(string.Join(", ", destinations), "Stage-Support", GuideKind.Support);

    public static GuideAction Exchange(LabMachine machine, bool export, IReadOnlyList<string>? files = null) =>
        On(machine, files is { Count: 0 } ? "Disconnect-TransferDisk"
            : files?.Any(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) == true ? "Export-Readiness"
            : export ? (machine.Offline ? "Export-CAResponse" : "Export-CARequest")
            : "Import-TransferFiles", GuideKind.Transfer);

    public static string ModuleName(string id) => id switch
    {
        "lab-ad-baseline" => "Tier0Baseline",
        "lab-pki-web" => "Publication",
        "lab-online-responder" => "OCSP",
        "lab-online-responder-pqc" => "OCSP-ML-DSA",
        "lab-certificate-templates" => "CertificateTemplates",
        "lab-templates-2" => "CertificateTemplates-2",
        "lab-templates-3" => "CertificateTemplates-3",
        "lab-server-tls" => "ServerTLS",
        "lab-kdc-check" => "DomainControllerCertificates",
        "lab-ndes" => "NDES",
        "lab-cep-ces" => "Enrollment",
        "lab-nps" => "NPS",
        "lab-pqc-test" => "PostQuantumCertificates",
        _ => string.Concat(id.Split('-').Where(part => part.Length > 0 && part != "lab")
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]))
    };

    public static IEnumerable<LabMachine> VerifyTargets(string module, IReadOnlyList<LabMachine> targets) => module switch
    {
        "lab-ndes" => targets.Where(m => m.Key == LabNames.Ndes),
        "lab-auto-backup" or "lab-crl-automation" => targets.Where(m => m.ReadinessRole == "enterprise-ca"),
        _ => []
    };

    public static bool Verification(string id) => id is "Templates-sign" or "Tls-rdp" or "Tls-verify-web" or "Tls-verify-rdp"
        or "MlDsaTest-sign" or "Exercise-roles-verify" or "PkiAlerts-test" or "Archive-check" or "Nps-check";

    public static GuideAction Module(string moduleId, LabMachine? machine, string commandId, bool verify)
    {
        var operation = commandId switch
        {
            "PkiWebAlias" or "OcspAlias" or "OcspPqcAlias" => "New-DnsAlias",
            "Templates-sign" or "MlDsaTest-sign" => "Test-CodeSigning",
            "Tls-verify-rdp" => "Test-RdpCertificate",
            "Tls-verify-web" => "Test-WebCertificate",
            "Tls-rdp" => "Test-RdpCertificate",
            "Tls-policy" => "Set-TlsPolicy",
            "Tls-request" => "New-WebCertificateRequest",
            "Tls-approve" => "Approve-WebCertificate",
            "Tls-bind" => "Set-WebCertificate",
            "Tls-rdp-enroll" => "Enable-RemoteDesktop",
            "Nps-client" => "Connect-TestVPN",
            "Archive-user" => "New-ArchiveTestUser",
            "Archive-kra" => "New-KRARequest",
            "Archive-approve" => "Approve-KRARequest",
            "Archive-install" => "Install-KRA",
            "Archive-enroll" => "Request-ArchiveCertificate",
            "Archive-recover" => "Restore-ArchivedKey",
            "Exercise-backup" => "Backup-CA",
            "Exercise-restore" => "Restore-CA",
            "Exercise-ndes-gmsa" or "AutoBackup-gmsa" => "New-ManagedServiceAccount",
            "SmtpRelay-setup" => "Install-SmtpRelay",
            "Smtp2Graph-setup" => "Install-Smtp2GraphRelay",
            _ when commandId.StartsWith("Hsm-local-") => "Install-HsmSimulator",
            "Hsm-install" => "Install-HsmSimulator",
            _ when commandId.StartsWith("Hsm-connect-") => "Connect-HsmProvider",
            _ when commandId.StartsWith("Smartcard-create-") => "New-VirtualSmartCard",
            _ when commandId.StartsWith("Smartcard-enroll-") => "Request-SmartCardCertificate",
            _ when commandId.StartsWith("KspTest-") => "Test-KeyGeneration",
            _ when commandId.StartsWith("PkiAlerts-cred-") => "Set-AlertCredential",
            _ when commandId.StartsWith("OcspFor-") || commandId.StartsWith("OcspPqcFor-") => "Configure-OnlineResponder",
            _ when commandId.StartsWith("OcspSerials-", StringComparison.Ordinal) => "Export-OCSPSerials",
            _ when commandId.StartsWith("PublishingFor-", StringComparison.Ordinal) => "Set-CAPublication",
            _ when verify => "Test-" + ModuleName(moduleId),
            _ when LabCa.IsTemplates(moduleId) => "Publish-CertificateTemplates",
            _ => "Invoke-" + ModuleName(moduleId)
        };
        // Unresolved targets must be confirmed in the guide. Never guess a server from the package title.
        return machine == null ? new("ADMIN", operation, GuideKind.Instruction)
            : On(machine, operation, operation == "Restore-CA" ? GuideKind.Input
                : commandId is "Verify" or "Tls-rdp" or "Archive-check" or "Nps-check" or "Exercise-roles-verify" ? GuideKind.Check : GuideKind.Run);
    }

    public static string PackagePath(string key, string? target, string? family)
    {
        string Name() => LabGuideExport.Segment(target ?? key);
        if (key == "prepare-hyperv") return Path.Combine("01-Environment", "Prepare-HyperVTemplates");
        if (key == "prepare-vmware") return Path.Combine("01-Environment", "Prepare-VMwareTemplates");
        if (key.StartsWith("build-", StringComparison.Ordinal)) return Path.Combine("02-Provisioning", "Build-" + Name());
        if (key.StartsWith("collect-", StringComparison.Ordinal)) return Path.Combine("03-Readiness", "Check-" + Name());
        if (key.StartsWith("join-", StringComparison.Ordinal)) return Path.Combine("04-ActiveDirectory", "Join-" + Name());
        if (key.StartsWith("forest-", StringComparison.Ordinal)) return Path.Combine("04-ActiveDirectory", "Create-Forest-" + Name());
        if (key.StartsWith("child-", StringComparison.Ordinal)) return Path.Combine("04-ActiveDirectory", "Create-ChildDomain-" + Name());
        if (key == "lab-ad-baseline") return Path.Combine("04-ActiveDirectory", ModuleName(key));
        if (family != null) return Path.Combine("05-CertificationAuthorities", LabGuideExport.Segment(family), "Install-" + Name());
        return Path.Combine(key is "lab-kdc-check" or "lab-pqc-test" or "lab-network-ports" ? "07-Validation" : "06-PKIServices",
            LabGuideExport.Segment(ModuleName(key)));
    }
}
