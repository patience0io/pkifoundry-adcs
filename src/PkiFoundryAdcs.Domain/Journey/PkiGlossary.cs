namespace PkiFoundryAdcs.Domain;

/// <summary>A PKI term, what it means in one or two sentences, and other spellings it appears as.</summary>
public sealed record GlossaryTerm(string Term, string Meaning, IReadOnlyList<string> Also);

/// <summary>A piece of text, and the glossary term it is when it is one.</summary>
public sealed record GlossaryPart(string Text, GlossaryTerm? Term);

/// <summary>
/// Short meanings for the PKI terms the start screens, the design page and the step pages use, so a person new to
/// PKI can hover a term instead of leaving the app. Acronyms match exactly; phrases ignore the case of their first letter.
/// </summary>
public static class PkiGlossary
{
    public static readonly IReadOnlyList<GlossaryTerm> Terms =
    [
        new("root CA", "The CA at the top of a hierarchy. Its certificate is self-signed, and every certificate chain ends at it.", ["root CAs"]),
        new("issuing CA", "A CA that issues certificates to users, computers and services. A CA above it signs its own certificate.", ["issuing CAs"]),
        new("enterprise CA", "A CA joined to Active Directory. It publishes certificate templates, so domain members can enroll and renew automatically.", ["enterprise issuing CA", "enterprise root CA"]),
        new("standalone CA", "A CA that does not use Active Directory templates. Each request waits until an administrator issues it.", ["standalone root CA", "standalone root"]),
        new("offline root", "A root CA kept off the network and powered off, used only to sign CA certificates and CRLs.", []),
        new("CRL", "Certificate revocation list: a signed list of revoked certificates that clients download to check revocation.", ["CRLs"]),
        new("CDP", "CRL distribution point: the address in a certificate where clients download the CRL.", []),
        new("AIA", "Authority information access: the address in a certificate where clients find the issuing CA's certificate, and the OCSP responder.", []),
        new("OCSP", "Online Certificate Status Protocol: a client asks a responder whether one certificate is revoked, instead of downloading a whole CRL.", []),
        new("Online Responder", "Microsoft's OCSP responder, a role of AD CS.", []),
        new("key storage provider", "The Windows component that creates and keeps a private key: in software, in a TPM, or in an HSM.", ["KSP"]),
        new("HSM", "Hardware security module: a device that creates and uses a private key without the key ever leaving it.", []),
        new("TPM", "Trusted Platform Module: a chip, or a virtual one, that protects keys on one computer.", []),
        new("certificate template", "What an enterprise CA issues: the purpose, key, validity, and who may enroll.", ["certificate templates"]),
        new("auto-enrollment", "Domain members request and renew certificates through Group Policy, without anyone asking for them.", ["autoenrollment"]),
        new("NDES", "Network Device Enrollment Service: Microsoft's SCEP server, for devices that cannot join the domain.", []),
        new("SCEP", "Simple Certificate Enrollment Protocol, used by routers, switches and mobile devices to request certificates.", []),
        new("CEP/CES", "Certificate Enrollment Policy and Enrollment web services: enrollment over HTTPS instead of RPC.", []),
        new("ML-DSA", "A post-quantum signature algorithm, standardized in FIPS 204. Windows support for it in AD CS is new.", []),
        new("ECDSA", "Elliptic-curve signatures: smaller keys than RSA for similar strength, widely supported.", []),
        new("RSA", "The most widely supported public-key algorithm. Some older devices and services accept nothing else.", []),
        new("NTAuth", "The Active Directory list of CAs trusted to issue certificates for Windows sign-in.", []),
        new("KDC", "Key Distribution Center: the Kerberos service on a domain controller. Smart card sign-in needs it to have a certificate.", []),
        new("LDAPS", "LDAP over TLS. A domain controller needs a certificate for it.", []),
        new("EAP-TLS", "Network sign-in with a certificate instead of a password, for 802.1X, Wi-Fi and VPN.", []),
        new("S/MIME", "Signed and encrypted email with certificates.", []),
        new("key archival", "The CA keeps an encrypted copy of a user's encryption key, so a key recovery agent can recover it.", []),
        new("Tier 0", "The accounts and servers that control the domain, CAs included, kept apart from everything else.", []),
        new("key ceremony", "A witnessed, recorded procedure for creating or using a CA's key.", []),
        new("dual control", "Two authorized people acting together so neither can perform a sensitive operation alone. Does not require splitting a secret.", []),
        new("split knowledge", "Dividing a secret among independent custodians in separately sealed envelopes and locations so no single person knows the whole secret.", []),
        new("secret sharing", "A cryptographic M-of-N method, such as Shamir's Secret Sharing, where any M shares recover a secret and fewer reveal nothing. Not native to AD CS.", ["threshold secret sharing"]),
        new("quorum", "An M-of-N threshold, such as 2-of-3, requiring M custodians to cooperate. Native enforcement requires an HSM or external secret-sharing tooling.", ["M-of-N quorum"]),
        new("chain of custody", "A dated log of every handoff, seal check, and storage move for sealed envelopes, transfer disks, or tokens.", []),
        new("sysprep", "Microsoft's System Preparation tool that generalizes a Windows image, removing machine-specific SIDs before reuse as a template.", []),
        new("differencing disk", "A child Hyper-V VHDX that stores only changes from a read-only parent template VHDX, letting many VMs share one clean base image.", ["differencing disks"]),
        new("checkpoint cumulative update", "A Windows Server 2025 / 24H2 baseline update that later cumulative updates build upon; place both .msu files in one folder for DISM.", ["checkpoint update"]),
        new("clean source", "Acquiring official installation media and updates on a trusted workstation and verifying SHA-256 hashes before air-gapped transfer.", []),
        new("role separation", "Splitting CA administration from certificate management, so no one person controls both.", [])
    ];

    /// <summary>
    /// Splits text into plain parts and glossary terms. Each term is marked once, at its first whole-word appearance,
    /// and a longer term wins over a shorter one inside it, such as "enterprise root CA" over "root CA".
    /// </summary>
    public static IReadOnlyList<GlossaryPart> Mark(string text)
    {
        var spellings = Terms
            .SelectMany(term => new[] { term.Term }.Concat(term.Also).Select(spelling => (Spelling: spelling, Term: term)))
            .OrderByDescending(item => item.Spelling.Length)
            .ToList();
        var found = new List<(int Start, int Length, GlossaryTerm Term)>();
        var marked = new HashSet<GlossaryTerm>();
        foreach (var (spelling, term) in spellings)
        {
            if (marked.Contains(term))
                continue;
            var at = Find(text, spelling, found);
            if (at < 0)
                continue;
            found.Add((at, spelling.Length, term));
            marked.Add(term);
        }

        var parts = new List<GlossaryPart>();
        var position = 0;
        foreach (var (start, length, term) in found.OrderBy(item => item.Start))
        {
            if (start > position)
                parts.Add(new(text[position..start], null));
            parts.Add(new(text.Substring(start, length), term));
            position = start + length;
        }

        if (position < text.Length)
            parts.Add(new(text[position..], null));
        return parts;
    }

    private static int Find(string text, string spelling, List<(int Start, int Length, GlossaryTerm Term)> taken)
    {
        // An acronym matches exactly. A phrase also matches with its first letter in the other case, as at a sentence start.
        var acronym = spelling.Any(char.IsLetter) && spelling.Where(char.IsLetter).All(char.IsUpper);
        var from = 0;
        while (from < text.Length)
        {
            var at = acronym
                ? text.IndexOf(spelling, from, StringComparison.Ordinal)
                : IndexOfPhrase(text, spelling, from);
            if (at < 0)
                return -1;
            var end = at + spelling.Length;
            var whole = (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]));
            var free = taken.All(item => end <= item.Start || at >= item.Start + item.Length);
            if (whole && free)
                return at;
            from = at + 1;
        }

        return -1;
    }

    private static int IndexOfPhrase(string text, string spelling, int from)
    {
        var flipped = char.IsUpper(spelling[0]) ? char.ToLowerInvariant(spelling[0]) + spelling[1..] : char.ToUpperInvariant(spelling[0]) + spelling[1..];
        var first = text.IndexOf(spelling, from, StringComparison.Ordinal);
        var second = text.IndexOf(flipped, from, StringComparison.Ordinal);
        return first < 0 ? second : second < 0 ? first : Math.Min(first, second);
    }
}
