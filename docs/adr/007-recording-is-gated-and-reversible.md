# ADR 007: Recording is a separate, evidence-gated, reversible act

Status: Accepted. Changes how ADR 006 records a step.

In 0.2.0, Continue saved answers, moved to the next step, and recorded the current step, all at once. Looking ahead in a lab project wrote "forest built" or "CA installed" into the project. Nothing checked whether an imported observation agreed with the record. An answer could change after the steps built on it were recorded, and those steps stayed recorded.

Decisions:

- **Continue and the stepper only navigate.** They save what the person typed. They never record a step.
- **Record step is the human record.** It appears only on steps that can be recorded. It is a separate button, and the person chooses to press it.
- **Record and continue is offered only when the step is ready.** When a step is active, not yet recorded, and its gate passes on what is saved, Record and continue replaces Record step as the main button. Continue stays beside it and still only navigates. There is no pop-up on Continue: a prompt on every move would train a reflexive "yes", and most of the time it would offer a record the gate then refuses.
- **Gates refuse a record that the project's own evidence contradicts.** A gate does not make the decision. It refuses a record that would be false.
  - Lab boundary: the person confirms the lab is isolated from production. In a lab this is a checkbox in the design page's Lab environment section. Finishing that section records the boundary, and clearing the checkbox reopens it.
  - Design: a hierarchy and a key algorithm must be answered. A lab needs RSA, ECDSA, or ML-DSA, because those are the scripts it has. An unanswered hierarchy no longer becomes a single online enterprise root without anyone deciding it.
  - Directory target: the names must pass the same rules the scripts enforce.
  - Server readiness: at least one observation is imported, and none has a blocker for its role.
  - Directory check: an imported check matches the current target, and its domain, DNS, and domain controller checks pass.
- **Observations are evaluated at import.** Product code, not GenAI, produces blockers and notes. The preview shows them before anything is stored. They are stored with the observation and included in the report.
- **Changed answers reopen what was built on them.** Changing the hierarchy or the algorithm reopens the design step and the CA steps. Changing the directory choice also reopens the forest steps. Changing the directory target reopens the target and every step after it. A reopen is an `open` progress entry with a reason. History is appended, never rewritten.
- **Labeled samples can satisfy a gate, and the project says so.** A synthetic observation lets someone walk the journey without servers. The step, the observation, and the report are all labeled synthetic.

Consequences: the stepper is a navigation aid, and the record means something. Old 0.2.0 observations have no evaluation. They must be imported again before the step they belong to can be recorded.
