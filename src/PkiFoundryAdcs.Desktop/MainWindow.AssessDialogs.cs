using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Dedicated per-section Guided Assessment popups that combine targeted read-only PowerShell collection
/// &amp; prescriptive verification commands (AD trust-store discovery, on/off-network certutil &amp; HTTP
/// revocation checks, per-CA host controls) with interactive triage and tri-state Yes / No / Unsure controls.
/// </summary>
public partial class MainWindow
{
    private void OpenAssessSectionDialog(string sectionId, string windowTitle, string subtitle, Func<Window, Action, StackPanel> buildBody)
    {
        var dlg = new Window
        {
            Title = windowTitle,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 940,
            Height = 720,
            MinWidth = 740,
            MinHeight = 520,
            Background = Freeze("#F8FAFC")
        };

        var root = new DockPanel();

        // Top header bar
        var head = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 14, 20, 14)
        };
        var headDock = new DockPanel();
        var headBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var markCloseBtn = new Button
        {
            Content = "Mark reviewed  \u2713",
            Style = Chip("ChipButtonPrimary"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Close this popup, mark the section reviewed, collapse it, and advance to the next section."
        };
        markCloseBtn.Click += (_, _) =>
        {
            MarkAssessSectionReviewed(sectionId);
            dlg.Close();
        };
        headBtns.Children.Add(markCloseBtn);

        var doneBtn = new Button
        {
            Content = "Close",
            Style = Chip("ChipButtonMuted"),
            Padding = new Thickness(14, 6, 14, 6)
        };
        doneBtn.Click += (_, _) => dlg.Close();
        headBtns.Children.Add(doneBtn);
        DockPanel.SetDock(headBtns, Dock.Right);
        headDock.Children.Add(headBtns);

        var hStack = new StackPanel();
        hStack.Children.Add(new TextBlock { Text = windowTitle, FontSize = 18, FontWeight = FontWeights.Bold });
        hStack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 16, 0)
        });
        headDock.Children.Add(hStack);
        head.Child = headDock;
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(20, 16, 20, 20)
        };
        root.Children.Add(scroll);

        void Refresh()
        {
            var offset = scroll.VerticalOffset;
            scroll.Content = buildBody(dlg, Refresh);
            scroll.ScrollToVerticalOffset(offset);
            RenderAssess();
        }

        Refresh();
        dlg.Content = root;
        dlg.ShowDialog();
        RenderAssess();
    }

    private Border DialogCard(UIElement child, string? accentBorderHex = null) => new()
    {
        Background = Brushes.White,
        BorderBrush = accentBorderHex is null ? (Brush)FindResource("Line") : Freeze(accentBorderHex),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(16, 14, 16, 14),
        Margin = new Thickness(0, 0, 0, 12),
        Child = child
    };

    private Border CommandCopyBlock(string label, string command)
    {
        var stack = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var copyBtn = new Button
        {
            Content = "Copy",
            Style = Chip("ChipButtonMuted"),
            FontSize = 11,
            Padding = new Thickness(8, 2, 8, 2)
        };
        copyBtn.Click += (_, _) =>
        {
            Clipboard.SetText(command);
            copyBtn.Content = "Copied";
            StatusText.Text = "Copied command to clipboard.";
        };
        DockPanel.SetDock(copyBtn, Dock.Right);
        top.Children.Add(copyBtn);
        top.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(top);

        stack.Children.Add(new TextBox
        {
            Text = command,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Background = Freeze("#F8FAFC"),
            BorderBrush = (Brush)FindResource("Line"),
            Padding = new Thickness(8, 6, 8, 6)
        });
        return new Border { Margin = new Thickness(0, 0, 0, 8), Child = stack };
    }

    private UIElement StageOnTargetMachineBlock(Window owner, string targetHostLabel)
    {
        var (exists, _, scriptText) = LoadCollectorScript();
        var inner = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };
        inner.Children.Add(CommandCopyBlock(
            $"1) Create C:\\Temp\\PkiFoundry on {targetHostLabel}:",
            @"New-Item -ItemType Directory -Force -Path C:\Temp\PkiFoundry | Out-Null; Set-Location C:\Temp\PkiFoundry"));

        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        var saveBtn = new Button
        {
            Content = "Save Get-PkiPostureAssessment.ps1...",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 8, 4),
            IsEnabled = exists
        };
        saveBtn.Click += (_, _) => SaveCollectorScript(owner);
        bar.Children.Add(saveBtn);

        var copyScriptBtn = new Button
        {
            Content = "Copy full script",
            Style = Chip("ChipButtonMuted"),
            Margin = new Thickness(0, 0, 8, 4),
            IsEnabled = exists
        };
        copyScriptBtn.Click += (_, _) =>
        {
            Clipboard.SetText(scriptText);
            copyScriptBtn.Content = "Copied";
            StatusText.Text = "Copied Get-PkiPostureAssessment.ps1 to clipboard.";
        };
        bar.Children.Add(copyScriptBtn);
        inner.Children.Add(bar);

        inner.Children.Add(new TextBlock
        {
            Text = @"Place Get-PkiPostureAssessment.ps1 inside C:\Temp\PkiFoundry on the target machine before running the command below.",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        });

        inner.Children.Add(new Expander
        {
            Header = "Inspect full plaintext script (" + scriptText.Split('\n').Length + " lines — strictly read-only)",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            IsExpanded = false,
            Content = new ScrollViewer
            {
                MaxHeight = 200,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBox
                {
                    Text = scriptText,
                    IsReadOnly = true,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11,
                    BorderThickness = new Thickness(0),
                    Background = Freeze("#F8FAFC")
                }
            }
        });

        return new Border
        {
            Background = Freeze("#F8FAFC"),
            BorderBrush = Freeze("#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 10),
            Child = new Expander
            {
                Header = $"Prep on {targetHostLabel}: Create C:\\Temp\\PkiFoundry & copy Get-PkiPostureAssessment.ps1",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                IsExpanded = false,
                Content = inner
            }
        };
    }

    private UIElement ImportJsonActionBar(Window owner, Action refresh, string importLabel = "Import JSON...")
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        var importBtn = new Button
        {
            Content = importLabel,
            Style = Chip("ChipButtonPrimary"),
            Margin = new Thickness(0, 0, 8, 4)
        };
        importBtn.Click += (_, _) =>
        {
            if (ImportAssessmentJsonFiles(owner))
                refresh();
        };
        bar.Children.Add(importBtn);
        return bar;
    }

    // -------------------------------------------------------------------------
    // Section 1: CA Inventory, AD Trust Stores & Cryptography
    // -------------------------------------------------------------------------
    private void OpenAssessSection1Dialog()
    {
        var openCards = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["step-a"] = true,
            ["step-b"] = true,
            ["step-tpl"] = true,
            ["step-c"] = true,
            ["step-d"] = true
        };

        Border CollapsibleDialogCard(string key, string title, string? pillText, string pillBg, string pillInk, UIElement content, Action refresh, string? accentBorderHex = null)
        {
            var isOpen = !openCards.TryGetValue(key, out var v) || v;
            var outer = new StackPanel();
            var head = new DockPanel();

            var toggleLabel = new Button
            {
                Content = isOpen ? "Collapse" : "Expand",
                Style = Chip("ChipButtonMuted"),
                FontSize = 11,
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            toggleLabel.Click += (_, _) => { openCards[key] = !isOpen; refresh(); };
            DockPanel.SetDock(toggleLabel, Dock.Right);
            head.Children.Add(toggleLabel);

            if (!string.IsNullOrWhiteSpace(pillText))
            {
                var pill = MiniPill(pillText, pillBg, pillInk);
                pill.VerticalAlignment = VerticalAlignment.Center;
                pill.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(pill, Dock.Right);
                head.Children.Add(pill);
            }

            var leftBtn = new Button
            {
                Style = (Style)FindResource("RailButton"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            var leftDock = new DockPanel();
            var chev = new TextBlock
            {
                Text = isOpen ? "\u25BE" : "\u25B8",
                FontSize = 13,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center,
                Width = 16
            };
            DockPanel.SetDock(chev, Dock.Left);
            leftDock.Children.Add(chev);
            leftDock.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            leftBtn.Content = leftDock;
            leftBtn.Click += (_, _) => { openCards[key] = !isOpen; refresh(); };
            head.Children.Add(leftBtn);
            outer.Children.Add(head);

            if (isOpen)
            {
                outer.Children.Add(new Border
                {
                    Margin = new Thickness(0, 8, 0, 0),
                    Child = content
                });
            }

            return DialogCard(outer, accentBorderHex);
        }

        OpenAssessSectionDialog(
            "sec-ca",
            "1. CA Inventory, AD Trust Stores & Cryptography",
            "Discover every Root CA, NTAuth CA, AIA cert, and Enterprise Issuing CA published in Active Directory — catch legacy SHA-1 or decommissioned CAs still trusted by endpoints.",
            (dlg, refresh) =>
            {
                var body = new StackPanel();

                // Part A: Optional AD Inventory + Published Template Crypto-Floor Script
                var disc = new StackPanel();
                disc.Children.Add(new TextBlock
                {
                    Text = "Run this once from any domain-joined machine. It reads Trusted Roots, NTAuth, AIA, Enrollment Services, and every published Certificate Template in AD — catching forgotten SHA-1 roots as well as weak leaf templates (e.g., RSA-1024/2048 or legacy SHA-1 CSPs hiding beneath an RSA-4096 Root).",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                disc.Children.Add(StageOnTargetMachineBlock(dlg, "this domain-joined machine (workstation, jump host, or DC)"));
                disc.Children.Add(CommandCopyBlock(
                    "Read-only AD PKI + Template crypto-floor inventory (add -ForestDnsName <fqdn> for trusted forests):",
                    @"Set-Location C:\Temp\PkiFoundry; .\Get-PkiPostureAssessment.ps1 -Scope AdInventory -OutputPath .\ad-pki-inventory.json -Detailed"));
                disc.Children.Add(ImportJsonActionBar(dlg, refresh, "Import AD Inventory JSON..."));
                body.Children.Add(CollapsibleDialogCard(
                    "step-a",
                    "Step A — Discover AD CAs, Trust Stores & Published Template Crypto Floor (optional)",
                    _assessment.AdTrustEntries.Count > 0 ? "Imported \u2713" : "Optional",
                    _assessment.AdTrustEntries.Count > 0 ? "#DCFCE7" : "#F1F5F9",
                    _assessment.AdTrustEntries.Count > 0 ? "#166534" : "#475569",
                    disc, refresh));

                // Part B: Published CAs & Trust Store Triage Table (grouped by unique CA certificate/thumbprint) + Manual Add
                var groupedCas = _assessment.GroupedAdTrustCas();
                var triage = new StackPanel();
                var legendToggle = new Expander
                {
                    Header = "(?) What do Trusted Root, NTAuth, Enrollment Services, and AD AIA mean?",
                    FontSize = 11.5,
                    Foreground = TealInk,
                    Margin = new Thickness(0, 0, 0, 8),
                    IsExpanded = false
                };
                var legendStack = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };
                foreach (var storeKey in new[] { "TrustedRoot", "IssuingCa", "NTAuth", "AIA" })
                {
                    var lr = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
                    lr.Inlines.Add(new Run(AdTrustEntry.StoreLabelOf(storeKey) + ": ") { FontWeight = FontWeights.SemiBold, Foreground = Freeze("#075985") });
                    lr.Inlines.Add(new Run(AdTrustEntry.StoreDescription(storeKey)) { Foreground = (Brush)FindResource("Muted") });
                    legendStack.Children.Add(lr);
                }
                legendToggle.Content = new Border
                {
                    Background = Freeze("#F0F9FF"),
                    BorderBrush = Freeze("#BAE6FD"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 6),
                    Child = legendStack
                };

                triage.Children.Add(new TextBlock
                {
                    Text = "CAs published across multiple AD stores (Enrollment Services, NTAuth, AD AIA, Trusted Root) are grouped by certificate thumbprint so you triage each unique CA once. Hover any store pill (?) to see what that AD store controls.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                triage.Children.Add(legendToggle);

                if (groupedCas.Count == 0)
                {
                    triage.Children.Add(new Border
                    {
                        Background = Freeze("#F8FAFC"),
                        BorderBrush = (Brush)FindResource("Line"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 0, 0, 10),
                        Child = new TextBlock
                        {
                            Text = "No AD trust-store entries imported yet. Import ad-pki-inventory.json above, or add your known Root / NTAuth / Issuing CAs manually below.",
                            FontSize = 12,
                            Foreground = (Brush)FindResource("Muted"),
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }
                else
                {
                    foreach (var group in groupedCas)
                    {
                        var entry = group.Primary;
                        var hasRisk = group.Entries.Any(e => e.HasHygieneRisk);
                        var rowBorder = new Border
                        {
                            Background = hasRisk ? Freeze("#FEF2F2") : Freeze("#F8FAFC"),
                            BorderBrush = hasRisk ? Freeze("#FECACA") : (Brush)FindResource("Line"),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(10, 8, 10, 8),
                            Margin = new Thickness(0, 0, 0, 6)
                        };
                        var row = new DockPanel();

                        var rightCtrl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                        var (stBg, stBorder, stInk) = entry.LifecycleStatus switch
                        {
                            CaLifecycleStatus.ActiveProduction => ("#ECFDF5", "#86EFAC", "#166534"),
                            CaLifecycleStatus.LegacyMigrating => ("#FFFBEB", "#FCD34D", "#92400E"),
                            CaLifecycleStatus.DecommissionedStillTrusted => ("#FEF2F2", "#FCA5A5", "#991B1B"),
                            _ => ("#F8FAFC", "#CBD5E1", "#475569")
                        };
                        var statusBox = new ComboBox
                        {
                            Width = 210,
                            FontSize = 11.5,
                            FontWeight = FontWeights.SemiBold,
                            Background = Freeze(stBg),
                            BorderBrush = Freeze(stBorder),
                            Foreground = Freeze(stInk)
                        };
                        var statusOpts = new[]
                        {
                            (CaLifecycleStatus.ActiveProduction, "Active production"),
                            (CaLifecycleStatus.LegacyMigrating, "Legacy / migrating"),
                            (CaLifecycleStatus.DecommissionedStillTrusted, "Decommissioned — still in AD"),
                            (CaLifecycleStatus.Unsure, "Unsure / needs triage")
                        };
                        for (var i = 0; i < statusOpts.Length; i++)
                        {
                            statusBox.Items.Add(new ComboBoxItem { Tag = statusOpts[i].Item1, Content = statusOpts[i].Item2 });
                            if (statusOpts[i].Item1 == entry.LifecycleStatus)
                                statusBox.SelectedIndex = i;
                        }
                        statusBox.SelectionChanged += (_, _) =>
                        {
                            if (statusBox.SelectedItem is ComboBoxItem ci && ci.Tag is CaLifecycleStatus st && st != entry.LifecycleStatus)
                            {
                                foreach (var e in group.Entries)
                                    e.LifecycleStatus = st;
                                _assessment.CleanAdTrustStores = _assessment.TrustHygieneRiskCount == 0 ? AssessAnswer.Yes : AssessAnswer.No;
                                refresh();
                            }
                        };
                        rightCtrl.Children.Add(statusBox);

                        var removeBtn = new Button
                        {
                            Content = "\u2715",
                            Style = Chip("ChipButtonMuted"),
                            Padding = new Thickness(6, 2, 6, 2),
                            Margin = new Thickness(6, 0, 0, 0),
                            ToolTip = "Remove this CA certificate group from the assessment table"
                        };
                        removeBtn.Click += (_, _) =>
                        {
                            foreach (var e in group.Entries)
                                _assessment.AdTrustEntries.Remove(e);
                            refresh();
                        };
                        rightCtrl.Children.Add(removeBtn);
                        DockPanel.SetDock(rightCtrl, Dock.Right);
                        row.Children.Add(rightCtrl);

                        var info = new StackPanel();
                        var line1 = new WrapPanel { Orientation = Orientation.Horizontal };
                        line1.Children.Add(new TextBlock
                        {
                            Text = entry.CaName,
                            FontSize = 12.5,
                            FontWeight = FontWeights.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 6, 3)
                        });
                        if (group.HasDuplicateName && !string.IsNullOrWhiteSpace(entry.Thumbprint))
                        {
                            var shortTp = entry.Thumbprint.Length > 10 ? entry.Thumbprint[..8] + ".." : entry.Thumbprint;
                            line1.Children.Add(MiniPill("Cert " + shortTp, "#EDE9FE", "#5B21B6"));
                        }
                        foreach (var rb in group.Entries.SelectMany(e => e.RiskBadges()).Distinct(StringComparer.OrdinalIgnoreCase))
                            line1.Children.Add(MiniPill(rb, "#FEE2E2", "#991B1B"));
                        if (entry.CnsaTimelineBadge() is { } cnsaB && !entry.IsExpired)
                        {
                            var pill = MiniPill(cnsaB.Label, cnsaB.BgHex, cnsaB.InkHex);
                            pill.ToolTip = cnsaB.Tooltip;
                            line1.Children.Add(pill);
                        }
                        if (!string.IsNullOrWhiteSpace(entry.KspMode))
                        {
                            var (kBg, kInk) = LabKeyStorage.CanonicalMode(entry.KspMode) switch
                            {
                                LabKeyStorage.Custom => ("#DCFCE7", "#166534"),
                                LabKeyStorage.QuasiHardware => ("#CCFBF1", "#115E59"),
                                _ => ("#FEF3C7", "#92400E")
                            };
                            var kPill = MiniPill((entry.KspObserved ? "Observed: " : "") + entry.KspCategoryLabel(), kBg, kInk);
                            if (!string.IsNullOrWhiteSpace(entry.KspProvider))
                                kPill.ToolTip = "CSP/KSP: " + entry.KspProvider;
                            line1.Children.Add(kPill);
                        }
                        info.Children.Add(line1);

                        // Published AD store badges with (?) hover tooltip explaining what each store does
                        var storeRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 3) };
                        foreach (var stKey in group.Stores)
                        {
                            var (pillBg, pillInk) = stKey switch
                            {
                                "TrustedRoot" => ("#E0F2FE", "#075985"),
                                "IssuingCa" => ("#CCFBF1", "#115E59"),
                                "NTAuth" => ("#EDE9FE", "#5B21B6"),
                                "AIA" => ("#F1F5F9", "#334155"),
                                _ => ("#F1F5F9", "#475569")
                            };
                            var stPill = new Border
                            {
                                Background = Freeze(pillBg),
                                CornerRadius = new CornerRadius(8),
                                Padding = new Thickness(7, 1, 7, 2),
                                Margin = new Thickness(0, 0, 5, 2),
                                Cursor = System.Windows.Input.Cursors.Help,
                                ToolTip = AdTrustEntry.StoreDescription(stKey),
                                Child = new TextBlock
                                {
                                    Text = AdTrustEntry.StoreLabelOf(stKey) + " (?)",
                                    FontSize = 10.5,
                                    FontWeight = FontWeights.SemiBold,
                                    Foreground = Freeze(pillInk)
                                }
                            };
                            stPill.MouseLeftButtonUp += (_, _) => legendToggle.IsExpanded = !legendToggle.IsExpanded;
                            storeRow.Children.Add(stPill);
                        }
                        info.Children.Add(storeRow);

                        var shortThumbMeta = !string.IsNullOrWhiteSpace(entry.Thumbprint)
                            ? " · Thumbprint: " + (entry.Thumbprint.Length > 12 ? entry.Thumbprint[..8] + "..." + entry.Thumbprint[^4..] : entry.Thumbprint)
                            : "";
                        var meta = $"{entry.Algorithm}"
                            + (string.IsNullOrWhiteSpace(entry.SignatureHash) ? "" : $" / {entry.SignatureHash}")
                            + $" · Valid: {entry.ValidityRangeDisplay}"
                            + (string.IsNullOrWhiteSpace(entry.DnsHostName) ? "" : $" · Host: {entry.DnsHostName}")
                            + (entry.PublishedTemplateCount > 0 ? $" · {entry.PublishedTemplateCount} template(s)" : "")
                            + shortThumbMeta;
                        info.Children.Add(new TextBlock { Text = meta, FontSize = 11.5, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap });
                        row.Children.Add(info);

                        rowBorder.Child = row;
                        triage.Children.Add(rowBorder);
                    }
                }

                // Collapsible manual add CA mini-form (stays collapsed by default so imported inventories stay uncluttered)
                var addStack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                addStack.Children.Add(new TextBlock { Text = "Enter a CA name and its store, algorithm, signature hash, and status (useful when you cannot run the AD script):", FontSize = 11.5, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 6) });
                var addRow = new WrapPanel { Orientation = Orientation.Horizontal };

                var storeCombo = new ComboBox { Width = 136, MinHeight = 32, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                foreach (var s in new[] { ("TrustedRoot", "Trusted Root"), ("NTAuth", "NTAuth Store"), ("IssuingCa", "Issuing CA"), ("AIA", "AD AIA") })
                    storeCombo.Items.Add(new ComboBoxItem { Tag = s.Item1, Content = s.Item2 });
                storeCombo.SelectedIndex = 0;

                var nameTxt = new TextBox { Width = 195, MinHeight = 32, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, ToolTip = "Enter CA Common Name (e.g. Contoso Legacy Root CA)", VerticalAlignment = VerticalAlignment.Center };
                var algCombo = new ComboBox { Width = 112, MinHeight = 32, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                foreach (var a in new[] { "RSA-1024", "RSA-2048", "RSA-3072", "RSA-4096", "ECDSA-P384", "ML-DSA-65", "ML-DSA-87" })
                    algCombo.Items.Add(a);
                algCombo.SelectedIndex = 1;

                var hashCombo = new ComboBox { Width = 108, MinHeight = 32, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                foreach (var h in new[] { "sha1RSA", "sha256RSA", "sha384ECDSA", "ML-DSA" })
                    hashCombo.Items.Add(h);
                hashCombo.SelectedIndex = 0;

                var lifeCombo = new ComboBox { Width = 210, MinHeight = 32, Margin = new Thickness(0, 0, 6, 6), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                foreach (var l in new[]
                {
                    (CaLifecycleStatus.DecommissionedStillTrusted, "Decommissioned — still in AD"),
                    (CaLifecycleStatus.ActiveProduction, "Active production"),
                    (CaLifecycleStatus.LegacyMigrating, "Legacy / migrating"),
                    (CaLifecycleStatus.Unsure, "Unsure / needs triage")
                })
                    lifeCombo.Items.Add(new ComboBoxItem { Tag = l.Item1, Content = l.Item2 });
                lifeCombo.SelectedIndex = 0;

                var addBtn = new Button { Content = "+ Add CA", Style = Chip("ChipButtonAccent"), MinHeight = 32, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
                addBtn.Click += (_, _) =>
                {
                    var name = nameTxt.Text.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        StatusText.Text = "Enter a CA name before adding.";
                        nameTxt.Focus();
                        return;
                    }
                    var store = (storeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "TrustedRoot";
                    var alg = algCombo.SelectedItem as string ?? "RSA-2048";
                    var hash = hashCombo.SelectedItem as string ?? "sha256RSA";
                    var life = (lifeCombo.SelectedItem as ComboBoxItem)?.Tag is CaLifecycleStatus ls ? ls : CaLifecycleStatus.Unsure;
                    _assessment.AdTrustEntries.Add(new AdTrustEntry
                    {
                        Store = store,
                        CaName = name,
                        Algorithm = alg,
                        SignatureHash = hash,
                        IsSha1 = hash.Contains("sha1", StringComparison.OrdinalIgnoreCase),
                        IsWeakKey = alg.Equals("RSA-1024", StringComparison.OrdinalIgnoreCase),
                        LifecycleStatus = life
                    });
                    refresh();
                };

                addRow.Children.Add(storeCombo);
                addRow.Children.Add(nameTxt);
                addRow.Children.Add(algCombo);
                addRow.Children.Add(hashCombo);
                addRow.Children.Add(lifeCombo);
                addRow.Children.Add(addBtn);
                addStack.Children.Add(addRow);

                var addExpander = new Expander
                {
                    Header = "+ Add a CA / trust entry manually (optional)",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TealInk,
                    IsExpanded = false,
                    Margin = new Thickness(0, 8, 0, 0),
                    Content = new Border
                    {
                        Background = Freeze("#F8FAFC"),
                        BorderBrush = (Brush)FindResource("Line"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 6, 10, 8),
                        Margin = new Thickness(0, 4, 0, 0),
                        Child = addStack
                    }
                };
                triage.Children.Add(addExpander);

                body.Children.Add(CollapsibleDialogCard(
                    "step-b",
                    $"Step B — Triage Unique Published CAs ({groupedCas.Count} unique CA cert(s))",
                    _assessment.TrustHygieneRiskCount > 0
                        ? $"{_assessment.TrustHygieneRiskCount} risk(s)"
                        : groupedCas.Count > 0 ? $"{groupedCas.Count} CA(s) · Clean" : "None yet",
                    _assessment.TrustHygieneRiskCount > 0 ? "#FEE2E2" : groupedCas.Count > 0 ? "#DCFCE7" : "#F1F5F9",
                    _assessment.TrustHygieneRiskCount > 0 ? "#991B1B" : groupedCas.Count > 0 ? "#166534" : "#475569",
                    triage, refresh, _assessment.TrustHygieneRiskCount > 0 ? "#FCA5A5" : null));

                // Part B2: Published Certificate Template Crypto-Floor Findings (catches weak leaf certs under a strong Root!)
                if (_assessment.PublishedTemplateTotal > 0 || _assessment.FlaggedTemplates.Count > 0)
                {
                    var tplCard = new StackPanel();
                    if (_assessment.FlaggedTemplates.Count == 0)
                    {
                        tplCard.Children.Add(new TextBlock
                        {
                            Text = "Published templates meet RSA-3072 or ECDSA P-384. CNSA 1.0 signatures use SHA-384. CNSA 2.0 signatures are ML-DSA-87.",
                            FontSize = 12,
                            Foreground = Freeze("#166534")
                        });
                    }
                    else
                    {
                        tplCard.Children.Add(new TextBlock
                        {
                            Text = "An RSA-4096 or ECDSA P-384 Root CA does not protect endpoints if published templates still issue RSA-1024/2048 or legacy SHA-1 CSP leaf certificates:",
                            FontSize = 12,
                            Foreground = (Brush)FindResource("Muted"),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 0, 0, 8)
                        });
                        foreach (var t in _assessment.FlaggedTemplates.Take(12))
                        {
                            var tr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                            var sev = MiniPill(t.Severity, t.Severity == "High" ? "#FEE2E2" : "#FEF3C7", t.Severity == "High" ? "#991B1B" : "#92400E");
                            DockPanel.SetDock(sev, Dock.Right);
                            tr.Children.Add(sev);
                            var txt = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                            txt.Inlines.Add(new Run(t.Name) { FontWeight = FontWeights.SemiBold });
                            txt.Inlines.Add(new Run($" ({t.Algorithm}) — {t.Issue}") { Foreground = (Brush)FindResource("Muted"), FontSize = 11.5 });
                            tr.Children.Add(txt);
                            tplCard.Children.Add(tr);
                        }
                    }
                    body.Children.Add(CollapsibleDialogCard(
                        "step-tpl",
                        $"Published Leaf Certificate Templates ({_assessment.FlaggedTemplates.Count} flagged of {Math.Max(_assessment.PublishedTemplateTotal, _assessment.FlaggedTemplates.Count)})",
                        _assessment.FlaggedTemplates.Count == 0 ? "CNSA 1.0 OK" : $"{_assessment.FlaggedTemplates.Count} flagged",
                        _assessment.FlaggedTemplates.Count == 0 ? "#DCFCE7" : _assessment.HighRiskTemplateCount > 0 ? "#FEE2E2" : "#FEF3C7",
                        _assessment.FlaggedTemplates.Count == 0 ? "#166534" : _assessment.HighRiskTemplateCount > 0 ? "#991B1B" : "#92400E",
                        tplCard, refresh, _assessment.HighRiskTemplateCount > 0 ? "#FCA5A5" : null));
                }

                // Part C: Offline Standalone Root CA Issued-SubCA Ledger Audit (-Scope RootAudit)
                var rootCard = new StackPanel();
                rootCard.Children.Add(new TextBlock
                {
                    Text = "Even when AD Enrollment Services shows 1 active Issuing CA, an Offline Root CA database can contain 4–6 active unrevoked Subordinate CA certificates from past migrations or rebuilds. Run this read-only command on your Standalone Root CA to compare every unrevoked cert minted by the Root against AD.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                rootCard.Children.Add(StageOnTargetMachineBlock(dlg, "your Offline Standalone Root CA"));
                rootCard.Children.Add(CommandCopyBlock(
                    "Read-only Root CA ledger audit (run on Offline Standalone Root CA):",
                    "Set-Location C:\\Temp\\PkiFoundry; .\\Get-PkiPostureAssessment.ps1 -Scope RootAudit -OutputPath .\\root-subca-ledger.json -Detailed\r\n# Or quick manual check:\r\ncertutil -view -restrict \"Disposition=20\" -out \"RequestID,CommonName,NotAfter,SerialNumber\""));
                rootCard.Children.Add(ImportJsonActionBar(dlg, refresh, "Import Root SubCA Ledger JSON..."));

                if (_assessment.RootIssuedSubCas.Count > 0)
                {
                    var matchOk = _assessment.UnaccountedRootSubCaCount == 0;
                    rootCard.Children.Add(new Border
                    {
                        Background = matchOk ? Freeze("#ECFDF5") : Freeze("#FEF2F2"),
                        BorderBrush = matchOk ? Freeze("#6EE7B7") : Freeze("#FECACA"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 0, 0, 8),
                        Child = new TextBlock
                        {
                            Text = matchOk
                                ? $"Ledger reconciled: {_assessment.RootIssuedSubCas.Count} active unrevoked SubCA cert(s) in Root DB matches {_assessment.ExpectedActiveSubCaCount} expected active Issuing CA(s) in AD."
                                : $"MISMATCH: Root CA DB contains {_assessment.RootIssuedSubCas.Count} active unrevoked cert(s), but only {_assessment.ExpectedActiveSubCaCount} active Issuing CA(s) are published in AD ({_assessment.UnaccountedRootSubCaCount} unaccounted!). Revoke any retired or unknown SubCAs.",
                            FontSize = 12,
                            Foreground = matchOk ? Freeze("#065F46") : Freeze("#991B1B"),
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                    foreach (var sub in _assessment.RootIssuedSubCas)
                    {
                        var sr = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 0, 0, 3), TextWrapping = TextWrapping.Wrap };
                        sr.Inlines.Add(new Run($"Req #{sub.RequestId} · {sub.CommonName}") { FontWeight = FontWeights.SemiBold });
                        sr.Inlines.Add(new Run($" ({sub.Algorithm}, expires {sub.NotAfter}, serial {sub.SerialNumber})") { Foreground = (Brush)FindResource("Muted") });
                        rootCard.Children.Add(sr);
                    }
                }
                body.Children.Add(CollapsibleDialogCard(
                    "step-c",
                    "Step C — Offline Standalone Root CA SubCA Ledger Audit",
                    _assessment.RootIssuedSubCas.Count == 0
                        ? "Optional"
                        : _assessment.UnaccountedRootSubCaCount > 0 ? $"{_assessment.UnaccountedRootSubCaCount} shadow SubCA(s)" : "Reconciled \u2713",
                    _assessment.RootIssuedSubCas.Count == 0 ? "#F1F5F9" : _assessment.UnaccountedRootSubCaCount > 0 ? "#FEE2E2" : "#DCFCE7",
                    _assessment.RootIssuedSubCas.Count == 0 ? "#475569" : _assessment.UnaccountedRootSubCaCount > 0 ? "#991B1B" : "#166534",
                    rootCard, refresh, _assessment.UnaccountedRootSubCaCount > 0 ? "#FCA5A5" : null));

                // Part D: Per-CA Key Protection, Validity/CNSA Timeline, & Split Online vs. Offline Root Key Protection
                var arch = new StackPanel();
                arch.Children.Add(BuildAuthorKeyCommentaryCard(defaultExpanded: false, automationId: "AssessAuthorKeyCommentary"));

                // D1: Per-CA Inventory pulled straight from Step B (Validity From -> To, CNSA/NIST deadline, & per-CA CSP/KSP)
                arch.Children.Add(new TextBlock
                {
                    Text = $"Per-CA Key Protection & CNSA Validity Check ({groupedCas.Count} CA(s) from Step B)",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 2, 0, 4)
                });
                if (groupedCas.Count == 0)
                {
                    arch.Children.Add(new Border
                    {
                        Background = Freeze("#F0F9FF"),
                        BorderBrush = Freeze("#BAE6FD"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 0, 0, 10),
                        Child = new TextBlock
                        {
                            Text = "No CAs imported yet. Import AD inventory in Step A (or add CAs in Step B) to inspect every CA's From -> To validity, CNSA 2030/2035 deadline status, and per-CA CSP/KSP — or configure your overall Online Issuing CA and Offline Root CA key protection below.",
                            FontSize = 11.5,
                            Foreground = Freeze("#075985"),
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }
                else
                {
                    arch.Children.Add(new TextBlock
                    {
                        Text = "Each CA discovered in Step B is listed below with its validity window (From \u2192 To), expiration/CNSA timeline check, and CSP/KSP provider. Running -Scope LocalCa (on Issuing CAs) or -Scope RootAudit (on Offline Roots) auto-populates the exact Windows CSP/KSP provider; otherwise select how each CA's private key is protected.",
                        FontSize = 11.5,
                        Foreground = (Brush)FindResource("Muted"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 8)
                    });

                    foreach (var group in groupedCas)
                    {
                        var caEntry = group.Primary;
                        var isRoot = caEntry.IsRootCa && !group.Stores.Contains("IssuingCa", StringComparer.OrdinalIgnoreCase);
                        var roleText = isRoot ? "Offline Root CA" : group.Stores.Contains("IssuingCa", StringComparer.OrdinalIgnoreCase) ? "Online Issuing CA" : "Intermediate / Trust CA";
                        var (roleBg, roleInk) = isRoot ? ("#E0F2FE", "#075985") : ("#CCFBF1", "#115E59");
                        var currentCaKsp = group.Entries.Select(e => e.KspMode).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "";
                        var currentProvider = group.Entries.Select(e => e.KspProvider).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? "";
                        var isKspObs = group.Entries.Any(e => e.KspObserved);

                        var hasDeadlineIssue = caEntry.IsExpired || caEntry.ExceedsRsa2048Deadline || caEntry.ExceedsCnsa2035Deadline;
                        var caCard = new Border
                        {
                            Background = caEntry.IsExpired ? Freeze("#FEF2F2") : hasDeadlineIssue ? Freeze("#FFFBEB") : Freeze("#F8FAFC"),
                            BorderBrush = caEntry.IsExpired ? Freeze("#FECACA") : hasDeadlineIssue ? Freeze("#FDE68A") : (Brush)FindResource("Line"),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(10, 8, 10, 8),
                            Margin = new Thickness(0, 0, 0, 6)
                        };
                        var caRow = new DockPanel();

                        var kspPicker = new ComboBox
                        {
                            Width = 280,
                            MinHeight = 32,
                            FontSize = 11.5,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(10, 0, 0, 0)
                        };
                        var kspItems = isRoot
                            ? new[]
                            {
                                ("", "Unsure / needs clarification"),
                                (LabKeyStorage.Software, "Pure Software"),
                                (LabKeyStorage.QuasiHardware, "Quasi-hardware (bound later)"),
                                (LabKeyStorage.Native, "Minted in a vTPM, smart card, or YubiKey"),
                                (LabKeyStorage.Custom, "Named HSM")
                            }
                            : new[]
                            {
                                ("", "Unsure / needs clarification"),
                                (LabKeyStorage.Software, "Pure Software (-10)"),
                                (LabKeyStorage.QuasiHardware, "Quasi-hardware, bound later (5/8)"),
                                (LabKeyStorage.Native, "Minted in the device (8/8)"),
                                (LabKeyStorage.Custom, "Named HSM (8/8)")
                            };
                        var canonicalCurrent = string.IsNullOrWhiteSpace(currentCaKsp) ? "" : LabKeyStorage.CanonicalMode(currentCaKsp);
                        foreach (var (val, lbl) in kspItems)
                        {
                            var ci = new ComboBoxItem { Tag = val, Content = lbl };
                            kspPicker.Items.Add(ci);
                            if (string.Equals(val, canonicalCurrent, StringComparison.OrdinalIgnoreCase))
                                kspPicker.SelectedItem = ci;
                        }
                        if (kspPicker.SelectedIndex < 0) kspPicker.SelectedIndex = 0;
                        kspPicker.SelectionChanged += (_, _) =>
                        {
                            if (kspPicker.SelectedItem is ComboBoxItem ci && ci.Tag is string chosen)
                            {
                                foreach (var e in group.Entries)
                                    e.KspMode = chosen;
                                _assessment.SyncKeyProtectionFromPerCaInventory();
                                refresh();
                            }
                        };
                        DockPanel.SetDock(kspPicker, Dock.Right);
                        caRow.Children.Add(kspPicker);

                        var caInfo = new StackPanel();
                        var caHead = new WrapPanel { Orientation = Orientation.Horizontal };
                        caHead.Children.Add(MiniPill(roleText, roleBg, roleInk));
                        caHead.Children.Add(new TextBlock
                        {
                            Text = caEntry.CaName,
                            FontSize = 12,
                            FontWeight = FontWeights.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 6, 3)
                        });
                        if (caEntry.CnsaTimelineBadge() is { } cBadge)
                        {
                            var cPill = MiniPill(cBadge.Label, cBadge.BgHex, cBadge.InkHex);
                            cPill.ToolTip = cBadge.Tooltip;
                            caHead.Children.Add(cPill);
                        }
                        if (isKspObs)
                            caHead.Children.Add(MiniPill("Observed KSP", "#DCFCE7", "#166534"));
                        caInfo.Children.Add(caHead);

                        var validLine = $"Algorithm: {caEntry.Algorithm}"
                            + (string.IsNullOrWhiteSpace(caEntry.SignatureHash) ? "" : $" ({caEntry.SignatureHash})")
                            + $"  ·  Valid: {caEntry.ValidityRangeDisplay}";
                        caInfo.Children.Add(new TextBlock { Text = validLine, FontSize = 11.5, Foreground = (Brush)FindResource("Ink"), TextWrapping = TextWrapping.Wrap });

                        if (caEntry.IsExpired)
                        {
                            caInfo.Children.Add(new TextBlock
                            {
                                Text = $"Expired on {caEntry.NotAfterUtc} — remove stale certificate from AD trust stores or renew/replace.",
                                FontSize = 11,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = Freeze("#991B1B"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 2, 0, 0)
                            });
                        }
                        else if (caEntry.ExceedsRsa2048Deadline)
                        {
                            caInfo.Children.Add(new TextBlock
                            {
                                Text = $"Won't expire before deadline: valid until {caEntry.NotAfterUtc}, exceeding NIST IR 8547's 2030 RSA-2048 deprecation deadline.",
                                FontSize = 11,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = Freeze("#991B1B"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 2, 0, 0)
                            });
                        }
                        else if (caEntry.ExceedsCnsa2035Deadline)
                        {
                            caInfo.Children.Add(new TextBlock
                            {
                                Text = $"Won't expire before deadline: classical {caEntry.Algorithm} is valid until {caEntry.NotAfterUtc}, past the 2035 CNSA 2.0 / NIST IR 8547 transition deadline.",
                                FontSize = 11,
                                Foreground = Freeze("#92400E"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 2, 0, 0)
                            });
                        }

                        var provLine = !string.IsNullOrWhiteSpace(currentProvider)
                            ? $"Discovered CSP/KSP: {currentProvider}  [{caEntry.KspCategoryLabel()}]"
                            : caEntry.IsMlDsa
                                ? "CSP/KSP not yet observed locally (Windows ML-DSA uses Microsoft Software KSP unless backed by a PQC-capable HSM)."
                                : "CSP/KSP not yet observed via -Scope LocalCa / -Scope RootAudit — clarify on the right.";
                        caInfo.Children.Add(new TextBlock { Text = provLine, FontSize = 11, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

                        caRow.Children.Add(caInfo);
                        caCard.Child = caRow;
                        arch.Children.Add(caCard);
                    }
                }

                // D2: Split Online Issuing CA Key Protection vs. Offline Root CA Key Protection
                arch.Children.Add(new Border
                {
                    Background = Freeze("#FFFFFF"),
                    BorderBrush = (Brush)FindResource("Line"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 9, 10, 9),
                    Margin = new Thickness(0, 6, 0, 8),
                    Child = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "1) Online Issuing CA Key Protection (Network-Reachable CAs — Risk 2 Exfiltration Defense)" + (_assessment.IsObserved("kspMode") ? " · Observed" : ""),
                                FontSize = 12,
                                FontWeight = FontWeights.SemiBold,
                                Margin = new Thickness(0, 0, 0, 2)
                            },
                            new TextBlock
                            {
                                Text = "Applies to network-reachable online issuing CAs. Software is 0/8 and a -10 point deduction. A software key bound later is 5/8. A key minted in the device or a named HSM is 8/8.",
                                FontSize = 11.5,
                                Foreground = (Brush)FindResource("Muted"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 0, 0, 8)
                            },
                            BuildKeyProtectionModeCards(
                                _assessment.KspMode,
                                selectedId =>
                                {
                                    _assessment.KspMode = selectedId;
                                    _assessment.HardwareKeyProtection = LabKeyStorage.IsHardwareBacked(selectedId) ? AssessAnswer.Yes : AssessAnswer.No;
                                    refresh();
                                },
                                compact: true).Host
                        }
                    }
                });

                var custodySelection = _assessment.OfflineRootKeyMode switch
                {
                    LabKeyStorage.Software when _assessment.OfflineRootIsolation == AssessAnswer.No => "software-exposed",
                    LabKeyStorage.Software when _assessment.KeyCeremony == AssessAnswer.Yes => "software-ceremony",
                    _ => _assessment.OfflineRootKeyMode
                };
                var offlineRootKspBox = AssessCombo("DlgOfflineRootKsp",
                [
                    ("", "Unsure / not confirmed yet"),
                    ("software-exposed", "Software, not air-gapped, no ceremony (0/4)"),
                    (LabKeyStorage.Software, "Software, air-gapped, no ceremony (1/4)"),
                    ("software-ceremony", "Software, air-gapped, witnessed ceremony (2/4)"),
                    (LabKeyStorage.QuasiHardware, "Quasi-hardware: created in software, then bound (3/4 with ceremony)"),
                    (LabKeyStorage.Native, "Pure hardware: minted in a vTPM, smart card, or YubiKey (4/4 with ceremony)"),
                    (LabKeyStorage.Custom, "Pure hardware: named HSM or other KSP (4/4 with ceremony)")
                ], custodySelection, v =>
                {
                    _assessment.OfflineRootKeyMode = v is "software-exposed" or "software-ceremony" ? LabKeyStorage.Software : v;
                    _assessment.OfflineRootKeyProtection = string.IsNullOrWhiteSpace(v) ? AssessAnswer.Unsure : AssessAnswer.Yes;
                    if (v == "software-exposed")
                    {
                        _assessment.OfflineRootIsolation = AssessAnswer.No;
                        _assessment.KeyCeremony = AssessAnswer.No;
                        if (_assessment.Hierarchy is "ad-2" or "ad-3")
                            _assessment.Hierarchy = "ad-1";
                        else if (_assessment.Hierarchy == "standalone-2")
                            _assessment.Hierarchy = "standalone-1";
                    }
                    else if (v == LabKeyStorage.Software)
                    {
                        _assessment.OfflineRootIsolation = AssessAnswer.Yes;
                        _assessment.KeyCeremony = AssessAnswer.No;
                        if (_assessment.Hierarchy is "ad-1" or "standalone-1" or "")
                            _assessment.Hierarchy = "ad-2";
                    }
                    else if (!string.IsNullOrWhiteSpace(v))
                    {
                        _assessment.OfflineRootIsolation = AssessAnswer.Yes;
                        _assessment.KeyCeremony = AssessAnswer.Yes;
                        if (_assessment.Hierarchy is "ad-1" or "standalone-1" or "")
                            _assessment.Hierarchy = "ad-2";
                    }
                    refresh();
                });
                arch.Children.Add(new Border
                {
                    Background = Freeze("#F0FDFA"),
                    BorderBrush = Freeze("#99F6E4"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 9, 10, 9),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "2) Offline Root CA Key Protection & Custody" + (_assessment.IsObserved("offlineRootKspMode") ? " · Observed" : ""),
                                FontSize = 12,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = Freeze("#115E59"),
                                Margin = new Thickness(0, 0, 0, 2)
                            },
                            new TextBlock
                            {
                                Text = "Software and no ceremony is 0/4 if the root is not air-gapped, and 1/4 once it is. A witnessed ceremony raises software to 2/4. That is 1 point under hardware. A key created in software and then bound is 3/4. A key minted in a vTPM, smart card, YubiKey, or HSM is 4/4. An imported vTPM or smart card starts as quasi-hardware until you record that the key was minted there.",
                                FontSize = 11.5,
                                Foreground = Freeze("#0F5C5A"),
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 0, 0, 6)
                            },
                            offlineRootKspBox
                        }
                    }
                });

                // D3: Overall Hierarchy & Fallback Validity Assumptions (for manual questionnaires & Remediation Lab export)
                arch.Children.Add(new TextBlock
                {
                    Text = "Overall Hierarchy & Fallback Validity Parameters (feeds NIST advisory & Remediation Lab export)",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 2, 0, 6)
                });
                var hierBox = AssessCombo("DlgHierarchy",
                [
                    ("ad-2", "AD-integrated 2-tier (Offline Root + Enterprise Issuing CA)"),
                    ("ad-3", "AD-integrated 3-tier (Offline Root + Offline Policy + Issuing CA)"),
                    ("ad-1", "AD-integrated 1-tier (Online Enterprise Root CA)"),
                    ("standalone-2", "Standalone 2-tier (Offline Root + Standalone Issuing CA)"),
                    ("standalone-1", "Standalone 1-tier (Online Standalone Root CA)")
                ], _assessment.Hierarchy, v =>
                {
                    _assessment.Hierarchy = v;
                    _assessment.OfflineRootIsolation = v is "ad-2" or "ad-3" or "standalone-2" ? AssessAnswer.Yes : AssessAnswer.No;
                    refresh();
                });
                arch.Children.Add(LabeledAssess("Active production hierarchy shape", hierBox, _assessment.IsObserved("hierarchy")));

                var g1 = new UniformGrid { Columns = 3 };
                var aBox = AssessCombo("DlgAlgorithm",
                [
                    ("RSA-2048", "RSA-2048 (deprecated after 2030)"),
                    ("RSA-3072", "RSA-3072 (CNSA 1.0 min; disallowed after 2035)"),
                    ("RSA-4096", "RSA-4096 (disallowed after 2035)"),
                    ("ECDSA-P256", "ECDSA P-256 (below CNSA 1.0)"),
                    ("ECDSA-P384", "ECDSA P-384 (CNSA 1.0 floor)"),
                    ("ECDSA-P521", "ECDSA P-521"),
                    ("ML-DSA-65", "ML-DSA-65 (FIPS 204, smaller than CNSA 2.0)"),
                    ("ML-DSA-87", "ML-DSA-87 (CNSA 2.0 signature)")
                ], _assessment.KeyAlgorithm, v => { _assessment.KeyAlgorithm = v; refresh(); });
                var rvBox = AssessCombo("DlgRootVal", [("5", "5 years"), ("10", "10 years (default)"), ("15", "15 years"), ("20", "20 years")],
                    _assessment.RootValidityYears.ToString(CultureInfo.InvariantCulture),
                    v => { if (int.TryParse(v, out var n)) { _assessment.RootValidityYears = n; refresh(); } });
                var ivBox = AssessCombo("DlgIssVal", [("2", "2 years"), ("3", "3 years"), ("5", "5 years (default)"), ("8", "8 years"), ("10", "10 years")],
                    _assessment.IssuingValidityYears.ToString(CultureInfo.InvariantCulture),
                    v => { if (int.TryParse(v, out var n)) { _assessment.IssuingValidityYears = n; refresh(); } });
                g1.Children.Add(LabeledAssess("Primary active CA algorithm", aBox, _assessment.IsObserved("keyAlgorithm")));
                g1.Children.Add(LabeledAssess("Root CA validity", rvBox, _assessment.IsObserved("rootValidityYears")));
                g1.Children.Add(LabeledAssess("Issuing CA validity", ivBox, _assessment.IsObserved("issuingValidityYears")));
                arch.Children.Add(g1);

                var stepDBadge = groupedCas.Count > 0
                    ? $"{groupedCas.Count} CA(s) · Online: {(string.IsNullOrWhiteSpace(_assessment.KspMode) ? "Unsure" : LabKeyStorage.ModeInfo(_assessment.KspMode).ShortTitle)}"
                    : $"{_assessment.KeyAlgorithm} · Online: {(string.IsNullOrWhiteSpace(_assessment.KspMode) ? "Unsure" : LabKeyStorage.ModeInfo(_assessment.KspMode).ShortTitle)}";
                body.Children.Add(CollapsibleDialogCard(
                    "step-d",
                    "Step D — Per-CA Key Protection, Validity & Architecture Parameters",
                    stepDBadge,
                    "#F1F5F9", "#475569",
                    arch, refresh));

                return body;
            });
    }

    // -------------------------------------------------------------------------
    // Section 2: Revocation, CDP/AIA & Client Reachability Verification
    // -------------------------------------------------------------------------
    private void OpenAssessSection2Dialog()
    {
        OpenAssessSectionDialog(
            "sec-rev",
            "2. Revocation, CDP/AIA & Client Reachability",
            "Verify HTTP CDP/AIA & OCSP architecture (Azure Blob, S3, CDN, reverse proxy, or web server) and run prescriptive on-network + off-network reachability checks.",
            (dlg, refresh) =>
            {
                var body = new StackPanel();

                // Conceptual note
                body.Children.Add(new Border
                {
                    Background = Freeze("#F0FDFA"),
                    BorderBrush = Freeze("#99F6E4"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = new TextBlock
                    {
                        Text = "Architecture-neutral guidance: HTTP CDP and AIA endpoints do not require IIS. Azure Blob Storage + Front Door/CDN, AWS S3 + CloudFront, reverse proxies, and load-balanced web servers are all valid — the critical requirements are plain HTTP (not HTTPS-only), space-free URLs, HTTP listed before LDAP in CDP extensions, and reliable off-network reachability.",
                        FontSize = 12,
                        Foreground = Freeze("#115E59"),
                        TextWrapping = TextWrapping.Wrap
                    }
                });

                // Step 1: Grab a recently issued sample certificate (contains current CDP/AIA/OCSP URLs)
                var sampleCard = new StackPanel();
                sampleCard.Children.Add(new TextBlock { Text = "Step A — Export One Recently Issued Sample Certificate (No Private Key)", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                sampleCard.Children.Add(new TextBlock
                {
                    Text = "Grab a recently issued certificate so it carries your current CDP, AIA, and OCSP extensions. Use either the 1-line PowerShell export below on any domain machine, or export via GUI: open Manage Computer Certificates (certlm.msc -> Personal -> Certificates) or Certification Authority (certsrv.msc -> Issued Certificates), right-click a recent cert -> All Tasks -> Export -> No, do not export private key -> Base-64 encoded X.509 (.CER) -> save as C:\\Temp\\PkiFoundry\\sample-issued-cert.cer.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
                sampleCard.Children.Add(CommandCopyBlock(
                    "Option 1 — PowerShell 1-liner (exports the newest machine certificate from LocalMachine\\My as .cer, no private key):",
                    "$c = Get-ChildItem Cert:\\LocalMachine\\My | Sort-Object NotBefore -Descending | Select-Object -First 1; Export-Certificate -Cert $c -FilePath C:\\Temp\\PkiFoundry\\sample-issued-cert.cer | Out-Null; \"Exported: $($c.Subject) (issued $($c.NotBefore))\""));
                body.Children.Add(DialogCard(sampleCard));

                // Step B: On-network & Off-network Prescriptive Verification using that SAME sample cert
                var verify = new StackPanel();
                verify.Children.Add(new TextBlock { Text = "Step B — Run Full-Chain Verification (On-Network & Off-Network)", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                verify.Children.Add(new TextBlock
                {
                    Text = "Using the same sample-issued-cert.cer for both checks means you never have to type or guess URLs — the script walks the entire chain (Leaf -> Issuing CA -> Root CA) and follows HTTP AIA certificates in memory to probe every tier automatically.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });

                verify.Children.Add(StageOnTargetMachineBlock(dlg, "each verification machine (on-network and off-network)"));
                verify.Children.Add(CommandCopyBlock(
                    "1) On-network scripted verification (domain-joined machine — full-chain certutil -verify -urlfetch + HTTP/OCSP probes):",
                    @"Set-Location C:\Temp\PkiFoundry; .\Get-PkiPostureAssessment.ps1 -Scope RevocationVerify -NetworkContext OnNetwork -SampleCertPath .\sample-issued-cert.cer -OutputPath .\rev-onnet.json -Detailed"));

                verify.Children.Add(CommandCopyBlock(
                    "2) Off-network / external verification (copy Get-PkiPostureAssessment.ps1 + sample-issued-cert.cer to an off-VPN / non-domain machine):",
                    @"Set-Location C:\Temp\PkiFoundry; .\Get-PkiPostureAssessment.ps1 -Scope RevocationVerify -NetworkContext OffNetwork -SampleCertPath .\sample-issued-cert.cer -OutputPath .\rev-offnet.json -Detailed"));

                verify.Children.Add(CommandCopyBlock(
                    "Optional quick manual full-chain CLI check (note: certutil -URL only checks one cert at a time, not parent issuers):",
                    "certutil -verify -urlfetch C:\\Temp\\PkiFoundry\\sample-issued-cert.cer | Select-String -Pattern \"Verified|Failed|ERROR|Revocation\""));

                verify.Children.Add(ImportJsonActionBar(dlg, refresh, "Import Verification JSON (On-Net / Off-Net)..."));

                // Probe results table (if any imported)
                if (_assessment.RevocationProbes.Count > 0)
                {
                    verify.Children.Add(new TextBlock
                    {
                        Text = $"IMPORTED REVOCATION PROBE RESULTS ({_assessment.RevocationProbes.Count})",
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)FindResource("Muted"),
                        Margin = new Thickness(0, 10, 0, 6)
                    });
                    foreach (var p in _assessment.RevocationProbes)
                    {
                        var pr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                        var pill = MiniPill(p.Reachable ? "Reachable" : "Failed", p.Reachable ? "#DCFCE7" : "#FEE2E2", p.Reachable ? "#166534" : "#991B1B");
                        DockPanel.SetDock(pill, Dock.Right);
                        pr.Children.Add(pill);

                        var txt = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                        txt.Inlines.Add(new Run($"[{p.Scope} · {p.Protocol}] ") { FontWeight = FontWeights.SemiBold, Foreground = TealInk });
                        txt.Inlines.Add(new Run(p.Url));
                        txt.Inlines.Add(new Run($" — {p.Detail}") { Foreground = (Brush)FindResource("Muted") });
                        pr.Children.Add(txt);
                        verify.Children.Add(pr);
                    }
                }

                body.Children.Add(DialogCard(verify));

                // Step C: Revocation Controls
                var ctrls = new StackPanel();
                ctrls.Children.Add(new TextBlock { Text = "Step C — Confirm Revocation & Reachability Controls", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
                ctrls.Children.Add(AssessTriStateRow("External HTTP CDP/AIA endpoint (plain HTTP, space-free URLs)", _assessment.HttpCdp, _assessment.IsObserved("hasHttpCdp"), v => { _assessment.HttpCdp = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Online Responder (OCSP) deployed for Issuing CA", _assessment.Ocsp, _assessment.IsObserved("hasOcsp"), v => { _assessment.Ocsp = v; refresh(); }));
                if (_assessment.ParallelMlDsa == AssessAnswer.Yes && _assessment.Ocsp == AssessAnswer.Yes)
                    ctrls.Children.Add(AssessTriStateRow("Dedicated PQC ML-DSA Online Responder", _assessment.PqcOcsp, _assessment.IsObserved("hasPqcOcsp"), v => { _assessment.PqcOcsp = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Resilient CRL schedule & automated publishing sync", _assessment.CrlAutomation, _assessment.IsObserved("hasCrlAutomation"), v => { _assessment.CrlAutomation = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("On-network CRL/OCSP verified (certutil -verify -urlfetch)", _assessment.OnNetworkRevocationVerified, _assessment.IsObserved("onNetworkRevocationVerified"), v => { _assessment.OnNetworkRevocationVerified = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Off-network HTTP CRL/OCSP reachability verified", _assessment.OffNetworkRevocationVerified, _assessment.IsObserved("offNetworkRevocationVerified"), v => { _assessment.OffNetworkRevocationVerified = v; refresh(); }));
                body.Children.Add(DialogCard(ctrls));

                return body;
            });
    }

    // -------------------------------------------------------------------------
    // Section 3: Disaster Resiliency & Business Continuity
    // -------------------------------------------------------------------------
    private void OpenAssessSection3Dialog()
    {
        OpenAssessSectionDialog(
            "sec-dr",
            "3. Disaster Resiliency & Business Continuity",
            "Evaluate what happens if your primary datacenter or cloud region fails today: existing endpoint validation depends on HTTP CRL/OCSP survivability first.",
            (dlg, refresh) =>
            {
                var body = new StackPanel();
                body.Children.Add(new Border
                {
                    Background = Freeze("#F0FDFA"),
                    BorderBrush = Freeze("#99F6E4"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = new TextBlock
                    {
                        Text = "Why revocation survivability carries the highest DR weight (7 of 15 pts): losing a single Issuing CA pauses new certificate issuance (often tolerable for a short RTO), whereas losing HTTP CRL/AIA or OCSP immediately breaks validation for existing certificates across browsers, VPNs, and APIs. Geo-redundant object storage (Azure Blob/S3 + CDN) or multi-site load-balanced HTTP endpoints protect existing workloads.",
                        FontSize = 12,
                        Foreground = Freeze("#115E59"),
                        TextWrapping = TextWrapping.Wrap
                    }
                });

                var ctrls = new StackPanel();
                ctrls.Children.Add(new TextBlock { Text = "Confirm Disaster Resiliency Controls (Choose Unsure If Untested)", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
                ctrls.Children.Add(AssessTriStateRow("Multi-site HTTP CRL / AIA survivability", _assessment.RedundantHttpRevocation, _assessment.IsObserved("hasRedundantHttpRevocation"), v => { _assessment.RedundantHttpRevocation = v; refresh(); }));
                if (_assessment.Ocsp == AssessAnswer.Yes)
                    ctrls.Children.Add(AssessTriStateRow("Multi-site OCSP responder redundancy", _assessment.RedundantOcsp, _assessment.IsObserved("hasRedundantOcsp"), v => { _assessment.RedundantOcsp = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Redundant multi-site Issuing CAs (active-active A/B)", _assessment.RedundantIssuingCa, _assessment.IsObserved("hasRedundantIssuingCa"), v => { _assessment.RedundantIssuingCa = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Automated daily CA DB & registry backups", _assessment.AutomatedDbBackup, _assessment.IsObserved("hasAutomatedDbBackup"), v => { _assessment.AutomatedDbBackup = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Practiced CA backup & recovery drill (past 12 mo)", _assessment.PracticedBackupDrill, false, v => { _assessment.PracticedBackupDrill = v; refresh(); }));
                body.Children.Add(DialogCard(ctrls));

                return body;
            });
    }

    // -------------------------------------------------------------------------
    // Section 4: Per-CA Host Security Controls
    // -------------------------------------------------------------------------
    private void OpenAssessSection4Dialog()
    {
        OpenAssessSectionDialog(
            "sec-host",
            "4. Per-CA Host Security Controls",
            "Run the read-only local CA collector on each active Issuing CA (or answer manually if you don't have CA host access). Importing multiple CA JSONs automatically detects cross-CA configuration drift.",
            (dlg, refresh) =>
            {
                var body = new StackPanel();

                var scriptCard = new StackPanel();
                scriptCard.Children.Add(new TextBlock { Text = "Step A — Collect Local Settings from Each Active Issuing CA (Optional)", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                scriptCard.Children.Add(new TextBlock
                {
                    Text = "Active Directory does not replicate local CA settings like RoleSeparationEnabled, AuditFilter, CSP/KSP provider, static RPC endpoints, or scheduled backup/alert tasks. Run this read-only command on each active Issuing CA and multiselect the JSON files to merge them.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });

                if (_assessment.DiscoveredCas.Count > 0)
                {
                    var caBox = new Border
                    {
                        Background = Freeze("#F8FAFC"),
                        BorderBrush = (Brush)FindResource("Line"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    var caStack = new StackPanel();
                    caStack.Children.Add(new TextBlock { Text = "DISCOVERED ENTERPRISE ISSUING CAs", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 6) });
                    foreach (var ca in _assessment.DiscoveredCas)
                    {
                        var r = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                        var pill = MiniPill(ca.LocalInspected ? "Local CA inspected" : "Pending (optional)", ca.LocalInspected ? "#DCFCE7" : "#FEF3C7", ca.LocalInspected ? "#166534" : "#92400E");
                        DockPanel.SetDock(pill, Dock.Right);
                        r.Children.Add(pill);
                        var lbl = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                        lbl.Inlines.Add(new Run(ca.CaName) { FontWeight = FontWeights.SemiBold });
                        lbl.Inlines.Add(new Run($"  ({ca.DnsHostName} · {ca.Algorithm})") { Foreground = (Brush)FindResource("Muted"), FontSize = 11.5 });
                        r.Children.Add(lbl);
                        caStack.Children.Add(r);
                    }
                    caBox.Child = caStack;
                    scriptCard.Children.Add(caBox);
                }

                scriptCard.Children.Add(StageOnTargetMachineBlock(dlg, "each active Issuing CA server"));
                scriptCard.Children.Add(CommandCopyBlock(
                    "Read-only per-CA host command (run on each active Issuing CA):",
                    @"Set-Location C:\Temp\PkiFoundry; .\Get-PkiPostureAssessment.ps1 -Scope LocalCa -OutputPath "".\ca-$env:COMPUTERNAME.json"" -Detailed"));
                scriptCard.Children.Add(ImportJsonActionBar(dlg, refresh, "Import Per-CA JSON(s) (Multiselect)..."));

                var driftNotes = _assessment.RawNotes.Where(n => n.Contains("Cross-CA drift", StringComparison.OrdinalIgnoreCase) || n.Contains("CDP ordering", StringComparison.OrdinalIgnoreCase)).ToList();
                if (driftNotes.Count > 0)
                {
                    scriptCard.Children.Add(new Border
                    {
                        Background = Freeze("#FEF2F2"),
                        BorderBrush = Freeze("#FECACA"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 8, 0, 0),
                        Child = new TextBlock
                        {
                            Text = string.Join(Environment.NewLine, driftNotes.Select(n => "\u26A0 " + n)),
                            FontSize = 12,
                            Foreground = Freeze("#991B1B"),
                            TextWrapping = TextWrapping.Wrap
                        }
                    });
                }

                body.Children.Add(DialogCard(scriptCard));

                var ctrls = new StackPanel();
                ctrls.Children.Add(new TextBlock { Text = "Step B — Review Observed Host Controls (or Answer Manually)", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
                ctrls.Children.Add(AssessTriStateRow("AD CS role separation enforced (RoleSeparationEnabled=1)", _assessment.RoleSeparation, _assessment.IsObserved("hasRoleSeparation"), v => { _assessment.RoleSeparation = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("CA auditing enabled (AuditFilter = 127 + local auditpol)", _assessment.CaAuditing, _assessment.IsObserved("hasCaAuditing"), v => { _assessment.CaAuditing = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Static RPC port pinning on Issuing CA / DCs", _assessment.StaticRpc, _assessment.IsObserved("hasStaticRpc"), v => { _assessment.StaticRpc = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Proactive alerts for pending approvals & CRL expiry", _assessment.PkiAlerting, _assessment.IsObserved("hasPkiAlerting"), v => { _assessment.PkiAlerting = v; refresh(); }));
                body.Children.Add(DialogCard(ctrls));

                return body;
            });
    }

    // -------------------------------------------------------------------------
    // Section 5: Tier 0 Isolation, Governance & Ceremonies
    // -------------------------------------------------------------------------
    private void OpenAssessSection5Dialog()
    {
        OpenAssessSectionDialog(
            "sec-gov",
            "5. Tier 0 Isolation, Governance & Ceremonies",
            "Human-verified operational and governance controls that scripts cannot prove. Leave any unverified control as 'Unsure' so it is documented in your Follow-Up Verification Checklist.",
            (dlg, refresh) =>
            {
                var body = new StackPanel();
                body.Children.Add(new Border
                {
                    Background = Freeze("#FFFBEB"),
                    BorderBrush = Freeze("#FDE68A"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = new TextBlock
                    {
                        Text = "Why 'Unsure' is a useful answer: Many PKI teams inherit an environment without signed Root Key Ceremony transcripts, witness records, or recent restore drill logs. Marking those controls 'Unsure' keeps your PKI Security Posture conservative and generates a ready-to-use audit checklist in the exported report.",
                        FontSize = 12,
                        Foreground = Freeze("#92400E"),
                        TextWrapping = TextWrapping.Wrap
                    }
                });

                var ctrls = new StackPanel();
                ctrls.Children.Add(new TextBlock { Text = "Tier 0 Hardening, Operational Governance & Ceremonies", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
                ctrls.Children.Add(AssessTriStateRow("Dedicated Tier 0 PKI management jump host / PAW", _assessment.JumpServer, false, v => { _assessment.JumpServer = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Tier 0 AD isolation & DC logon restriction GPO", _assessment.Tier0Hardening, false, v => { _assessment.Tier0Hardening = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Windows Security Baseline GPOs enforced", _assessment.SecurityBaseline, false, v => { _assessment.SecurityBaseline = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Host firewall deny-inbound segmentation", _assessment.DenyInboundFirewall, false, v => { _assessment.DenyInboundFirewall = v; refresh(); }));
                ctrls.Children.Add(AssessTriStateRow("Formal Key Ceremonies & physical custody records", _assessment.KeyCeremony, false, v => { _assessment.KeyCeremony = v; refresh(); }));
                if (_assessment.KeyCeremony == AssessAnswer.Yes)
                {
                    var modeBox = AssessCombo("DlgCeremonyMode",
                        LabCeremony.Modes.Select(m => (m.Id, m.Title)).ToList(),
                        _assessment.CeremonyMode,
                        v => { _assessment.CeremonyMode = v; refresh(); });
                    ctrls.Children.Add(LabeledAssess("Key Ceremony protection mode", modeBox));
                }
                ctrls.Children.Add(AssessTriStateRow("Witnessed change ratification (separation of duties)", _assessment.ChangeRatification, false, v => { _assessment.ChangeRatification = v; refresh(); }));
                body.Children.Add(DialogCard(ctrls));

                return body;
            });
    }
}
