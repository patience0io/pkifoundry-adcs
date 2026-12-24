using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private void AddPreflight(Panel panel, Button install, string module)
    {
        if (_project is not { } project || !CaPreflight.Applies(project)) return;
        var problem = CaPreflight.Problem(project, module);
        if (problem != null) Explain(install, problem);
        var status = Muted(problem ?? "Preflight released. Repeat the check if the device, host or service configuration changes.", 13);
        AutomationProperties.SetAutomationId(status, "PreflightStatus-" + module);
        panel.Children.Add(status);
        if (project.Hardened is not { } lab || HardenedLab.Configuration(project, module) is not { } config) return;
        panel.Children.Add(Muted(CaPreflight.Setup, 12));
        var assessment = HardenedAssessment.Evaluate(project, DateTimeOffset.UtcNow);
        InstalledKeyPanel(panel, project, module, assessment, () => ShowStep(_stepIndex));
        panel.Children.Add(PolicyPanel(assessment));
        if (config.Identity.Provider == null) return;
        var actions = new WrapPanel();
        panel.Children.Add(actions);
        foreach (var method in Enum.GetValues<KeyTestMethod>())
        {
            var button = new Button
            {
                Content = method switch
                {
                    KeyTestMethod.Disposable => "Record disposable test",
                    KeyTestMethod.Alternative => "Review alternative test",
                    _ => "Record missing method"
                },
                Style = Chip("ChipButtonMuted"), Margin = new Thickness(0, 5, 6, 5)
            };
            AutomationProperties.SetAutomationId(button, "Preflight-" + module + "-" + method);
            if (method == KeyTestMethod.Disposable && config.Identity.Target.Family == "pqc")
                Explain(button, "Windows PowerShell cannot perform this ML-DSA test. Review an equivalent method.");
            if (method == KeyTestMethod.Alternative && CaPreflight.Unresolved(lab, config.Identity) != null)
                Explain(button, "Resolve the failed test and verify cleanup first.");
            button.Click += (_, _) => ReviewPreflight(project, module, config, method);
            actions.Children.Add(button);
        }
    }

    private void ReviewPreflight(LabProject project, string module, CaConfiguration config, KeyTestMethod method)
    {
        var ca = config.Identity;
        KeyDialog(ca.Host + " · " + ca.Algorithm + " · " + method, body =>
        {
            body.Children.Add(Muted(ca.Provider?.Name + " · " + ca.Provider?.DeviceId + ". " + CaPreflight.Setup, 13));
            body.Children.Add(Muted(method switch
            {
                KeyTestMethod.Disposable => "Use the Key storage test only when creation and deletion are safe. Check each successful stage. Record failures including incomplete cleanup.",
                KeyTestMethod.Alternative => "Document the constraint, exact device-specific procedure and equivalent results. A failed disposable test cannot be waived.",
                _ => "Describe the missing capability and next action. Installation stays blocked."
            }, 13));
            var reviewer = KeyField(body, "Reviewer or approving operator", "");
            var witness = KeyField(body, "Independent witness for witnessed exceptions or alternative methods", "");
            var artifact = KeyField(body, "Reviewed evidence reference (letters, digits, hyphens and underscores)", "");
            var reason = KeyField(body, "Reason, loss impact, remediation or next action", "");
            var alternative = method == KeyTestMethod.Alternative ? KeyField(body, "Approved equivalent method", "") : null;
            var prior = CaPreflight.Unresolved(project.Hardened!, ca);
            var resolve = new CheckBox { Content = "Remediation and deletion confirmed for " + prior?.Id };
            if (prior != null && method == KeyTestMethod.Disposable) body.Children.Add(resolve);
            var checks = new Dictionary<PreflightCheck, CheckBox>();
            if (method != KeyTestMethod.Unavailable)
            {
                foreach (var check in CaPreflight.Required(config, method))
                {
                    var label = check switch
                    {
                        PreflightCheck.ServiceAccess => "CertSvc identity can use this provider and device",
                        PreflightCheck.VirtualBoundary => "Accept host admins, hypervisor and VM protection material",
                        PreflightCheck.RebuildApproved => "Approve permanent loss, rebuild and trust redistribution or re-enrollment",
                        PreflightCheck.BackupDecision => "Backup requirement and protected backup plan reviewed",
                        PreflightCheck.SeparateDevices => "Offline signing device isolated from online signing devices",
                        PreflightCheck.ConnectorRestricted => "Connector restricted to approved peers or unused",
                        PreflightCheck.CredentialExceptionApproved => "Approve documented vendor plaintext exception",
                        PreflightCheck.EquivalentCapability => "Equivalent creation, signing, verification and lifecycle evidence approved",
                        PreflightCheck.ExperimentalStrength => "Documented approval of this experimental parameter set for the policy and protection horizon",
                        _ => System.Text.RegularExpressions.Regex.Replace(check.ToString(), "(?<=[a-z])([A-Z])", " $1")
                    };
                    var item = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 4, 0, 3) };
                    AutomationProperties.SetName(item, label);
                    checks.Add(check, item);
                    body.Children.Add(item);
                }
            }
            var fips = config.Requirements.MinimumLevel > 0 && method != KeyTestMethod.Unavailable;
            var status = fips ? Pick(body, "CMVP status", CmvpStatus.Unknown) : null;
            var level = fips ? KeyField(body, "Validated level", "") : null;
            var sunset = fips ? KeyField(body, "Sunset (yyyy-MM-dd)", "") : null;
            static string? Text(TextBox? box) => box?.Text.Trim() is { Length: > 0 } text ? text : null;
            return () =>
            {
                if (HardenedLab.Configuration(project, module) != config) return "Configuration changed. Reopen this review.";
                if (method == KeyTestMethod.Unavailable && Text(reason) == null) return "Record the missing method and next action.";
                var review = new PreflightReview(method, checks.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToList(),
                    reviewer.Text.Trim(), artifact.Text.Trim(), Text(witness), Text(reason), Text(alternative),
                    status == null ? CmvpStatus.Unknown : Picked<CmvpStatus>(status),
                    int.TryParse(Text(level), out var n) ? n : null,
                    DateOnly.TryParseExact(Text(sunset), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var date) ? date : null,
                    resolve.IsChecked == true ? prior?.Id : null);
                if (CaPreflight.Record(project, module, review, DateTimeOffset.UtcNow) is { } error) return error;
                SaveProject();
                ShowStep(_stepIndex);
                return null;
            };
        }, "Record review");
    }
}
