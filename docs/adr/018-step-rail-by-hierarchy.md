# ADR 018: A step rail grouped by hierarchy

Status: Accepted. Replaces the step bar, its lanes and its phase band from [ADR 015](015-second-ca-hierarchy.md) and [ADR 016](016-parallel-ca-hierarchies.md).

With three hierarchies a lab has about 38 steps. The step bar put them in one row of about 88 pixels each, with a lane per extra hierarchy and a band of phases over it. On a 1366x768 laptop that row was about three times the window's width and scrolled sideways, the band and lanes took about 150 pixels above the page, and three hierarchies read as one long sequence.

Decisions:

- **A rail on the left, in groups.** `LabStepGroups` puts each step in one group: the shared Foundation (configure, VMs, readiness, key storage, the forest, the join, the PKI web server), one group per CA hierarchy, Finish and test (network ports, the CA backup, then the use-case tests), and the report. The first hierarchy's group also holds its templates, role separation, NDES, CEP/CES, publishing and OCSP, which run on its issuing CA. `JourneyPlanner.LabStepOrder` keeps each group's steps together, in that order, and no step comes before a step it requires.
- **The open step's group is open.** A closed group shows a check, a dot for the open step, or a lock when everything left in it waits; how many of its steps are done; and one line: steps reopened by a changed answer, what a locked group waits on outside itself, or a hierarchy's two CAs and its key. A header opens or closes its group for as long as the lab is open. A step row shows its number, a check or a lock, a title that fits the rail, and Current, Done, Pending or Locked. The rail scrolls up and down, never sideways.
- **The bar over the page is a breadcrumb.** "ECDSA hierarchy > Issuing CA · 2 of 4", with Back, Record step and Continue. Continue still walks the steps in order and does not open a locked step.
- **The inventory gives way on a laptop.** Until the person opens or hides it, the inventory pane is open when the page is at least 1440 units wide after the scale. At 1366x768 the page keeps about 770 units beside the rail.
- **The hierarchies do not wait on each other.** An extra root waits on what the first root waits on: the lab boundary, the design, readiness and key storage. An extra hierarchy's publishing waits on its issuing CA and the PKI web server, and its templates on its publishing and the base templates. Recording again in one hierarchy no longer reopens another.
- **One navigation.** The phase band and the lanes are gone. Phases stay on each step: the report lists the steps by phase, and Finish and test lists its lab-wide steps before its tests.

Not changed: the steps, their scripts and guides, gates, recording, reopening, and saving when moving between steps.

Not in this change: `lab-server-tls` requires the first hierarchy's publishing, though web and Remote Desktop are published on the ECDSA issuing CA when there is one ([ADR 017](017-ecc-hierarchies-and-constraints.md)). A fixed requirement cannot name the ECDSA hierarchy, so that needs a gate.
