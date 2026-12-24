# ADR 034: Notes and issues on every step

**Accepted for v0.28.0.** Amends the journal in [ADR 021](021-lab-record.md) and the closeout in [ADR 031](031-witnessed-ceremony-seals.md).

A lab could keep a witness's note when a step was sealed, a ceremony's exceptions, and one *Add note* box on the lab page. Nothing was at hand while a step was going wrong, which is when a note is worth most.

## Decisions

- **A notes button is on every step, every guide page, the designer and the lab overview.** It works on a step in any state, including sealed and waiting ones. The step list counts the notes on each step.
- **A note saves at once and knows where it was written.** Foundry adds the step and, inside a guide, the machine, the page and the command. Text that is not added yet stays with its step while the lab is open.
- **An issue is a note that stays open** until someone writes what fixed it or accepts it as it is. Open issues never stop a step from being recorded or sealed. The seal dialog lists them for the witness.
- **Notes do not change a seal.** A step's seal does not cover its notes, so adding one later breaks nothing. The closeout is different: every issue must be resolved or accepted first, and it fixes the number of notes and a hash of them. Foundry marks later notes *added after closeout*. A closeout from before notes existed verifies as it did.
- **Notes cannot be edited, only removed.** Someone will paste a password one day. Removing a note deletes its text and leaves who removed it and when. Each note carries a random salt in its hash, so the text cannot be guessed from what remains.
- **Foundry refuses obvious secrets.** It checks a note for passwords and private keys before it saves, as it does for ceremony records.
- **Names are what people type.** In a ceremony the author picks a participant from the roster. Elsewhere a name is optional. Foundry does not read the Windows account name.
- **Notes are never evidence.** They satisfy no gate and earn no points.
- **Each export says what happens to notes.** The report on screen and Save HTML include them, with a box to leave them out. The report archive is made to be shared, so it asks, and leaves them out unless told otherwise.

## Consequences

- Error messages pasted into notes can hold real names and addresses. The lab folder already does.
- A removed note is gone from the lab file. It can remain in earlier exports, backups and file history.
- The witness's verification note and the ceremony exceptions keep their own fields, because a seal covers them. Notes from the old *Add note* box stay where they were and appear in the thread.
- An older version of the app cannot open a lab saved with notes, because its reader rejects unknown fields.

## Not included

Screenshots and other files, replies, and notes shared between copies of a lab.
