# Lab Enterprise Root CA (one tier)

`New-LabEnterpriseRootCa.ps1` installs a single online Enterprise Root CA on a domain-joined lab machine. Use it when the recorded design is AD-integrated with one tier. A design with a separate root uses `build/lab/root-ca` and `build/lab/enterprise-subordinate-ca` instead.

```powershell
.\New-LabEnterpriseRootCa.ps1 -Lab -CACommonName 'Lab Root CA' -KeyAlgorithm RSA-4096
```

`-KeyAlgorithm` is required. The script checks that the session is a member of Enterprise Admins and refuses a computer that already has a CA. The certificate is valid for 5 years. Before the install it writes `C:\Windows\CAPolicy.inf` with path length 0, so this CA cannot sign a subordinate. `-PolicyUrl` adds the lab certificate policy. The OID is the sample from Microsoft's CAPolicy.inf guide. This version does not write the practice statement that URL names.

An online enterprise root, and a CA on a domain controller, are lab shapes. Microsoft does not recommend them for production.
