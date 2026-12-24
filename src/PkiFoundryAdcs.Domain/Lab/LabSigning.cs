using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// One participant's signature on a seal log entry: the participant's key signed the entry's statement, which names the
/// entry and its SHA-256. Holds the public certificate only, never a private key or the key's password.
/// </summary>
public sealed class SealSignature
{
    public required string Name { get; set; }

    /// <summary>The SHA-256 thumbprint of the signer's certificate.</summary>
    public required string Thumbprint { get; set; }

    /// <summary>The signer's public certificate, base64 DER.</summary>
    public string Certificate { get; set; } = "";

    /// <summary>The signature over <see cref="LabSigning.Statement"/>, base64.</summary>
    public required string Signature { get; set; }

    public DateTimeOffset At { get; set; }
}

/// <summary>Signs a statement with a participant's key, or returns null when the participant did not sign.</summary>
public delegate SealSignature? SealSigner(CeremonyPerson person, byte[] statement);

/// <summary>
/// Participant signing keys for a witnessed ceremony (ADR 031). When the charter turns them on, each participant
/// enrolls a key whose certificate the charter seal records, and every later seal and break carries the signatures of
/// the people it needs: the operator and witness for a step, everyone for the charter and the closeout, and everyone
/// who agreed to a break. Verify checks each signature against the key the charter seal in force recorded, so a
/// signature cannot be swapped or removed without the seal log failing. Foundry keeps the public certificates only.
/// </summary>
public static class LabSigning
{
    /// <summary>The first line of every signed statement, so a seal signature cannot be reused for anything else.</summary>
    public const string Purpose = "PKI Foundry witnessed ceremony seal v1";

    /// <summary>Document Signing (Microsoft). The only extended key usage a ceremony key's certificate has.</summary>
    public const string DocumentSigningOid = "1.3.6.1.4.1.311.10.3.12";

    /// <summary>How long a ceremony key is valid: create the keys on the day of the ceremony.</summary>
    public const int ValidityDays = 7;

    /// <summary>The organization in a ceremony certificate's subject, which also finds Foundry's certificates in the store.</summary>
    public const string Organization = "PKI Foundry";

    /// <summary>
    /// The common name of a participant's ceremony certificate, which Windows shows as Issued To and Issued By, such as
    /// "PKI Foundry - Ceremony Signing (Alice)". Kept to the 64 characters a common name allows.
    /// </summary>
    public static string SubjectName(string name)
    {
        const string head = "PKI Foundry - Ceremony Signing (";
        var room = 64 - head.Length - 1;
        var shown = name.Length <= room ? name : name[..(room - 3)] + "...";
        return head + shown + ")";
    }

    /// <summary>
    /// Why a certificate is not a ceremony signing certificate, or null: it has only the Document Signing extended key
    /// usage, signs with digital signature only, is not a CA, is valid for at most seven days, and has an ECDSA key of
    /// at least P-256 or an RSA key of at least 2048 bits.
    /// </summary>
    public static string? CertificateProblem(string? certificate)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate ?? ""));
            var eku = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
            if (eku is null || eku.EnhancedKeyUsages.Count != 1 || eku.EnhancedKeyUsages[0].Value != DocumentSigningOid)
                return "The certificate must have exactly one extended key usage, Document Signing.";
            if (cert.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault() is { CertificateAuthority: true })
                return "A ceremony key's certificate cannot be a CA certificate.";
            var usage = cert.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages ?? X509KeyUsageFlags.None;
            if (!usage.HasFlag(X509KeyUsageFlags.DigitalSignature)
                || (usage & (X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.DataEncipherment | X509KeyUsageFlags.KeyAgreement)) != 0)
                return "A ceremony key's certificate signs only: digital signature, and nothing else.";
            if (cert.NotAfter - cert.NotBefore > TimeSpan.FromDays(ValidityDays) + TimeSpan.FromHours(1))
                return "A ceremony key is valid for " + ValidityDays + " days at most.";
            using var ecdsa = cert.GetECDsaPublicKey();
            using var rsa = ecdsa is null ? cert.GetRSAPublicKey() : null;
            if (ecdsa is { KeySize: < 256 } || rsa is { KeySize: < 2048 } || (ecdsa is null && rsa is null))
                return "A ceremony key is ECDSA P-256 or larger, or RSA 2048 or larger.";
            return null;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return "That certificate does not load.";
        }
    }

    /// <summary>True when the certificate was valid at that time.</summary>
    public static bool ValidAt(string? certificate, DateTimeOffset at)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate ?? ""));
            var when = at.UtcDateTime;
            return when >= cert.NotBefore.ToUniversalTime() && when <= cert.NotAfter.ToUniversalTime();
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>When the certificate stops being valid, or null when it does not load.</summary>
    public static DateTimeOffset? Expires(string? certificate)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate ?? ""));
            return new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The hash a key signs with: SHA-384 for P-384, SHA-512 for P-521, otherwise SHA-256.</summary>
    public static HashAlgorithmName HashFor(X509Certificate2 cert)
    {
        using var ecdsa = cert.GetECDsaPublicKey();
        return ecdsa?.KeySize switch
        {
            384 => HashAlgorithmName.SHA384,
            521 => HashAlgorithmName.SHA512,
            _ => HashAlgorithmName.SHA256
        };
    }

    /// <summary>True when the charter asks every participant to sign with a key.</summary>
    public static bool Requested(LabProject project) =>
        LabSeals.IsOn(project) && project.Charter?.RequireSigningKeys == true;

    /// <summary>The bytes a participant signs for one seal log entry.</summary>
    public static byte[] Statement(StepSeal entry) =>
        Encoding.UTF8.GetBytes(Purpose + "\n"
            + entry.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n"
            + entry.Kind + "\n"
            + entry.ModuleId + "\n"
            + entry.Sha256.ToUpperInvariant() + "\n");

    /// <summary>The SHA-256 thumbprint of a base64 DER certificate, or null when it does not load.</summary>
    public static string? Thumbprint(string? certificate)
    {
        if (string.IsNullOrWhiteSpace(certificate))
            return null;
        try
        {
            using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate));
            return cert.GetCertHashString(HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    /// <summary>True when the signature over the statement verifies with the certificate's public key.</summary>
    public static bool Verifies(string certificate, byte[] statement, string signature)
    {
        try
        {
            using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate));
            var bytes = Convert.FromBase64String(signature);
            using var ecdsa = cert.GetECDsaPublicKey();
            if (ecdsa is not null)
                return ecdsa.VerifyData(statement, bytes, HashFor(cert));
            using var rsa = cert.GetRSAPublicKey();
            return rsa?.VerifyData(statement, bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) == true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Saves a participant's public certificate. Refused once the charter is sealed.</summary>
    public static IReadOnlyList<string> Enroll(LabProject project, string name, string certificate, DateTimeOffset now)
    {
        var person = project.Participants.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (person is null)
            return [name + " is not a participant. Save the roster first."];
        if (LabSeals.IsSealed(project, LabSeals.Charter))
            return ["The charter is sealed, so its keys are fixed. Break the charter's seal to change a key."];
        if (CertificateProblem(certificate) is { } problem)
            return [problem];
        person.SigningCertificate = certificate;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>
    /// The keys in force for an entry: name to certificate thumbprint. A charter seal declares its own; any other entry
    /// uses the latest charter seal before it. Empty when the ceremony does not sign.
    /// </summary>
    public static IReadOnlyDictionary<string, string> KeysFor(LabProject project, StepSeal entry)
    {
        if (entry is { ModuleId: LabSeals.Charter, Kind: LabSeals.KindSeal })
            return Parse(entry.Keys);
        var index = project.Seals.IndexOf(entry);
        if (index < 0)
            index = project.Seals.Count;
        var charter = project.Seals.Take(index).LastOrDefault(item => item is { ModuleId: LabSeals.Charter, Kind: LabSeals.KindSeal });
        return charter is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : Parse(charter.Keys);
    }

    /// <summary>Who signs an entry: everyone for the charter and the closeout, the operator and witness for a step, and everyone who agreed to a break.</summary>
    public static IReadOnlyList<string> Signers(LabProject project, StepSeal entry) =>
        Signers(entry, KeysFor(project, entry), project.Participants.Select(person => person.Name));

    private static IReadOnlyList<string> Signers(StepSeal entry, IReadOnlyDictionary<string, string> keys, IEnumerable<string> participants)
    {
        IEnumerable<string> names = entry.Kind == LabSeals.KindBreak
            ? entry.AgreedBy
            : entry.ModuleId == LabSeals.Charter || (entry.ModuleId == LabSeals.Closeout && entry.Present.Count == 0)
                ? (keys.Count > 0 ? keys.Keys : participants)
                // Under the charter's quorum, everyone present signs; before it, the operator and the witness.
                : new[] { entry.OperatorName, entry.WitnessName }.Concat(entry.Present);
        return names.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The signers who have not signed yet. Empty when the ceremony does not sign.</summary>
    public static IReadOnlyList<string> Missing(LabProject project, StepSeal entry)
    {
        if (KeysFor(project, entry).Count == 0)
            return [];
        return Signers(project, entry)
            .Where(name => !entry.Signatures.Any(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>Checks one signature against the key in force for its signer, and adds it. Returns what is wrong, or null.</summary>
    public static string? Accept(LabProject project, StepSeal entry, SealSignature signature)
    {
        var keys = KeysFor(project, entry);
        if (!keys.TryGetValue(signature.Name, out var thumbprint))
            return signature.Name + " has no key on the sealed charter.";
        var person = project.Participants.FirstOrDefault(item => string.Equals(item.Name, signature.Name, StringComparison.OrdinalIgnoreCase));
        var certificate = signature.Certificate is { Length: > 0 } given ? given : person?.SigningCertificate ?? "";
        if (!string.Equals(Thumbprint(certificate), thumbprint, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(signature.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase))
            return signature.Name + " signed with a different key from the one on the charter.";
        if (!ValidAt(certificate, entry.At))
            return signature.Name + "'s key is not valid at " + entry.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                + " UTC: a ceremony key lasts " + ValidityDays + " days. Break the charter's seal to give everyone new keys.";
        if (!Verifies(certificate, Statement(entry), signature.Signature))
            return signature.Name + "'s signature does not verify.";
        signature.Name = keys.Keys.First(name => string.Equals(name, signature.Name, StringComparison.OrdinalIgnoreCase));
        signature.Certificate = certificate;
        entry.Signatures.RemoveAll(item => string.Equals(item.Name, signature.Name, StringComparison.OrdinalIgnoreCase));
        entry.Signatures.Add(signature);
        return null;
    }

    /// <summary>Asks every missing signer to sign, in turn. Stops at the first who does not, or whose signature fails.</summary>
    public static IReadOnlyList<string> Sign(LabProject project, StepSeal entry, SealSigner signer)
    {
        foreach (var name in Missing(project, entry))
        {
            var person = project.Participants.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (person is null)
                return [name + " is not a participant."];
            var signature = signer(person, Statement(entry));
            if (signature is null)
                return [name + " did not sign."];
            if (Accept(project, entry, signature) is { } error)
                return [error];
        }

        return [];
    }

    /// <summary>Checks an entry's signatures against the keys in force. Returns what is wrong, or null.</summary>
    internal static string? Check(StepSeal entry, IReadOnlyDictionary<string, string> keys, IEnumerable<string> participants)
    {
        if (keys.Count == 0)
            return null;
        var statement = Statement(entry);
        foreach (var name in Signers(entry, keys, participants))
        {
            if (!keys.TryGetValue(name, out var thumbprint))
                return name + " agreed to seal #" + entry.Number + " but has no key on the charter.";
            var signature = entry.Signatures.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (signature is null)
                return "Seal #" + entry.Number + " is missing " + name + "'s signature.";
            if (!string.Equals(signature.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Thumbprint(signature.Certificate), thumbprint, StringComparison.OrdinalIgnoreCase)
                || !Verifies(signature.Certificate, statement, signature.Signature))
                return name + "'s signature on seal #" + entry.Number + " does not verify.";
            if (!ValidAt(signature.Certificate, entry.At))
                return name + "'s key was not valid when seal #" + entry.Number + " was made.";
        }

        return null;
    }

    internal static Dictionary<string, string> Parse(IEnumerable<string> keys)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in keys)
        {
            var bar = line.LastIndexOf('|');
            if (bar > 0)
                map[line[..bar]] = line[(bar + 1)..];
        }

        return map;
    }
}
