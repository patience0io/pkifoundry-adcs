# Lab CA publishing

`Set-LabCaPublishing.ps1` points an online lab CA's CRL distribution points (CDP) and authority information access (AIA) at the PKI web server. Run it on each online CA right after the CA is installed, before it issues certificates. PKI Foundry for AD CS shows the command for your design on the **Publishing** step.

## What it does

1. Derives a clean, space-free lowercase URL slug from the CA name (or `-FilePrefix`) so URLs never contain `%20` and never expose the CA server's internal DNS hostname (`%1_`).
2. Replaces `CRLPublicationURLs` and `CACertPublicationURLs` with: the local CertEnroll folder; **HTTP first** (`-HttpBaseUrl`, included in issued certificates); AD LDAP (publish-only by default, or embedded after HTTP when `-IncludeLdapInCerts` is passed); `-OcspUrl` (when given); and `-PublishShare` (server-side CRL write only, never embedded in certificates and never added to AIA).
3. Prints the new lists and asks you to type the CA name.
4. Restarts Certificate Services, publishes a new CRL, copies the CA certificate as `<slug>.crt` to `-PublishShare`, and runs a read-only HTTP `HEAD` check against the published `.crl` and `.crt` URLs.

## What it does not do

It does not change certificates that were already issued, or the CA's own certificate. It does not install a CA, IIS, or an Online Responder. It restarts the Certificate Services service, not the computer.
