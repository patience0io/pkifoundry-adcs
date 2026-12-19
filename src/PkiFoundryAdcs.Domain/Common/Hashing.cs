using System.Security.Cryptography;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>SHA-256 as upper-case hex, the format Get-FileHash prints.</summary>
public static class Hashing
{
    public static string FileSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    public static string TextSha256(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
