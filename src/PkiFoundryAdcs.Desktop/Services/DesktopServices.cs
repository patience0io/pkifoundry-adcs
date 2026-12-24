using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>The content the app reads at start: the lab steps, the design questions, and the citations the checklist uses.</summary>
public sealed class Workspace
{
    /// <summary>The design page's questions: the shared PKI questions, then the lab questions, then the directory.</summary>
    public required Catalog Catalog { get; init; }

    public required JourneyCatalog Journeys { get; init; }

    public required IReadOnlyList<Citation> Citations { get; init; }

    public required string SyntheticReadinessPath { get; init; }

    public required string SyntheticDirectoryCheckPath { get; init; }

    public static Workspace Load()
    {
        var root = AppContext.BaseDirectory;
        var providerCatalog = Path.Combine(root, "content", "catalogs", CspKspCatalog.FileName);
        if (File.Exists(providerCatalog))
            CspKspCatalog.Load(File.ReadAllText(providerCatalog));
        var journeys = Read<JourneyCatalog>(root, "content", "journeys", "pki-journeys.json");
        var journeyErrors = JourneyCatalogRules.Validate(journeys);
        if (journeyErrors.Count > 0)
            throw new InvalidDataException(string.Join(" ", journeyErrors));

        return new Workspace
        {
            Catalog = Catalog.Combine(
                "lab-design",
                Read<Catalog>(root, "content", "catalogs", "design-choices.json"),
                Read<Catalog>(root, "content", "catalogs", "lab-design.json"),
                Read<Catalog>(root, "content", "catalogs", "lab-directory.json")),
            Journeys = journeys,
            Citations = Read<List<Citation>>(root, "content", "packs", "microsoft-enterprise-pki-rsa", "citations.json"),
            SyntheticReadinessPath = Path.Combine(root, "fixtures", "discovery", "server-readiness.synthetic.json"),
            SyntheticDirectoryCheckPath = Path.Combine(root, "fixtures", "discovery", "lab-directory-check.synthetic.json")
        };
    }

    public string ContentRoot => AppContext.BaseDirectory;

    private static T Read<T>(string root, params string[] parts)
    {
        var path = Path.Combine(new[] { root }.Concat(parts).ToArray());
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, JsonSettings.Strict)
            ?? throw new InvalidDataException("Empty content file: " + path);
    }
}

public enum SignatureState
{
    Verified,
    Unsigned,
    NotTrusted
}

/// <summary>
/// Asks Windows whether a file's Authenticode signature verifies. Revocation is not checked and
/// URL retrieval is limited to the local cache, so this check does not open a network connection.
/// Finding an embedded certificate is not enough: a modified signed file must not hide the banner.
/// </summary>
public static class SignatureCheck
{
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;
    private const int TrustENoSignature = unchecked((int)0x800B0100);

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static SignatureState Verify(string? path, string? expectedPublisher = null)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return SignatureState.Unsigned;

        var fileInfo = new WintrustFileInfo
        {
            CbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
            FilePath = path,
            File = IntPtr.Zero,
            KnownSubject = IntPtr.Zero
        };
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        var marshaled = false;
        try
        {
            Marshal.StructureToPtr(fileInfo, filePointer, false);
            marshaled = true;
            var data = new WintrustData
            {
                CbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                PolicyCallbackData = IntPtr.Zero,
                SipClientData = IntPtr.Zero,
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                File = filePointer,
                StateAction = WtdStateActionVerify,
                StateData = IntPtr.Zero,
                UrlReference = IntPtr.Zero,
                ProvFlags = WtdCacheOnlyUrlRetrieval,
                UiContext = 0,
                SignatureSettings = IntPtr.Zero
            };
            var action = GenericVerifyV2;
            var result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            try
            {
                if (result != 0)
                    return result == TrustENoSignature ? SignatureState.Unsigned : SignatureState.NotTrusted;
                return expectedPublisher == null || Publisher(data.StateData) == expectedPublisher
                    ? SignatureState.Verified : SignatureState.NotTrusted;
            }
            finally
            {
                data.StateAction = WtdStateActionClose;
                _ = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            }
        }
        finally
        {
            if (marshaled)
                Marshal.DestroyStructure<WintrustFileInfo>(filePointer);
            Marshal.FreeHGlobal(filePointer);
        }
    }

    // Query the signer Windows just verified while its trust state is still open.
    private static string? Publisher(IntPtr state)
    {
        var data = WTHelperProvDataFromStateData(state);
        if (data == IntPtr.Zero) return null;
        var signer = WTHelperGetProvSignerFromChain(data, 0, false, 0);
        if (signer == IntPtr.Zero) return null;
        var cert = WTHelperGetProvCertFromChain(signer, 0);
        if (cert == IntPtr.Zero) return null;
        var context = Marshal.PtrToStructure<ProviderCertHeader>(cert).Context;
        if (context == IntPtr.Zero) return null;
        using var certificate = new System.Security.Cryptography.X509Certificates.X509Certificate2(context);
        return certificate.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertHeader { public uint Size; public IntPtr Context; }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, bool counterSigner, uint counterIndex);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint index);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WintrustFileInfo
    {
        public uint CbStruct;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string FilePath;

        public IntPtr File;

        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint CbStruct;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProvFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WintrustData data);
}

public sealed class ProjectListItem
{
    public int? VmwareMacBlock { get; init; }

    public required string Title { get; init; }

    public required string Path { get; init; }

    public required bool CanOpen { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>What the file holds, or null when it cannot be opened.</summary>
    public ProjectOverview? Overview { get; init; }

    /// <summary>Why the file cannot be opened, or null.</summary>
    public string? Error { get; init; }

    /// <summary>Lower-case text the filter box matches.</summary>
    public string SearchText { get; init; } = "";

    public override string ToString() => Title;
}
