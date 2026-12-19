# Lab standalone root CA

These scripts are the offline-root half of a two-machine lab. Run both on a workgroup lab machine, in an elevated session.

`New-LabRootCa.ps1` writes `C:\Windows\CAPolicy.inf` before it installs the standalone root, and leaves the file there so renewal uses the same rules. A copy is in `D:\PkiFoundry`. The root certificate has no CRL or AIA address. Renewal keeps the key length and hash from the install, and the signature stays PKCS#1 v1.5. `-IssuesSubordinate` means this root signs one issuing CA: the root certificate itself is not path-limited, and `Policy\CAPathLength` is set to 1 so the issuing certificate is born with path length 0. Without that switch the file sets `PathLength=0` on the root certificate.

It then sets what the root needs before it signs a subordinate:

- `CRLPublicationURLs` and `CACertPublicationURLs`: the local CertEnroll folder (publish only), an LDAP CDP and AIA in the forest when `-ForestDnsName` is given, and HTTP locations when `-HttpBaseUrl` is given
- `DSConfigDN` from `-ForestDnsName`, so `%6` resolves on a workgroup machine
- a 26-week CRL with a 2-week overlap, and no delta CRLs
- a 5-year validity for the subordinate certificate it issues

Then it restarts Certificate Services and publishes the first CRL. The root certificate is valid for 10 years. If you give neither `-ForestDnsName` nor `-HttpBaseUrl`, the script makes you type `CONTINUE`. Without one of them, revocation checking of the subordinate fails.

```powershell
.\New-LabRootCa.ps1 -Lab -CACommonName 'Lab Root CA' -KeyAlgorithm RSA-4096 -ForestDnsName lab.example
```

`Approve-LabSubordinateRequest.ps1` issues the enterprise CA request on this root with `certreq -submit`, `certutil -resubmit`, and `certreq -retrieve`. Before it submits, it sets `Policy\CAPathLength` to 1 and restarts Certificate Services, so the issued certificate has path length 0. It prints the request first and asks you to type the subject's common name.

```powershell
.\Approve-LabSubordinateRequest.ps1 -Lab -RequestFile .\lab-issuing.req -CertificateFile .\lab-issuing.cer
```

Carry the issued certificate, the root `.crt`, and the root `.crl` from `C:\Windows\System32\CertSrv\CertEnroll` to the enterprise CA machine.

## Getting files to and from the root

The root has no network, and PKI Foundry for AD CS does not count on copy and paste reaching it. The CA design asks how files travel: a transfer disk the Hyper-V host attaches and detaches (the lab default), a USB drive, or copy and paste through Enhanced session or RDP. With the disk or the drive, the guides give one line per move: on the host, fill the disk and attach it to the VM; in the VM, bring it online and copy its files into `D:\PkiFoundry`; in the VM, put files on it and take it offline; on the host, detach it or move it to the next VM. The disk and the drive are found by their label, `P0TRANSFER`, never by a drive letter.

With ML-DSA, the root also needs the 2026-05 cumulative update (KB5087539) or later. Patch the template before the first VM (see `hyperv-vms\README.md`). Otherwise the Root CA guide carries the `.msu` files in on the disk and installs them with `Add-WindowsPackage -Online`.
