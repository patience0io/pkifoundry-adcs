# What has been tested

This page says what the automated checks cover in 0.28.0, what still needs a real machine, and what to record if you test it. Nothing here certifies a CA, a device or a module.

## Covered by automated tests

| Area | How it is checked |
|---|---|
| Designs, plans, commands, reports and scoring | Domain tests, with fixtures and fixed dates |
| Labs saved by 0.27.0 | Six saved labs open, keep their settings and still pass their checks |
| Hyper-V and VMware scripts, issuance limits and the root ceremony scripts | PowerShell tests, with stand-ins for Hyper-V, `vmrun` and the CA |
| The app's pages | A walkthrough with UI Automation, in temporary labs |
| Every script | Parsed by Windows PowerShell 5.1 |

A physical TPM 2.0 on a workstation held RSA keys up to 2048 bits and ECDSA P-256 and P-384 with Microsoft Platform Crypto Provider. That says nothing about a virtual TPM or another device. Check each CA's own device before you choose a key size.

## Not tested yet

Each of these needs a real host, CA or device. If you try one, [tell us what happened](https://github.com/patience0io/pkifoundry-adcs/issues).

### Hosts and scripts

1. **Hyper-V:** one server with its own disk, and one that shares the template. Does the first still start after the template is renamed?
2. **VMware Workstation Pro:** a full clone without a virtual TPM, one with, and an offline root. Does the clone still start after the template is moved?
3. **Windows 11:** the local account steps from an ISO, on an isolated network.
4. **First boot, readiness and one CA install** from `C:\PkiFoundry`.
5. **A 0.27.0 lab on D:**, opened in this version, with one more VM built.
6. **The root ceremony rehearsal,** from charter to closeout.
7. **Online Responder:** the audit setting, the issued serial number folder, and the answer for a serial number that is not in it.
8. **HSM simulator:** remote connections, a restart, and sign-in for the CA service.

### CA keys

Test each on Windows Server 2025, then 2022 where it is supported. Start with the Hardened profile.

| Device | Keys to try | What to check |
|---|---|---|
| Hyper-V virtual TPM, one per CA | RSA-2048 where its lifetime allows, ECDSA P-384 | Host and guest match, an unsupported size is refused, restart and cold boot, VM protection and recovery |
| VMware virtual TPM in an encrypted VM | The same | Encryption and assignment, cold boot, loss of the host |
| Physical TPM | What the device reports | Device limits, and no effect on CAs that use another provider |
| Dedicated HSM, including YubiHSM 2 | What the vendor supports | Unattended service, offline disconnect, wrapped backup and restore |
| Smart card or PIV token | What the provider supports | Reconnect after boot, and signing without a prompt |

### Workloads

| Workload | CA key | What counts as working |
|---|---|---|
| LDAPS, StartTLS and ADWS | RSA | A bind and a query over each one |
| Smart card sign-in | RSA | An interactive sign-in |
| NPS and VPN | RSA | An EAP-TLS sign-in and an IKEv2 connection |
| NDES and appliances | RSA | The device enrolls and accepts the certificate |
| IIS and RDP | ECDSA P-384 | Each endpoint presents the certificate you expect |
| Code signing | RSA | A signed file verifies, with its trust path |
| Revocation | Every hierarchy | CRL and OCSP answers for a valid and a revoked certificate |
| ML-DSA | Its own hierarchy | Only the client and operation you tested |

## How to test a CA key

The [operator guide](hardened-ca-keys.md) has the steps in the app. For a test worth trusting:

1. **Before the key exists,** record the host, guest, firmware and provider versions. Run the disposable key check on the CA and confirm that it cleaned up. Turn on whatever audit log the device or provider has, because creation records cannot be made later.
2. **Install** with the generated command. Keep both event files, the started one and the finished one. If there is a start without a finish, look at the CA before you try again.
3. **Mark the CA installed in Foundry, then collect the key evidence.** Compare the certificate thumbprint and the public key's SHA-256 with your own records.
4. **Review custody, generation and export separately,** using the table below.
5. **Restart the service, then cold boot the machine,** and collect again. The key, provider and thumbprint should match, and the CA should sign a CRL.
6. **Test recovery** on another host, or carry out the rebuild you allowed instead.

<a id="evidence"></a>

| Control | Earns credit when | Stays open or fails when |
|---|---|---|
| Custody | The machine, key and provider match the device you chose, and someone reviewed that mapping | Software or a conflicting provider fails it. A device nobody has confirmed stays open. |
| Generation | Attestation, a device audit log or a provider creation record shows a new key, with import and reuse ruled out | A request for a new key is not proof. High Assurance needs native proof, and a virtual TPM cannot give it. |
| Export | The current export policy and the policy at creation were both reviewed | Plaintext export or archival fails it. Flags nobody can explain stay open. |

Keep the original files outside the lab folder, and link only to references without private details. Foundry records a reviewer's conclusion. It does not verify an attestation signature.
