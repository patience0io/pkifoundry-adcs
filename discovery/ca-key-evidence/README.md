# Installed CA key observation, module 1

Run locally on the installed CA using 64-bit Windows PowerShell 5.1. Use an account approved to read the CA configuration and key metadata. Keep offline roots disconnected. Use a fresh session and a new JSON filename in an existing protected local folder.

```powershell
Set-Location C:\PkiFoundry
.\Get-LabCaKeyEvidence.ps1 -OutputPath C:\PkiFoundry\ca-key-01.json
Get-FileHash -Algorithm SHA256 -LiteralPath .\ca-key-01.json
```

Record the script digest, output digest, UTC time, CA installation reference, operator, host and guest assignment separately. Repeat after restarting CertSvc and after a cold boot. Match each observation to the [validation matrix](../../docs/hardened-validation.md). Treat machine and CA identifiers as sensitive infrastructure metadata. Transfer the file through the approved evidence process. Keep it out of report attachments.

## Reading the observation

- The active local CertSvc registry configuration must identify exactly one certificate hash. The collector requires that exact CA certificate in LocalMachine My and checks the selection again before writing. Missing, malformed or multiple hashes stop collection, including some renewed CAs. Review these separately. Never select by subject name or newest date.
- The thumbprint identifies the certificate. The public key ID is SHA-256 of its original DER SubjectPublicKeyInfo, including algorithm parameters. The certificate length and curve describe the public key. The separate key algorithm and length come from the associated CNG handle.
- The collector requests a silent CNG public-key comparison without healing or requesting a cached handle. A mismatch, denied access or unavailable association leaves all handle properties unknown. Legacy CSP and interactive-only providers are outside this probe. No sign test, export attempt or provider configuration change occurs. The embedded Windows API helper requires Add-Type support.
- Provider name, implementation flags, machine scope, key length, algorithm, container digest and export policy are independent observations. A null property means unreadable or unsupported. The optional container digest covers the raw CNG Unique Name bytes. It is a correlation aid only.
- Export mask bits 1, 2, 4 and 8 indicate export, plaintext export, archival and plaintext archival permissions respectively. Retain unrecognized bits. A zero mask on a reopened key cannot establish the original handle's one-time archival permissions. See [Microsoft CNG properties](https://learn.microsoft.com/en-us/windows/win32/seccng/key-storage-property-identifiers).
- Machine UUID, guest platform hint and local TPM presence are separate observations. A guest hint or provider label cannot establish a physical boundary, actual key origin or host authorization. A read failure stays unknown.

## Scope

HV-002A supplies [the observation schema](../../schemas/discovery.ca-key-evidence.v1.json) and [synthetic fixtures](../../fixtures/discovery). It does not collect generation evidence, change the CA, import observations into the desktop or award policy credit. JSON is unsigned. Keep evidence custody and independent review separate. A synthetic marker is mandatory and fixtures never qualify as operational evidence.

Use [Check installed root or Installed key evidence](../../docs/hardened-ca-keys.md#after-installation) in the desktop to match the observation to the installation. Preserve completed events separately. For an existing PKI, the LocalCa and RootAudit checks in Assess provide a separate review of the current certificate and key.

Live acceptance remains open for Server 2025 and 2022, RSA-2048 and ECDSA P-384, and both CA tiers. Record the provider's actual property support, inspect export and archival flags, compare the SPKI digest independently and record unavailable fields without guessing.
