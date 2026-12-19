# Join a lab server to the domain

`Join-LabDomain.ps1` joins one lab server or the test client to the lab domain. PKI Foundry for AD CS shows the line for each server on the **Join** step, which comes after the forest exists and is checked. The domain controller and an offline CA do not join.

## What it does

1. Refuses a computer joined to another domain. A computer already joined to the lab domain is left as it is.
2. With `-ExpectedName`, refuses a computer with another name: the domain keeps the name it joins with.
3. With `-DnsServer`, refuses a computer that does not use the lab DNS server.
4. Looks up `_ldap._tcp.dc._msdcs.<domain>` in DNS and refuses when no domain controller answers.
5. Asks you to type the computer name, then asks for a domain account that may join computers (`-JoinAccount` fills in its name).
6. Joins the domain with `Add-Computer`.

## What it does not do

It does not restart the computer: restart it yourself to finish the join. It does not keep, print, or store the password, move the computer to an OU, install roles, or change its name, address, or DNS settings.
