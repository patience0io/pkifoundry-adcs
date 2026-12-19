# Threat model

PKI Foundry for AD CS writes lab designs, scripts and guides. It is a local editor of files. It is not an authority over a CA, and it cannot reach one.

## Assets

- The lab file: design answers, step records, imported observations, machine names and addresses
- The kept scripts and their hashes
- The imported JSON files from the read-only checks
- The exported lab report
- The lab servers and CAs, which the app cannot reach

## Actors

- The person running the app and, separately, the scripts
- Someone who obtains a lab file, a kept script or a report
- A person who tampers with a script or an observation file before it is used

## Boundaries

- The desktop process does not listen on a port and does not contain an HTTP client. CI rejects `HttpClient` and `WebRequest` in `src` and `tests`.
- The app does not start a script, open WinRM, or contact Active Directory or a CA. Script execution stays in the person's console, on the machine and account they choose.
- Read-only scripts live under `discovery/`. Scripts that change infrastructure live under `build/lab/`. A test fails the build if a discovery script installs, writes the CA registry, publishes to AD, or prompts.
- Every build script requires `-Lab`, elevation and a typed confirmation, never stores a password, and never restarts the computer. The forest script refuses a joined computer and runs `Test-ADDSForestInstallation` first. The CA scripts refuse a computer that already has a CA, require an explicit `-KeyAlgorithm`, and check Enterprise Admins membership by SID where AD is involved. The root script refuses a domain-joined computer.
- The design starts with an acknowledgment that the person reviews and runs any code and intends to keep the lab isolated from production. The design cannot be recorded without it.
- The first start shows a welcome that states the lab-first scripts, the person's control over running them, the as-is license, best-effort support, and independence from Microsoft. Continuing accepts the license. The record is a local file and is not sent anywhere.
- Recording a step is gated. The record must agree with the imported observations and the current answers. Changed answers reopen dependent steps. A labeled synthetic sample can satisfy a gate, and it labels the lab and the report as synthetic.
- Imported lab files and the readiness and directory-check observations are untrusted. Unknown fields fail. Property names `privateKey`, `private_key`, `private-key`, `password`, `secret`, `pin` and `passphrase` fail anywhere in those documents.
- Assessment JSON must be `pki-assessment.v1`. The same forbidden names fail. Unknown collector fields are ignored, because each scope adds its own objects. A field of the wrong JSON type is a parse failure.
- The checklist is guidance. It names citation ids and gates nothing.

## Mitigations in this version

- Preview before import, including Foundry's blockers and notes
- SHA-256 hashes for kept scripts and imported observations, shown in the app and in the report
- Kept scripts are separated per lab. The lab id is validated before it is used as a path segment, and stored relative paths cannot leave the lab folder.
- Strict, versioned schemas, for the lab file as well as the observations
- Synthetic fixtures are labeled, and the report says so when they are used
- The app does not start scripts. Guide export writes numbered `.ps1` files from the design. The person still reviews and runs them.
- The app manifest does not request administrator rights
- Unsigned development builds are labeled. The label verifies the application assembly with `WinVerifyTrust`. A signature that does not verify gets its own warning. Revocation is not checked, so the check stays offline. A framework-dependent host executable can carry Microsoft's signature even when this product's build does not.

## Residual risk

- Free-text answers are not scanned for secrets. Do not type a password into the organization, the description or a name.
- An imported file can be wrong or hostile. A gate checks what the file says. It cannot prove the file came from the server it names. The SHA-256 ties the record to a file, not the file to a server.
- A kept script's hash proves the file is the one Foundry copied. Release builds also carry Authenticode signatures on the binaries and the scripts (see [releasing.md](releasing.md)). Development builds are unsigned and labeled.
- A lab file holds the lab's names and addresses. Treat it as lab material. Do not commit it.
- The scripts are written for an isolated lab. Running one on a production network is outside what they are designed for, even though `-Lab` and the typed confirmation make that a deliberate act.
- The PKI Security Posture score is a design projection or a questionnaire result. It is not a certification of a PKI.
- The operator-run posture collector performs HTTP GET and HEAD with redirects off. The desktop app does not. A CDP or AIA URL is still fetched by that script on the machine where the operator runs it.
- The two-tier lab root issues certificates with LDAP locations, and HTTP locations only when the person gives `-HttpBaseUrl`. A client outside the forest cannot check the root's CRL without HTTP.

- Assess reads only what the person enters or imports. A collector file can be edited before import, so an Assess score reflects the file, not a verified CA.

## Out of scope

Multi-user identity, remote execution, telemetry, and automatic updates. The posture collector is run by the operator. It is not a service inside the app.
