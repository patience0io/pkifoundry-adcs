namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The Enterprise HSM simulator: Utimaco's SecurityServer simulator holds the classical CA keys through the Utimaco
/// CryptoServer Key Storage Provider, and, when the design has ML-DSA, the Quantum Protect simulator shows ML-DSA keys in
/// an HSM over PKCS#11. Facts come from Utimaco's SecurityServer 6.7 manuals (CryptoServer CSP/CNG Key Storage Provider,
/// Administration, csadm) and the Quantum Protect 1.5 quick start. Foundry formats the commands; it does not run them,
/// and it does not download Utimaco software, which needs a Utimaco support portal account.
/// </summary>
public static class LabHsm
{
    /// <summary>The build step: the simulator on LAB-HSM01 (and on each offline CA), then each CA's provider.</summary>
    public const string Module = "lab-hsm-simulator";

    /// <summary>The test step shown when the design also has ML-DSA: ML-DSA keys in the Quantum Protect simulator.</summary>
    public const string PqcModule = "lab-hsm-pqc";

    /// <summary>The CNG key storage provider AD CS uses, as cngtool EnumProvider and certutil -csplist list it.</summary>
    public const string ProviderName = "Utimaco CryptoServer Key Storage Provider";

    /// <summary>The SecurityServer simulator's default port. The CNG provider reaches it as 3001@address.</summary>
    public const int Port = 3001;

    /// <summary>The port the Quantum Protect simulator is started on, so it runs beside the standard simulator.</summary>
    public const int PqcPort = 3301;

    public const string InstallScript = "Install-LabHsmSimulator.ps1";
    public const string ConnectScript = "Connect-LabCaToHsm.ps1";
    public const string PqcScript = "Test-LabHsmMlDsa.ps1";

    /// <summary>Where a CA writes its HSM sign-in key file. Only SYSTEM and Administrators can read it.</summary>
    public const string KeyFolder = @"C:\ProgramData\PkiFoundry\hsm";

    /// <summary>Where the installer is expected on each machine, carried there on the transfer media.</summary>
    public const string InstallerFolder = @"C:\PkiFoundry\Utimaco";

    /// <summary>
    /// Providers whose vendor documents the key algorithms they hold through CNG, and ML-DSA is not one of them. The Utimaco
    /// CryptoServer CSP/CNG manual (product version 6.7.0) lists RSA, ECDSA and ECDH P-256, P-384 and P-521 only.
    /// </summary>
    private static readonly HashSet<string> KnownWithoutMlDsa = new(StringComparer.OrdinalIgnoreCase) { ProviderName };

    /// <summary>Whether the provider's vendor documents that it holds no ML-DSA keys through CNG.</summary>
    public static bool LacksMlDsa(string? provider) => provider is not null && KnownWithoutMlDsa.Contains(provider.Trim());

    public static bool IsOn(IReadOnlyDictionary<string, string> answers) => LabDesigner.Has(LabDesigner.HsmSimulator, answers);

    public static bool IsOn(LabProject project) => IsOn(DesignAnswers.Latest(project.Answers));

    /// <summary>Whether the Quantum Protect step applies: the simulator is on and a hierarchy is ML-DSA.</summary>
    public static bool ShowsPqc(IReadOnlyDictionary<string, string> answers) =>
        IsOn(answers) && LabHierarchies.All(answers).Any(item => item.IsMlDsa);

    /// <summary>
    /// The HSM user and key group for one CA. The name stays within eight characters, as the manuals' examples do:
    /// CNGROOT1, CNGISS1, CNGPOL1, CNGISSB1.
    /// </summary>
    public static string UserFor(string machineKey) => machineKey switch
    {
        LabNames.RootCa => "CNGROOT1",
        LabNames.RootCa2 => "CNGROOT2",
        LabNames.RootCa3 => "CNGROOT3",
        LabNames.IssuingCa => "CNGISS1",
        LabNames.IssuingCa2 => "CNGISS2",
        LabNames.IssuingCa3 => "CNGISS3",
        LabNames.PolicyCa => "CNGPOL1",
        LabNames.IssuingCaDr => "CNGISSB1",
        _ => "CNGCA"
    };

    /// <summary>The CAs whose key goes in the simulator: the ones whose provider is Utimaco's, so not an ML-DSA CA.</summary>
    public static IReadOnlyList<LabMachine> CaMachines(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan) =>
        plan.Machines
            .Where(machine => machine.Source == MachineSource.Build && machine.ReadinessRole is "root-ca" or "enterprise-ca" or "policy-ca" or "standalone-ca")
            .Where(machine => KeyAlgorithmFor(answers, machine.Key) is { } algorithm
                && string.Equals(LabKeyStorage.NameFor(answers, algorithm), ProviderName, StringComparison.Ordinal))
            .ToList();

    /// <summary>The key algorithm a hierarchy's root or issuing CA is created with, or null for another machine.</summary>
    public static string? KeyAlgorithmFor(IReadOnlyDictionary<string, string> answers, string machineKey)
    {
        foreach (var hierarchy in LabHierarchies.All(answers))
        {
            if (machineKey == hierarchy.RootKey)
                return hierarchy.RootKeyAlgorithm;
            if (machineKey == hierarchy.IssuingKey)
                return hierarchy.IssuingKeyAlgorithm;
        }

        return null;
    }

    /// <summary>The device a CA's provider uses: its own simulator when it is offline, else LAB-HSM01.</summary>
    public static string DeviceFor(LabMachine ca, LabMachine? hsm) =>
        ca.Offline || hsm?.KnownAddress is not { Length: > 0 } address ? Port + "@127.0.0.1" : Port + "@" + address;

    /// <summary>The commands for the build step, or null when the simulator is off or no CA uses it.</summary>
    public static LabCommandSet? Commands(LabProject project, LabInventoryPlan plan)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        if (!IsOn(answers))
            return null;
        var cas = CaMachines(answers, plan);
        if (cas.Count == 0)
            return null;
        var folder = LabWorkspace.Folder(project);
        var hsm = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.HsmSimulator && machine.Source == MachineSource.Build);
        var online = cas.Where(machine => !machine.Offline).ToList();
        var installer = InstallerFolder + @"\SecurityServer-<version>.msi";
        var lines = new List<LabCommandLine>();

        if (hsm is not null && online.Count > 0)
        {
            var allow = string.Join(",", online.Select(machine => machine.KnownAddress).Where(address => !string.IsNullOrWhiteSpace(address)));
            lines.Add(new LabCommandLine(hsm.Name + " (install the simulator)", "Hsm-install",
                LabHost.Location(folder) + "; .\\" + InstallScript + " -Lab -InstallerPath '" + installer + "'"
                    + (allow.Length > 0 ? " -AllowFrom " + allow : ""),
                "Checks the installer's SHA-256 against the hash you type, installs the SecurityServer host software and simulator, starts the simulator at every startup, and opens TCP " + Port + " to " + (allow.Length > 0 ? allow : "the online CAs") + " only.", RunOn: hsm.Name));
        }

        foreach (var ca in cas)
        {
            var device = DeviceFor(ca, hsm);
            if (ca.Offline)
                lines.Add(new LabCommandLine(ca.Name + " (install its own simulator)", "Hsm-local-" + ca.Key,
                    LabHost.Location(folder) + "; .\\" + InstallScript + " -Lab -InstallerPath '" + installer + "' -Local",
                    ca.Name + " stays off the network, so it gets its own simulator at " + device + ". It is a separate HSM from " + (hsm?.Name ?? "LAB-HSM01") + ".", RunOn: ca.Name));
            var user = UserFor(ca.Key);
            lines.Add(new LabCommandLine(ca.Name + " (connect its key storage provider)", "Hsm-connect-" + ca.Key,
                LabHost.Location(folder) + "; .\\" + ConnectScript + " -Lab -InstallerPath '" + installer + "' -Device " + device + " -UserName " + user,
                "Installs the Utimaco CNG provider if it is missing, makes an RSA sign-in key file in " + KeyFolder + ", adds HSM user " + user
                    + " in key group " + user + ", writes cs_cng.cfg for " + device + ", and checks that cngtool lists " + ProviderName + ".", RunOn: ca.Name));
        }

        return new LabCommandSet(
            "Bring SecurityServer-<version>.msi from the Utimaco download portal to " + InstallerFolder + " on each machine, with its SHA-256. "
                + "Run the simulator line first, then each CA's lines, before the CA installs. The simulator is evaluation software with no physical protection, and its ADMIN key is the same on every install.",
            lines,
            InstallScript + " -Lab");
    }

    /// <summary>The commands for the Quantum Protect step, or null when it does not apply.</summary>
    public static LabCommandSet? PqcCommands(LabProject project, LabInventoryPlan plan)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        if (!ShowsPqc(answers))
            return null;
        var hsm = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.HsmSimulator && machine.Source == MachineSource.Build);
        if (hsm is null)
            return null;
        var mlDsa = LabHierarchies.All(answers).First(item => item.IsMlDsa);
        var folder = LabWorkspace.Folder(project);
        var level = MlDsaLevel(mlDsa.IssuingKeyAlgorithm);
        return new LabCommandSet(
            "On " + hsm.Name + ", after the HSM simulator step. Unzip the Quantum Protect package to " + InstallerFolder + @"\QuantumProtect first. "
                + "Windows has no ML-DSA in Utimaco's key storage provider, so the " + mlDsa.Title + " CA keys stay in the " + LabKeyStorage.SoftwareName
                + ". This step shows ML-DSA keys inside an HSM over PKCS#11 instead.",
            [
                new LabCommandLine(hsm.Name + " (ML-DSA in the Quantum Protect simulator)", "Hsm-pqc",
                    LabHost.Location(folder) + "; .\\" + PqcScript + " -Lab -QuantumProtectFolder '" + InstallerFolder + @"\QuantumProtect' -SecurityLevel " + level,
                    "Starts the Quantum Protect simulator on port " + PqcPort + ", checks that its HBS, ML and PQMI modules are loaded, then makes an ML-DSA key (security level " + level + ") in slot 0 and signs with it using qptool2. It asks for the slot 0 user PIN.", RunOn: hsm.Name)
            ],
            PqcScript + " -Lab");
    }

    /// <summary>The Quantum Protect security level for an ML-DSA parameter set: 2, 3 or 5 for ML-DSA-44, -65 or -87.</summary>
    public static int MlDsaLevel(string? algorithm) => algorithm switch
    {
        { } text when text.Contains("44", StringComparison.Ordinal) => 2,
        { } text when text.Contains("87", StringComparison.Ordinal) => 5,
        _ => 3
    };
}
