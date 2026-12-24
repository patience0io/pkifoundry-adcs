# ADR 035: Start from what you have

**Accepted for v0.28.0.** Amends the gates in [ADR 007](007-recording-is-gated-and-reversible.md), the hosting choices in [ADR 023](023-hosting-connectivity-and-lab-preparation.md) and [ADR 028](028-deployment-targets.md).

Every lab started from nothing. Someone with servers, DHCP and a test domain still had to plan fixed addresses on one subnet, record steps they never did, and join machines with a command that assumed `Administrator`. The only way past those steps was to record something false.

## Decisions

- **A foundation step can be *in place, stated by you*.** It applies to the VMs, the forest, the child domain, the directory check and the joins. Later steps open. It is not a record: reports, the step list and the score show it apart from recorded steps, and it earns no evidence.
- **CA, publishing, key and ceremony steps can never be in place.** The server readiness step can't either, because it has its own skip. In a witnessed ceremony the charter still comes first, and the closeout lists an in-place step as not witnessed.
- **Files can confirm the statement or contradict it.** Foundry compares it with the readiness and directory check files: names for the servers, the reported domain for the joins, a passing check or a joined server for the forest. A contradiction is shown and blocks nothing by itself. The gates of later steps still apply.
- **The statement can be taken back**, and a changed answer reopens it as it reopens a recorded step.
- **Addresses are planned or found.** *Foundry plans them* gives each server a fixed address, as before. *My network handles it* assigns none and writes no address commands. It is the starting choice when Foundry has no script to build the machines. Labs in progress keep what they have.
- **A step that needs an address asks for it.** Foundry uses the address the person typed, or the only usable one in the server's readiness file. If one is missing, the step withholds its commands. A firewall policy that left out one domain controller would lock the servers out of the domain.
- **An existing domain's DNS server can be on any subnet.** With planned addresses Foundry then asks for a default gateway. On the person's own network the DNS address is optional, because the servers may use it already.
- **Joining is an outcome.** A server counts as joined when Foundry's script joined it, when the person says it was joined another way, or when its readiness file reports the domain. The credential prompt starts with an account only if the person typed one or Foundry created the forest.

## Consequences

- A lab with its own servers, DHCP and domain reaches the CA steps with no planned address and no false record.
- A readiness file now also keeps the server's domain and IPv4 addresses in the lab file.
- The directory check's old *skip* box appears only in labs that already use it.
- Foundry still advises fixed addresses or reservations for domain controllers, DNS servers and the PKI web server. It cannot check them.

## Not validated

No lab has been built this way on real servers yet. The tests cover the generated commands, the gates and the screens.
