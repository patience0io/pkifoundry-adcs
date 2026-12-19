# ADR 020: Lessons, a glossary, and Harden a CA

Status: Accepted. Builds on [ADR 019](019-home-and-ready-made-labs.md).

A ready-made lab says what it teaches before it starts. Until now that list ended there. Nothing told the learner which step teaches each point, or whether they had done it. The pages also use PKI terms such as CDP, AIA, KSP and NDES that someone new has to look up elsewhere.

Decisions:

- **A lesson names the steps that teach it.** `LabLesson` is a line of text and step ids. For example, "How role separation splits CA administration from certificate management" is taught in `lab-adcs-roles`. A domain test checks that each lesson's steps are in its ready-made lab's plan.
- **Progress comes from recording, not from a second checkbox.**
  - `LabScenarios.Progress` marks a lesson Learned when every planned step that teaches it is recorded.
  - It marks a lesson Not in this design when the design no longer plans those steps, such as after role separation is turned off.
  - Otherwise the lesson is Open.

  A reopened step makes its lesson Open again, because the step is no longer recorded.
- **Where lessons show.**
  - The report gets a "What this lab teaches" section with a checkbox per lesson and the steps that teach it.
  - The report page in the app shows the same list above Export.
  - A step page adds "This step teaches" under the step's idea, for each lesson that step teaches.
  - A lab without a ready-made lab shows none of this.
- **A glossary on hover.** `PkiGlossary` holds about thirty terms, each with a one- or two-sentence meaning and other spellings, such as CRLs for CRL. `PkiGlossary.Mark` marks each term once per text, at its first whole-word appearance, and a longer term wins, so "enterprise root CA" is one term rather than "root CA" inside it. Acronyms match exactly; a phrase also matches with its first letter capitalized.
  - A marked term has a dotted underline and shows its meaning on hover.
  - Terms are marked in the use-case tiles, the ready-made lab cards and pages, each step's idea, and each design question's hint.
  - Marking changes the runs of a text block, not its text, so its accessible name is unchanged.
- **Harden a CA, a fourth ready-made lab.** It is the CA operations use case, which the advisor builds as Hardened 2-tier with ECDSA P-384. It teaches four lessons:
  - the key ceremony and auditing;
  - role separation;
  - the backup drill;
  - Tier 0 and the Windows security baseline.

  Its page lists, under Not built, that a lab key is held in software or a virtual TPM, not in an HSM. Home shows the four ready-made labs in one row on a wide window and two by two on a laptop.
