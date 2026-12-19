# Lab enterprise subordinate CA

`New-LabEnterpriseSubordinateCa.ps1` is the issuing-CA half of a two-machine lab. Use it after the standalone root from `build/lab/root-ca` exists and the forest is checked. Both runs happen on the domain-joined lab machine, in an elevated session, as an Enterprise Admin.

The request run writes `C:\Windows\CAPolicy.inf` and then a request. The file does not set a path length: the root sets that on the certificate it issues. `-PolicyUrl` adds the lab certificate policy. The OID is the sample from Microsoft's CAPolicy.inf guide, and this version does not write the practice statement that URL names. The install run does not rewrite the file. The request run does not publish the default certificate templates on this CA. The template definitions are still installed in Active Directory, and a later step can publish the one template it needs:

```powershell
.\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName 'Lab Issuing CA' -KeyAlgorithm RSA-4096 -RequestFile D:\PkiFoundry\lab-issuing.req
```

Issue the request on the root with `Approve-LabSubordinateRequest.ps1`. Bring back the issued certificate, the root certificate, and the root CRL.

The install run checks that the root is self-signed and that it issued the certificate. It then runs `certutil -dspublish` for the root certificate (`RootCA`) and the root CRL (into the root server's CDP container), adds both to this machine's Root store, runs `certutil -installcert`, and starts CertSvc:

```powershell
.\New-LabEnterpriseSubordinateCa.ps1 -Lab -CACommonName 'Lab Issuing CA' -IssuedCertificate .\lab-issuing.cer -RootCertificate '.\ROOT01_Lab Root CA.crt' -RootCrl '.\Lab Root CA.crl' -RootServerName ROOT01
```

Then check the result with `certutil -verify -urlfetch .\lab-issuing.cer`.

Version 1 ran `certutil -installcert` alone. On a machine that does not trust the root, or cannot read its CRL, that fails with an untrusted-root or `0x80092013` (revocation offline) error, and it never started the service.
