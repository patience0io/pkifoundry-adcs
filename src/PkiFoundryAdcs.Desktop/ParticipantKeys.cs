using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Ceremony signing keys in the Windows user key store (ADR 031). Each participant's key is an ECDSA P-384 key in the
/// Microsoft Software Key Storage Provider with strong protection forced on: Windows asks the participant to set a
/// password when the key is created. The key cannot be exported. Its self-signed certificate, "PKI Foundry - Ceremony
/// Signing (name)", is valid for seven days, has only the Document Signing extended key usage, and goes in Current
/// User\Personal. Foundry keeps only the public certificate in the lab file, and removes the keys after the ceremony.
///
/// Windows remembers an unlocked key for the process that unlocked it, so a key used twice in one process asks for its
/// password once. Each signature therefore runs in a short-lived copy of the app (<see cref="SignInHelperAsync"/>):
/// the password is asked for in that copy, which exits after one signature, so the next signature asks again.
/// </summary>
internal static class ParticipantKeys
{
    /// <summary>The argument that starts the app as a one-signature helper.</summary>
    public const string HelperArgument = "--sign-ceremony-seal";

    private sealed record HelperRequest(string Name, string Certificate, string Statement);

    private sealed record HelperResponse(SealSignature? Signature, string? Error);

    private const string Unit = "Witnessed ceremony participant";

    /// <summary>Creates a participant's key and certificate. Returns the certificate, base64 DER. Throws when the person cancels.</summary>
    public static string Create(string name, IntPtr owner)
    {
        var parameters = new CngKeyCreationParameters
        {
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
            KeyCreationOptions = CngKeyCreationOptions.None,
            UIPolicy = new CngUIPolicy(
                CngUIProtectionLevels.ForceHighProtection,
                LabSigning.SubjectName(name),
                "Only " + name + " sets and types this password. Windows asks for it every time this key signs a ceremony seal."),
            ParentWindowHandle = owner
        };
        var keyName = "PKI Foundry ceremony " + Guid.NewGuid().ToString("N");
        using var key = CngKey.Create(CngAlgorithm.ECDsaP384, keyName, parameters);
        try
        {
            using var ecdsa = new ECDsaCng(key);
            var subject = new X500DistinguishedNameBuilder();
            subject.AddCommonName(LabSigning.SubjectName(name));
            subject.AddOrganizationalUnitName(Unit);
            subject.AddOrganizationName(LabSigning.Organization);
            var request = new CertificateRequest(subject.Build(), ecdsa, HashAlgorithmName.SHA384);
            // Signs only, never a CA, only for document signing, and only for the days of the ceremony.
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(LabSigning.DocumentSigningOid, "Document Signing")], true));
            var keyId = new X509SubjectKeyIdentifierExtension(request.PublicKey, false);
            request.CertificateExtensions.Add(keyId);
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier(keyId));
            var now = DateTimeOffset.UtcNow;
            // Signing the certificate is the key's first use, so Windows asks for the new password once here.
            using var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddMinutes(-5).AddDays(LabSigning.ValidityDays));
            cert.FriendlyName = LabSigning.SubjectName(name);
            using (var store = new X509Store(StoreName.My, StoreLocation.CurrentUser))
            {
                store.Open(OpenFlags.ReadWrite);
                store.Add(cert);
            }

            return Convert.ToBase64String(cert.Export(X509ContentType.Cert));
        }
        catch
        {
            key.Delete();
            throw;
        }
    }

    /// <summary>True when this computer's user key store holds the key for the certificate.</summary>
    public static bool IsHere(string? certificate) => Find(certificate) is { } cert && Dispose(cert, cert.HasPrivateKey);

    /// <summary>
    /// Signs a statement with the participant's key in this process; Windows asks for the key's password the first time
    /// this process uses the key. The app signs through <see cref="SignInHelperAsync"/> instead. Returns null with the
    /// reason when the key is not here or the participant cancels.
    /// </summary>
    public static SealSignature? Sign(CeremonyPerson person, byte[] statement, IntPtr owner, out string? error)
    {
        error = null;
        using var cert = Find(person.SigningCertificate);
        if (cert is null || !cert.HasPrivateKey)
        {
            error = person.Name + "'s key is not on this computer, in this Windows account.";
            return null;
        }

        var now = DateTime.Now;
        if (now < cert.NotBefore || now > cert.NotAfter)
        {
            error = person.Name + "'s key expired on " + cert.NotAfter.ToString("g", System.Globalization.CultureInfo.CurrentCulture)
                + ". A ceremony key lasts " + LabSigning.ValidityDays + " days. Break the charter's seal to give everyone new keys.";
            return null;
        }

        try
        {
            byte[] signature;
            using (var ecdsa = cert.GetECDsaPrivateKey())
            using (var rsa = ecdsa is null ? cert.GetRSAPrivateKey() : null)
            {
                if (ecdsa is ECDsaCng ecCng)
                    ecCng.Key.ParentWindowHandle = owner;
                if (rsa is RSACng rsaCng)
                    rsaCng.Key.ParentWindowHandle = owner;
                signature = ecdsa is not null
                    ? ecdsa.SignData(statement, LabSigning.HashFor(cert))
                    : rsa?.SignData(statement, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                        ?? throw new CryptographicException(person.Name + "'s certificate has no ECDSA or RSA key.");
            }

            return new SealSignature
            {
                Name = person.Name,
                Thumbprint = cert.GetCertHashString(HashAlgorithmName.SHA256),
                Certificate = person.SigningCertificate!,
                Signature = Convert.ToBase64String(signature),
                At = DateTimeOffset.Now
            };
        }
        catch (CryptographicException ex)
        {
            error = Cancelled(ex) ? person.Name + " cancelled, so nothing was signed." : person.Name + "'s key did not sign: " + ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Signs in a new copy of the app, which exits afterwards, so Windows asks for the key's password every time. The
    /// password prompt belongs to the window given. Returns the signature, or null with the reason.
    /// </summary>
    public static async Task<(SealSignature? Signature, string? Error)> SignInHelperAsync(CeremonyPerson person, byte[] statement, IntPtr owner)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
            return (null, "Foundry could not start its signing helper.");
        var start = new System.Diagnostics.ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(HelperArgument);
        start.ArgumentList.Add(owner.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            using var helper = System.Diagnostics.Process.Start(start);
            if (helper is null)
                return (null, "Foundry could not start its signing helper.");
            var request = System.Text.Json.JsonSerializer.Serialize(new HelperRequest(person.Name, person.SigningCertificate ?? "", Convert.ToBase64String(statement)));
            await helper.StandardInput.WriteLineAsync(request);
            helper.StandardInput.Close();
            var output = await helper.StandardOutput.ReadToEndAsync();
            await helper.WaitForExitAsync();
            var response = System.Text.Json.JsonSerializer.Deserialize<HelperResponse>(output.Trim());
            return response is null
                ? (null, "The signing helper gave no answer.")
                : (response.Signature, response.Signature is null ? response.Error ?? person.Name + " did not sign." : null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return (null, "The signing helper failed: " + ex.Message);
        }
    }

    /// <summary>The helper: reads one request from standard input, signs it, writes the answer, and exits.</summary>
    public static int RunHelper(string[] args)
    {
        HelperResponse response;
        try
        {
            var owner = args.Length > 1 && long.TryParse(args[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var handle)
                ? new IntPtr(handle)
                : IntPtr.Zero;
            var request = System.Text.Json.JsonSerializer.Deserialize<HelperRequest>(Console.In.ReadLine() ?? "");
            if (request is null)
            {
                response = new HelperResponse(null, "The signing helper got no request.");
            }
            else
            {
                var person = new CeremonyPerson { Name = request.Name, Role = LabCeremony.RoleWitness, SigningCertificate = request.Certificate };
                var signature = Sign(person, Convert.FromBase64String(request.Statement), owner, out var error);
                response = new HelperResponse(signature, error);
            }
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or IOException)
        {
            response = new HelperResponse(null, "The signing helper could not read its request: " + ex.Message);
        }

        Console.Out.Write(System.Text.Json.JsonSerializer.Serialize(response));
        Console.Out.Flush();
        return response.Signature is null ? 1 : 0;
    }

    /// <summary>Deletes the participant's key and certificate from this Windows account. The lab file keeps the public certificate.</summary>
    public static bool Remove(string? certificate)
    {
        using var cert = Find(certificate);
        if (cert is null)
            return false;
        Delete(cert);
        return true;
    }

    /// <summary>
    /// Expired Foundry ceremony certificates in this Windows account. A key that is still valid may belong to a ceremony in
    /// progress, so it stays.
    /// </summary>
    public static IReadOnlyList<string> Leftovers()
    {
        var found = new List<string>();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        foreach (var cert in store.Certificates)
        {
            using (cert)
            {
                var subject = cert.SubjectName.Name ?? "";
                var ours = subject.Contains("O=" + LabSigning.Organization, StringComparison.Ordinal) && subject.Contains("OU=" + Unit, StringComparison.Ordinal);
                if (ours && cert.NotAfter < DateTime.Now)
                    found.Add(Convert.ToBase64String(cert.RawData));
            }
        }

        return found;
    }

    private static void Delete(X509Certificate2 cert)
    {
        try
        {
            using (var ecdsa = cert.GetECDsaPrivateKey())
            {
                if (ecdsa is ECDsaCng ecCng)
                    ecCng.Key.Delete();
            }

            using (var rsa = cert.GetRSAPrivateKey())
            {
                if (rsa is RSACng rsaCng)
                    rsaCng.Key.Delete();
            }
        }
        catch (CryptographicException)
        {
            // The key is gone already; the certificate is still removed below.
        }

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        store.Remove(cert);
    }

    /// <summary>True when the exception means the person closed the password prompt.</summary>
    public static bool Cancelled(CryptographicException ex) =>
        ex.HResult is unchecked((int)0x80090036) or unchecked((int)0x800704C7);

    private static X509Certificate2? Find(string? certificate)
    {
        var thumbprint = LabSigning.Thumbprint(certificate);
        if (thumbprint is null)
            return null;
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        X509Certificate2? found = null;
        foreach (var cert in store.Certificates)
        {
            if (found is null && string.Equals(cert.GetCertHashString(HashAlgorithmName.SHA256), thumbprint, StringComparison.OrdinalIgnoreCase))
                found = cert;
            else
                cert.Dispose();
        }

        return found;
    }

    private static bool Dispose(IDisposable item, bool result)
    {
        item.Dispose();
        return result;
    }
}
