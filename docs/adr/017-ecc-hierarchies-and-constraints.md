# ADR 017: ECDSA hierarchies and CA constraints

Status: Accepted. Builds on [ADR 016](016-parallel-ca-hierarchies.md).

ECDSA P-384 is the classical hierarchy unless a chosen use needs RSA. One chain stays one algorithm family. A new algorithm is a parallel hierarchy, not a subordinate of the other root. The Microsoft article is [Securing PKI: Planning Certificate Algorithms and Usages](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-server-2012-r2-and-2012/dn786428(v=ws.11)).

Decisions:

- **RSA is required by ADWS, SCEP, and older devices.** Domain controller certificates, passwordless sign-in (it depends on those certificates), Network devices (SCEP), and Legacy IoT and network appliances recommend RSA as the primary hierarchy. Smart card, NPS, S/MIME, CEP/CES, code signing and issuing by hand follow whichever classical hierarchy is primary.
- **ECDSA P-384 is the classical default.** SHA-384 already matches that curve in the CA scripts. Server TLS and Forward secrecy want an ECDSA hierarchy. When RSA is also required, ECDSA is an extra hierarchy. Catalog order makes ML-DSA hierarchy 2 and ECDSA hierarchy 3 when post-quantum is selected too. Forward secrecy does not add the IIS server. Legacy devices do not add NDES. An RSA certificate can negotiate ECDHE; the choice still builds the ECDSA hierarchy.
- **Web and Remote Desktop are published on the ECDSA hierarchy** when one exists, with ECDSA P-384 keys. The server TLS commands approve on that issuing CA. Kerberos, SCEP and sign-in stay on the first classical CA. OCSP, NDES and CEP stay there too. The ECDSA hierarchy still publishes CRLs. User, Machine and generic Web Server copies on an extra classical CA stay.
- **A CA that the design does not give a subordinate cannot issue one.** An enterprise root, and an offline root that issues no subordinate, get path length 0 in `CAPolicy.inf`. A two-tier root sets `Policy\CAPathLength` to 1, and the approve script sets it again before it signs, so the issuing certificate is born with path length 0. The subordinate's own file does not set a path length. This version has no policy CA, so the value stays 1.

Not generated: EKU constraints on the CA certificate, a practice statement at the hardened policy URL, and three-tier path length.
