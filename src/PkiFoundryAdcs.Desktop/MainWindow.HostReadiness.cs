using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow
{
    private void AddHostReadiness(Panel parent)
    {
        if (_project is not { Hardened: not null } project || _projectPath is not { } path
            || LabEnvironment.Hosting(DesignAnswers.Latest(project.Answers)) != LabEnvironment.HostingHyperV) return;
        var guests = HardenedLab.Preview(project).Where(c => c.Provider?.Device == KeyDevice.VirtualTpm).ToList();
        if (guests.Count == 0) return;

        const string file = "Get-LabServerReadiness.ps1";
        var panel = new StackPanel { Margin = new Thickness(8) };
        var section = new Expander { Header = "Check Hyper-V host · vTPM guests", Content = panel };
        AutomationProperties.SetAutomationId(section, "HostReadiness");
        parent.Children.Add(section);
        panel.Children.Add(Muted("Run on the Hyper-V host after creating the VMs. Optional unless a host is assigned. Check each CA inside its guest separately.", 13));
        EvidenceAction(panel, "Save collector", "SaveHostCollector", () => SaveCollectorCopy("lab-server-readiness", file));
        foreach (var group in guests.GroupBy(c => c.Provider?.Setup?.Host, StringComparer.OrdinalIgnoreCase))
        {
            var names = string.Join(", ", group.Select(c => LabHost.Quote(c.Host)));
            if (group.Key != null) panel.Children.Add(Muted(group.Key, 14));
            panel.Children.Add(new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                Text = "foreach ($guest in @(" + names + ")) { .\\" + file
                    + " -IntendedRole lab-host -GuestName $guest -OutputPath \".\\host-$guest.json\" }" });
            foreach (var ca in group)
            {
                if (HardenedLab.ModuleFor(project, ca.Target) is not { } module) continue;
                var facts = KeyReadiness.Evaluate(project, module, DateTimeOffset.UtcNow, HardenedDesigner.DiscoveryAge, group.Key);
                if (facts.Host is { } host)
                {
                    var source = project.Observations.First(o => o.Sha256 == facts.HostHash);
                    panel.Children.Add(Muted($"{source.Host} · {source.ObservedAt:u}\n{host.HostSummary()}", 13));
                    foreach (var note in facts.HostFindings) panel.Children.Add(Muted(note, 13));
                }
                else panel.Children.Add(Muted(ca.Host + " · " + (facts.HostBlockers.FirstOrDefault() ?? "no current host match"), 12));
            }
        }

        EvidenceAction(panel, "Import host results", "ImportHostReadiness", () =>
        {
            var picker = new OpenFileDialog { Multiselect = true, Filter = "Host checks|*.json" };
            if (picker.ShowDialog(this) != true) return;
            var problems = new List<string>();
            var count = 0;
            foreach (var selected in picker.FileNames)
            {
                try
                {
                    var json = File.ReadAllText(selected);
                    var read = DocumentReader.Read<ServerReadinessDocument>(json, ServerReadinessDocument.Version);
                    if (read.Value is not { IntendedRole: KeyReadiness.HostRole, Synthetic: false, Server: { } server }
                        || !guests.Any(c => c.Host.Equals(server.Capabilities?.GuestName, StringComparison.OrdinalIgnoreCase)
                            && (c.Provider?.Setup?.Host is not { } assigned || assigned.Equals(server.ComputerName, StringComparison.OrdinalIgnoreCase))))
                    {
                        problems.Add(Path.GetFileName(selected) + " · select a real host result matching a configured guest and its assigned host.");
                        continue;
                    }
                    var errors = ObservationStore.Keep(project, json, path, ObservationStore.ReadinessModule, DateTimeOffset.Now);
                    if (errors.Count == 0) count++;
                    else problems.AddRange(errors);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add("Could not read or store " + Path.GetFileName(selected));
                }
            }
            if (count > 0)
            {
                SaveProject();
                ShowStep(_stepIndex);
                StatusText.Text = $"Imported {Words.Count(count, "host result")}. Guest readiness is separate.";
            }
            JourneyError.Text = string.Join(" ", problems);
        });
    }
}
