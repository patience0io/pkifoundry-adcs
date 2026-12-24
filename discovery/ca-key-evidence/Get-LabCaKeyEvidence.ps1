<#
HOW TO USE
On the CA, open 64-bit Windows PowerShell 5.1 and run:
  .\Get-LabCaKeyEvidence.ps1 -OutputPath C:\PkiFoundry\ca-key-evidence.json

Read the configured CA certificate and inspect its associated CNG key silently.
Use a new local file in a protected folder. No signing, key export or configuration
changes. This local observation cannot establish key origin or prior archival.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string] $OutputPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# BEGIN shared CA inspection (standalone collector copies checked by tests)
function Get-SingleCaHash([string[]] $Hashes) {
    if ($Hashes.Count -ne 1) { throw 'Missing or multiple CA hash entries. Review CA renewal history separately.' }
    $value = $Hashes[0] -replace '\s', ''
    if ($value -notmatch '^[a-fA-F0-9]{40}$') { throw 'Invalid configured CA certificate hash.' }
    return $value.ToUpperInvariant()
}

function Get-CaRecord {
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    $active = [string](Get-ItemPropertyValue -LiteralPath $root -Name Active)
    if ($active -notmatch '^[^\\/\x00-\x1f]{1,128}$' -or $active -in @('.', '..')) {
        throw 'No unambiguous local CA configuration.'
    }
    $path = Join-Path $root $active
    $hash = Get-SingleCaHash @(Get-ItemPropertyValue -LiteralPath $path -Name CACertHash)
    $kind = [int](Get-ItemPropertyValue -LiteralPath $path -Name CAType)
    $tier = switch ($kind) {
        0 { 'root' }
        1 { 'issuing' }
        3 { 'root' }
        4 { 'issuing' }
        default { throw 'Unsupported CA type.' }
    }
    return [ordered]@{ name = $active; tier = $tier; thumbprint = $hash }
}

function Initialize-CaInspection {
    if ('Foundry.CaInspectionV1' -as [type]) { return }
    Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Foundry {
    public static class CaInspectionV1 {
        [DllImport("crypt32.dll", SetLastError=true)]
        static extern bool CryptAcquireCertificatePrivateKey(IntPtr certificate, uint flags, IntPtr reserved,
            out IntPtr key, out uint spec, out bool release);
        [DllImport("ncrypt.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int NCryptGetProperty(IntPtr handle, string property, [Out] byte[] data,
            int capacity, out int count, uint flags);
        [DllImport("ncrypt.dll")]
        static extern int NCryptFreeObject(IntPtr handle);

        static string Digest(byte[] bytes) {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }

        // Copy the exact encoded SubjectPublicKeyInfo, including algorithm parameters.
        // Windows PowerShell 5.1 lacks ExportSubjectPublicKeyInfo.
        static int ReadField(byte[] data, ref int pos, int tag, int limit) {
            if (pos + 2 > limit || data[pos++] != tag) throw new FormatException();
            int length = data[pos++];
            if (length >= 128) {
                int size = length & 127;
                if (size == 0 || size > 4 || size > limit - pos) throw new FormatException();
                length = 0;
                for (int i = 0; i < size; i++) length = checked(length * 256 + data[pos++]);
            }
            if (length > limit - pos) throw new FormatException();
            return pos + length;
        }

        public static string PublicKeyId(X509Certificate2 cert) {
            byte[] raw = cert.RawData;
            int p = 0;
            int outer = ReadField(raw, ref p, 48, raw.Length);
            int tbs = ReadField(raw, ref p, 48, outer);
            if (raw[p] == 160) p = ReadField(raw, ref p, 160, tbs);
            // Serial number, signature, issuer, validity, subject.
            foreach (int tag in new int[] { 2, 48, 48, 48, 48 }) p = ReadField(raw, ref p, tag, tbs);
            int first = p;
            int end = ReadField(raw, ref p, 48, tbs);
            var spki = new byte[end - first];
            Buffer.BlockCopy(raw, first, spki, 0, spki.Length);
            return Digest(spki);
        }

        static byte[] Property(IntPtr handle, string name) {
            byte[] bytes = new byte[4096];
            int count;
            if (handle == IntPtr.Zero || NCryptGetProperty(handle, name, bytes, bytes.Length,
                out count, 0x40) != 0 || count <= 0 || count > bytes.Length) return null;
            Array.Resize(ref bytes, count);
            return bytes;
        }

        static uint? Number(IntPtr h, string name) {
            var b = Property(h, name);
            return b != null && b.Length == 4 ? (uint?)BitConverter.ToUInt32(b, 0) : null;
        }

        static string Label(IntPtr h, string name) {
            var b = Property(h, name);
            if (b == null || b.Length % 2 != 0) return null;
            string text = Encoding.Unicode.GetString(b).TrimEnd('\0');
            if (text.Length == 0 || text.Length > 128) return null;
            foreach (char c in text) if (Char.IsControl(c)) return null;
            return text;
        }

        public static Dictionary<string,object> Inspect(X509Certificate2 cert) {
            var result = new Dictionary<string,object> {
                {"association","unavailable"}, {"provider",null}, {"algorithm",null},
                {"lengthBits",null}, {"machineKey",null}, {"implementationFlags",null},
                {"containerSha256",null}, {"exportPolicy",null}
            };
            IntPtr key;
            uint spec;
            bool release;
            // CNG only, silent, no healing, compare public key. Never request handle caching.
            if (!CryptAcquireCertificatePrivateKey(cert.Handle, 0x40000 | 0x40 | 8 | 4,
                IntPtr.Zero, out key, out spec, out release)) {
                uint error = unchecked((uint)Marshal.GetLastWin32Error());
                if (error == 0x80090015) result["association"] = "mismatch"; // NTE_BAD_PUBLIC_KEY
                if (error == 5 || error == 0x80090010) result["association"] = "denied";
                return result;
            }
            try {
                // Cached handles can bypass comparison. Never treat these as verified.
                if (!release || spec != UInt32.MaxValue || key == IntPtr.Zero) return result;
                result["association"] = "matched";
                var ptr = Property(key, "Provider Handle");
                if (ptr != null && ptr.Length == IntPtr.Size) {
                    IntPtr provider = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(ptr,0))
                                                     : new IntPtr(BitConverter.ToInt32(ptr,0));
                    result["provider"] = Label(provider, "Name");
                    result["implementationFlags"] = Number(provider, "Impl Type");
                }
                result["algorithm"] = Label(key, "Algorithm Name");
                result["lengthBits"] = Number(key, "Length");
                uint? type = Number(key, "Key Type");
                if (type.HasValue) result["machineKey"] = (type.Value & 0x20) != 0;
                byte[] id = Property(key, "Unique Name");
                if (id != null) result["containerSha256"] = Digest(id);
                result["exportPolicy"] = Number(key, "Export Policy");
                return result;
            } finally {
                if (release) NCryptFreeObject(key);
                GC.KeepAlive(cert);
            }
        }
    }
}
'@
}

function Get-ExportFacts($Policy) {
    $facts = [ordered]@{ exportAllowed = $null; plaintextExport = $null; archiveAllowed = $null;
        plaintextArchive = $null; unknownBits = $null }
    if ($null -ne $Policy) {
        $facts.exportAllowed = ($Policy -band 1) -ne 0
        $facts.plaintextExport = ($Policy -band 2) -ne 0
        $facts.archiveAllowed = ($Policy -band 4) -ne 0
        $facts.plaintextArchive = ($Policy -band 8) -ne 0
        $facts.unknownBits = [long]$Policy -band 4294967280L
    }
    return $facts
}

function Get-DeviceFacts {
    $facts = [ordered]@{ machineInstance = $null; platformHint = 'unknown'; tpm = 'unknown';
        manufacturerId = $null; manufacturerVersion = $null }
    try {
        $uuid = [guid](Get-CimInstance Win32_ComputerSystemProduct -Property UUID).UUID
        if ($uuid -ne [guid]::Empty -and $uuid.ToString('N') -ne ('f' * 32)) { $facts.machineInstance = $uuid.ToString('D') }
    } catch { $facts.machineInstance = $null }
    try {
        $system = Get-CimInstance Win32_ComputerSystem -Property Manufacturer,Model
        if ($system.Manufacturer -like 'Microsoft*' -and $system.Model -eq 'Virtual Machine') { $facts.platformHint = 'hyperV' }
        elseif ($system.Manufacturer -like 'VMware*') { $facts.platformHint = 'vmware' }
    } catch { $facts.platformHint = 'unknown' }
    try {
        $tpm = Get-CimInstance -Namespace 'root\CIMV2\Security\MicrosoftTpm' -ClassName Win32_Tpm -Property ManufacturerId,ManufacturerVersion
        if ($null -eq $tpm) { $facts.tpm = 'absent' }
        else {
            $facts.tpm = 'present'
            $facts.manufacturerId = $tpm.ManufacturerId
            if ($tpm.ManufacturerVersion -match '^[0-9.]{1,64}$') { $facts.manufacturerVersion = $tpm.ManufacturerVersion }
        }
    } catch { $facts.tpm = 'unknown' }
    return $facts
}

function Get-CertificateFacts([System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate) {
    $curve = switch ([BitConverter]::ToString($Certificate.PublicKey.EncodedParameters.RawData)) {
        '06-08-2A-86-48-CE-3D-03-01-07' { 'P-256' }
        '06-05-2B-81-04-00-22' { 'P-384' }
        '06-05-2B-81-04-00-23' { 'P-521' }
        default { $null }
    }
    $bits = $null
    if ($Certificate.PublicKey.Oid.Value -eq '1.2.840.113549.1.1.1') {
        try { $bits = $Certificate.PublicKey.Key.KeySize } catch { $bits = $null }
    } elseif ($Certificate.PublicKey.Oid.Value -eq '1.2.840.10045.2.1' -and $curve) {
        $bits = [int]$curve.Substring(2)
    }
    return [ordered]@{
        serial = $Certificate.SerialNumber
        lengthBits = $bits
        publicKeyId = [Foundry.CaInspectionV1]::PublicKeyId($Certificate)
        publicKeyOid = $Certificate.PublicKey.Oid.Value
        curve = $curve
        signatureOid = $Certificate.SignatureAlgorithm.Value
        notBefore = $Certificate.NotBefore.ToUniversalTime().ToString('o')
        notAfter = $Certificate.NotAfter.ToUniversalTime().ToString('o')
    }
}

function Read-InstalledCaKey {
    if (-not [Environment]::Is64BitProcess) { throw 'Use a 64-bit PowerShell process.' }
    $ca = Get-CaRecord
    $cert = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $ca.thumbprint)
    try {
        if ($cert.Thumbprint -ne $ca.thumbprint -or -not ($cert.Extensions | Where-Object {
            $_ -is [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension] -and $_.CertificateAuthority
        })) { throw 'Configured certificate is missing or is not a CA certificate.' }
        Initialize-CaInspection
        $key = [Foundry.CaInspectionV1]::Inspect($cert)
        $document = [ordered]@{
            schemaVersion = 'discovery.ca-key-evidence.v1'
            moduleVersion = '1'
            synthetic = $false
            observedAt = [DateTimeOffset]::UtcNow.ToString('o')
            host = [Environment]::MachineName
            device = Get-DeviceFacts
            ca = $ca
            certificate = Get-CertificateFacts $cert
            key = $key
            export = Get-ExportFacts $key['exportPolicy']
        }
        $again = Get-CaRecord
        if ($ca.thumbprint -ne $again.thumbprint -or $ca.name -ne $again.name -or $ca.tier -ne $again.tier) {
            throw 'CA selection changed during collection. Repeat the observation.'
        }
        return $document
    } finally { $cert.Dispose() }
}
# END shared CA inspection

$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ($destination -notmatch '^[A-Za-z]:\\[^:]+\.json$') { throw 'Choose a local JSON file.' }
$document = Read-InstalledCaKey
$json = ConvertTo-Json -InputObject $document -Depth 5
$bytes = [Text.Encoding]::UTF8.GetBytes($json)
$file = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
try { $file.Write($bytes, 0, $bytes.Length) } finally { $file.Dispose() }
