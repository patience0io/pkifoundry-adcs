# ADR 008: Discovery reads, build changes, and each project owns its files

Status: Accepted

**Separate trees.** `discovery/` holds scripts that only read a computer. `build/lab/` holds scripts that change one: they create a forest, a Tier 0 baseline, or a CA. Before 0.3.0 both lived under `discovery/`, so the folder name described the wrong risk. A domain test fails the build if a script under `discovery/` uses an installing, writing, or prompting command. The test also checks that every script under `build/` requires `-Lab`, elevation, and a typed confirmation, and that every build step in the journey is lab-only.

**One script per role, with an explicit algorithm.** Three near-identical scripts per CA role (RSA, ECDSA, ML-DSA) had already drifted apart. Each role is now one script with a required `-KeyAlgorithm`. The design records the algorithm, and the app shows the matching argument.

**Integrity is checkable.** Each copied script is stored with its SHA-256 hash. The app, the change note, and the report show that hash, so the engineer can compare it with `Get-FileHash` on the server. Each imported evidence file and observation also keeps a SHA-256 of the imported text.

**Each project owns its artifacts.** Copies, targets, and observations live under `artifacts/<project id>/<step id>/` next to the project file. In 0.2.0, every project in the default folder shared `artifacts/<step id>/`, so two lab projects overwrote each other's target file and observations. The project id must be 32 hexadecimal characters, because it is now a path segment. A stored relative path that resolves outside the project folder is ignored.

**The signature banner verifies.** The unsigned-build banner now uses `WinVerifyTrust`. Revocation is not checked, and URL retrieval is limited to the cache, so the check does not open a network connection. Before 0.3.0 the check only looked for an embedded certificate, so a modified signed binary would have hidden the banner.
