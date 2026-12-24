# Choose a PKI experiment

Open **Explore labs**. Choose a preset to preview its requirements and estimated hands-on time after Windows setup. Allow extra time for installation, downloads, hardware and witness coordination.

| Starting point | What to try |
|---|---|
| Standalone ML-DSA root | Issue a certificate on one workgroup server |
| AD-integrated ML-DSA | Test code signing with an offline root and enterprise issuer |
| Hardened ML-DSA | Rehearse a witnessed ceremony with a compatible HSM KSP for each CA |
| Root key ceremony | Practice the people and the procedure on one offline machine, alone or with a team |
| Domain controller enrollment | Test domain controller enrollment using one RSA hierarchy |
| Enterprise PKI | Practice enrollment, revocation and recovery across RSA and ECDSA hierarchies |
| Hardened enterprise PKI | Rehearse hardware custody and witnessed operations |

### Root key ceremony rehearsal

One offline workgroup server is enough. The root is a real AD CS root CA; what it signs is a sample.

1. On **Ceremony charter**, start a solo dry run or name your team. Write what the ceremony is for, agree to it and seal it.
2. Create the machine and read it. These steps need no witness.
3. Install the root CA, sign the sample request, revoke it and sign a CRL. Fill in the ceremony sheet on each step before you seal it.
4. Back up the CA and run the restore drill.
5. On **Close the ceremony**, destroy the rehearsal root, its checkpoints and its backups. Print the closeout form. It lists how long each step took.

Never add the rehearsal root to a trusted root store in production, and never reuse its key. To rehearse with the hardware you plan to use, change the root's key storage provider under **CA keys and validity**. Reset the device afterwards, following its vendor's procedure.

### Guided setup

The guide has four pages. They open in any order, and the panel beside them shows the machines, steps and estimated time as you choose.

1. **Goal.** Choose *Try one thing*, *Rehearse a key ceremony* or *Prepare for production*, then a ready-made lab if one fits. All three run only in an isolated lab, and none of them authorizes a production deployment.
2. **What you have.** Say whether Foundry helps you build the machines, you provide them, or they are already running. Running machines, and servers that are already in the domain, start as *in place, stated by you*. Choose who gives the servers their addresses. For an existing test domain, enter its FQDN and NetBIOS name.
   - With **Foundry plans them**, an existing domain also needs its DNS server's IPv4 address, the servers' subnet in CIDR notation, and a default gateway if DNS is on another subnet. Check the planned addresses against your machines.
   - With **My network handles it**, use DHCP or your own fixed addresses. Type the DNS server only if the servers do not use it yet.
   - An existing domain must be a single-domain test forest. Foundry skips its domain controller, DNS and firewall steps, so manage firewall and RPC rules yourself. Joining machines, publishing a CA, templates and policy exercises still change that directory.
3. **Design.** Each row is already filled in from your goal. Select **Change** to edit the hierarchy, keys, key protection or extras. For Hardened ML-DSA, choose a compatible HSM provider for each CA and keep the root hardware local.
4. **Review.** Check the stopping points, the machines and anything that still needs fixing. **Fix it** opens the right page. Leave out a part you don't need yet.

Switch to **Advanced designer** at any time to edit the same answers on one page.

#### Stop early, continue later

A build has up to five stopping points: Foundation, Chain, Operations, Hardening and Use cases. The step list marks each one. When you reach one, open the lab record and stop, or carry on. To add a part to a finished lab, reopen the design and turn on what you want. Steps the change does not affect stay recorded.

The times shown are estimates. They leave out installing Windows, downloads and patching.

#### Prepare for production

Open **Prepare for production** below **Report**. If the lab has another goal, select **Compare with your design** on its report page.

1. Start from **This lab**, from the PKI you assessed, or from assessment files.
2. Fill in what production will use, and why. CA names and addresses start empty. Leave anything you have not decided as it is.
3. Read what the lab did for each decision. *Not rehearsed* means no recorded step did it.
4. Select **Write the pack**. It goes into a new folder under `production` in the lab folder. Start with the open items in `production-pack.html`, and give each one an owner and a date.
5. Print `ceremony-kit.html` for the real ceremony. If you rehearsed on the machine, token or HSM you will use for it, follow the reset checklist first.

The pack is confidential. It is not an approval to deploy, and the CAPolicy drafts need a review before anyone uses them.

To inspect an existing public certificate without a lab, open **Assess** and choose **Inspect a certificate**. Inspection does not install the certificate, validate trust or exercise a client.

## Try the standalone path

1. Select **Standalone ML-DSA root**. Use **Guided setup** for the software defaults or **Choose an HSM and review** for a hardware experiment. A prepared, disposable workgroup server can use manual hosting.
2. Use an isolated Windows Server 2025 machine with KB5087539 or later. Check [Microsoft’s ML-DSA prerequisites](https://learn.microsoft.com/en-us/windows-server/identity/ad-cs/ml-dsa-overview). The online standalone CA signs requests directly. No domain controller, enrollment template or separate Windows client is required.
3. Follow the root guide. Keep the same PowerShell session through submission, approval and retrieval. Check the pending request ID before approval. The exercise creates an ECDSA P-256 subject key. The default issuer signs with ML-DSA-87.
4. Inspect `pqc-test.cer` from the working directory. Compare its public key algorithm with signature OID `2.16.840.1.101.3.4.3.19`. This tests an ML-DSA signature on a certificate with a classical public key. It does not demonstrate an ML-DSA private key on the client, key exchange or end-to-end TLS.
5. For an existing client, transfer only the public certificate. Compare the fingerprint and test chain validation and the intended application operation separately on a representative test system. Record the OS, application, trust configuration and outcome. Avoid installing lab roots in production trust stores.

## Providers and boundaries

A provider name is a plan. Check the vendor's exact Windows KSP version, ML-DSA parameter set, device firmware, service account access, recovery requirements and cost. The CA script checks provider support on the target. Provider registration alone cannot establish device custody. Credentials stay outside Foundry.

- Physical and cloud HSMs need a compatible KSP. Cloud selection requires connected operation and an approved service route. Foundry does not provision cloud accounts, network access or credentials. An offline root needs local hardware.
- For simulation, use **Combine use cases** and choose **Enterprise HSM simulator**. The simulator counts as software. Its separate PKCS#11 exercise does not put an ML-DSA CA key on a hardware device.
- Foundry currently generates enterprise issuing CAs for two-tier labs. It does not generate a standalone subordinate workgroup CA. Keep standalone tests isolated and start a separate enterprise lab for enrollment. Changing the design does not migrate an installed CA or its keys.

## Existing labs and extensions

Saved designs keep their scenario IDs and answers. Opening one does not reapply the advisor. A new recommendation for PQC alone now selects single-tier. Use **Combine use cases** for a new mix or change use cases inside the designer to review a draft. Add services such as OCSP, audit or backups when they support the experiment. A security assessment measures controls in context. Its score does not rank learning outcomes.
