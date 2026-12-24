using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>Read one public certificate locally. Do not build a chain or consult trust stores.</summary>
public sealed record CertificateInspection(string Subject, string Issuer, string PublicKey, string Signature, string Sha256)
{
    public const int MaxBytes = 1024 * 1024;

    public static string Describe(Oid oid)
    {
        var label = oid.Value switch
        {
            "2.16.840.1.101.3.4.3.17" => "ML-DSA-44",
            "2.16.840.1.101.3.4.3.18" => "ML-DSA-65",
            "2.16.840.1.101.3.4.3.19" => "ML-DSA-87",
            "1.2.840.10045.2.1" => "EC",
            "1.2.840.113549.1.1.1" => "RSA",
            _ => oid.FriendlyName == oid.Value ? null : oid.FriendlyName
        };
        return (label ?? "Unrecognized algorithm") + " · " + oid.Value;
    }

    public static CertificateInspection Read(byte[] data)
    {
        if (data.Length is 0 or > MaxBytes) throw new InvalidDataException("Choose one public certificate up to 1 MB.");
        if (data[0] != 0x30)
        {
            var pem = Encoding.ASCII.GetString(data).Trim();
            if (!PemEncoding.TryFind(pem, out var fields) || pem[fields.Label] != "CERTIFICATE" || pem[fields.Location] != pem)
                throw new InvalidDataException("Choose one public certificate without keys or extra PEM blocks.");
            data = Convert.FromBase64String(pem[fields.Base64Data]);
        }
        using var cert = X509CertificateLoader.LoadCertificate(data);
        if (!data.AsSpan().SequenceEqual(cert.RawDataMemory.Span))
            throw new InvalidDataException("Expected one DER certificate.");
        return new(cert.Subject, cert.Issuer, Describe(cert.PublicKey.Oid), Describe(cert.SignatureAlgorithm),
            cert.GetCertHashString(HashAlgorithmName.SHA256));
    }
}
