# Lab enterprise subordinate CA

`New-LabEnterpriseSubordinateCa.ps1` is the issuing-CA half of a two-machine lab. Use it after the standalone root from `build/lab/root-ca` exists and the forest is checked. Both runs happen on the domain-joined lab machine, in an elevated session, as an Enterprise Admin.

Use the generated commands for this issuer and its own parent. The examples show a Standard lab with a five-year issuer. The request uses `-IssuingValidityYears` for renewal settings. The [root approval](../root-ca/README.md) checks the installed root's issuance period. Keep the generated provider and preflight arguments on the applicable steps.

The request run writes `C:\Windows\CAPolicy.inf` and then a request. The file does not set a path length: the root sets that on the certificate it issues. `-PolicyUrl` adds the lab certificate policy. The OID is the sample from Microsoft's CAPolicy.inf guide, and this version does not write the practice statement that URL names. The install run does not rewrite the file. The request run does not publish the default certificate templates on this CA. The template definitions are still installed in Active Directory, and a later step can publish the one template it needs:

```powershell
.\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName 'Lab Issuing CA' -KeyAlgorithm RSA-4096 -RequestFile C:\PkiFoundry\lab-issuing.req
```

Issue the request on the root with `Approve-LabSubordinateRequest.ps1`. Bring back the issued certificate, the root certificate, and the root CRL.

The install run checks that the root is self-signed and that it issued the certificate. With `-PlannedYears` it also checks the name, issuer and validity against the plan before publishing. Retain `-ParentThumbprint`, `-ExpiryLimit` and `-LastSignature` when supplied. Review any shorter term and stop if it cannot cover the approved signing schedule. It then runs `certutil -dspublish` for the root certificate (`RootCA`) and the root CRL (into the root server's CDP container), adds both to this machine's Root store, runs `certutil -installcert`, and starts CertSvc:

```powershell
.\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName 'Lab Issuing CA' -IssuedCertificate .\lab-issuing.cer -RootCertificate '.\ROOT01_Lab Root CA.crt' -RootCrl '.\Lab Root CA.crl' -RootServerName ROOT01 -PlannedYears 5 -ExpiryLimit 2035-12-31
```

For Hardened evidence retain the completed request, approval and completion events. A `.started.json` file only records an attempt. Match the public key through all three events and the [installed CA observation](../../../discovery/ca-key-evidence/README.md).

Then check the result with `certutil -verify -urlfetch .\lab-issuing.cer`.

Version 1 ran `certutil -installcert` alone. On a machine that does not trust the root, or cannot read its CRL, that fails with an untrusted-root or `0x80092013` (revocation offline) error, and it never started the service.
