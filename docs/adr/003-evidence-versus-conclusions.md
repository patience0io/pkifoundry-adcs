# ADR 003: Evidence versus conclusions

Status: Accepted, narrowed by ADR 010. The assessment records (evidence, GenAI analysis, findings, decisions) were removed in 0.5.0. The idea stays in the lab checklist: the recommendation, the design, what an imported file shows, and what the person marked are kept apart (ADR 009).

A project keeps five records distinct:

- Observed facts, from an imported evidence file
- Human answers, with provenance `human`
- GenAI analysis, stored only after the engineer keeps a validated reply
- Patience0 findings, computed by product code and tied to citation ids
- Decisions, appended only when the engineer accepts, rejects, or records an exception

Importing analysis does not create a decision. Findings are not decisions either. The report has separate sections so those records do not collapse into one kind of truth.

Offline and any future connected collector share the evidence schema. The collection preference on the project can change without deleting evidence.
