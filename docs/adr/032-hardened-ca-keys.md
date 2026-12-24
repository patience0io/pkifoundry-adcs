# ADR 032 — Hardened CA key policy and evidence

**Accepted for v0.28.0** · Policy `hardened-policy.v2` (HV-001, superseding v1 for new decisions)

Foundry must decide whether a CA can proceed and separately report what the installed CA can demonstrate. Neither a provider name nor a general posture score establishes key custody. These decisions apply to CA signing keys. End-entity templates retain their own requirements.

## 1. Virtual custody and recovery

Allow a vTPM on either tier when policy permits and the operator explicitly accepts the host, hypervisor administrators and VM protection material inside the custody boundary. Physical-only and dedicated HSM requirements still apply. Require distinct offline and online devices. Cloud devices are candidates for issuers only.

Require a recovery plan, loss-impact review, protected backup wherever supported and permitted, and an exercise. Verify VM and vTPM state recovery separately from key export. Where policy permits, accept an unrecoverable root only with permanent loss and full trust redistribution acknowledged. For an issuer, plan replacement under the surviving root, revocation and re-enrollment. Use recorded self-approval in solo mode and an independent witness in witnessed mode. Rebuild approval earns no restoration credit. A successful reviewed exercise can verify preparedness while the exception remains visible.

## 2. Three profiles

| Profile | Minimum FIPS 140-3 level per tier | Recovery and custody |
|---|---|---|
| Hardened (default) | Off unless requested | Device custody, conditional rebuild |
| Hardened + FIPS 140-3 | 1 | Restoration unless policy expressly permits rebuild |
| High Assurance | 3 | Separate dedicated physical HSMs, protected backup and demonstrated restoration |

Tier overrides can tighten the floors. Generate in the selected device and prohibit plaintext key export. Review module, environment and approved services before installation and confirm installed mapping afterwards. Recheck annually or every six months for High Assurance and on material change. These are Foundry policy decisions. Foundry makes no certification claim.

### Certificate lifecycle

The designer caps projected RSA and ECDSA expiry at 2035-12-31 for all three lab types. ML-DSA has no classical cutoff. Single-tier uses its online root to issue for at most five years or the root term, whichever is shorter. In two-tier labs the installed root's issuance period must match the approved issuer term at signing. Check the actual child certificate again at retrieval and installation.

Hardened RSA-2048 requires a projected and observed expiry through 2030-12-31, including an independent check of the final CRL signing date and protection horizon. This conservative expiry limit is Foundry policy. Anchor installed projections to the installation event. Verify actual dates separately. Require the issuer term to be shorter than its parent and reassess eligibility at renewal. Previously recorded policy results retain their original version.

## 3. Workload compatibility

Keep the parallel hierarchies of ADRs 016 and 017. Prefer an all-RSA path for AD and RSA-dependent workloads and a separate ECDSA path for capable services. This conservative choice avoids inferring client support from a leaf key. Never silently switch AD to ECC. Record path validation and the application operation independently for each applicable workload, client class and hierarchy. Infer a plan from use cases and offer optional adjustments under **Cryptography → Compatibility** across all three presets. Only the Hardened assessment scores live checks. Inferred and manually chosen requirements earn no points by themselves.

## 4. Operator-managed credentials

Review signing authorization independently of export protection. The operator provisions and rotates provider credentials using the vendor procedure outside Foundry. Prefer device-managed authentication or a supported protected store. Reject shared administration and factory defaults. Vendor-mandated persistent plaintext requires explicit approval and all [safeguards](../hardened-ca-keys.md). High Assurance prohibits it. A permitted exception earns zero authorization points. Existing domain join and alert credential workflows remain separate.

## 5. Installation and evidence

Bind each installation to its hierarchy, host, role, key, provider, term and parent where applicable. Preserve old decisions when the active design changes. Match completed installation events to a read-only observation of the current CA. A matching public key establishes continuity across the supplied records. Device custody, in-device generation and export protection require separate reviews. See the [evidence each control needs](../hardened-validation.md#evidence).

Keep the nine-control assessment separate from the general posture score. Only verified requirements earn points. An exception remains visible and earns zero. A design change or partial installation cannot turn an unverified choice into observed protection.

## Consequences

Use the deployment boundaries of [028](028-deployment-targets.md), keep the [029 simulator](029-enterprise-hsm-simulator.md) in training, scope connector access under [030](030-outbound-firewall-and-alert-delivery.md) and preserve [031 ceremony seals](031-witnessed-ceremony-seals.md). Record historical decisions and re-evaluate changed evidence. ZIPs omit the lab folder for all profiles. Release claims depend on the [validation matrix](../hardened-validation.md).
