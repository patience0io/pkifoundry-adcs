# ADR 021: The lab file is the lab record

Status: Accepted. Builds on [ADR 003](003-evidence-versus-conclusions.md), [ADR 007](007-recording-is-gated-and-reversible.md), and [ADR 009](009-lab-presets-and-checklist.md).

**Export update for v0.28.0.** [ADR 032](032-hardened-ca-keys.md) supersedes the ZIP contents below for all labs. Reports and applicable scripts are regenerated. Retain the project, evidence and history separately.

**Notes update for v0.28.0.** [ADR 034](034-step-notes.md) replaces *Add note* with notes and issues on every step.

The lab file already held the design, the recorded steps, the scripts, and the imported files. Saving a new design replaced the answers, copying a script again replaced the file, and importing a check again replaced the row. The report was a Markdown view of whatever was current. A lab that changed along the way could not show what had been recorded.

A ceremony sheet was also outside the lab. The root guide can start a transcript and print its hash, and the checklist says the key ceremony is not checkable. That stays true. What was missing was a place to write down who was there and the hash they read, without Foundry treating that note as proof.

Decisions:

- **Four labels, and no fifth store.** Planned is the design. Generated is a script Foundry copied, with its SHA-256; Foundry did not run it. Operator-attested is a recorded step, a guide activity, a CA marked installed, or a ceremony sheet; Foundry did not watch it. Checked is an imported file whose hash still matches, plus the blockers and notes Foundry read in it. The journal is computed from those rows. It is not a second log.
- **A recorded step keeps the moment.** The progress row stores an optional note, the script hashes then current, and a copy of the design answers. A later edit can reopen the step. It does not erase what was recorded. Recording still does not mean the script ran. The report step stays unrecorded.
- **A replaced file stays.** When a script, a readiness file, a directory check, or the directory target is written again and the hash differs, the previous bytes move to `artifacts/<step>/history/` and the old row points at them. The same hash leaves the current row as it is. Reassess reads the current row, and only when the file still matches its hash.
- **The HTML record is one file.** `LabRecord.html` is filled after every string is encoded. Its CSS and the few lines that switch sections are inline. Nothing is loaded from the network. Without that script every section is visible, so print works. Ceremonies is absent when the lab has none. Save HTML writes `record.html` beside the lab file. Export lab record zips the HTML, the lab file, the current and historical scripts, the observations, and the ceremony files, plus a note to extract the zip before opening it.
- **Key material stays out.** The zip refuses `.pfx`, `.p12`, `.key`, `.pem`, `.bkf`, and a file whose name contains `password`. Imported discovery files already reject the property names `privateKey`, `password`, `secret`, `pin`, and `passphrase`. That check stays. It does not scan the text inside values. A backup script is not a backup archive.
- **A ceremony sheet is optional and operator-attested.** It sits on the root, issuing, publishing, and backup steps. The lab shows it when the key ceremony is on, when a sheet is already saved, or when the operator adds one. It records names and roles, the times as typed, a short checklist, exceptions, the transcript hash the operator types, and an optional file hashed like any other imported file. There is no account directory and no cryptographic signature. The sheet is not a step gate. The checklist control stays "Not checkable," because Foundry still does not fetch the transcript from the CA.

Consequences: an ordinary lab has no ceremony. A note or a file in the record is untrusted text. The HTML can be opened from the lab folder with no network. Opening it from inside the zip is the reader's mistake, and the zip says so.
