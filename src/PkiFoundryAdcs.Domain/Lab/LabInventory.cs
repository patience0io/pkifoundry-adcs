namespace PkiFoundryAdcs.Domain;

/// <summary>Where a machine in the lab inventory comes from.</summary>
public enum MachineSource
{
    /// <summary>A VM this lab builds.</summary>
    Build,

    /// <summary>A machine that is already there, such as the domain controller of an existing lab forest.</summary>
    Existing
}

/// <summary>
/// One machine the recorded design proposes. Key is the machine's stable slot, such as "issuing-ca", which a
/// renamed machine keeps. Name is the suggested host name, or the person's own name for it.
/// ReadinessRole is the -IntendedRole the readiness script takes for it, or null when the machine is not read.
/// </summary>
public sealed record LabMachine(
    string Key,
    string Name,
    string Title,
    string? ReadinessRole,
    string Os,
    MachineSource Source,
    bool DomainJoined,
    bool Offline,
    bool IsClient)
{
    /// <summary>The planned fixed IPv4 address on the lab network. Null for an offline or existing machine.</summary>
    public string? Address { get; init; }

    /// <summary>True when the machine also gets the optional second adapter.</summary>
    public bool Uplink { get; init; }

    /// <summary>
    /// True when the VM needs a virtual TPM: a Windows 11 client always, and a member server that holds a virtual
    /// smart card.
    /// </summary>
    public bool NeedsTpm { get; init; }
}

public sealed record LabInventoryPlan(IReadOnlyList<LabMachine> Machines, IReadOnlyList<string> Notes)
{
    /// <summary>The lab network, or null when the address space answer cannot be used.</summary>
    public LabSubnet? Subnet { get; init; }

    /// <summary>The DNS server address every lab machine points at, or null when DNS is outside the lab.</summary>
    public string? DnsServer { get; init; }

    /// <summary>The switch the second adapters connect to, or null when there are none.</summary>
    public string? UplinkSwitch { get; init; }

    /// <summary>The VMs a build script would create: servers first, then client test machines.</summary>
    public IReadOnlyList<LabMachine> ToBuild => Machines.Where(machine => machine.Source == MachineSource.Build).ToList();

    /// <summary>The machines the readiness script should read, one per role.</summary>
    public IReadOnlyList<LabMachine> ToRead => Machines
        .Where(machine => machine.ReadinessRole is not null && machine.Source == MachineSource.Build)
        .ToList();
}

/// <summary>
/// Turns the design answers into a high-level list of the machines the lab needs. It reads answers only.
/// It does not contact a host. The names are suggestions; the person's own names, kept in the project, replace them.
/// </summary>
public static class LabInventory
{
    public static LabInventoryPlan Plan(LabProject project) =>
        Plan(DesignAnswers.Latest(project.Answers), project.MachineNames, project.MachineAddresses);

    public static LabInventoryPlan Plan(
        IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<MachineName>? names = null,
        IReadOnlyList<MachineAddress>? addresses = null)
    {
        var plan = Suggest(answers);
        if (names is { Count: > 0 })
        {
            var machines = plan.Machines
                .Select(machine => machine.Source == MachineSource.Build
                    && names.LastOrDefault(item => item.Key == machine.Key) is { } own
                        ? machine with { Name = own.Name }
                        : machine)
                .ToList();
            plan = plan with { Machines = machines };
        }

        return Network(plan, answers, addresses ?? []);
    }

    private static LabInventoryPlan Suggest(IReadOnlyDictionary<string, string> answers)
    {
        string? Get(string id) => answers.TryGetValue(id, out var value) && value.Length > 0 ? value : null;

        var forest = Get(JourneyPlanner.QuestionForest) ?? JourneyPlanner.ForestNew;
        var withAd = forest != JourneyPlanner.ForestNone;
        var hierarchy = Get(DesignAnswers.QuestionHierarchy);
        var family = JourneyPlanner.EffectiveHierarchy(hierarchy, forest);
        var server = ServerOs(Get(DesignAnswers.QuestionOsVersion), Get(DesignAnswers.QuestionOsInstall));
        var dns = Get(DesignAnswers.QuestionDns);
        var revocation = Get(DesignAnswers.QuestionRevocation);
        var tests = Get(DesignAnswers.QuestionTestMachines) ?? "none";

        var machines = new List<LabMachine>();
        var notes = new List<string>();

        string Host(string roleSuffix) => LabWorkspace.HostName(answers, roleSuffix);

        if (forest == JourneyPlanner.ForestNew)
        {
            // With a child domain, the first domain controller makes the forest root, and the second makes the child
            // domain the servers join. Enterprise Admins and the forest-wide Public Key Services container stay in the root.
            var child = Get(DirectoryTarget.QuestionLayout) == DirectoryTarget.LayoutChild;
            var title = (child ? "Forest root domain controller" : "Domain controller") + (dns == "ad-dns" ? " with AD-integrated DNS" : "");
            machines.Add(new LabMachine(LabNames.DomainController, Host("DC01"), title, "domain-controller", server, MachineSource.Build, true, false, false));
            if (child)
                machines.Add(new LabMachine(LabNames.ChildDomainController, Host("DC02"), "Child domain controller, for the domain the servers join", "child-domain-controller", server, MachineSource.Build, true, false, false));
        }
        else if (forest == JourneyPlanner.ForestExisting)
        {
            machines.Add(new LabMachine(LabNames.DomainController, "(existing)", "Existing lab domain controller", null, "Already running", MachineSource.Existing, true, false, false));
        }

        if (dns == "separate")
            machines.Add(new LabMachine(LabNames.Dns, Host("DNS01"), "DNS server", "dns", server, MachineSource.Build, withAd, false, false));
        else if (dns == "external")
            notes.Add("DNS comes from a server outside this lab. Point every lab machine at it.");

        if (LabDesigner.Has(LabDesigner.Tier0Jump, answers))
        {
            var jumpName = Host("PKIJMP01");
            var jumpOs = ServerOs(Get(DesignAnswers.QuestionOsVersion), "desktop");
            machines.Add(new LabMachine(LabNames.JumpServer, jumpName, "Tier 0 PKI management jump server (Desktop Experience: certsrv.msc, pkiview.msc, RSAT)", "jump-server", jumpOs, MachineSource.Build, withAd, false, false));
            notes.Add(jumpName + " runs Desktop Experience with AD CS and AD GUI/RSAT tools so hardened Server Core Tier 0 PKI servers can restrict inbound RDP, WinRM (WSMan), and remote management to it. Offline Root and Policy CAs remain strictly disconnected (console only).");
        }

        switch (family)
        {
            case "ad-1":
                machines.Add(new LabMachine(LabNames.RootCa, Host("ROOTCA01"), "Enterprise root CA, online", "enterprise-ca", server, MachineSource.Build, true, false, false));
                break;
            case "ad-2":
                machines.Add(Root(server, Host("ROOTCA01")));
                machines.Add(new LabMachine(LabNames.IssuingCa, Host("ISSCA01"), "Enterprise issuing CA", "enterprise-ca", server, MachineSource.Build, true, false, false));
                break;
            case "ad-3":
                machines.Add(Root(server, Host("ROOTCA01")));
                machines.Add(new LabMachine(LabNames.PolicyCa, Host("POLCA01"), "Policy CA, offline", "policy-ca", server, MachineSource.Build, false, true, false));
                machines.Add(new LabMachine(LabNames.IssuingCa, Host("ISSCA01"), "Enterprise issuing CA", "enterprise-ca", server, MachineSource.Build, true, false, false));
                notes.Add("This version does not generate the policy CA script. The inventory lists it so the VM and its readiness are planned.");
                break;
            case "standalone-1":
                machines.Add(new LabMachine(LabNames.RootCa, Host("ROOTCA01"), "Standalone root CA, online", "root-ca", server, MachineSource.Build, false, false, false));
                break;
            case "standalone-2":
                machines.Add(Root(server, Host("ROOTCA01")));
                machines.Add(new LabMachine(LabNames.IssuingCa, Host("ISSCA01"), "Standalone issuing CA", "standalone-ca", server, MachineSource.Build, false, false, false));
                notes.Add("This version does not generate the standalone issuing CA script.");
                break;
        }

        if (hierarchy is null)
            notes.Add("No hierarchy is chosen yet. The CAs above follow the one-tier layout until you choose one.");

        // The CAs publish CRLs and CA certificates to a separate web server, so the HTTP locations in issued
        // certificates do not depend on a CA being online. LDAP locations are added when the lab has AD.
        var where = withAd ? " to AD and to the PKI web server over HTTP." : " to the PKI web server over HTTP.";
        switch (revocation)
        {
            case "crl":
                machines.Add(WebServer(server, withAd, Host("PKIWEB01")));
                notes.Add("CRLs and CA certificates publish from the CAs" + where);
                break;
            case "crl-ocsp":
                machines.Add(WebServer(server, withAd, Host("PKIWEB01")));
                machines.Add(new LabMachine(LabNames.Ocsp, Host("OCSP01"), "Online Responder (OCSP)", "ocsp", server, MachineSource.Build, withAd, false, false));
                notes.Add("CRLs and CA certificates publish from the CAs" + where + " The Online Responder answers OCSP requests.");
                if (!family.StartsWith("ad-", StringComparison.Ordinal))
                    notes.Add("This version scripts the Online Responder only for an enterprise CA, which enrolls its signing certificate from a template.");
                break;
            case "none":
                notes.Add("No revocation publishing. Clients that check revocation will reject this lab's certificates.");
                break;
        }

        if (LabDesigner.Has(LabDesigner.Ndes, answers))
            machines.Add(new LabMachine(LabNames.Ndes, Host("NDES01"), "Network Device Enrollment Service (SCEP)", "ndes", server, MachineSource.Build, withAd, false, false));
        if (LabDesigner.Has(LabDesigner.Cep, answers))
            machines.Add(new LabMachine(LabNames.Enrollment, Host("CES01"), "Certificate enrollment web services (CEP and CES)", "enrollment", server, MachineSource.Build, withAd, false, false));
        if (LabDesigner.Has(LabDesigner.Nps, answers))
        {
            var npsName = Host("NPS01");
            machines.Add(new LabMachine(LabNames.Nps, npsName, "Network Policy Server and IKEv2 VPN, for EAP-TLS", "nps", server, MachineSource.Build, withAd, false, false));
            notes.Add(npsName + " runs NPS and the VPN on one network adapter. VPN clients get addresses from a small pool at the top of the lab network.");
        }

        if (LabDesigner.Has(LabDesigner.PkiAlerts, answers))
        {
            var smtpName = Host("SMTP01");
            machines.Add(new LabMachine(LabNames.SmtpRelay, smtpName, "Private IP-restricted SMTP relay for PKI pending-approval & CRL expiry alerts", "smtp-relay", server, MachineSource.Build, withAd, false, false));
            notes.Add(smtpName + " listens on TCP 25 strictly allowlisted to your Issuing CA IP(s) and captures PKI alert emails as .eml files in SmtpDrop.");
        }

        if (LabDesigner.Has(LabDesigner.DisasterResiliency, answers))
        {
            var drCa = Host("ISSCA-B01");
            var drWeb = Host("PKIWEB-B01");
            machines.Add(new LabMachine(LabNames.IssuingCaDr, drCa, "Site B Enterprise Issuing CA (DR / Active-Active under the same Offline Root CA)", "enterprise-ca", server, MachineSource.Build, withAd, false, false));
            machines.Add(new LabMachine(LabNames.PkiWebDr, drWeb, "Site B PKI web server (redundant HTTP CDP/AIA mirror)", "publication", server, MachineSource.Build, withAd, false, false));
            if (revocation == "crl-ocsp")
            {
                var drOcsp = Host("OCSP-B01");
                machines.Add(new LabMachine(LabNames.OcspDr, drOcsp, "Site B Online Responder (redundant OCSP)", "ocsp", server, MachineSource.Build, withAd, false, false));
            }
            notes.Add("Disaster Resiliency adds a mirrored Site B (" + drCa + ", " + drWeb + (revocation == "crl-ocsp" ? ", " + Host("OCSP-B01") : "") + ") under the shared Offline Root CA so both HTTP revocation and new certificate issuance survive a Site A failure.");
        }

        var smartCard = LabDesigner.Has(LabDesigner.VirtualSmartCard, answers);
        if (tests is "member" or "both")
            machines.Add(new LabMachine(LabNames.Member, Host("MEM01"),
                LabDesigner.Has(LabDesigner.ServerTls, answers) ? "Member server with the lab's IIS site" : "Member server for enrollment tests, such as IIS TLS",
                "member", server, MachineSource.Build, withAd, false, false) { NeedsTpm = smartCard });
        if (tests is "client" or "both")
            machines.Add(new LabMachine(LabNames.Client, Host("CL01"), "Windows 11 client for smart card logon and client authentication tests", "client", "Windows 11", MachineSource.Build, withAd, false, true) { NeedsTpm = true });
        if (smartCard)
        {
            var holders = machines.Where(machine => machine.NeedsTpm).Select(machine => machine.Name).ToList();
            notes.Add("The virtual smart card lives in a TPM, so " + string.Join(" and ", holders) + (holders.Count == 1 ? " needs" : " need")
                + " a virtual TPM. The Hyper-V lines turn it on. On another platform, turn on a TPM yourself, such as an Azure Trusted Launch VM.");
        }

        // Extra hierarchies come last, so the inventory lists each one under its own heading.
        foreach (var extra in LabHierarchies.All(answers).Where(item => !item.IsPrimary))
        {
            var rootHost = Host("ROOTCA0" + extra.Number);
            var issuingHost = Host("ISSCA0" + extra.Number);
            machines.Add(new LabMachine(extra.RootKey, rootHost, extra.FamilyTitle + " root CA, offline, " + extra.RootKeyAlgorithm, "root-ca", server, MachineSource.Build, false, true, false));
            machines.Add(new LabMachine(extra.IssuingKey, issuingHost, extra.FamilyTitle + " enterprise issuing CA, " + extra.IssuingKeyAlgorithm, "enterprise-ca", server, MachineSource.Build, true, false, false));
            notes.Add(extra.IsMlDsa
                ? rootHost + " (" + extra.RootKeyAlgorithm + ") and " + issuingHost + " (" + extra.IssuingKeyAlgorithm + ") follow Microsoft's Pure ML-DSA pilot (" + extra.RootKeyAlgorithm + " root -> " + extra.IssuingKeyAlgorithm + " issuing CA -> " + extra.LeafKeyAlgorithm + " leaf). It publishes only its own templates, so sign-in stays on the first classical issuing CA."
                : rootHost + " and " + issuingHost + " are a " + extra.FamilyTitle + " hierarchy on " + extra.KeyAlgorithm
                    + ". It publishes only its own templates, so sign-in stays on the first classical issuing CA.");
        }

        if (LabHierarchies.NeedsPqcOcsp(answers) && LabHierarchies.MlDsa(answers) is { } pqcHierarchy)
        {
            var pqcOcspHost = Host("OCSP02");
            machines.Add(new LabMachine(LabNames.OcspPqc, pqcOcspHost, "PQC Online Responder (ML-DSA OCSP, " + pqcHierarchy.OcspKeyAlgorithm + ")", "ocsp", server, MachineSource.Build, withAd, false, false));
            notes.Add(pqcOcspHost + " is a dedicated PQC Online Responder for the ML-DSA hierarchy (" + pqcHierarchy.OcspKeyAlgorithm + ", NoHash). Classical (SHA-256) and ML-DSA OCSP responders run on separate servers with distinct OCSP URLs.");
        }

        return new LabInventoryPlan(machines, notes);

        static LabMachine WebServer(string os, bool joined, string name) =>
            new(LabNames.PkiWeb, name, "PKI web server: IIS hosts the CRLs and CA certificates (CDP and AIA)", "publication", os, MachineSource.Build, joined, false, false);

        static LabMachine Root(string os, string name) =>
            new(LabNames.RootCa, name, "Root CA, offline", "root-ca", os, MachineSource.Build, false, true, false);
    }

    /// <summary>
    /// Gives each online machine its fixed address and, when the design asks for one, a second adapter. The domain
    /// controller and the DNS server never get the second adapter, because a multi-homed DNS server registers both
    /// addresses and clients may get the one they cannot reach.
    /// </summary>
    /// <remarks>
    /// The person's own addresses replace the planned ones. One outside the current lab network, for example after
    /// the address space changed, is ignored with a note, and the machine keeps its planned address.
    /// </remarks>
    private static LabInventoryPlan Network(LabInventoryPlan plan, IReadOnlyDictionary<string, string> answers, IReadOnlyList<MachineAddress> own)
    {
        string? Get(string id) => answers.TryGetValue(id, out var value) && value.Length > 0 ? value : null;

        var notes = plan.Notes.ToList();
        // Auto keeps the proposed range. A stored address is used only when the person chose manual, or has not chosen.
        var cidr = Get(LabFirewall.QuestionMode) == LabFirewall.Auto ? null : Get(DesignAnswers.QuestionNetwork);
        var subnet = LabNetwork.Parse(cidr, out var error);
        var uplink = Get(DesignAnswers.QuestionVmBuild) == "hyperv"
            ? Get(DesignAnswers.QuestionUplink) switch
            {
                "default-switch" => LabNetwork.DefaultSwitch,
                "external" => LabNetwork.ExternalSwitchPlaceholder,
                _ => null
            }
            : null;

        var machines = plan.Machines.Select(machine =>
        {
            if (machine.Source != MachineSource.Build || machine.Offline)
                return machine;
            var offset = LabNetwork.Offset(machine.Key);
            var address = subnet is not null && offset is { } host ? subnet.Address(host) : null;
            if (subnet is not null && address is not null && own.LastOrDefault(item => item.Key == machine.Key) is { } chosen)
            {
                if (LabNetwork.CheckAddress(subnet, chosen.Address) is null)
                    address = chosen.Address;
                else
                    notes.Add(machine.Name + "'s address " + chosen.Address + " is not usable on " + subnet.Cidr + ", so it uses " + address + ". Change it again to keep your own.");
            }

            return machine with
            {
                Address = address,
                Uplink = uplink is not null && machine.Key is not (LabNames.DomainController or LabNames.ChildDomainController or LabNames.Dns or LabNames.JumpServer)
            };
        }).ToList();

        string? AddressOf(string key) => machines.FirstOrDefault(machine => machine.Key == key)?.Address;
        var dnsServer = Get(DesignAnswers.QuestionDns) switch
        {
            "ad-dns" => AddressOf(LabNames.DomainController),
            "separate" => AddressOf(LabNames.Dns),
            _ => null
        };

        if (subnet is null)
            notes.Add(error + " The inventory shows no addresses until then.");
        else if (machines.Any(machine => machine.Address is not null))
            notes.Add("Each online server gets a fixed address on " + subnet.Cidr + ", an internal network the servers share. The Hyper-V host is " + subnet.HostAddress + "."
                + (machines.Any(machine => machine.Offline && machine.Source == MachineSource.Build) ? " Offline CAs get no connected network adapter." : ""));
        if (uplink is not null)
            notes.Add("Servers other than the domain controller and DNS server also get a second adapter on " + (uplink == LabNetwork.DefaultSwitch ? "the Hyper-V Default Switch, which gives them NAT to the internet." : "your external switch, which connects them to your network. The lab is then not isolated from it."));

        return plan with { Machines = machines, Notes = notes, Subnet = subnet, DnsServer = dnsServer, UplinkSwitch = uplink };
    }

    public static string ServerOs(string? version, string? install)
    {
        var name = version is { Length: > 0 } ? "Windows Server " + version : "Windows Server (version not chosen)";
        return name + (install == "core" ? " Core" : " Desktop Experience");
    }
}
