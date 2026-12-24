# ADR 031: Witnessed Ceremony Seals, Charter, and Closeout

- **Status:** Accepted (v0.28.0)
- **Context:** A lab that runs a witnessed, dual-control, split-knowledge, or quorum key ceremony already asked for a witness's ratification on each build step ([ADR 022](022-ceremony-protection-and-custody.md)). But nothing stopped a recorded step from changing afterwards: changing a design answer silently reopened it, and the ceremony had no start or end. A real ceremony is scripted from an agreed charter, every action is witnessed, nothing is changed after the fact without the participants knowing, and it ends with everything put away. The lab should practise that discipline, visibly, in the record, and in what the app allows.

## Decision

### When it applies

Seals are on when the design turns on the key ceremony capability with a mode other than single operator, unless witnessed ratification is explicitly turned off (`LabSeals.IsOn`). An ordinary lab is unchanged. The lab boundary acknowledgment stays outside the ceremony: it is made before anything else.

### Which steps it covers

A new ceremony covers its **key steps**: the charter, creating the root key, signing with it, CRL signing, the key backup and the closeout (`LabSeals.IsKeyStep`). Those are the steps a real ceremony witnesses. Asking for a witness on every VM and firewall step made a rehearsal take a second person's whole day, and people turned the seals off.

- This is the scope whenever a design turns the ceremony on, in every architecture. Standard 2-tier still starts with the ceremony off. The answer `lab-step-ratification` is `key-steps`.
- **Witness every step** stays an option, and writes `yes`. Everything below about "each step" then applies to every build and test step. In a key-steps ceremony it applies to the key steps, and the other steps are recorded as in any lab.
- A lab saved before this choice keeps the scope it had. If it witnessed every step, opening it records that as the person's choice, so a later design change does not narrow it (`LabDesigner.Migrate`). If its seals were off, they stay off.
- The charter fixes the scope. While it is sealed, turning the ceremony off or changing its scope means breaking its seal.
- After the closeout, the key steps are read-only. Other steps can go on.

### A solo dry run

The charter page offers a dry run to one person before anyone is named. That person takes every role. The point is to find out that the procedure works before a team gives up a morning for it.

Nothing in a dry run counts as witnessed. The banner, every seal, the report, the HTML record, the closeout form and every page of the custody forms say it was a solo dry run, and the scorecard does not count it as independent witnessing. A sealed charter fixes the roster, so a team's ceremony cannot turn into one person's.

### A ceremony on its own

**Root key ceremony** is an architecture of its own (`standalone-root`): one offline workgroup root, no directory and no issuing CA. Its steps are the charter, the machine, the root key, signing a sample subordinate request, revoking it and signing a CRL, the key backup and restore, and the closeout. A person and a team follow the same steps.

- `New-LabSampleRequest.ps1` stands in for an issuing CA. It makes a key in memory, writes a request for a CA with path length 0, and discards the key, so no CA can ever use the certificate. The root signs with `Approve-LabSubordinateRequest.ps1`, the script a full lab uses.
- `Publish-LabRootCrl.ps1` revokes that certificate, signs a CRL and stops unless the CRL lists it.
- **The key is destroyed at the end.** The put-away list asks for the machine, its checkpoints and every backup to be destroyed, and for the root to be in no trusted store outside the lab. A full lab's list still has the offline root stored.
- **Times are measured.** A step starts when its guide is first opened and ends when it is recorded, breaks included. The closeout form lists them, for the run sheet of the real ceremony.

### The charter opens the ceremony

A **Ceremony charter** step comes first in the rail. It holds the roster (name, role, affiliation), what the ceremony is for, where and when it runs, the quorum, and a tick from every participant that they agree. Sealing it opens the ceremony. Every later step waits for it. Configure the lab is the exception, because the ceremony is chosen there: it stays editable, but it cannot be sealed before the charter.

### Roles and the quorum

Each person has one role, fixed on the charter's roster: **Operator** (runs the script and types), **Witness**, **Auditor**, **Security officer** (owns the rules and the room), or **Custodian** (holds a key share or the safe). The Witness and seal dialog no longer asks for the witness's role; it comes from the roster. A small lab uses the two-person preset rather than giving one person two roles.

The charter sets an **attendance quorum** (`LabQuorum`): how many of the roster must be present to seal a step, break a seal, or close the ceremony. It is at least two and defaults to a simple majority (2 of 2 or 3, 3 of 4 or 5), so in a five-person ceremony two people can step out and the work goes on. Whoever is present must always include:

- an **Operator**, who operates the step, and a **Witness, Auditor or Security officer**, who witnesses it. A custodian holds key material and does not witness under the quorum;
- an **Auditor** for key generation, key signing (the root, issuing and CRL signing steps and the key backup) and the close, when the charter says so;
- for a step whose key ceremony sheet is an M-of-N quorum, **M Custodians**, to hold the key shares. The charter cannot be sealed until the roster names enough custodians.

Named people who must always be present were considered and left out: a role rule covers the same need, since a required role that is not in the room stops the work anyway, and it lets a person step out when another holds the same role.

Presence is recorded, not assumed. The dialog lists the roster with a tick for each person present, and the operator and the witness are always ticked. Everyone ticked signs the seal with their key, or confirms it without keys, and the seal entry lists them (`StepSeal.Present`, inside the entry's hash). The seal log therefore shows who was in the room for each step, and the banner on a sealed step names them.

| Entry | Who must sign or confirm |
| --- | --- |
| Charter | Everyone on the roster: they agree to the roster, the roles and the quorum |
| Each step | The quorum, including the required roles |
| Breaking a seal | The quorum, including the operator and an independent witness |
| Closeout | The quorum's attestations; the report and the closeout form name anyone absent |

Three presets fill the roster's roles and the quorum:

| Preset | Roster | Quorum |
| --- | --- | --- |
| Lab | Operator, Witness | 2 |
| Standard | Operator, Witness, Security officer | 2 |
| Hardened | Operator, Witness, Auditor, Security officer, Custodian | 3, and the auditor attends key generation, key signing and the close |

The hardened preset follows the common pattern of public CA and DNSSEC root key ceremonies: separate trusted roles, no one alone with the keys, and an independent auditor present for key generation and the final report. The quorum and its rules are part of the charter's content hash, so lowering the quorum after the charter is sealed fails verification; changing them means breaking the charter's seal. A solo lab drill keeps a quorum of one and no role rules, and is labeled as before.

A charter saved before the quorum existed has none (`CeremonyCharter.Quorum` is null) and keeps the earlier rules: the operator and one witness seal a step, a break needs two (or the largest M on the sheets), and every participant attests the close. Its hashes are unchanged, so an existing seal log still verifies. Saving such a charter before it is sealed sets the quorum.

### Witness and seal, a dialog of its own

A step is sealed through a **Witness and seal** dialog, never by an inline card. The card that opens it sits at the bottom of the step, after everything the step asks the operator to do, and the step's main button reads **Witness and seal…**. A long step, such as creating the VMs, cannot be sealed by mistake before its work is done.

The dialog runs in stages:

1. **Witness.** Foundry first checks that the step is ready: its own checks, the charter, and that the ceremony is not concluded. If not, the dialog lists what is missing and seals nothing. Otherwise the operator and a witness are chosen from the roster, with the witness's role as the roster gives it, the people present are ticked against the quorum, an optional note says what the witness checked, and the witness's attestation is ticked.
2. **Sign.** Foundry records the step and writes its seal entry, without saving yet (`LabSeals.PrepareSeal`). The dialog shows the entry's number, its SHA-256 in groups of eight for reading aloud, the content hash, and the entry it follows. Each person who must sign has a row: everyone present for a step or the closeout under the charter's quorum (the operator and the witness for a charter from before it), and every participant for the charter. Without signing keys each person ticks that they agree. With signing keys each person signs (below).
3. **Sealed.** Seal is enabled only when everyone has signed or agreed. Back or Cancel undoes the witness, the record, and the seal (`LabSeals.Restore`), so nothing half-sealed is ever saved.

A sealed step:

- turns read-only. Its page sits in a sealed frame under a banner such as "Sealed #7, witnessed by Bob (Witness) for operator Alice". Scripts, guides, and code summaries still open as previews;
- shows a seal in the rail, and Configure the lab turns read-only when the design is sealed;
- cannot be reopened by changing an answer. A change that would reopen a sealed step is undone, and the app explains how to break the seal (`LabSeals.ReopenForChangedAnswers`).

Steps unlock by their dependencies, as before. There is no forced linear order.

### Breaking a seal

**Break seal** runs in the same stages. It asks for a reason (15 to 400 characters, no secret material), the operator and a different witness from the charter, and who else agrees: under the charter's quorum, enough to meet it. The break entry is written without being added (`LabSeals.PrepareBreak`), and each person who agrees signs it or ticks that they agree before it is added (`LabSeals.CommitBreak`). It reopens the step and every recorded step that depends on it, and lists them before anyone agrees. The break is a permanent entry in the seal log. Reopened steps show "Seal broken: reason", and the rail shows a broken seal until they are sealed again. A solo lab drill, where one person plays both roles, is labeled as such wherever it appears.

### The seal log is a hash chain

`project.Seals` is append-only. Each entry (seal or break) records its number, step, operator, witness, role, agreement, reason, reopened steps, and time. It also records the SHA-256 of what the step recorded: its design snapshot, script hashes, ratification, ceremony sheet, and the charter or closeout. Its own SHA-256 covers those fields and the previous entry's hash. `LabSeals.Verify` recomputes the chain and each sealed step's content hash. The ceremony banner, the closeout, and the report say whether it verifies.

Without signing keys this is **tamper-evident, not tamper-proof**. The lab file is not signed, so anyone with it can write a new, consistent chain. What pins the record is the printed closeout form, with the final hash on it, signed by the participants. The report says so.

### Participant signing keys

The charter can ask every participant to sign with a key of their own (`CeremonyCharter.RequireSigningKeys`). Before the charter is sealed, each person creates their key on the charter page, at the keyboard:

- The key is ECDSA P-384 in the **Microsoft Software Key Storage Provider**, in the current Windows account, with strong key protection forced on (`NCRYPT_UI_FORCE_HIGH_PROTECTION_FLAG`). Windows asks the person to set a password when the key is made, in its own Windows Security prompt. Foundry never sees the password. The key cannot be exported.
- Windows remembers an unlocked key for the process that unlocked it: in testing, a second signature in the same process did not ask again, although Microsoft documents this setting as prompting on every use. So the app never signs in its own process. Each **Sign** starts a short-lived copy of the app (`PkiFoundryAdcs.exe --sign-ceremony-seal`) that reads one request on standard input, signs it, writes the signature, and exits. Windows asks for the password in that copy, so every signature asks again, and an unlocked key never stays behind in the app for someone else to click Sign. Each signature takes about a second longer.
- ECDSA P-384 rather than RSA: the software provider makes RSA keys of any size, but P-384 is as strong as RSA 7680, signs fast, and matches the key strength of a modern CA hierarchy. The signature is SHA-384 ECDSA. `LabSigning.Verifies` still checks RSA keys, so a certificate made another way can be verified.
- Its self-signed certificate is named for what it is, so it is easy to find and delete in Certificates - Current User\Personal: Issued To and Issued By read **PKI Foundry - Ceremony Signing (name)** (subject O = PKI Foundry, OU = Witnessed ceremony participant), and its friendly name is the same. The lab file keeps only the public certificate (`CeremonyPerson.SigningCertificate`).
- The certificate is constrained to its one job: Basic Constraints not a CA (critical), Key Usage digital signature only (critical), Extended Key Usage Document Signing only (1.3.6.1.4.1.311.10.3.12, critical), and subject and authority key identifiers. It is valid for **seven days** from creation, so keys are made on the day of the ceremony and are useless soon after. `LabSigning.CertificateProblem` enforces this profile when a key is enrolled, the charter cannot be sealed while a participant's key does not meet it, and a signature is refused, and fails verification, when the entry's time falls outside the key's validity. A ceremony that runs past seven days breaks the charter's seal and everyone makes new keys.
- The keys are deleted when the ceremony ends. Concluding the ceremony asks at once whether to delete every participant's key and certificate from this Windows account, while everyone is still in the room. Close the ceremony keeps a **Clean up the ceremony keys** card for as long as any remain, which also picks up expired Foundry ceremony keys and keys from earlier builds. A key that is still valid and belongs to another lab is left alone, since its ceremony may be in progress. The seal log still verifies after the keys are gone, from the public certificates in the lab file.

The charter's seal records each participant's certificate thumbprint (`StepSeal.Keys`, inside the entry's hash). Every later seal and break then needs the signatures of the people it names: the operator and the witness for a step, everyone for the charter and the closeout, and everyone who agreed to a break. Each signs `LabSigning.Statement`: a fixed purpose line, the entry's number, kind, step, and SHA-256. The signatures sit beside the entry (`StepSeal.Signatures`), with the signer's public certificate. `LabSeals.Verify` checks each one against the thumbprint the charter seal in force recorded. A removed, swapped, or re-keyed signature fails verification, and so does an unsigned entry. Changing a key means breaking the charter's seal, which the old keys sign.

What this adds, and what it does not:

- A seal shows that the person who holds that key's password was at the keyboard, not only that their name was typed. The same key signs throughout, so a signature cannot be moved from one person to another.
- All keys live in one Windows account on one computer. Anyone with that account and a participant's password can sign as them. The keys show continuity, not identity, and the report says names are what the participants typed.
- A TPM-backed key (Microsoft Platform Crypto Provider with a PIN) or a smart card would bind each key to hardware. That is left for later: a TPM's dictionary-attack lockout and smart card middleware add failure modes a lab drill does not need.

When the ceremony is concluded, the Close the ceremony page offers to delete the keys from the Windows account. The signatures still verify from the certificates in the lab file.

### Close the ceremony

A **Close the ceremony** step comes last, before the report. Foundry checks:

- that every step is sealed;
- that the seal log verifies;
- that the ceremony sheets are recorded;
- that every envelope has a seal ID and a storage place;
- that a recovery procedure is written down where the mode needs one;
- that every reported issue is resolved or accepted ([ADR 034](034-step-notes.md)). An exception cannot replace this check;
- and it lists the seal breaks.

The operator then confirms what Foundry cannot see: the root is shut down and its media sealed, transfer media wiped or sealed, tokens returned, no secret left in sight, evidence collected, the room cleared. They write the end time and any exceptions; an exception is required when a check fails. Every participant then attests. Witnessing and sealing this step concludes the ceremony: the whole lab is read-only, and no other step records. Reopening means breaking the final seal.

The report, the HTML record, and the journal carry the charter, the seal log, the verification, the final hash, and the closeout. **Print closeout form** writes `ceremony-closeout.html` with a "Ceremony concluded" stamp and a signature line per participant.

## Consequences

- A ceremony lab takes more clicks per key step: that is the point, and an ordinary lab is unaffected.
- With key steps only, the record does not show who watched the machines being built. A team that needs that chooses **Witness every step**.
- The rehearsal scripts' request and check logic is tested on a workstation. Neither script has run against a real root CA.
- The roster cannot change after the charter is sealed without breaking the charter's seal, which reopens every sealed step that depends on it. A charter mistake is therefore expensive, as it is in a real ceremony.
- Names are what participants type. Foundry does not check identities, and says so in the report. Signing keys add continuity, not identity.
- Sealing needs every signer at the keyboard in turn. With signing keys a participant who forgets their password cannot sign: their key is replaced only by breaking the charter's seal.
- Steps recorded before the ceremony was turned on stay recorded but unsealed. The closeout lists them, and they need an exception.
