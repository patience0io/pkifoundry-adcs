namespace PkiFoundryAdcs.Domain;

/// <summary>Design intent only. Actual version, endpoint and test results belong to the assessment.</summary>
public sealed record LabCompatibility(string[] Clients, bool Directory, bool Authentication,
    bool NeedsDirectory, bool NeedsAuthentication, bool NeedsAppliance, bool NeedsWindows,
    bool RsaRequired, bool Conflict, bool Review, string Status, string Advice)
{
    public const string Question = "lab-compatibility";
    public const string Modern = "Modern Windows", Legacy = "Legacy Windows", Other = "Third-party systems";
    public static readonly string[] Platforms = [Modern, Legacy, "Linux", "Java", "Appliance", Other];

    public static string Platform(string client)
    {
        if (client == Legacy || new[] { "Windows 10", "Windows 8", "Windows 7", "Windows Server 2019",
            "Windows Server 2016", "Windows Server 2012", "Windows Server 2008" }
            .Any(prefix => client.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return Legacy;
        if (client == Modern || client.StartsWith("Windows", StringComparison.OrdinalIgnoreCase)) return Modern;
        if (client.StartsWith("Java", StringComparison.OrdinalIgnoreCase)) return "Java";
        if (client.StartsWith("Appliance", StringComparison.OrdinalIgnoreCase)) return "Appliance";
        if (client.Contains("Linux", StringComparison.OrdinalIgnoreCase) || client.StartsWith("Ubuntu", StringComparison.OrdinalIgnoreCase))
            return "Linux";
        return Other;
    }

    public static bool Windows(string client) => Platform(client) is Modern or Legacy;
    public bool Selected(string platform) => Clients.Any(c => Platform(c) == platform);
    public string Summary => "Compatibility plan · " + string.Join(", ", Clients.Select(Platform).Distinct())
        + (Directory ? " · Active Directory" : "") + (Authentication ? " · Certificate authentication" : "") + " · " + Advice;

    // Store only deliberate additions to the workload set. Inferred requirements follow the use cases.
    public static Dictionary<string, string> Apply(IReadOnlyDictionary<string, string> answers,
        IEnumerable<string> platforms, bool directory, bool authentication)
    {
        var ids = Platforms.Where(platforms.Contains).ToList();
        if (directory) ids.Add("ad");
        if (authentication) ids.Add("auth");
        return new(answers) { [Question] = string.Join(",", ids) };
    }

    public static LabCompatibility For(IReadOnlyDictionary<string, string> answers, ClientScope? saved = null)
    {
        var hardened = LabDesigner.Architecture(answers) == LabPresets.Hardened;
        var prior = hardened && saved != null ? saved.Clients.Split(',', StringSplitOptions.RemoveEmptyEntries
            | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : [];
        var choices = answers.GetValueOrDefault(Question)?.Split(',') ?? [];
        var uses = HardenedDesigner.BaseWorkloads(answers);
        var needsAd = uses.Contains(LabAdvisor.DcCertificates);
        var needsAuth = uses.Any(u => u is LabAdvisor.HelloForBusiness or LabAdvisor.SmartCardLogon);
        var needsAppliance = uses.Any(u => u is LabAdvisor.NetworkDevices or LabAdvisor.LegacyDevices);
        var ad = needsAd || choices.Contains("ad");
        var auth = needsAuth || choices.Contains("auth");
        var windows = ad || auth || uses.Any(u => u is LabAdvisor.EnrollmentWeb or LabAdvisor.CodeSigning or LabAdvisor.Smime or LabAdvisor.NetworkAccess);
        var selected = choices.Length > 0 ? Platforms.Where(choices.Contains).ToList()
            : prior.Length > 0 ? prior.Select(Platform).Distinct().ToList() : [Modern];
        if (needsAppliance && !selected.Contains("Appliance")) selected.Add("Appliance");
        if (selected.Count == 0 || windows && !selected.Any(Windows)) selected.Insert(0, Modern);
        var clients = selected.SelectMany(p => prior.Where(c => Platform(c) == p).DefaultIfEmpty(p)).ToArray();
        var rsa = ad || auth || HardenedDesigner.RequiresRsa(uses);
        var conservative = selected.Any(p => p != Modern);
        var chains = LabHierarchies.All(answers);
        var hasRsa = chains.Any(h => h.Family == "rsa");
        var hasEcc = chains.Any(h => h.Family == "ecc");
        var hasMlDsa = chains.Any(h => h.IsMlDsa);
        var required = hardened && rsa;
        var conflict = required && !hasRsa;
        var review = conservative || (rsa || !hasEcc) && !hasRsa;
        var status = conflict ? "RSA required" : review ? "Review recommended"
            : (hasRsa && hasEcc ? "RSA + ECDSA" : hasRsa ? "RSA" : "ECDSA") + (hasMlDsa ? " + ML-DSA" : "");
        var purpose = (ad, auth) switch
        {
            (true, true) => "directory services and certificate sign-in",
            (true, false) => "directory services",
            (false, true) => "certificate sign-in",
            _ => "the selected workloads"
        };
        var advice = rsa
            ? (required ? "Hardened requires" : "Foundry recommends") + " an RSA path for "
                + purpose + "."
            : conservative ? "Prefer RSA until the selected clients have been tested."
            : !hasRsa && !hasEcc ? "Check experimental ML-DSA support on each client."
            : "RSA or ECDSA can be planned for modern clients.";
        if (hasEcc && (hasRsa || LabAdvisor.LightsEcc(uses)))
            advice += " Use ECDSA for compatible services.";
        else if (rsa && LabAdvisor.LightsEcc(uses) && LabHierarchies.IsTwoTier(answers))
            advice += " Consider parallel ECDSA for modern services.";
        if (hasMlDsa && (hasRsa || hasEcc)) advice += " Test the experimental ML-DSA path separately.";
        if (rsa && conservative) advice += " Test each older or third-party client.";
        return new(clients, ad, auth, needsAd, needsAuth, needsAppliance, windows, required, conflict, review, status, advice);
    }

    public ClientScope TestScope(IReadOnlyDictionary<string, string> answers, ClientScope? saved)
    {
        var key = HardenedDesigner.ScopeKey(answers);
        if (saved != null && saved.Workloads == key && !answers.ContainsKey(Question)
            && Clients.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(saved.Clients.Split(',', StringSplitOptions.TrimEntries)))
            return saved;
        return new(key, string.Join(", ", Clients), saved?.Exclusions ?? "", false);
    }

    public static bool Applies(string use, string operation, string client)
    {
        var platform = Platform(client);
        return use switch
        {
            LabAdvisor.DcCertificates => operation is not ("ADWS query" or "Kerberos PKINIT") || Windows(client),
            LabAdvisor.SmartCardLogon or LabAdvisor.EnrollmentWeb or LabAdvisor.CodeSigning or LabAdvisor.Smime => Windows(client),
            LabAdvisor.HelloForBusiness => Windows(client),
            LabAdvisor.ServerTls => operation != "RDP connection" || Windows(client) || platform == "Linux",
            LabAdvisor.NetworkDevices or LabAdvisor.LegacyDevices => platform == "Appliance",
            LabAdvisor.NetworkAccess => Windows(client) || platform == "Linux",
            _ => true
        };
    }
}
