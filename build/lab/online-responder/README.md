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
2. Adds a revocation configuration that reads the CA's CRL from `-CrlUrl`, enrolls and renews its signing certificate automatically, refreshes every 15 minutes, and signs with SHA-256.

Each run asks you to type a name before it changes anything. The script refuses a computer that is not domain-joined, a responder that has a CA, and a revocation configuration that already exists. It does not restart the computer.

Check the result in the Online Responder Management console. The configuration should show **Working** once the signing certificate is enrolled.
