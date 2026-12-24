# Hardened CA key operator guide

Use this guide with [ADR 032](adr/032-hardened-ca-keys.md) and the [validation matrix](hardened-validation.md). Work in an isolated lab. Keep the original project folder and evidence under access control. A report ZIP cannot restore a lab.

## Design a lab

Select **?** on a designer card for a short explanation. You can review the settings for a hierarchy, compare security profiles or see why a choice is disabled without changing the design.

Expand **CA keys and validity**. Choose the algorithm chip to adjust the key parameters for a hierarchy, the device chip to select a provider for one CA, or a year chip to review lifetimes together. A mixed pair shows each role's device and term. Expand **Environment** to change hosting or connectivity.

For a physical or cloud HSM, the provider list shows the entire catalog. Select **KSP** or **CSP** to bring matching HSM providers to the top. Foundry offers CSP only for RSA. A yellow **Legacy** label is advisory. Disabled rows explain which setting conflicts, and typing the same name applies the same checks. You can still enter an unlisted provider by its exact registered name.

The catalog records the vendor, API, device category and status. Confirm support for the actual key size or curve with the provider and device. For example, a CSP name that mentions GOST or DSS prompts an extra RSA check. A selectable entry alone does not establish RSA-4096 support.

When you add ML-DSA to the default Hardened lab, choose a compatible HSM KSP separately for its root and issuer. **Choose HSM** means the provider is still pending. The four RSA and ECDSA CA VMs keep their planned vTPMs. Confirm ML-DSA support on the selected devices before installation.

| Lab | Starting point | What to review |
|---|---|---|
| Single-tier | One online standalone root, software key | Only the root has a CA term. Its issuance limit is the shorter of five years and the root term. |
| Standard 2-tier | Offline root and enterprise issuer, software keys | Select hardware independently for either role. Check each issuer against its own root. |
| Hardened 2-tier | Hardened profile, hardware required | Choose a profile and review the devices and compatibility guidance. Complete preflight before releasing the CA commands. |

Software defaults to Microsoft Software Key Storage Provider. RSA also offers built-in software CSPs. Shared simulator and legacy binding workflows keep their lab-wide storage settings. The preflight and installed-key review steps below apply to Hardened labs.

## Plan compatibility

**Compatibility** beside **Cryptography** shows the planned path or a reason to review it. Continue directly if the defaults fit. Open the chip to include older Windows clients, directory services, certificate authentication or third-party consumers. The use cases and enabled features determine which requirements stay selected. A compatibility card alone does not provision a service or change the selected key family.

![Compatibility requirements with modern Windows, Active Directory and Java selected](images/compatibility.png)

- **Review recommended** is advisory. For older or third-party clients, prefer RSA until the actual application is tested. Select Linux, Java or Appliance to narrow the test cases.
- **RSA required** means a Hardened workload needs an RSA hierarchy under Foundry policy. Select RSA or add it as a parallel hierarchy. Keep ECDSA for compatible services.
- **RSA**, **ECDSA** or **RSA + ECC** describes the design. None of these labels establishes client support.

For example, a Java application using LDAPS needs a trust check and a successful bind and query. It receives no Windows smart card sign-in or ADWS check. Record the actual version and endpoint during Hardened assessment. Open **Client details and exclusions** to review earlier client names and record reasons for exclusions. Exclusion notes do not waive an active workload. Changed requirements or certificate paths require fresh compatibility evidence.

## Lab prerequisites

When you create a lab, expand **Virtual TPM** to see the planned machines. The Hyper-V build script adds vTPMs to the listed CA VMs. On VMware Workstation, encrypt the listed VMs and add their vTPMs manually. The setup summary is informational. A ready lab plan still needs host and guest checks before installation.

![Hardened lab prerequisites with one vTPM summary and two operator questions](images/prerequisites.png)

## Before installation

1. Inspect every hierarchy, including parallel issuers. Preserve a legacy project copy before adopting Hardened.
2. Choose **Hardened**, **Hardened + FIPS 140-3** or **High Assurance**. The profile sets minimum requirements for both tiers. Stricter requirements already saved in a lab remain in effect. Review the suggested last signing date including CRLs and the protection horizon. For Hardened RSA-2048, projected expiry, final signing, protection and evaluation must all be through 2030-12-31 and the minimum must allow 112 bits. If the device cannot support the required RSA key, choose another device. Keep ECDSA P-384 on a compatible separate path.
3. Select the device chip on a CA to choose its hardware. Check disabled choices against the profile, hosting and discovery. Use vTPM for a supported VM or physical TPM for a physical CA. A machine with unknown hosting still needs confirmation. TPMs use the Windows Platform Crypto Provider. For an HSM, pick a catalog KSP or enter the registered name. Legacy CSPs are available only for RSA. Include the device ID, machine instance and host assignment where applicable before preflight. Accept the virtual boundary explicitly where allowed. Review each VM separately in mixed deployments. Collect [version 6 readiness](../discovery/lab-server-readiness/README.md) on the target and, where applicable, the assigned host with the exact guest name. Refresh discovery after 30 days or a relevant change. Unknown, missing or conflicting evidence needs follow-up.
4. Review recovery, device separation and service access. Record loss impact and approval before relying on a rebuild. For a witnessed exception record the independent witness. Mandatory restoration always takes precedence.
5. Where FIPS applies, retain the dated CMVP certificate and security policy reference, status, level, module and firmware versions, OS build, dependencies, approved mode, caveats and coverage for generation and signing. Review interim status explicitly. Block new approvals for historical, revoked, unknown or overdue status. Review again when the configuration changes or sunset approaches.
6. On each CA review the generated provider check. Use a disposable test only when safe for the device. Verify creation, signing, verification and deletion. Resolve a failed test or uncertain cleanup before retrying. Document an approved equivalent and reason when a disposable test is unsuitable, including ML-DSA. A listing alone cannot release installation.
7. Regenerate commands after any change. Check the root and issuer at request, approval and completion. Old exported commands cannot be recalled. Foundry does not run them.

## Choosing certificate lifetimes

Select the key size or either year chip in a hierarchy. In two-tier labs the popup shows the root and issuer together. Shortening the root also shortens its issuer if necessary. A change to RSA leaves the ECDSA hierarchy alone. Older labs keep their shared lifetimes until you edit a hierarchy.

[NIST IR 8547, Table 2](https://nvlpubs.nist.gov/nistpubs/ir/2026/NIST.IR.8547.pdf#page=22) gives RSA and ECDSA the same timeline for new signatures. Both are deprecated after 2030 and disallowed after 2035 under NIST guidance. Some systems have earlier deadlines. Foundry uses **31 December 2035** as the latest planned certificate expiry for both families. This is a lab planning rule. Changing FIPS profiles does not change the NIST timeline.

All three Hardened profiles keep Foundry’s stricter **31 December 2030** cutoff for RSA-2048, suggesting three and two years when they fit. Other classical keys start at up to ten and five years, shortened to fit the remaining whole years. In 2026 the suggestion is nine and five. ML-DSA retains ten and five years. Selecting a profile shortens overlong draft terms and leaves valid shorter terms and installed lifetimes alone.

In Hardened labs, **Signing and protection dates** lets you adjust the planned final signature and protection horizon. **Use suggested** resets both lifetimes and dates. **Cancel** keeps the prior design.

Check actual dates at deployment and before renewal. For two tiers the issuer term must be shorter than the root term and fit the remaining parent lifetime. Foundry uses matching certificate dates where available. Otherwise it projects expiry from the recorded installation date, or from the evaluation date for a planned CA.

An issuer with two years or less in a card-based design caps newly copied classical workload templates at 365 days, preserving shorter terms. Existing templates, OCSP signing and key recovery agent templates keep their separate settings. Review the effective enrollment period against remaining CA validity. Compare actual NotBefore and NotAfter UTC dates to the plan in the Strength review. Record any mismatch even when the key parameters match.

Policy v2 binds reviews to certificate lifetimes. After a term change or upgrade from v1, refresh readiness and preflight for affected CAs and review current evidence. Older decisions remain historical and the installed CA identity is retained.

## Changing a recorded lab

Check the reason beside a stale CA. A changed machine, role, key, provider or term can invalidate the installation record for the current design. Replacing a root also affects its issuer. An issuer-only provider change leaves its root intact. Changing only the issuer term keeps the root installation but requires checking its issuance settings. Review affected steps and regenerate commands. The original records remain in the lab.

For a two-tier build, use the current [root approval command](../build/lab/root-ca/README.md) and [issuer completion command](../build/lab/enterprise-subordinate-ca/README.md). If approval stops, check the active root certificate, its remaining life and the configured issuance period. Foundry does not rewrite an existing issuance period during approval. A shorter certificate needs review even if the operation succeeds. A blocked parent prevents release of that issuer's commands and scripts without blocking a healthy parallel path.

## Provider authentication

Use the vendor's approved procedure directly on the management system. Replace defaults, assign a dedicated identity per CA, restrict signing permissions and verify CertSvc access after restart. Restrict connector access to approved peers. Configure rotation, incident response and auditing. For an offline root record device disconnection after each ceremony.

If the vendor requires stored plaintext, including a registry value, document the requirement, residual signing risk, explicit approval, restricted store permissions, volume and backup protection, connector restrictions, audit review and disconnect plan. Confirm coverage under any required validated configuration. High Assurance forbids this exception. Never put credentials, private key material, recovery secrets or vendor transcripts into Foundry or report fields.

## Assess an existing CA

In **Assess your PKI**, run **LocalCa** on the issuing CA or **RootAudit** on the offline root. Import that one JSON file. Open **CA key protection** for the configured provider, certificate association, machine key and current export flags. A missing or ambiguous certificate hash, denied access or unknown policy leaves the check incomplete. Foundry never tries to export a key. The check cannot establish original generation or historical archival.

## After installation

1. During the [offline ceremony](manual-transfer.md#collect-evidence-during-an-offline-root-installation), collect the observation before closing the transcript. Compare the returned hashes with the witness record. Mark the root installed and open **Check installed root**. Use the returned files directly. If you skipped collection or need another observation, choose **Save collector** and run the [read-only check](../discovery/ca-key-evidence/README.md) locally. Keep the root offline.
2. Select the completed installation event and the new observation. Skip the `.started.json` file. If you witnessed generation, confirm the operator and witness. **Match and save** links both files to this installation and fills in the public identifiers. Keep the original unsigned files and their independently checked hashes in controlled storage.
3. Review the certificate match, provider and export flags. A matched event shows that the installer requested a new key. The witness statement records what people saw. Only independent evidence can verify device origin.

For an issuer, use **Installed key evidence**. For a root without its event, use **Manual identification** and **Advanced import**. Match the certificate thumbprint and SHA-256 of DER SubjectPublicKeyInfo against independent records. Include all three completed issuer events or leave event fields empty. Each new observation replaces the three current reviews and preserves their history.

### Independent technical review
1. Review custody against the actual device mapping. For generation, verify external attestation or native audit evidence, or use the matched creation ceremony where policy permits. Record the witness or solo approval. Existing issuers without a matched chain need an independent continuity reference. For export, check creation-time history and any allowed protected transfers. Never attempt key extraction. See the [evidence each control needs](hardened-validation.md#evidence).
2. Leave unknowns pending. Record contrary evidence only for a documented failure. Recollect and review after remediation, restart, cold boot, relevant changes or expiry. Keep the evidence files and technical proof outside the project. Protect reports as infrastructure records because they include machine identifiers, public-key digests and review references.
3. In the report review the remaining requirements against external documents. Enter the sanitized document ID, collection or exercise time in UTC, reviewer, witness where required and applicable ceremony. Confirm the installed parameters, exercise outcome, module mapping and effective signing permissions.

Record client version and endpoint and review trust and operation separately. A successful handshake followed by a failed bind is a failed operation. Review every selected client class. Reassess after changes and check recorded versus current results before export.

## Reading the results

Compare the host, role, algorithm, provider API, term, expiry source and evidence status in the lab record with the design. The general score uses the weakest active classical key regardless of which hierarchy is primary. A partial set of installations cannot verify the whole lab.

The Hardened assessment covers compatibility, strength, custody, generation, export protection, separation, recovery, FIPS and signing authorization. Verified rows earn one point. Failed, pending and accepted-exception rows stay in the denominator with zero points. Optional FIPS is excluded when off. One failure makes the scope nonconforming. Otherwise pending rows keep it incomplete. Approved exceptions qualify an otherwise passing result. An empty scope is unassessed. Review general posture separately.
