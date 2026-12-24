# Lab Online Responder

`New-LabOnlineResponder.ps1` sets up an Online Responder (OCSP) for a lab enterprise CA. PKI Foundry for AD CS shows both commands for your design on the **OCSP** step. That step appears when the design picks CRL + OCSP with an enterprise CA.

Run `Set-LabCaPublishing.ps1 -OcspUrl` on the CA first, so issued certificates carry the OCSP location.

## First run, on the enterprise CA (`-PrepareCa`)

As an Enterprise Admin, elevated:

1. Finds the responder's computer account.
2. Grants it Read and Enroll on the `OCSPResponseSigning` template in AD.
3. Adds that template to the CA, if it is not there yet.

## Second run, on the responder

On the domain-joined responder, elevated:

1. Installs `ADCS-Online-Cert` and configures the Online Responder.
2. Adds a revocation configuration that reads the CA's CRL from `-CrlUrl`, enrolls and renews its signing certificate automatically, refreshes every 15 minutes, and signs with SHA-256 (`NoHash` for ML-DSA).
3. Creates `C:\OcspIssuedSerials\<CA name>`, shares the parent as `OcspSerials$`, lets only the CA's computer account write its folder, and points the configuration's `IssuedSerialNumbersDirectories` at it. This is the change in Microsoft KB 2960124. Without it, an Online Responder answers *good* for any serial number that is not on the CRL, even one the CA never issued.
4. Turns on Online Responder auditing (service, configuration, security and requests, in the Security log under Certification Services) and restarts the Online Responder service.

Run it again where the configuration already exists and it adds steps 3 and 4 to that configuration.

## Third run, back on the enterprise CA (`-ExportSerials`)

Right after the second run, elevated:

1. Writes `Export-LabIssuedSerials.ps1` into `%ProgramData%\PkiFoundry`, which only SYSTEM and Administrators can change.
2. Registers the task **PKI Foundry - Export issued serial numbers**. Every `-ExportEveryMinutes` minutes (15 by default), as SYSTEM, it lists the certificates the CA issued (`certutil -view`, disposition 20) and writes one empty file per serial number into `\\<responder>\OcspSerials$\<CA name>`.
3. Runs the task once and shows what it wrote. A failed export is logged to `issued-serials.log` and to the Application log (source PKI-Foundry-Alerts, event 4101).

Until the first export, the responder does not answer *good* for any certificate from that CA. After that, a certificate the CA has just issued is answered *good* from the next export on. Run `-ExportSerials` again with another `-ResponderComputer` to add a second responder.

## One responder for several CAs

Each run of the install part adds one revocation configuration, so one Online Responder can answer for several issuing CAs, one configuration per CA. Each configuration enrolls its own signing certificate from its own CA, as RFC 6960 expects. Foundry gives a second RSA or ECDSA hierarchy its own configuration on the same responder. An ML-DSA hierarchy gets a separate responder (OCSP02), which keeps the preview algorithm away from the responder the other hierarchies rely on. The offline root has no OCSP: its CRL is enough.

Each run asks you to type a name before it changes anything. The script refuses a computer that is not domain-joined and a responder that has a CA. It does not restart the computer.

Check the result in the Online Responder Management console. The configuration should show **Working** once the signing certificate is enrolled. To see the serial number check work, look for Certification Services events from the Online Responder in the Security log while you check a certificate.
