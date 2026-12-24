using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace PkiFoundryAdcs.Desktop;

/// <summary>The hash list is inside the signed desktop assembly. Keep the verified resources
/// open read-only through the entire session, including every script export.</summary>
internal sealed class ReleaseResources : IDisposable
{
    private readonly List<FileStream> _locks = [];

    public static ReleaseResources? Open()
    {
        var assembly = typeof(ReleaseResources).Assembly;
        using var manifest = assembly.GetManifestResourceStream("Foundry.Resources.json");
#if FOUNDRY_OFFICIAL
        if (manifest == null || SignatureCheck.Verify(assembly.Location, "Patience0 LLC") != SignatureState.Verified)
            throw new InvalidDataException("Windows could not verify the signed content manifest. Check the local certificate trust chain.");
#else
        if (manifest == null) return null; // SDK build
#endif
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(manifest);
        if (entries is not { Count: > 0 }) throw new InvalidDataException("Empty release manifest.");
        var resources = new ReleaseResources();
        try
        {
            foreach (var (relative, hash) in entries)
            {
                var path = Path.GetFullPath(relative, AppContext.BaseDirectory);
                if (!path.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid release path.");
                var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                resources._locks.Add(file);
                if (Convert.ToHexString(SHA256.HashData(file)) != hash)
                    throw new InvalidDataException("Changed file: " + relative);
            }
            return resources;
        }
        catch
        {
            resources.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var file in _locks) file.Dispose();
        _locks.Clear();
    }
}
