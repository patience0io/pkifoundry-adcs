# ADR 037: Preparing for production

**Accepted for v0.28.0.** Amends [ADR 010](010-lab-builder-focus.md), which removed an earlier production design goal.

People build a lab to learn, then plan a real PKI with different names, keys, hardware and people. Foundry's record described only the lab. Nothing said which production decisions had been tried, so a lab could look like proof of a design it never tested.

## Decisions

- **Foundry prepares people for production. It does not deploy it.** The pack holds documents and drafts. It has no deployment scripts, and Foundry connects to nothing.
- **The intended design is written down beside the lab.** It covers the hierarchy, each CA's name, key, lifetime and key protection, publication, the ceremony and its roles, recovery, operations and hardening. Each decision can have a reason.
- **It starts from a copy.** Copy the lab and change what differs, or start from an assessment of an existing PKI. The lab's CA names and addresses are not copied. Neither is an assessment answer that nobody gave or observed. A lab without a ceremony leaves that decision open.
- **Every decision is in one of three states:** *rehearsed as intended*, *rehearsed differently* or *not rehearsed*. Only a recorded step counts as rehearsed. A planned step, a step stated as *in place*, and a failed restore drill do not. An HSM simulator is not an HSM.
- **Open items come first, and there is no overall mark.** Undecided, conflicting and not rehearsed decisions are listed before the design, with the open and accepted issues from the lab's notes. Each has space for an owner and a date.
- **The pack is a folder of files:** `production-pack.html`, `ceremony-kit.html` and one `CAPolicy` draft for each CA. The kit has a charter, a run sheet with the times the lab measured, a custody log and a checklist for resetting rehearsal hardware. An undecided value is a comment in the draft, never a guess.
- **A new pack never replaces an old one.** Each goes to its own dated folder, because people edit drafts and fill in forms.
- **Production names stay out of what people share.** They are kept in the lab file and the pack. The lab report, *Save HTML*, the ceremony forms and the report archive leave them out. The page and every document in the pack say *Confidential*.

## Consequences

- The *Prepare for production* page follows the report when that is the lab's goal. Any other lab offers it on its report page.
- A design with a policy CA or a standalone issuing CA can be written down. Its CAs without scripts show as *not rehearsed*.
- A lab file can now be more sensitive than the lab it describes. The [threat model](../threat-model.md) covers this.

## Not validated

The CAPolicy drafts use the settings that Foundry's own CA scripts write. No draft has been used to install a CA. The conflict checks cover lifetimes, key algorithms, Windows versions and missing roles. They don't review a design.
