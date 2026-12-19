# ADR 016: Parallel CA hierarchies

Status: Accepted. Replaces the "not more than two, and only ML-DSA" limit in [ADR 015](015-second-ca-hierarchy.md). Where web and Remote Desktop are published, and which family is recommended, is updated by [ADR 017](017-ecc-hierarchies-and-constraints.md). Since 0.9.0 the hierarchies do not wait on each other, and each is its own group in the step rail instead of a lane ([ADR 018](018-step-rail-by-hierarchy.md)).

ADR 015 added one extra hierarchy, and it was always ML-DSA. A person who wants RSA and ECDSA side by side, or all three families, had no way to say that. Version 0.8.0 makes each selected family its own hierarchy.

Decisions:

- **The primary card stays the primary.** The three cryptography cards still write `algorithm-intent`. Parallel hierarchies, under those cards, turns them into a multi-select. The extra families are `lab-parallel-hierarchies`, in catalog order (`pqc`, then `ecc`, then `rsa`), skipping the primary. Absent or empty means one hierarchy. A saved lab with `lab-second-hierarchy=yes` is read as parallel ML-DSA and still builds `LAB-ROOTCA02` and `LAB-ISSCA02`. Opening it does not rewrite the file.
- **One list drives the lab.** `LabHierarchies.All` is hierarchy 1, then 2, then 3. Machine keys are `root-ca`, `root-ca-2`, `root-ca-3`, and the same for the issuing CAs. `LAB-ISSCA03` takes address offset 24. Inventory, CA commands, publishing, the report and the step list iterate that list. Step ids stay `lab-root-ca-2` and gain the same set with `-3`. Titles use the family ("ECDSA root CA").
- **What each hierarchy publishes.** The primary keeps today's templates, auto-enrollment and the domain controller certificate. An extra classical hierarchy publishes its own User, Machine and Web Server copies, named with the algorithm, on its issuing CA only. An ML-DSA hierarchy keeps the chain templates and the chain test. End-entity ML-DSA keys stay out. Sign-in, smart card, KDC, S/MIME, NPS and server TLS use the first classical hierarchy. OCSP, NDES and CEP stay on that issuing CA. They are not copied per hierarchy.
- **What is refused.** Parallel hierarchies need an offline root and an enterprise issuing CA. Single-tier and a one-tier enterprise root stay one algorithm, and the control says why. The same family is not selected twice. Windows Server 2022 moves to 2025 when any hierarchy is ML-DSA. The TPM provider is not used for an ML-DSA hierarchy; that hierarchy's CAs use the Microsoft Software Key Storage Provider. Another hierarchy in the same lab can still use the TPM.

Not generated: three-tier, more than one issuing CA under one root, cross-certification between the hierarchies, an Online Responder per hierarchy, and TLS over an ML-DSA chain.
