using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private void CompatibilityButton(Panel actions, IReadOnlyDictionary<string, string> answers,
        LabCompatibility plan, HardenedDesign? design, DesignerChange change, bool starting)
    {
        var button = MediaCard(plan.Conflict ? "\uE783" : plan.Review ? "\uE7BA" : "\uE716",
            "Compatibility · " + plan.Status, "ClientScope");
        button.Name = "ClientScope";
        button.Margin = new Thickness(8, 0, 0, 0);
        if (plan.Conflict) button.Foreground = (Brush)FindResource("ErrorInk");
        else if (plan.Review) button.Foreground = Freeze("#865109");
        button.ToolTip = plan.Summary;
        AutomationProperties.SetHelpText(button, plan.Summary);
        actions.Children.Add(button);
        if (!starting && _project is { } project && project.Seals.Any(s =>
            (s.ModuleId == "design-choices" || LabCa.IsCaStep(s.ModuleId) || s.ModuleId == LabSeals.Closeout)
            && LabSeals.IsSealed(project, s.ModuleId)))
        {
            Explain(button, "Review affected seals before changing compatibility.");
            return;
        }

        button.Click += (_, _) =>
        {
            var platforms = LabCompatibility.Platforms.Where(plan.Selected).ToHashSet();
            var ad = plan.Directory;
            var auth = plan.Authentication;
            var original = answers.GetValueOrDefault(LabCompatibility.Question)?.Split(',') ?? [];
            Dictionary<string, string> Draft() => LabCompatibility.Apply(answers, platforms,
                ad && (!plan.NeedsDirectory || original.Contains("ad")),
                auth && (!plan.NeedsAuthentication || original.Contains("auth")));
            Dictionary<string, string>? result = null;
            var exclusions = design?.Scope?.Exclusions ?? "";
            CaPopup("Compatibility requirements", "What does your PKI need to work with? Selected use cases stay included.",
                "\uE716", body =>
            {
                var cards = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -10, 0) };
                body.Children.Add(cards);
                var advice = Muted("", 13);
                advice.TextWrapping = TextWrapping.Wrap;
                AutomationProperties.SetAutomationId(advice, "CompatibilityAdvice");
                body.Children.Add(new Border { Background = SelectedFill, CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12), Child = advice });
                var note = Muted("These choices guide the design. They do not enable services or verify clients."
                    + (design == null ? "" : " Record versions and live results in the Hardened assessment."), 12);
                note.Margin = new Thickness(0, 8, 0, 0);
                note.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(note);
                TextBox? exclusionBox = null;
                if (design != null)
                {
                    var detail = new StackPanel();
                    if (design.Scope is { Clients.Length: > 0 } saved)
                        detail.Children.Add(Muted("Earlier client list · " + saved.Clients, 12));
                    if (!starting && _project != null)
                    {
                        var observed = _project.Observations.Where(o => !o.Synthetic && ObservationStore.IsCurrent(o)
                            && o.Role is "client" or "member" && o.Host != null).Select(o => o.Host).Distinct().ToList();
                        if (observed.Count > 0) detail.Children.Add(Muted("Discovered · " + string.Join(", ", observed), 12));
                    }
                    exclusionBox = KeyField(detail, "Exclusions and reasons (optional)", exclusions);
                    body.Children.Add(new Expander { Header = exclusions.Length == 0 ? "Client details and exclusions" : "Review exclusions",
                        Content = detail, Margin = new Thickness(0, 6, 0, 0) });
                }

                void Toggle(string platform)
                {
                    if (!platforms.Remove(platform)) platforms.Add(platform);
                }
                void Draw(string? focus = null)
                {
                    cards.Children.Clear();
                    void Card(string id, string title, string hint, string icon, bool selected, bool required, Action toggle)
                    {
                        var label = new DockPanel();
                        var mark = SelectionMark(selected);
                        DockPanel.SetDock(mark, Dock.Right);
                        label.Children.Add(mark);
                        label.Children.Add(CaIcon(icon));
                        label.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                            TextWrapping = TextWrapping.Wrap });
                        var stack = new StackPanel();
                        stack.Children.Add(label);
                        var sub = Muted(hint, 12);
                        sub.Margin = new Thickness(0, 4, 0, 0);
                        sub.TextWrapping = TextWrapping.Wrap;
                        stack.Children.Add(sub);
                        var card = SelectionCard(stack, selected, "Compatibility_" + id, "Client-" + id,
                            title, selected ? "Selected" : "Optional", hint);
                        card.Margin = new Thickness(0, 0, 10, 8);
                        if (required) Explain(card, "Included by your selected use cases.");
                        else
                        {
                            card.ToolTip = null; // The subtitle is already visible. Keep neighboring cards unobscured.
                            card.Cursor = System.Windows.Input.Cursors.Hand;
                            card.Click += (_, _) => { toggle(); Draw(id); };
                        }
                        cards.Children.Add(card);
                        if (focus == id) card.Focus();
                    }
                    var third = platforms.Any(p => !LabCompatibility.Windows(p));
                    Card("Modern", LabCompatibility.Modern, "Windows 11 · Server 2022 and 2025", "\uE7F8",
                        platforms.Contains(LabCompatibility.Modern), false, () => Toggle(LabCompatibility.Modern));
                    Card("Legacy", LabCompatibility.Legacy, "Windows 10 · Server 2016, 2019 or older", "\uE968",
                        platforms.Contains(LabCompatibility.Legacy), false, () => Toggle(LabCompatibility.Legacy));
                    Card("Directory", "Active Directory", "LDAPS and StartTLS binds · ADWS", "\uE8CE",
                        ad, plan.NeedsDirectory, () => ad = !ad);
                    Card("Authentication", "Certificate authentication",
                        plan.NeedsAuthentication && !HardenedDesigner.Workloads(answers).Contains(LabAdvisor.SmartCardLogon)
                            ? "Windows Hello · KDC prerequisites" : "Kerberos PKINIT · Smart card logon",
                        "\uE8D7", auth, plan.NeedsAuthentication, () => auth = !auth);
                    Card("ThirdParty", LabCompatibility.Other, "Linux · Java · Network appliances", "\uE774",
                        third, plan.NeedsAppliance, () =>
                        {
                            if (third) platforms.RemoveWhere(p => !LabCompatibility.Windows(p));
                            else platforms.Add(LabCompatibility.Other);
                        });
                    if (third)
                    {
                        var choices = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 6) };
                        choices.Children.Add(Muted("Narrow by client type (optional)", 12));
                        var options = new WrapPanel();
                        choices.Children.Add(options);
                        cards.Children.Add(choices);
                        foreach (var p in new[] { "Linux", "Java", "Appliance" })
                        {
                            var option = new CheckBox { Content = p, IsChecked = platforms.Contains(p),
                                Margin = new Thickness(0, 4, 12, 0) };
                            AutomationProperties.SetAutomationId(option, "Client-" + p);
                            if (p == "Appliance" && plan.NeedsAppliance) Explain(option, "Included by the device workload.");
                            void Changed(object sender, RoutedEventArgs args)
                            {
                                platforms.Remove(LabCompatibility.Other);
                                Toggle(p);
                                if (platforms.All(LabCompatibility.Windows)) platforms.Add(LabCompatibility.Other);
                                Draw(p);
                            }
                            option.Checked += Changed;
                            option.Unchecked += Changed;
                            options.Children.Add(option);
                            if (focus == p) option.Focus();
                        }
                    }
                    var preview = LabCompatibility.For(Draft(), design?.Scope);
                    advice.Text = preview.Advice;
                }
                Draw();
                return () =>
                {
                    if (platforms.Count == 0) return "Choose at least one client group.";
                    if ((ad || auth || plan.NeedsWindows) && !platforms.Any(LabCompatibility.Windows))
                        return "Include a Windows group for Windows operations.";
                    exclusions = exclusionBox?.Text.Trim() ?? "";
                    if (ad != plan.Directory || auth != plan.Authentication ||
                        !platforms.SetEquals(LabCompatibility.Platforms.Where(plan.Selected)))
                        result = Draft();
                    return null;
                };
            });
            if (design != null && exclusions != (design.Scope?.Exclusions ?? ""))
            {
                var saved = design.Scope ?? new ClientScope("", "", "", false);
                var updated = design with { Scope = saved with { Exclusions = exclusions } };
                if (starting) _startingKeys = updated;
                else _draftKeys = updated;
                result ??= new(answers);
            }
            if (result != null) change(button.Name, _ => result);
        };
    }
}
