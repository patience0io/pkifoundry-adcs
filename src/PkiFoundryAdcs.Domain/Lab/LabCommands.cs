namespace PkiFoundryAdcs.Domain;

/// <summary>
/// One labeled command in a step's "Commands for your design" card. Command is null for a note. Detail is a short
/// description shown beside the label, such as the machine's role.
/// </summary>
public sealed record LabCommandLine(string Label, string AutomationId, string? Command, string? Detail = null, string? RunOn = null);

/// <summary>The commands for one step, and the text that marks the script's generic example lines they replace.</summary>
public sealed record LabCommandSet(string Note, IReadOnlyList<LabCommandLine> Lines, string GenericMarker);

/// <summary>A further RSA or ECDSA hierarchy's issuing CA, which gets a revocation configuration on the classical Online Responder.</summary>
public sealed record OcspCa(int Number, string IssuingKey, string CaName);

/// <summary>
/// Builds the revocation steps' commands from the design inventory and the directory target. It only formats text.
/// Foundry does not run these commands.
/// </summary>
public static class LabCommands
{
    /// <summary>The CA names the CA scripts' examples use. The person replaces them when theirs differ.</summary>
    public const string IssuingCaName = "Lab Issuing CA";

    public const string RootCaName = "Lab Root CA";

    /// <summary>
    /// The RSA and ECDSA hierarchies after the first, each of which gets its own revocation configuration on the classical
    /// Online Responder. Empty when the first classical hierarchy signs with ML-DSA or there is none.
    /// </summary>
    public static IReadOnlyList<OcspCa> ExtraOcsp(LabProject project)
    {
        var signing = LabHierarchies.Signing(project);
        if (signing is null || signing.IsMlDsa)
            return [];
        return LabHierarchies.All(project)
            .Where(item => item.IsClassical && item.Number != signing.Number)
            .Select(item => new OcspCa(item.Number, item.IssuingKey, LabCaNames.Issuing(project, item.Number)))
            .ToList();
    }

    /// <summary>The HTTP base URL the CAs stamp: the pki alias in the lab domain, or the web server's name without one.</summary>
    public static string PkiBaseUrl(string? domain, string webServer) =>
        string.IsNullOrWhiteSpace(domain) ? "http://" + webServer + "/pki" : "http://pki." + domain.Trim() + "/pki";

    /// <param name="httpBase">The CRL and CA certificate URL from the design. Null uses http://pki.domain/pki.</param>
    /// <param name="ocspUrl">The OCSP URL from the design. Null uses the responder's own name in the domain.</param>
    /// <param name="zones">The lab's DNS zones, for the aliases: the servers' domain and, with a child domain, the forest root.</param>
    public static LabCommandSet? For(string moduleId, LabInventoryPlan plan, string? domain, string? netbios,
        string? httpBase = null, string? ocspUrl = null, IReadOnlyList<string?>? zones = null,
        string? rootCaName = null, string? issuingCaName = null, string? ocspTemplate = null,
        string? signingCaKey = null, int ocspHierarchy = 1, string? workDir = null,
        string? pqcOcspUrl = null, int? pqcOcspHierarchy = null, string? pqcCaKey = null,
        string? pqcCaName = null, string? pqcOcspTemplate = null, bool ocspIsMlDsa = false,
        IReadOnlyList<OcspCa>? extraOcsp = null)
    {
        var suffix = string.IsNullOrWhiteSpace(domain) ? "" : "." + domain.Trim();
        var web = plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "publication");
        var ocsp = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Ocsp)
            ?? plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "ocsp");
        var ocspPqc = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.OcspPqc);
        zones ??= [domain];
        var http = web is null ? null : httpBase ?? PkiBaseUrl(domain, web.Name);
        var ocspAt = ocsp is null ? null : ocspUrl ?? "http://" + ocsp.Name + suffix + "/ocsp";
        var pqcOcspAt = ocspPqc is null ? null : pqcOcspUrl ?? "http://" + ocspPqc.Name + suffix + "/ocsp";
        var workFolder = string.IsNullOrWhiteSpace(workDir) ? LabWorkspace.SystemDriveFolder : LabWorkspace.Normalize(workDir);

        // The three runs that give one CA a revocation configuration on a responder: on the CA, on the responder, on the CA again.
        List<LabCommandLine> ResponderLines(LabMachine ca, string caName, LabMachine responder, string? templateName, bool noHash,
            string prepareId, string installId, string caNote, string responderNote)
        {
            var template = string.IsNullOrWhiteSpace(templateName) ? "" : " -TemplateName \"" + templateName.Replace("\"", "", StringComparison.Ordinal) + "\"";
            var slug = UrlSlug(caName);
            return
            [
                new(ca.Name + " · " + caNote, prepareId,
                    ".\\New-LabOnlineResponder.ps1 -Lab -PrepareCa -ResponderComputer " + responder.Name + template, RunOn: ca.Name),
                new(responder.Name + " · " + responderNote + " (after copying " + slug + ".crt from the PKI web server)", installId,
                    ".\\New-LabOnlineResponder.ps1 -Lab -CaConfig \"" + ca.Name + suffix + "\\" + caName + "\""
                    + " -CaCertificate \"" + workFolder + "\\" + slug + ".crt\""
                    + " -CrlUrl \"" + http + "/" + slug + ".crl\"" + template + (noHash ? " -HashAlgorithm NoHash" : ""), RunOn: responder.Name),
                new(ca.Name + " · right after, so the responder answers good only for serial numbers " + ca.Name + " issued", "OcspSerials-" + ca.Name + "-" + responder.Name,
                    ".\\New-LabOnlineResponder.ps1 -Lab -ExportSerials -ResponderComputer " + responder.Name, RunOn: ca.Name)
            ];
        }

        var onlineCas = plan.Machines
            .Where(machine => machine.Source == MachineSource.Build && !machine.Offline
                && machine.ReadinessRole is "enterprise-ca" or "standalone-ca" or "root-ca")
            .ToList();

        switch (moduleId)
        {
            case "lab-pki-web":
            {
                if (web is null)
                    return null;
                var account = string.IsNullOrWhiteSpace(netbios) ? "LAB" : netbios.Trim();
                var publishers = onlineCas
                    .Where(machine => machine.DomainJoined)
                    .Select(machine => "'" + account + "\\" + machine.Name + "$'")
                    .ToList();
                var folder = LabUrls.VirtualDirectory(http!);
                var lines = new List<LabCommandLine>
                {
                    new(web.Name + " · " + web.Title, "PkiWebFor-" + web.Name,
                        ".\\New-LabPkiWebServer.ps1 -Lab"
                        + (string.Equals(folder, "pki", StringComparison.OrdinalIgnoreCase) ? "" : " -VirtualDirectory " + folder)
                        + (publishers.Count > 0 ? " -PublisherAccount " + string.Join(",", publishers) : ""), RunOn: web.Name)
                };
                if (LabUrls.Alias(http!, web.Name + suffix, zones) is { } alias)
                    lines.Add(new LabCommandLine("DNS alias for " + LabUrls.Host(http!) + ", on a domain controller for " + alias.Zone, "PkiWebAlias", alias.Command));

                return new LabCommandSet(
                    "Run the first line on " + web.Name + " in an elevated Windows PowerShell. Each online CA's computer account can then write into its share.",
                    lines,
                    "New-LabPkiWebServer.ps1 -Lab");
            }
            case LabCa.Publishing or LabCa.Publishing2 or LabCa.Publishing3:
            {
                // Each hierarchy publishes in its own step: a later hierarchy's CA does not exist yet when an earlier one publishes.
                var number = LabCa.Hierarchy(moduleId);
                var issuingKey = number == 1 ? LabNames.IssuingCa : "issuing-ca-" + number;
                var rootKey = number == 1 ? LabNames.RootCa : "root-ca-" + number;
                // Hierarchy 1 keeps every online CA that is not an extra hierarchy. A one-tier root is one of those.
                var cas = (number == 1
                    ? onlineCas.Where(ca => ca.Key is not (LabNames.IssuingCa2 or LabNames.IssuingCa3))
                    : onlineCas.Where(ca => ca.Key == issuingKey)).ToList();
                if (web is null || cas.Count == 0)
                    return null;
                // Classical OCSP answers for the classical signing CA; dedicated PQC OCSP (OCSP02) answers for the ML-DSA hierarchy.
                var extra = extraOcsp?.FirstOrDefault(item => item.Number == number);
                var effectiveOcspUrl = number == ocspHierarchy || extra is not null
                    ? ocspAt
                    : (pqcOcspAt is not null && pqcOcspHierarchy == number ? pqcOcspAt : null);
                var lines = cas
                    .Select(ca => new LabCommandLine(ca.Name + " · " + ca.Title, "PublishingFor-" + ca.Name,
                        ".\\Set-LabCaPublishing.ps1 -Lab -HttpBaseUrl " + http
                        + (ca.DomainJoined ? " -PublishShare \\\\" + web.Name + suffix + "\\PKI" : "")
                        + (effectiveOcspUrl is null ? "" : " -OcspUrl " + effectiveOcspUrl), RunOn: ca.Name))
                    .ToList();
                var offlineRoot = plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "root-ca" && machine.Offline
                    && machine.Key == rootKey);
                if (offlineRoot is not null)
                {
                    lines.Add(new LabCommandLine(
                        (number == 1 ? "The offline root" : offlineRoot.Name) + " stamps the same URL when its script gets -HttpBaseUrl. Copy its .crl and .crt into C:\\PKI on " + web.Name + " each time it publishes a CRL.",
                        "PublishingRootNote",
                        null));
                }

                // A further RSA or ECDSA hierarchy gets its own revocation configuration on the classical responder, once its CA exists.
                var extraCa = extra is null ? null : plan.Machines.FirstOrDefault(machine => machine.Key == extra.IssuingKey);
                if (extra is not null && extraCa is not null && ocsp is not null && ocspAt is not null)
                {
                    lines.AddRange(ResponderLines(extraCa, extra.CaName, ocsp, ocspTemplate, false,
                        "OcspFor-" + extraCa.Name, "OcspFor-" + ocsp.Name + "-" + extraCa.Name,
                        "as an Enterprise Admin, so " + ocsp.Name + " also answers for this hierarchy", "adds a second revocation configuration"));
                    return new LabCommandSet(
                        "Run on each online CA in an elevated Windows PowerShell, right after the CA is installed and before it issues certificates. Then give "
                        + extra.CaName + " its own revocation configuration on " + ocsp.Name + ": one Online Responder answers for several CAs, each with a signing certificate from its own CA.",
                        lines,
                        "Set-LabCaPublishing.ps1 -Lab");
                }

                return new LabCommandSet(
                    "Run on each online CA in an elevated Windows PowerShell, right after the CA is installed and before it issues certificates.",
                    lines,
                    "Set-LabCaPublishing.ps1 -Lab");
            }
            case "lab-online-responder":
            {
                var ca = signingCaKey is null
                    ? plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "enterprise-ca")
                    : plan.Machines.FirstOrDefault(machine => machine.Key == signingCaKey);
                if (ocsp is null || ca is null || web is null)
                    return null;
                // A one-tier lab's enterprise CA is the root. Its script example names it Lab Root CA.
                var caName = ca.Title.Contains("root", StringComparison.OrdinalIgnoreCase)
                    ? (string.IsNullOrWhiteSpace(rootCaName) ? RootCaName : rootCaName)
                    : (string.IsNullOrWhiteSpace(issuingCaName) ? IssuingCaName : issuingCaName);
                var responderLines = ResponderLines(ca, caName, ocsp, ocspTemplate, ocspIsMlDsa,
                    "OcspFor-" + ca.Name, "OcspFor-" + ocsp.Name, "as an Enterprise Admin", "installs the Online Responder");
                if (LabUrls.Alias(ocspAt!, ocsp.Name + suffix, zones) is { } ocspAlias)
                    responderLines.Add(new LabCommandLine("DNS alias for " + LabUrls.Host(ocspAt!) + ", on a domain controller for " + ocspAlias.Zone, "OcspAlias", ocspAlias.Command));
                return new LabCommandSet(
                    "Run each line elevated, on the machine named above it. The CA name is " + caName + (ocspIsMlDsa ? " (ML-DSA OCSP, NoHash)." : "."),
                    responderLines,
                    "New-LabOnlineResponder.ps1 -Lab");
            }
            case "lab-online-responder-pqc":
            {
                var targetCaKey = string.IsNullOrWhiteSpace(pqcCaKey) ? LabNames.IssuingCa2 : pqcCaKey;
                var ca = plan.Machines.FirstOrDefault(machine => machine.Key == targetCaKey);
                if (ocspPqc is null || ca is null || web is null)
                    return null;
                var caName = string.IsNullOrWhiteSpace(pqcCaName) ? IssuingCaName + " 2" : pqcCaName;
                var responderLines = ResponderLines(ca, caName, ocspPqc, pqcOcspTemplate, true,
                    "OcspPqcFor-" + ca.Name, "OcspPqcFor-" + ocspPqc.Name, "as an Enterprise Admin (ML-DSA Issuing CA)", "separate ML-DSA Online Responder");
                if (LabUrls.Alias(pqcOcspAt!, ocspPqc.Name + suffix, zones) is { } pqcAlias)
                    responderLines.Add(new LabCommandLine("DNS alias for " + LabUrls.Host(pqcOcspAt!) + ", on a domain controller for " + pqcAlias.Zone, "OcspPqcAlias", pqcAlias.Command));
                return new LabCommandSet(
                    "Separate Online Responder (" + ocspPqc.Name + ") for " + caName + ". It signs responses with ML-DSA (-HashAlgorithm NoHash). One responder could hold this configuration beside the classical ones; a separate one keeps the preview algorithm away from the responder the other hierarchies rely on.",
                    responderLines,
                    "New-LabOnlineResponder.ps1 -Lab");
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// The Hyper-V script lines for the inventory: servers, then a Windows 11 client with a virtual TPM. The first line
    /// creates the internal switch and gives the host its address. Offline CAs have no network adapter.
    /// </summary>
    /// <param name="host">The person's saved host settings. Null uses example paths to replace.</param>
    public static LabCommandSet? Vms(LabInventoryPlan plan, HyperVHost? host = null)
    {
        var separateJump = LabHost.NeedsSeparateJumpTemplate(plan);
        var servers = plan.ToBuild.Where(machine => !machine.IsClient && (!separateJump || machine.Key != LabNames.JumpServer)).ToList();
        var jump = separateJump ? plan.ToBuild.Where(machine => machine.Key == LabNames.JumpServer).ToList() : [];
        var clients = plan.ToBuild.Where(machine => machine.IsClient).ToList();
        if (servers.Count + jump.Count + clients.Count == 0)
            return null;

        var settings = host ?? LabHost.Suggested(plan);
        var lines = new List<LabCommandLine>();
        if (servers.Count > 0)
        {
            var tpm = servers.Where(machine => machine.NeedsTpm).Select(machine => machine.Name).ToList();
            var label = "Servers: " + string.Join(", ", servers.Select(machine => machine.Name))
                + (tpm.Count > 0 ? ". " + string.Join(", ", tpm) + " require a virtual TPM for CA keys or smart cards. This line adds -TpmVmName." : "");
            lines.Add(new LabCommandLine(label, "VmsFor-servers", VmLine(plan, settings, servers, true)));
        }

        if (jump.Count > 0)
        {
            lines.Add(new LabCommandLine(
                "Tier 0 PKI jump server (Desktop Experience): " + string.Join(", ", jump.Select(machine => machine.Name)) + ". Uses a Desktop Experience template for certsrv.msc, certtmpl.msc, and pkiview.msc while the other Tier 0 servers stay on Server Core.",
                "VmsFor-jump",
                VmLine(plan, settings, jump, servers.Count == 0)));
        }

        if (clients.Count > 0)
        {
            lines.Add(new LabCommandLine(
                "Windows 11 test client: " + string.Join(", ", clients.Select(machine => machine.Name)) + ". Windows 11 needs a virtual TPM, so this line adds -EnableTpm.",
                "VmsFor-clients",
                VmLine(plan, settings, clients, servers.Count == 0 && jump.Count == 0)));
            lines.Add(new LabCommandLine(
                string.Join(", ", clients.Select(machine => machine.Name)) + " · " + LabEnvironment.Win11AccountTitle + " during Windows setup",
                "VmClientAccount", null, LabEnvironment.Win11LocalAccountHyperV));
        }

        var creates = settings.SwitchMode == HyperVHost.CreateSwitch;
        var note = "Run on the Hyper-V host in an elevated Windows PowerShell. "
            + (host is null ? "Replace the templates and folder with yours, or save your host settings above. " : "")
            + "Use a generalized VHDX for template groups. For ISO groups, install Windows in each VM."
            + (creates
                ? " The first line creates the internal switch " + LabNetwork.SwitchName + " if it is not there" + (plan.Subnet is { } subnet ? " and gives the host " + subnet.HostAddress + " on it." : ".")
                : " The VMs join the existing switch " + LabHost.Switch(settings) + ".");

        if (LabHost.Uplink(plan, settings) == LabNetwork.ExternalSwitchPlaceholder)
            note += " Replace " + LabNetwork.ExternalSwitchPlaceholder + " with the name of your external switch.";
        return new LabCommandSet(note, lines, "New-LabHyperVVms.ps1 -Lab");
    }

    /// <summary>The New-LabHyperVVms.ps1 line for some machines. With the internal switch, each line may create it: the script skips what is there.</summary>
    public static string VmLine(LabInventoryPlan plan, HyperVHost host, IReadOnlyList<LabMachine> machines, bool setUpSwitch)
    {
        var clients = machines.Any(machine => machine.IsClient);
        var template = machines.Count > 0
            ? LabHost.TemplateFor(host, machines[0], plan)
            : (clients ? host.ClientTemplate ?? "D:\\Hyper-V\\Templates\\Win11.vhdx" : host.ServerTemplate);
        // VMs that are all offline, such as an offline root CA built on its own, need no switch: without -SwitchName
        // the script removes the adapters, so the line names no switch and no host address.
        var allOffline = machines.All(machine => machine.Offline);
        var iso = machines.Count > 0 ? LabHost.IsoFor(host, machines[0], plan) : null;
        var line = ".\\New-LabHyperVVms.ps1 -Lab " + (iso is not null ? "-IsoPath " + LabHost.Quote(iso) : "-TemplateVhdx " + LabHost.Quote(template));
        if (!allOffline)
        {
            line += " -SwitchName " + LabHost.Quote(LabHost.Switch(host));
            if (setUpSwitch && host.SwitchMode == HyperVHost.CreateSwitch)
                line += " -CreateInternalSwitch" + (plan.Subnet is { } subnet ? " -HostAddress " + subnet.HostAddress + "/" + subnet.PrefixLength : "");
        }

        line += " -VmRoot " + LabHost.Quote(host.VmRoot) + " -VmName " + string.Join(",", machines.Select(machine => machine.Name));
        var offline = machines.Where(machine => machine.Offline).Select(machine => machine.Name).ToList();
        if (offline.Count > 0 && !allOffline)
            line += " -DisconnectedVmName " + string.Join(",", offline);
        var uplink = machines.Where(machine => machine.Uplink).Select(machine => machine.Name).ToList();
        if (uplink.Count > 0 && LabHost.Uplink(plan, host) is { } uplinkSwitch)
            line += " -UplinkSwitchName " + LabHost.Quote(uplinkSwitch) + " -UplinkVmName " + string.Join(",", uplink);
        // Server VMs default to 2 GB startup RAM and 1 vCPU; Windows 11 clients need at least 4 GB and 2 vCPUs.
        var effectiveMem = clients ? Math.Max(4, host.MemoryGb) : host.MemoryGb;
        var effectiveCpu = clients ? Math.Max(2, host.Processors) : host.Processors;
        if (effectiveMem != 2)
            line += " -MemoryStartupBytes " + LabHost.Gb(effectiveMem);
        if (effectiveCpu != 1)
            line += " -ProcessorCount " + effectiveCpu.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // A Windows 11 client line turns the TPM on for every VM on it. A server line names the servers that need one.
        var tpm = machines.Where(machine => machine.NeedsTpm).Select(machine => machine.Name).ToList();
        if (!clients && tpm.Count > 0)
            line += " -TpmVmName " + string.Join(",", tpm);
        // Without a name here the script gives a VM its own disk.
        var shared = machines.Where(machine => machine.SharedDisk).Select(machine => machine.Name).ToList();
        if (iso is null && shared.Count > 0)
            line += " -DifferencingVmName " + string.Join(",", shared);
        if (iso is not null && clients)
            line += " -OsDiskSizeBytes " + LabHost.Gb(LabMedia.ClientDiskGb);
        if (LabWorkspace.UseDataDisk(plan, host))
            line += " -DataDiskSizeBytes " + LabHost.Gb(LabWorkspace.DataDiskGb(host));
        return line + (clients ? " -EnableTpm" : "");
    }

    /// <summary>
    /// A read-only check of the host for one machine. It runs as one block, then prints one table with OK or STOP for
    /// each line and a closing verdict, so a pasted console stays readable. It changes nothing.
    /// </summary>
    public static string HostCheck(LabInventoryPlan plan, HyperVHost host, LabMachine machine)
    {
        var uplink = machine.Uplink ? LabHost.Uplink(plan, host) : null;
        var values = new List<(string Name, string Value)>
        {
            ("vm", machine.Name),
            LabHost.IsoFor(host, machine, plan) is { } iso ? ("iso", iso) : ("template", LabHost.TemplateFor(host, machine, plan)),
            ("vmRoot", host.VmRoot)
        };
        if (!machine.Offline)
            values.Insert(2, ("switch", LabHost.Switch(host)));
        if (uplink is not null)
            values.Add(("uplink", uplink));
        var width = values.Max(value => value.Name.Length);

        var lines = new List<string> { "& {" };
        lines.AddRange(values.Select(value => "    $" + value.Name.PadRight(width) + " = " + LabHost.Quote(value.Value)));
        lines.AddRange(new[]
        {
            "",
            "    $need  = " + (LabHost.IsoFor(host, machine, plan) is not null ? "15GB" : machine.SharedDisk ? "1GB"
                : "1GB + $(if (Test-Path -LiteralPath $template) { (Get-Item -LiteralPath $template).Length } else { 0 })"),
            "    $at    = $vmRoot; while ($at -and -not (Test-Path -LiteralPath $at)) { $at = Split-Path -Parent $at }",
            "    $free  = if ($at) { Get-Volume -FilePath $at -ErrorAction SilentlyContinue | ForEach-Object SizeRemaining }",
            "    $hv    = [bool](Get-Command Get-VM -ErrorAction SilentlyContinue)",
            "    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(544)   # 544: Administrators",
            "    $row   = { param($check, $status) [pscustomobject]@{ Check = $check; Status = $status } }",
            "    $rows  = @(",
            "        & $row 'Running as administrator' $(if ($admin) { 'OK' } else { 'STOP: open PowerShell as an administrator' })",
            "        & $row 'Hyper-V module' $(if ($hv) { 'OK' } else { 'STOP: not on this computer' })",
            LabHost.IsoFor(host, machine, plan) is not null
                ? "        & $row \"ISO $(Split-Path -Leaf $iso)\" $(if (Test-Path -LiteralPath $iso) { 'OK' } else { 'STOP: not found' })"
                : "        & $row \"Template $(Split-Path -Leaf $template)\" $(if (-not (Test-Path -LiteralPath $template)) { 'STOP: not found' } elseif (-not (Get-Item -LiteralPath $template).IsReadOnly) { 'OK, not read-only yet' } else { 'OK' })",
            machine.Offline
                ? "        & $row 'Network' 'OK: none, " + machine.Name + " is offline'"
                : host.SwitchMode == HyperVHost.CreateSwitch
                ? "        & $row \"Switch $switch\" $(if ($hv -and (Get-VMSwitch -Name $switch -ErrorAction SilentlyContinue)) { 'OK: exists' } else { 'OK: Build creates it' })"
                : "        & $row \"Switch $switch\" $(if ($hv -and (Get-VMSwitch -Name $switch -ErrorAction SilentlyContinue)) { 'OK' } else { 'STOP: not found' })"
        });
        if (uplink is not null)
            lines.Add("        & $row \"Second adapter switch $uplink\" $(if ($hv -and (Get-VMSwitch -Name $uplink -ErrorAction SilentlyContinue)) { 'OK' } else { 'STOP: not found' })");
        lines.AddRange(new[]
        {
            "        & $row 'Disk space' $(if ($null -eq $free) { 'CHECK: free space could not be read' } elseif ($free -lt $need) { 'STOP: needs {0:N0} GB, {1:N0} GB is free' -f ($need / 1GB), ($free / 1GB) } else { 'OK: needs {0:N0} GB, {1:N0} GB is free' -f ($need / 1GB), ($free / 1GB) })",
            "        & $row 'VM folder' $(if (Test-Path -LiteralPath $vmRoot) { 'OK: exists' } else { 'OK: Build creates it' })",
            "        & $row \"$vm is new\" $(if ($hv -and (Get-VM -Name $vm -ErrorAction SilentlyContinue)) { \"STOP: a VM named $vm exists\" } elseif (Test-Path -LiteralPath (Join-Path $vmRoot \"$vm\\$vm.vhdx\")) { 'STOP: its disk exists' } else { 'OK' })",
            "    )",
            "",
            "    Write-Host (($rows | Format-Table -AutoSize -Wrap | Out-String).Trim())",
            "    if ($rows.Status -like 'STOP*') { Write-Host 'Stop here. Fix each STOP line before you create the VM.' -ForegroundColor Yellow }",
            "    else { Write-Host 'All OK. Go on to Create the VM.' -ForegroundColor Green }",
            "}"
        });
        return string.Join(NewLine, lines);
    }

    /// <summary>Address commands are several lines, which paste into Windows PowerShell and run in order.</summary>
    private const string NewLine = "\r\n";

    /// <summary>
    /// One line per machine to run in its console after Windows setup: the fixed address, the lab DNS server, and the
    /// computer name. Offline machines are only named. The Hyper-V script names each VM's internal adapter Lab, which
    /// the guest reads through device naming. A VMware clone has a fixed MAC address, which finds its adapter. Any other
    /// machine must have exactly one connected adapter: the lines stop, and change nothing, when there are more.
    /// Outside Hyper-V the lines run as one script block, so a stop also skips the rename and restart.
    /// </summary>

    public static LabCommandSet? Addresses(LabInventoryPlan plan, string? vmBuild, bool initDataDisk = false, string? workDir = null)
    {
        var machines = plan.ToBuild;
        if (machines.Count == 0)
            return null;

        var hyperV = vmBuild == LabEnvironment.HostingHyperV;
        var vmware = vmBuild == LabEnvironment.HostingVmware;
        string Nic(LabMachine machine)
        {
            if (hyperV)
                return "$nic = (Get-NetAdapterAdvancedProperty -RegistryKeyword HyperVNetworkAdapterName | Where-Object DisplayValue -eq '" + LabNetwork.AdapterName + "').Name" + NewLine;
            if (vmware && !machine.IsClient && LabVmware.Mac(machine) is { } mac)
            {
                var expected = LabVmware.GuestMac(mac);
                return "$adapters = @(Get-NetAdapter)" + NewLine
                    + "$matching = @($adapters | Where-Object MacAddress -eq '" + expected + "')" + NewLine
                    + "if ($matching.Count -ne 1) {" + NewLine
                    + "    $actual = if ($adapters.Count) { ($adapters | ForEach-Object { $_.Name + ' ' + $_.MacAddress }) -join ', ' } else { 'none' }" + NewLine
                    + "    throw ('Expected one adapter with MAC " + expected + " on " + machine.Name + ". Found: ' + $actual"
                    + " + '. With the VM powered off, set " + mac + " in VM > Settings > Network Adapter > Advanced, then retry.')" + NewLine
                    + "}" + NewLine
                    + "$nic = $matching[0].Name" + NewLine;
            }
            return "$up = @(Get-NetAdapter -Physical | Where-Object Status -eq 'Up')" + NewLine
                + "if ($up.Count -ne 1) { throw ('Expected one connected adapter, found ' + $up.Count + ': ' + (($up | ForEach-Object Name) -join ', ') + '. Disconnect the others, or set $nic to the lab adapter''s name.') }" + NewLine
                + "$nic = $up[0].Name" + NewLine;
        }

        string Wrap(string command) => hyperV
            ? command
            : "& {" + NewLine + "$ErrorActionPreference = 'Stop'" + NewLine + command + NewLine + "}";
        var diskInit = initDataDisk
            ? LabWorkspace.GuestDataDiskInitCommand(string.IsNullOrWhiteSpace(workDir) ? LabWorkspace.DataDriveFolder : workDir) + NewLine
            : string.IsNullOrWhiteSpace(workDir) ? "" : LabWorkspace.CreateFolderCommand(workDir) + NewLine;
        var lines = new List<LabCommandLine>();
        foreach (var machine in machines)
        {
            var rename = "Rename-Computer -NewName " + machine.Name + " -Restart";
            if (machine.Address is null || plan.Subnet is null)
            {
                var why = machine.Offline ? "offline, no network: name it only"
                    : plan.OwnNetwork ? "your network gives its address: name it only" : "no address planned: name it only";
                lines.Add(new LabCommandLine(machine.Name + " · " + why, "AddressFor-" + machine.Key, diskInit.Length == 0 ? rename : Wrap(diskInit + rename), machine.Title));
                continue;
            }

            var command = diskInit
                + Nic(machine)
                + "New-NetIPAddress -InterfaceAlias $nic -IPAddress " + machine.Address + " -PrefixLength " + plan.Subnet.PrefixLength
                + (plan.Gateway is { } router ? " -DefaultGateway " + router : "") + " | Out-Null" + NewLine
                + (plan.DnsServer is null ? "" : "Set-DnsClientServerAddress -InterfaceAlias $nic -ServerAddresses " + plan.DnsServer + NewLine)
                + rename;
            lines.Add(new LabCommandLine(machine.Name + " · " + machine.Address, "AddressFor-" + machine.Key, Wrap(command), machine.Title));
        }

        var note = "After Windows setup, paste each server's lines into its console as a local administrator in Windows PowerShell. "
            + "Copy a server's lines from its row, or open the row to read them first. They "
            + (initDataDisk ? "initialize the D:\\ data disk (" + LabWorkspace.DataVolumeLabel + "), " : "")
            + (string.IsNullOrWhiteSpace(workDir) ? "" : "create " + LabWorkspace.Normalize(workDir) + ", ")
            + (plan.OwnNetwork ? "" : "set the fixed address" + (plan.DnsServer is null ? "" : ", point DNS at " + plan.DnsServer) + ", ") + "name the computer, and restart it."
            + (plan.Subnet is { } network ? " -PrefixLength " + network.PrefixLength + " is the size of the lab network " + network.Cidr + ", which the adapter needs to reach the other servers." : "");
        if (plan.OwnNetwork)
            return new LabCommandSet(note + " Your network gives the addresses. The domain controller and DNS server need fixed ones or DHCP reservations.", lines, "");
        if (vmware)
            note += " A cloned VM's lab adapter is found by its fixed MAC address. The Windows 11 client, built by hand, needs exactly one connected adapter.";
        else if (!hyperV)
            note += " Each machine needs exactly one connected network adapter, which the lines find; with more, they stop before changing anything. Disconnect the others, or set $nic to the lab adapter's name from Get-NetAdapter.";
        if (plan.DnsServer is null)
            note += " DNS is outside this lab: point each machine at your lab DNS server with Set-DnsClientServerAddress.";
        if (plan.UplinkSwitch is not null)
            note += " The " + LabNetwork.UplinkAdapterName + " adapter keeps DHCP.";
        return new LabCommandSet(note, lines, "");
    }

    /// <summary>
    /// The machine build sheet for a lab built without Foundry's VM scripts (your own machines): one line per machine
    /// with what to install and how to connect it. It is text to follow, not commands; the address lines come after it.
    /// </summary>
    public static LabCommandSet? BuildSheet(LabInventoryPlan plan, IReadOnlyDictionary<string, string> answers)
    {
        if (plan.ToBuild.Count == 0)
            return null;
        var transfer = LabTransfer.Method(answers, plan);
        var lines = new List<LabCommandLine>();
        foreach (var machine in plan.ToBuild)
        {
            var parts = new List<string> { machine.Os + (machine.IsClient ? "" : machine.DomainJoined ? ", joins the lab domain later" : ", workgroup") };
            parts.Add(machine.IsClient || machine.NeedsTpm
                ? "UEFI with Secure Boot and TPM 2.0 (a vTPM on a VM)"
                : "UEFI with Secure Boot");
            if (machine.Offline)
                parts.Add("no network adapter connected; files move by " + (transfer is null ? "USB drive" : LabTransfer.Describe(transfer)));
            else if (machine.Address is not null && plan.Subnet is not null)
                parts.Add("one adapter on the lab network, " + machine.Address + "/" + plan.Subnet.PrefixLength + (plan.DnsServer is null ? "" : ", DNS " + plan.DnsServer));
            else
                parts.Add("one adapter on the lab network" + (plan.OwnNetwork ? ", which gives its address" : ""));
            lines.Add(new LabCommandLine(machine.Name + " · " + machine.Title + ": " + string.Join("; ", parts) + ".", "BuildSheet-" + machine.Key, null));
        }

        var note = "Install each machine from verified media, with the computer name left to the address lines below. "
            + "Keep the lab network on its own switch or VLAN, or a host-only virtual network, with no route to production"
            + (plan.Subnet is { } subnet ? " and no DHCP on " + subnet.Cidr : "") + ".";
        return new LabCommandSet(note, lines, "");
    }

    public static string TemplateName(string? os)
    {
        os ??= "";
        var version = os.Contains("2022", StringComparison.Ordinal) ? "WS2022" : "WS2025";
        return version + (os.EndsWith(" Core", StringComparison.Ordinal) ? "-Core" : "-Desktop");
    }

    /// <summary>Matches Set-LabCaPublishing.ps1's ConvertTo-UrlSlug (lowercase letters/digits/hyphens, max 48 chars).</summary>
    public static string UrlSlug(string text)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(clean))
            return "ca";
        return clean.Length > 48 ? clean[..48].TrimEnd('-') : clean;
    }
}
