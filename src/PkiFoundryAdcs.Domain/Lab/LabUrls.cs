using System.Text.RegularExpressions;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The URLs the lab's certificates carry: the HTTP base for CRLs and CA certificates (CDP and AIA), and the OCSP
/// responder. Unanswered, each follows the forest root, through a DNS alias in its zone: http://pki.corp.local/pki and
/// http://ocsp.corp.local/ocsp. One name in the root's zone serves every domain in the forest. The CA, publishing, web server and responder lines all read them from here.
/// </summary>
public static class LabUrls
{
    public const string QuestionHttp = "ca-http-url";
    public const string QuestionOcsp = "ca-ocsp-url";

    private static readonly Regex HttpPattern = new(
        "^http://(?<host>[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*)/(?<path>[A-Za-z0-9][A-Za-z0-9_-]{0,31})$",
        RegexOptions.CultureInvariant);

    /// <summary>The HTTP base the design suggests: the pki alias in the forest root, or the web server's name without a domain.</summary>
    public static string SuggestedHttp(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        var domain = Domain(answers);
        var web = plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "publication")?.Name ?? "LAB-PKIWEB01";
        return domain is null ? "http://" + web + "/pki" : "http://pki." + domain + "/pki";
    }

    /// <summary>The OCSP URL the design suggests: the ocsp alias in the forest root, or the responder's name.</summary>
    public static string SuggestedOcsp(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        var domain = Domain(answers);
        var responder = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.Ocsp)?.Name
            ?? plan.Machines.FirstOrDefault(machine => machine.ReadinessRole == "ocsp")?.Name
            ?? "LAB-OCSP01";
        return domain is null ? "http://" + responder + "/ocsp" : "http://ocsp." + domain + "/ocsp";
    }

    /// <summary>The dedicated PQC OCSP URL for OCSP02 when an ML-DSA hierarchy runs beside a classical hierarchy.</summary>
    public static string SuggestedPqcOcsp(IReadOnlyDictionary<string, string> answers, LabInventoryPlan plan)
    {
        var domain = Domain(answers);
        var responder = plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.OcspPqc)?.Name ?? "LAB-OCSP02";
        return domain is null ? "http://" + responder + "/ocsp" : "http://ocsp-pqc." + domain + "/ocsp";
    }

    public static string Http(LabProject project) =>
        Answer(project, QuestionHttp) ?? SuggestedHttp(DesignAnswers.Latest(project.Answers), LabInventory.Plan(project));

    public static string Ocsp(LabProject project) =>
        Answer(project, QuestionOcsp) ?? SuggestedOcsp(DesignAnswers.Latest(project.Answers), LabInventory.Plan(project));

    public static string PqcOcsp(LabProject project) =>
        SuggestedPqcOcsp(DesignAnswers.Latest(project.Answers), LabInventory.Plan(project));

    /// <summary>The host of a URL, such as pki.corp.local.</summary>
    public static string Host(string url) => new Uri(url).Host;

    /// <summary>The single path segment of the HTTP base, which is the PKI web server's virtual directory.</summary>
    public static string VirtualDirectory(string url) => new Uri(url).AbsolutePath.Trim('/');

    /// <summary>What is wrong with the URL answers, in words. Unanswered URLs follow the domain and are fine.</summary>
    public static IReadOnlyList<string> Validate(LabProject project)
    {
        var errors = new List<string>();
        var revocation = DesignAnswers.Value(project, DesignAnswers.QuestionRevocation);
        if (revocation is "crl" or "crl-ocsp" && Answer(project, QuestionHttp) is { } http && !HttpPattern.IsMatch(http))
            errors.Add("The CRL and CA certificate URL must look like http://pki.corp.local/pki: http, a host name, and one folder. Clients fetch CRLs over plain HTTP.");
        if (revocation == "crl-ocsp" && Answer(project, QuestionOcsp) is { } ocsp
            && (!HttpPattern.IsMatch(ocsp) || !string.Equals(VirtualDirectory(ocsp), "ocsp", StringComparison.OrdinalIgnoreCase)))
            errors.Add("The OCSP URL must look like http://ocsp.corp.local/ocsp. The Online Responder answers at /ocsp.");
        return errors;
    }

    /// <summary>
    /// The DNS alias that points a URL's host at the server that answers it, when the host is a name in one of the lab's
    /// zones and not the server itself. Null when no alias is needed or the host is outside the lab's zones. The alias
    /// can sit in the forest root's zone and point at a server in the child domain.
    /// </summary>
    /// <param name="serverFqdn">The server's own name, such as LAB-PKIWEB01.hq.corp.local.</param>
    public static (string Zone, string Command)? Alias(string url, string serverFqdn, IEnumerable<string?> zones)
    {
        var host = Host(url);
        var zone = zones.OfType<string>()
            .Where(item => item.Length > 0 && host.EndsWith("." + item, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.Length)
            .FirstOrDefault();
        if (zone is null)
            return null;
        if (string.Equals(host, serverFqdn, StringComparison.OrdinalIgnoreCase))
            return null;
        var name = host[..^(zone.Length + 1)];
        return (zone, "Add-DnsServerResourceRecordCName -ZoneName " + zone + " -Name " + name + " -HostNameAlias " + serverFqdn);
    }

    /// <summary>The forest root: the root answer with a child domain, otherwise the one domain. Null without AD.</summary>
    private static string? Domain(IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest) && forest == JourneyPlanner.ForestNone)
            return null;
        var child = (!answers.TryGetValue(JourneyPlanner.QuestionForest, out var mode) || mode == JourneyPlanner.ForestNew)
            && answers.TryGetValue(DirectoryTarget.QuestionLayout, out var layout) && layout == DirectoryTarget.LayoutChild;
        var id = child ? DirectoryTarget.QuestionForestRoot : DirectoryTarget.QuestionDomain;
        return answers.TryGetValue(id, out var domain) && domain.Trim().Length > 0 ? domain.Trim() : null;
    }

    private static string? Answer(LabProject project, string questionId) =>
        DesignAnswers.Value(project, questionId) is { Length: > 0 } value ? value.Trim() : null;
}
