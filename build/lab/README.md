# Lab build scripts

Everything under `build/` changes infrastructure. Everything under `discovery/` only reads it. A test enforces that split. A file under `discovery/` that installs a role, writes the CA registry, or creates directory objects fails the build.

These scripts are for an isolated lab. PKI Foundry for AD CS copies them into a lab's folder after the step that needs them is active. It records a SHA-256 hash for each copy. PKI Foundry for AD CS does not run them.

| Folder | Journey step | Runs on | Changes |
| --- | --- | --- | --- |
| `hyperv-vms` | Create the VMs (when the design picks Hyper-V script) | Hyper-V host | Creates the internal lab switch and one generation 2 VM per inventory machine from a sysprepped template VHDX, with an optional second adapter |
| `vmware-vms` | Create the VMs (VMware) (when the design picks VMware Workstation Pro) | VMware Workstation Pro host | Makes independent full clones, or linked clones for the servers you name, on the lab's host-only VMnet with a fixed MAC address; a second script adds a USB controller and power-on USB devices to one VM |
| `ad-ds-dns` | Forest | Workgroup lab VM (LAB-DC01) | Installs AD DS and DNS and creates the forest named in the directory target: the forest root, when the design has a child domain |
| `ad-ds-child` | Child domain (when the design has a forest root and a child domain) | Second workgroup lab VM (LAB-DC02) | Installs AD DS and DNS and creates the child domain the servers join, under the forest root |
| `ad-baseline` | Tier 0 baseline (optional) | Lab domain controller | Creates Tier 0 OUs, a group, and one admin account |
| `domain-join` | Join the servers | Each workgroup member server and the client | Joins the computer to the lab domain after checking its name, DNS server, and a domain controller; does not restart |
| `enterprise-root-ca` | Enterprise root CA (one tier) | Domain-joined lab VM | Installs an online Enterprise Root CA |
| `root-ca` | Root CA | Workgroup lab VM | Installs and configures a standalone root, then issues the subordinate request |
| `enterprise-subordinate-ca` | Issuing CA | Domain-joined lab VM | Requests, then completes, an Enterprise Subordinate CA |
| `pki-web` | PKI web server (when the design publishes CRLs) | Lab PKI web server | Installs IIS and serves a folder, and optionally a share, for CRLs and CA certificates |
| `ca-publishing` | Publish CRLs | Each online lab CA | Rewrites the CA's CDP and AIA to the web server, adds the OCSP URL, publishes a CRL |
| `online-responder` | Online Responder (CRL + OCSP, enterprise CA) | Enterprise CA, then the responder | Lets the responder enroll for OCSP signing, installs the Online Responder, adds a revocation configuration, and has the CA export its issued serial numbers |
| `hsm-simulator` | Enterprise HSM simulator (when the design adds it), and ML-DSA in the HSM simulator (with an ML-DSA hierarchy) | LAB-HSM01, each offline CA, then each RSA or ECDSA CA | Installs Utimaco's SecurityServer simulator from an installer you bring and starts it at startup; on each CA, installs the Utimaco CNG provider, adds an HSM user that signs in with a key file, and writes `cs_cng.cfg`; runs Utimaco's `qptool2` against the Quantum Protect simulator |

Every script:

- requires `-Lab`, an elevated session, and Windows PowerShell 5.1
- asks you to type the domain, account, or CA name again before it changes anything (the VM scripts ask you to type CONFIRM)
- refuses a machine that is in the wrong state, such as a joined computer for a new forest or a computer that already has a CA
- never stores a password and never restarts the computer (`Set-LabCaPublishing.ps1` restarts the Certificate Services service)

Every script also has a plain-English code summary in `content/catalogs/script-summaries.json`, which the app shows behind its **What it does** chip. A new script needs one: a test fails for a script under `build/` or `discovery/` that has none. Keep each summary short and true to the script; the guard rails in the popup are read from the script's text, not from the summary.

The CA scripts take a required `-KeyAlgorithm`: `RSA-2048`, `RSA-3072`, `RSA-4096`, `ECDSA-P256`, `ECDSA-P384`, `ECDSA-P521`, `ML-DSA-44`, `ML-DSA-65`, or `ML-DSA-87`. The design step records the algorithm and its size (RSA bits, ECDSA curve, or ML-DSA parameter set; 4096, P-384, or ML-DSA-65 when left unanswered), and each CA step uses its own hierarchy’s algorithm. The root and issuer each generate their own key and may use different providers. A lab design on Windows Server 2022 cannot choose ML-DSA, and an ML-DSA design cannot choose 2022. ML-DSA needs Windows Server 2025 with the 2026-05 security update (KB5087539) or later. The scripts stop if `certutil -csplist` does not list the parameter set.

Use the generated commands for the selected [CA keys and validity](../../docs/hardened-ca-keys.md). The steps below show the order only. A Single-tier lab runs the standalone root installation without a subordinate request. Its issuance limit is at most five years and cannot exceed the root term.

## Two-tier order

1. `root-ca\New-LabRootCa.ps1 -ForestDnsName lab.example` on the workgroup root. This sets DSConfigDN, the LDAP CDP and AIA, a 26-week CRL, and the chosen issuance period. It then publishes the first CRL.
2. `enterprise-subordinate-ca\New-LabEnterpriseSubordinateCa.ps1 -RequestFile …` on the domain-joined machine. This run does not publish the default certificate templates.
3. `root-ca\Approve-LabSubordinateRequest.ps1` on the root. The generated command checks the active parent and issuance settings before signing and the actual certificate after retrieval.
4. `enterprise-subordinate-ca\New-LabEnterpriseSubordinateCa.ps1 -IssuedCertificate … -RootCertificate … -RootCrl … -RootServerName …`. This publishes the root to AD with `-dspublish`, trusts the root locally, installs the certificate, and starts CertSvc.
5. `certutil -verify -urlfetch <issued.cer>` on a domain member, to check the chain and the CRL locations of what was built.

Steps 1 to 4 follow Microsoft's AD CS two-tier test lab guide. The root's CRL is valid for 26 weeks. Power the root on and run `certutil -crl` before that CRL expires, then publish the new CRL again with `certutil -dspublish`.

## Revocation publishing order

When the design publishes CRLs, the inventory adds LAB-PKIWEB01, and LAB-OCSP01 for CRL + OCSP. These are the suggested names. Rename them in the inventory pane before you build the VMs, and the commands follow.

1. `pki-web\New-LabPkiWebServer.ps1 -PublisherAccount 'LAB\LAB-ISSCA01$'` on the web server, then a `pki` CNAME for it on the domain controller.
2. Pass `-HttpBaseUrl http://pki.lab.example/pki` to the root script, so the issuing CA's certificate carries the HTTP CDP and AIA. Copy the root's .crl and .crt into `C:\PKI` on the web server.
3. `ca-publishing\Set-LabCaPublishing.ps1 -HttpBaseUrl http://pki.lab.example/pki -PublishShare \\LAB-PKIWEB01.lab.example\PKI` on each online CA right after it is installed. Add `-OcspUrl http://LAB-OCSP01.lab.example/ocsp` for CRL + OCSP.
4. For CRL + OCSP: `online-responder\New-LabOnlineResponder.ps1 -PrepareCa -ResponderComputer LAB-OCSP01` on the CA, then the install run on LAB-OCSP01, then `-ExportSerials -ResponderComputer LAB-OCSP01` on the CA.
5. Issue a test certificate and run `certutil -verify -urlfetch` on it.

The app shows each of these lines with the names from your design.
