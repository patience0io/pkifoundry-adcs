using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

public partial class MainWindow : Window
{
    private readonly Workspace _workspace = Workspace.Load();
    private LabProject? _project;
    private string? _projectPath;
    private bool _rendering;
    private bool _refreshingProjects;

    /// <summary>The design chosen in the lab designer, applied once when that project is created.</summary>
    private IReadOnlyDictionary<string, string>? _pendingDesign;
    private bool _applyingName;
    private bool _nameIsDefault = true;
    private List<WalkStep> _steps = [];

    /// <summary>The rail groups the person opened or closed while this lab is open. Any other group is open when it holds the step.</summary>
    private readonly Dictionary<string, bool> _railOpen = new(StringComparer.Ordinal);

    /// <summary>More options the person opened or closed, by design section, for as long as the lab is open.</summary>
    private readonly Dictionary<string, bool> _moreOpen = new(StringComparer.Ordinal);

    private Panel? _questionTargetPanel;

    /// <summary>Where question rendering adds controls: the page, or the open design section.</summary>
    private Panel _questionTarget
    {
        get => _questionTargetPanel ?? QuestionsHost;
        set => _questionTargetPanel = value;
    }

    private string? _openSection;

    /// <summary>
    /// Design answers on screen, including ones whose section is collapsed or not built yet.
    /// Null until the design page draws, and after a discard, so the page falls back to the saved project.
    /// </summary>
    private Dictionary<string, string>? _designDraft;

    private readonly Dictionary<string, string> _sectionErrors = new(StringComparer.Ordinal);

    private bool _sidePaneOpen = true;

    /// <summary>What the inventory pane is editing: nothing, the names, or the fixed addresses.</summary>
    private InventoryEdit _inventoryEdit;

    private enum InventoryEdit
    {
        None,
        Names,
        Addresses
    }

    /// <summary>The design answers the inventory pane last followed, or null when it follows the saved answers.</summary>
    private IReadOnlyDictionary<string, string>? _sidePaneAnswers;

    private bool _fullScreen;

    /// <summary>False until the saved scale is selected, so that first selection does not write the file again.</summary>
    private bool _scaleReady;

    private WindowState _restoreState = WindowState.Maximized;
    private int _stepIndex;

    private static readonly SolidColorBrush Teal = Freeze("#347A78");
    private static readonly SolidColorBrush TealInk = Freeze("#0F5C5A");
    private static readonly SolidColorBrush PendingFill = Freeze("#E2E8F0");
    private static readonly SolidColorBrush PendingInk = Freeze("#64748B");
    private static readonly SolidColorBrush LineDone = Freeze("#99C5C3");
    private static readonly SolidColorBrush CommandFill = Freeze("#F4F7F8");
    private static readonly SolidColorBrush CommandLine = Freeze("#D8DEE6");
    private static readonly SolidColorBrush StepBadge = Freeze("#E6F1F0");

    private static SolidColorBrush Freeze(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private sealed class FittedScroll : ScrollViewer
    {
        protected override Size MeasureOverride(Size constraint)
        {
            var desired = base.MeasureOverride(constraint);
            return new Size(
                double.IsInfinity(constraint.Width) ? desired.Width : Math.Min(desired.Width, constraint.Width),
                double.IsInfinity(constraint.Height) ? desired.Height : Math.Min(desired.Height, constraint.Height));
        }
    }

    private sealed record WalkStep(string Id, string Title, string Section, string? ModuleId)
    {
        /// <summary>The rail group the step is in: the foundation, a hierarchy, operations, hardening, use cases, or the report.</summary>
        public string Group { get; init; } = LabStepGroups.Foundation;

        /// <summary>An extra hierarchy's step under its own heading in the rail, such as "Root CA". Null for every other step.</summary>
        public string? RailTitle { get; init; }

        /// <summary>Design, build, test or document. A group lists its lab-wide steps before its tests.</summary>
        public string Phase { get; init; } = JourneyPlanner.PhaseBuild;
    }

    public MainWindow()
    {
        InitializeComponent();
        StartScroller.SizeChanged += (_, _) => ArrangeDiscovery();
        StartScroller.SizeChanged += (_, _) => ArrangeHome();
        StartPanel.SizeChanged += (_, _) => FitPlan();
        UseCaseHost.SizeChanged += (_, _) => FitAdviceCard();
        DiscoverLayout.SizeChanged += (_, _) => ArrangeDiscovery();
        LoadScale();
        // Any edit on a form step re-checks whether it differs from the saved project.
        IntakePanel.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => QueueDirtyCheck()));
        IntakePanel.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueueDirtyCheck()));
        IntakePanel.AddHandler(System.Windows.Controls.Primitives.ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => QueueDirtyCheck()));
        IntakePanel.AddHandler(System.Windows.Controls.Primitives.ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => QueueDirtyCheck()));
        var version = typeof(MainWindow).Assembly.GetName().Version;
        ProductFoot.Text = "PKI Foundry for AD CS " + (version?.ToString(3) ?? "0.0.0") + " · Patience0";
        SourceInitialized += (_, _) => ApplyTitleIcon();
        var assemblyPath = typeof(MainWindow).Assembly.Location;
        var signature = SignatureCheck.Verify(assemblyPath);
        if (signature != SignatureState.Verified)
        {
            UnsignedBanner.Visibility = Visibility.Visible;
            if (signature == SignatureState.NotTrusted)
                UnsignedBannerText.Text = "This copy's signature could not be verified by Windows. It may have been changed after it was signed. Download it again from the official release page before you use it.";
        }


        // The inventory pane opens on a wide window and stays closed on a laptop, until the person chooses.
        if (Content is FrameworkElement root)
            root.SizeChanged += (_, _) =>
            {
                FitSidePane();
                FitNotes();
            };

        RefreshProjectList();
        if (FirstLaunchAcknowledgment.IsRecorded(FirstLaunchAcknowledgment.StateDirectory()))
            ShowStart();
        else
            Loaded += AcknowledgeFirstLaunch;
    }

    private void License_Click(object sender, RoutedEventArgs e) => LicenseWindow.Show(this);

    private void AcknowledgeFirstLaunch(object sender, RoutedEventArgs e)
    {
        Loaded -= AcknowledgeFirstLaunch;
        if (!FirstLaunchWindow.Ask(this))
        {
            Close();
            return;
        }

        try
        {
            FirstLaunchAcknowledgment.Record(FirstLaunchAcknowledgment.StateDirectory());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // They acknowledged this session. The next start asks again if the file could not be saved.
        }

        ShowStart();
    }

    private void ApplyTitleIcon()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var target = (int)Math.Round(16 * dpi.PixelsPerDip);
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var decoder = new IconBitmapDecoder(uri, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame? best = null;
            var bestDelta = int.MaxValue;
            foreach (var frame in decoder.Frames)
            {
                if (frame.PixelWidth <= 0)
                    continue;
                var delta = Math.Abs(frame.PixelWidth - target);
                if (best is null || delta < bestDelta)
                {
                    best = frame;
                    bestDelta = delta;
                }
            }

            if (best is not null)
                Icon = best;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
        {
        }
    }

    private void ShowLabs_Click(object sender, RoutedEventArgs e) => ShowStart();

    private void ShowOpen_Click(object sender, RoutedEventArgs e) => ShowOpen();

    /// <summary>
    /// A lab name the person can keep or replace. The version is already stored on the project file.
    /// The time has no colon, so the name can also be a report file name.
    /// </summary>
    private void ApplySuggestedLabName(string presetTitle)
    {
        _applyingName = true;
        var local = DateTimeOffset.Now.ToLocalTime();
        ProjectNameBox.Text = presetTitle + " lab - " + local.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture);
        _applyingName = false;
        _nameIsDefault = true;
    }

    /// <summary>The start screen: the lab designer. A design already on it stays, so Back from naming keeps it.</summary>
    private void ShowLabs()
    {
        ShowStartPage(LabsPanel, header: true);
        _nameIsDefault = true;
        _pendingDesign = null;
        RenderStartDesigner();
        UpdateOpenLabsButton();
    }

    private void ShowName() => ShowStartPage(NamePanel, header: false);

    private void ShowOpen()
    {
        ShowStartPage(OpenPanel, header: false);
        _pendingDesign = null;
        RefreshProjectList();
    }

    private void StartBack_Click(object sender, RoutedEventArgs e) => ShowLabs();

    private void ProjectName_Changed(object sender, TextChangedEventArgs e)
    {
        if (_applyingName)
            return;
        _nameIsDefault = false;
    }

    private Style Chip(string key) => (Style)FindResource(key);

    private readonly List<ProjectListItem> _projectItems = [];

    private void RefreshProjectList()
    {
        _refreshingProjects = true;
        _projectItems.Clear();
        var directory = ProjectStore.DefaultDirectory();
        var now = DateTimeOffset.Now;
        StartError.Text = "";
        if (Directory.Exists(directory))
        {
            var files = Directory.EnumerateDirectories(directory)
                .Select(folder => Path.Combine(folder, ProjectArtifacts.ProjectFileName))
                .Where(File.Exists)
                .Concat(Directory.EnumerateFiles(directory, "*.json"));
            foreach (var file in files)
            {
                var parsed = ProjectStore.Load(file);
                if (parsed.IsSuccess && parsed.Value is not null)
                {
                    var project = parsed.Value;
                    ProjectOverview? overview = null;
                    try
                    {
                        overview = ProjectOverviews.Summarize(project, _workspace.Journeys, AnswerLabel);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
                    {
                        overview = null;
                    }

                    _projectItems.Add(new ProjectListItem
                    {
                        Title = project.Name,
                        VmwareMacBlock = project.VmwareMacBlock,
                        Path = file,
                        CanOpen = true,
                        UpdatedAt = project.UpdatedAt,
                        Overview = overview,
                        SearchText = (project.Name + " " + project.Organization + " " + PresetLabel(overview?.Preset)).ToLowerInvariant()
                    });
                }
                else
                {
                    _projectItems.Add(new ProjectListItem
                    {
                        Title = Path.GetFileName(file),
                        Path = file,
                        CanOpen = false,
                        UpdatedAt = File.GetLastWriteTime(file),
                        Error = string.Join(" ", parsed.Errors),
                        SearchText = Path.GetFileName(file).ToLowerInvariant()
                    });
                }
            }
        }

        _projectItems.Sort((left, right) => right.UpdatedAt.CompareTo(left.UpdatedAt));
        FillProjectList(now);
        _refreshingProjects = false;
        UpdateProjectChoice();
    }

    /// <summary>"Standard lab" for a preset value, or null when the lab has none.</summary>
    private string? PresetLabel(string? preset) =>
        string.IsNullOrEmpty(preset) ? null : AnswerLabel(LabPresets.Question, preset) + " lab";

    /// <summary>The design page's label for an answer, without its parenthesized detail.</summary>
    private string AnswerLabel(string questionId, string value)
    {
        var option = _workspace.Catalog.Questions.FirstOrDefault(question => question.Id == questionId)?.Options.FirstOrDefault(item => item.Value == value);
        if (option is null)
            return value;
        var label = option.Label;
        foreach (var separator in new[] { " (", " — " })
        {
            var cut = label.IndexOf(separator, StringComparison.Ordinal);
            if (cut > 0)
                label = label[..cut];
        }

        return label;
    }

    private void FillProjectList(DateTimeOffset now)
    {
        var filter = ProjectFilter.Text.Trim().ToLowerInvariant();
        var selectedPath = (ProjectList.SelectedItem as ListBoxItem)?.Tag is ProjectListItem selected ? selected.Path : null;
        ProjectList.Items.Clear();
        foreach (var item in _projectItems.Where(item => filter.Length == 0 || item.SearchText.Contains(filter, StringComparison.Ordinal)))
            ProjectList.Items.Add(ProjectRow(item, now));

        if (ProjectList.Items.Count == 0)
        {
            ProjectList.Items.Add(new ListBoxItem
            {
                Content = new TextBlock
                {
                    Text = _projectItems.Count == 0 ? "No labs on this computer yet." : "No lab matches the filter.",
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(4)
                },
                IsEnabled = false
            });
            ProjectList.SelectedIndex = -1;
            return;
        }

        var keep = ProjectList.Items.Cast<ListBoxItem>().FirstOrDefault(row => row.Tag is ProjectListItem item && item.Path == selectedPath);
        ProjectList.SelectedItem = keep ?? ProjectList.Items[0];
    }

    /// <summary>One lab in the list: its name, preset and progress, and when it was saved.</summary>
    private ListBoxItem ProjectRow(ProjectListItem item, DateTimeOffset now)
    {
        var stack = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        var overview = item.Overview;
        var preset = overview is null ? null : PresetLabel(overview.Preset);
        stack.Children.Add(new TextBlock
        {
            Text = overview?.Name ?? item.Title,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var detail = item.Error is not null
            ? "Cannot be opened: " + item.Error
            : string.Join(" · ", new[]
            {
                preset,
                string.IsNullOrWhiteSpace(overview?.Organization) ? null : overview.Organization,
                overview is { Steps: > 0 } ? overview.Recorded + " of " + overview.Steps + (overview.Steps == 1 ? " step" : " steps") : null,
                overview is { Synthetic: true } ? "synthetic" : null
            }.Where(part => part is not null));
        stack.Children.Add(new TextBlock
        {
            Text = detail,
            Foreground = item.Error is null ? (Brush)FindResource("Muted") : (Brush)FindResource("ErrorInk"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Saved " + ProjectOverviews.When(item.UpdatedAt, now)
                + (overview is null ? "" : " · created " + ProjectOverviews.When(overview.CreatedAt, now)),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 11
        });
        var row = new ListBoxItem { Content = stack, Tag = item, BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
        AutomationProperties.SetName(row, overview?.Name ?? item.Title);
        return row;
    }

    private void ProjectFilter_Changed(object sender, TextChangedEventArgs e)
    {
        ProjectFilterHint.Visibility = ProjectFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_refreshingProjects)
            return;
        _refreshingProjects = true;
        FillProjectList(DateTimeOffset.Now);
        _refreshingProjects = false;
        UpdateProjectChoice();
    }

    private void ProjectList_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingProjects)
            return;
        UpdateProjectChoice();
    }

    private void ProjectList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (SelectedProjectItem() is { CanOpen: true } item)
            OpenPath(item.Path);
    }

    private void ProjectList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Delete || SelectedProjectItems().Count == 0)
            return;
        e.Handled = true;
        RemoveSelected_Click(sender, new RoutedEventArgs());
    }

    /// <summary>The one lab chosen in the list, or null when none or several are chosen.</summary>
    private ProjectListItem? SelectedProjectItem() => SelectedProjectItems() is [var only] ? only : null;

    /// <summary>The labs chosen in the list, in list order.</summary>
    private List<ProjectListItem> SelectedProjectItems() =>
        ProjectList.Items.Cast<ListBoxItem>()
            .Where(row => row.IsSelected && row.Tag is ProjectListItem)
            .Select(row => (ProjectListItem)row.Tag)
            .ToList();

    private void UpdateProjectChoice()
    {
        var items = SelectedProjectItems();
        var item = items is [var only] ? only : null;
        LoadProjectButton.IsEnabled = item is { CanOpen: true };
        RevealProjectButton.IsEnabled = item is not null;
        RemoveProjectButton.IsEnabled = items.Count > 0;
        RemoveProjectButton.Content = items.Count > 1 ? "Remove " + items.Count + " labs" : "Remove";
        if (items.Count > 1)
            RenderSelectionOverview(items);
        else
            RenderProjectOverview(item);
    }

    /// <summary>Several labs chosen: how many, and which, so Remove says what it will delete.</summary>
    private void RenderSelectionOverview(IReadOnlyList<ProjectListItem> items)
    {
        ProjectOverviewHost.Children.Clear();
        var title = new TextBlock { Text = items.Count + " labs selected", FontSize = 18, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetAutomationId(title, "OverviewName");
        ProjectOverviewHost.Children.Add(title);
        ProjectOverviewHost.Children.Add(new TextBlock
        {
            Text = "Open and Show file work on one lab. Remove deletes every lab chosen here.",
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        });
        var now = DateTimeOffset.Now;
        foreach (var item in items)
        {
            var overview = item.Overview;
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            line.Inlines.Add(new System.Windows.Documents.Run(overview?.Name ?? item.Title) { FontWeight = FontWeights.SemiBold });
            var detail = string.Join(" · ", new[]
            {
                overview is null ? null : PresetLabel(overview.Preset),
                "saved " + ProjectOverviews.When(item.UpdatedAt, now)
            }.Where(part => part is not null));
            line.Inlines.Add(new System.Windows.Documents.Run("  " + detail) { Foreground = (Brush)FindResource("Muted") });
            ProjectOverviewHost.Children.Add(line);
        }
    }

    /// <summary>What the selected lab holds: its preset, dates, version, progress, and design facts.</summary>
    private void RenderProjectOverview(ProjectListItem? item)
    {
        ProjectOverviewHost.Children.Clear();
        if (item is null)
        {
            ProjectOverviewHost.Children.Add(new TextBlock { Text = "Choose a lab to see what is in it.", Foreground = (Brush)FindResource("Muted") });
            return;
        }

        var now = DateTimeOffset.Now;
        var overview = item.Overview;
        var title = new TextBlock { Text = overview?.Name ?? item.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(title, "OverviewName");
        ProjectOverviewHost.Children.Add(title);
        if (item.Error is not null || overview is null)
        {
            ProjectOverviewHost.Children.Add(new TextBlock
            {
                Text = item.Error ?? "Foundry could not summarize this lab. It may still open.",
                Style = (Style)FindResource("ErrorText"),
                TextWrapping = TextWrapping.Wrap
            });
            AddFact("File", item.Path);
            return;
        }

        var preset = PresetLabel(overview.Preset);
        ProjectOverviewHost.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", new[] { preset, string.IsNullOrWhiteSpace(overview.Organization) ? null : overview.Organization }.Where(part => part is not null)),
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 10)
        });

        if (overview.Steps > 0)
        {
            var progress = new System.Windows.Controls.ProgressBar
            {
                Minimum = 0,
                Maximum = overview.Steps,
                Value = overview.Recorded,
                Height = 6,
                Foreground = Teal,
                Background = StepBadge,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 4)
            };
            ProjectOverviewHost.Children.Add(progress);
            var progressText = new TextBlock
            {
                Text = overview.Recorded + " of " + overview.Steps + (overview.Steps == 1 ? " step recorded" : " steps recorded")
                    + (overview.CurrentStep is null ? "" : " · next: " + overview.CurrentStep),
                Margin = new Thickness(0, 0, 0, 10)
            };
            AutomationProperties.SetAutomationId(progressText, "OverviewProgress");
            ProjectOverviewHost.Children.Add(progressText);
        }

        if (overview.Synthetic)
        {
            ProjectOverviewHost.Children.Add(new TextBlock
            {
                Text = "Holds synthetic sample data. Its report is labeled synthetic.",
                Foreground = (Brush)FindResource("BannerInk"),
                Background = (Brush)FindResource("Banner"),
                Padding = new Thickness(8, 4, 8, 4),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }

        foreach (var (label, value) in overview.Facts)
            AddFact(label, value);
        AddFact("Created", overview.CreatedAt.ToLocalTime().ToString("f", System.Globalization.CultureInfo.CurrentCulture));
        AddFact("Last saved", overview.UpdatedAt.ToLocalTime().ToString("f", System.Globalization.CultureInfo.CurrentCulture) + " (" + ProjectOverviews.When(overview.UpdatedAt, now) + ")");
        if (overview.CreatedWith != null) AddFact("Created with", "PKI Foundry for AD CS " + overview.CreatedWith);
        AddFact("Saved with", overview.SavedWith is null ? "an earlier version" : "PKI Foundry for AD CS " + overview.SavedWith);
        AddFact("File", item.Path);

        void AddFact(string label, string value)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("Muted") });
            var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetAutomationId(text, "OverviewFact-" + label.Replace(" ", "", StringComparison.Ordinal));
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            ProjectOverviewHost.Children.Add(grid);
        }
    }

    private void LoadSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProjectItem() is { CanOpen: true } item)
            OpenPath(item.Path);
    }

    private void RevealSelected_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProjectItem() is not { } item || !File.Exists(item.Path))
            return;
        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + item.Path + "\"") { UseShellExecute = true });
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedProjectItems().Where(item => !string.IsNullOrEmpty(item.Path)).ToList();
        if (items.Count == 0)
            return;

        var anyFolder = items.Any(OwnsLabFolder);
        var name = (ProjectListItem item) => item.Overview?.Name ?? item.Title;
        string message;
        string detail;
        if (items.Count == 1)
        {
            message = "Remove \"" + name(items[0]) + "\" from this computer?";
            detail = anyFolder ? "This deletes the lab folder, with its kept scripts and imported files. It cannot be undone." : "This deletes the lab file. It cannot be undone.";
        }
        else
        {
            const int shown = 8;
            var names = items.Take(shown).Select(item => "\u2022 " + name(item)).ToList();
            if (items.Count > shown)
                names.Add("and " + (items.Count - shown) + " more");
            message = "Remove these " + items.Count + " labs from this computer?\n" + string.Join("\n", names);
            detail = (anyFolder ? "Each lab folder is deleted, with its kept scripts and imported files." : "Each lab file is deleted.") + " This cannot be undone.";
        }

        var answer = ChoiceDialog.Ask(
            this,
            items.Count == 1 ? "Remove lab" : "Remove " + items.Count + " labs",
            message,
            detail,
            items.Count == 1 ? "Remove" : "Remove " + items.Count + " labs",
            null,
            "Cancel",
            primaryIsRisky: true);
        if (answer != Choice.Primary)
            return;

        var failed = new List<string>();
        foreach (var item in items)
        {
            try
            {
                // A lab in its own folder under the labs folder goes with its kept scripts and observations.
                if (OwnsLabFolder(item))
                    Directory.Delete(Path.GetDirectoryName(item.Path)!, recursive: true);
                else
                    File.Delete(item.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(name(item) + ": " + ex.Message);
            }
        }

        StartError.Text = failed.Count == 0 ? "" : "Could not remove " + string.Join("; ", failed);
        RefreshProjectList();
        var removed = items.Count - failed.Count;
        StatusText.Text = removed switch
        {
            0 => "Nothing was removed.",
            1 => "Removed 1 lab.",
            _ => "Removed " + removed + " labs."
        };
    }

    /// <summary>True when the lab file sits in a folder of its own directly under the labs folder, so removing it takes the folder.</summary>
    private static bool OwnsLabFolder(ProjectListItem item)
    {
        var folder = Path.GetDirectoryName(item.Path);
        return ProjectArtifacts.OwnsFolder(item.Path)
            && folder is not null
            && string.Equals(Path.GetDirectoryName(folder), Path.GetFullPath(ProjectStore.DefaultDirectory()).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        StartError.Text = "";
        if (string.IsNullOrWhiteSpace(ProjectNameBox.Text))
        {
            StartError.Text = "A lab name is required.";
            return;
        }

        void CommitCreate()
        {
            LabProject project;
            try
            {
                project = ProjectStore.Create(ProjectNameBox.Text, DateTimeOffset.Now,
                    _projectItems.Select(item => item.VmwareMacBlock).OfType<int>());
            }
            catch (ArgumentException ex)
            {
                StartError.Text = ex.Message;
                return;
            }

            if (_designerReadinessResponses.Count > 0)
            {
                foreach (var pair in _designerReadinessResponses)
                    project.ReadinessResponses[pair.Key] = pair.Value;
            }

            TakeDesignNotes(project);
            var path = ProjectStore.NewProjectPath(project);
            ProjectStore.Save(path, project, DateTimeOffset.Now);
            OpenProject(project, path);
        }

        // Surface the contextual readiness modal right when Create lab is clicked (after preset or custom choices),
        // only when the selected configuration has significant prerequisites (basic labs stay friction-free).
        if (_pendingDesign is not null)
        {
            var readiness = LabReadiness.Evaluate(_pendingDesign, LabInventory.Plan(_pendingDesign, design: KeysFor(_pendingDesign, true)), responses: _designerReadinessResponses);
            if (readiness.IsSignificant)
            {
                ShowLabReadinessDialog(
                    _pendingDesign,
                    onProceed: CommitCreate,
                    onCustomize: () =>
                    {
                        _startDesign = new Dictionary<string, string>(_pendingDesign, StringComparer.Ordinal);
                        _customizeOpen = false;
                        ShowLabs();
                    });
                return;
            }
        }

        CommitCreate();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "PKI Foundry for AD CS lab (*.json)|*.json",
            Title = "Open a lab file"
        };
        if (dialog.ShowDialog(this) == true)
            OpenPath(dialog.FileName);
    }

    private void OpenPath(string path)
    {
        var parsed = ProjectStore.Load(path);
        if (!parsed.IsSuccess || parsed.Value is null)
        {
            StartError.Text = string.Join(" ", parsed.Errors);
            return;
        }

        OpenProject(parsed.Value, path);
    }

    /// <summary>
    /// Writes the designer's choices onto a new lab, after the defaults. The answers count as the person's choice, so a
    /// later open does not put the Standard defaults back.
    /// </summary>
    private void ApplyStartingDesign(LabProject project, IReadOnlyDictionary<string, string> design)
    {
        var now = DateTimeOffset.Now;
        foreach (var (id, value) in design)
        {
            if (!DesignAnswers.IsKept(id, _workspace.Catalog))
                continue;
            if (project.Answers.LastOrDefault(answer => answer.QuestionId == id)?.Value == value)
                continue;
            project.Answers.RemoveAll(answer => answer.QuestionId == id);
            project.Answers.Add(new Answer { QuestionId = id, Value = value, Provenance = "human", AnsweredAt = now });
        }
    }

    private void OpenProject(LabProject project, string path)
    {
        _project = project;
        _editingParticipants = false;
        _inventoryEdit = InventoryEdit.None;
        _sidePaneAnswers = null;
        // The design page reads what its controls show, so a re-render keeps unsaved edits. Those controls belong to
        // the project that was open before: without this, its answers would fill the new project's design page.
        QuestionsHost.Children.Clear();
        _designDraft = null;
        _draftKeys = null;
        _sectionErrors.Clear();
        _projectPath = path;
        // A lab saved before the designer gets the answers the designer reads, keeping what it built.
        var filled = LabDesigner.Migrate(project, _workspace.Catalog, DateTimeOffset.Now);
        // A lab in progress keeps its folder and disks before the defaults below are read again.
        filled |= LabWorkspace.KeepExisting(project, DateTimeOffset.Now);
        // A lab design that is not recorded yet starts from the lab defaults, such as Windows Server 2025 and ML-DSA.
        filled |= DesignDefaults.Apply(project, _workspace.Catalog, DateTimeOffset.Now);
        if (_pendingDesign is { } design)
        {
            ApplyStartingDesign(project, design);
            if (KeysFor(design, true) is { } keys)
                HardenedLab.Apply(project, _workspace.Journeys, keys, DateTimeOffset.Now);
            _startingKeys = null;
            _pendingDesign = null;
            _startDesign = null;
            // The next new lab starts folded again, from no use cases.
            _customizeOpen = false;
            _useCases.Clear();
            filled = true;
        }
        if (filled)
            ProjectStore.Save(path, project, DateTimeOffset.Now);
        StartError.Text = "";
        ShellBar.Visibility = Visibility.Visible;
        TitleText.Text = project.Name;
        StartPanel.Visibility = Visibility.Collapsed;
        ProjectActions.Visibility = Visibility.Visible;
        NavBar.Visibility = Visibility.Visible;
        ApplyChrome();
        LoadIntakeFields();
        RebuildSteps();
        ShowStep(FirstReachableStep());
        StatusText.Text = "Opened " + path;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || !ConfirmLeave("close the lab") || !ConfirmDropDraft("close the lab"))
            return;

        ClearProject();
        ShowStart();
        StatusText.Text = "Lab closed.";
    }

    /// <summary>
    /// When the step has unsaved changes, asks whether to save them before the person leaves it: Save, Discard, or
    /// Stay here. Returns true when it is fine to go on.
    /// </summary>
    private bool ConfirmLeave(string leaving)
    {
        if (_project is null || !IntakeIsDirty())
            return true;

        var choice = ChoiceDialog.Ask(
            this,
            "Unsaved changes",
            "This step of \"" + _project.Name + "\" has changes that are not saved. Save them before you " + leaving + "?",
            "Save writes them to the lab file. Discard puts back what was saved.",
            "Save",
            "Discard",
            "Stay here");
        switch (choice)
        {
            case Choice.Cancel:
                return false;
            case Choice.Secondary:
                StatusText.Text = "Discarded the unsaved changes.";
                return true;
            default:
                if (!ApplyIntake())
                    return false;
                SaveProject();
                ShowSaved("Saved", "\"" + _project.Name + "\" before you " + leaving + ".");
                return true;
        }
    }

    private bool IntakeIsDirty()
    {
        if (_project is null || IntakePanel.Visibility != Visibility.Visible)
            return false;
        if (!string.Equals(OrganizationBox.Text.Trim(), _project.Organization, StringComparison.Ordinal))
            return true;
        if (!string.Equals(ScopeBox.Text.Trim(), _project.Scope, StringComparison.Ordinal))
            return true;

        if (_draftKeys != null && _draftKeys != _project.Hardened?.Design) return true;

        // Compare only the questions this step shows. Answers from other steps are not on screen.
        var stepId = _steps.Count == 0 ? null : _steps[_stepIndex].Id;
        var ids = _workspace.Catalog.Questions
            .Select(question => question.Id)
            .ToHashSet(StringComparer.Ordinal);
        if (stepId == "design-choices")
            ids.Add(JourneyPlanner.QuestionForest);
        // Answers whose controls are not built, such as a locked section, stay as saved or in the design draft.
        var shown = AnswersOnScreen();
        foreach (var id in ids)
        {
            shown.TryGetValue(id, out var value);
            var saved = _project.Answers.LastOrDefault(answer => answer.QuestionId == id)?.Value;
            if (!string.Equals(value, saved, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private void ClearProject()
    {
        _project = null;
        _projectPath = null;
        ShowNotes(false);
        Notes.Drafts.Clear();
        _editingParticipants = false;
        UnsavedPill.Visibility = Visibility.Collapsed;
        DiscardChangesButton.Visibility = Visibility.Collapsed;
        _steps = [];
        _stepIndex = 0;
        _railOpen.Clear();
        _moreOpen.Clear();
        TitleText.Text = "";
        SubtitleText.Text = "";
        SidePane.Visibility = Visibility.Collapsed;
        _openSection = null;
        _designDraft = null;
        _draftKeys = null;
        _sectionErrors.Clear();
        ProjectActions.Visibility = Visibility.Collapsed;
        NavBar.Visibility = Visibility.Collapsed;
        HideSections();
        StartPanel.Visibility = Visibility.Visible;
        RefreshProjectList();
    }

    private void RefitKeepingCurrent()
    {
        if (_project is null || _steps.Count == 0)
            return;

        var id = _steps[_stepIndex].Id;
        _steps = BuildSteps().ToList();
        var index = _steps.FindIndex(step => step.Id == id);
        _stepIndex = index < 0 ? 0 : index;
        RenderStepper();
        UpdateStepButtons();
    }

    private string? CurrentHierarchy() =>
        ShownChoice("hierarchy-intent", _project is null ? null : JourneyPlanner.HierarchyAnswer(_project));

    private string? CurrentDirectoryOption() =>
        ShownChoice(DirectoryTarget.QuestionOption, _project is null ? null : JourneyPlanner.DirectoryOption(_project));

    /// <summary>The answer shown on the design page when it is open, otherwise the saved answer.</summary>
    private string? CurrentAnswer(string questionId) =>
        ShownChoice(questionId, _project is null ? null : DesignAnswers.Value(_project, questionId));

    private string? CurrentForestMode() =>
        ShownChoice(JourneyPlanner.QuestionForest, _project is null ? null : JourneyPlanner.ForestMode(_project));

    /// <summary>
    /// A choice the design page is showing. A control on screen wins, then the draft for a section that is not built,
    /// then the saved answer.
    /// </summary>
    private string? ShownChoice(string questionId, string? saved)
    {
        if (_project is null)
            return null;

        if (IntakePanel.Visibility == Visibility.Visible)
        {
            foreach (var child in QuestionControls())
            {
                if (child is ComboBox combo && Equals(combo.Tag, questionId))
                    return combo.SelectedItem is ComboBoxItem item && item.Tag is string value && value.Length > 0 ? value : null;
            }

            if (_designDraft is not null && _designDraft.TryGetValue(questionId, out var drafted))
                return string.IsNullOrEmpty(drafted) ? null : drafted;
        }

        return saved;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (IntakePanel.Visibility == Visibility.Visible && !ApplyIntake())
            return;
        SaveProject();
        ShowSaved("Saved \"" + _project?.Name + "\"", _projectPath);
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || !IntakeIsDirty())
            return;
        var choice = ChoiceDialog.Ask(
            this,
            "Discard changes?",
            "Put back what was saved on this step? What you typed since the last save is lost.",
            null,
            "Discard",
            null,
            "Keep editing",
            primaryIsRisky: true);
        if (choice != Choice.Primary)
            return;
        _designDraft = null;
        _draftKeys = null;
        LoadIntakeFields();
        ShowStep(_stepIndex);
        StatusText.Text = "Discarded the unsaved changes. The step shows what was saved.";
        RefreshDirty();
    }

    /// <summary>Re-checks for unsaved changes once the current burst of edits has settled.</summary>
    private void QueueDirtyCheck()
    {
        if (_dirtyCheckQueued)
            return;
        _dirtyCheckQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _dirtyCheckQueued = false;
            RefreshDirty();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private bool _dirtyCheckQueued;

    /// <summary>Shows the Unsaved changes pill and Discard while the step differs from the saved project.</summary>
    private void RefreshDirty()
    {
        var dirty = IntakeIsDirty();
        UnsavedPill.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        DiscardChangesButton.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Confirms a save: the status line, and a short toast in the corner that fades after a few seconds.
    /// </summary>
    private void ShowSaved(string title, string? detail = null)
    {
        StatusText.Text = title + (detail is null ? "" : ". " + detail);
        SaveToastTitle.Text = title;
        SaveToastDetail.Text = (detail is null ? "" : detail + Environment.NewLine) + "At " + DateTime.Now.ToString("t", System.Globalization.CultureInfo.CurrentCulture) + ".";
        SaveToast.Visibility = Visibility.Visible;
        var fade = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(150)));
        fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(3150)));
        fade.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(3650)));
        fade.Completed += (_, _) =>
        {
            if (SaveToast.Opacity == 0)
                SaveToast.Visibility = Visibility.Collapsed;
        };
        SaveToast.BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_project is not null && !ConfirmLeave("close PKI Foundry for AD CS") || !ConfirmDropDraft("close PKI Foundry for AD CS"))
            e.Cancel = true;
        base.OnClosing(e);
    }

    private void RebuildSteps()
    {
        _steps = BuildSteps().ToList();
        _stepIndex = 0;
    }

    private IEnumerable<WalkStep> BuildSteps()
    {
        if (_project is null)
            yield break;

        // The lab boundary is recorded when Before you build is finished.
        var order = JourneyPlanner.LabStepOrder;
        var hierarchy = JourneyPlanner.EffectiveHierarchy(CurrentHierarchy(), CurrentForestMode());
        var option = CurrentDirectoryOption();
        var forest = CurrentForestMode();
        var vmBuild = CurrentAnswer(DesignAnswers.QuestionVmBuild);
        var modules = _workspace.Journeys.Modules.ToDictionary(module => module.Id, StringComparer.Ordinal);
        foreach (var id in order)
        {
            if (!modules.TryGetValue(id, out var module))
                continue;
            if (!JourneyPlanner.ShapeMatches(module, hierarchy)
                || !JourneyPlanner.OptionMatches(module, option)
                || !JourneyPlanner.ForestMatches(module, forest)
                || !JourneyPlanner.VmBuildMatches(module, vmBuild)
                || !JourneyPlanner.RevocationMatches(module, CurrentAnswer(DesignAnswers.QuestionRevocation))
                || (module.Layout == "child" && CurrentAnswer(DirectoryTarget.QuestionLayout) != DirectoryTarget.LayoutChild)
                || (!string.IsNullOrEmpty(module.Capability) && !LabDesigner.Has(module.Capability, AnswersOnScreen()))
                || !JourneyPlanner.Shown(module, AnswersOnScreen()))
                continue;
            var section = id is "design-choices" ? "intake" : "module";
            yield return new WalkStep(id, LabStepGroups.StepTitle(module, AnswersOnScreen()), section, id)
            {
                Group = LabStepGroups.Of(module, AnswersOnScreen()),
                RailTitle = LabStepGroups.RoleTitle(id),
                Phase = JourneyPlanner.PhaseOf(module)
            };
        }

        yield return new WalkStep("report", "Report", "report", null) { Group = LabStepGroups.Report, Phase = JourneyPlanner.PhaseDocument };
        if (ShowsProduction())
            yield return new WalkStep(ProductionStep, "Prepare for production", ProductionStep, null) { Group = LabStepGroups.Report, Phase = JourneyPlanner.PhaseDocument };
    }

    private void ShowStep(int index)
    {
        if (_project is null || _steps.Count == 0)
            return;

        index = Math.Clamp(index, 0, _steps.Count - 1);
        _stepIndex = index;
        var step = _steps[_stepIndex];
        var waiting = IsStepWaiting(step);
        QueueDirtyCheck();
        HideSections();
        switch (step.Section)
        {
            case "module":
                JourneyPanel.Visibility = Visibility.Visible;
                RenderModule(step);
                break;
            case "report":
                ReportPanel.Visibility = Visibility.Visible;
                RefreshReport();
                break;
            case ProductionStep:
                ProductionPanel.Visibility = Visibility.Visible;
                RenderProduction();
                break;
            default:
                IntakePanel.Visibility = Visibility.Visible;
                IntakeHeading.Text = "Configure the lab";
                _openSection = DesignSections.FirstIncomplete(_project);
                _sectionErrors.Clear();
                WriteDesignIntro();
                RenderQuestions();
                break;
        }

        if (waiting)
            StatusText.Text = LockedMessage(step) + " Viewing in read-only mode.";

        if (step.Id != "design-choices")
            RenderSidePane();
        RenderStepper();
        UpdateStepButtons();
        RefreshNotes();
    }

    private void StepBack_Click(object sender, RoutedEventArgs e)
    {
        if (_stepIndex > 0)
        {
            if (ConfirmLeave("go back"))
                ShowStep(_stepIndex - 1);
            return;
        }

        if (_project is null || !ConfirmLeave("close the lab") || !ConfirmDropDraft("close the lab"))
            return;

        ClearProject();
        ShowStart();
        StatusText.Text = "Lab closed.";
    }

    private void StepNext_Click(object sender, RoutedEventArgs e)
    {
        if (_stepIndex < _steps.Count - 1 && IsStepWaiting(_steps[_stepIndex + 1]))
        {
            if (!ConfirmLeave("view " + _steps[_stepIndex + 1].Title))
                return;
            ShowStep(_stepIndex + 1);
            return;
        }

        var wasDirty = IntakeIsDirty();
        if (!SaveCurrentStep())
            return;
        if (wasDirty)
            ShowSaved("Saved", "What you typed on the step you left is in the lab file.");
        if (_stepIndex < _steps.Count - 1)
            ShowStep(_stepIndex + 1);
    }

    private void GoToStep(int index)
    {
        if (index < 0 || index >= _steps.Count || index == _stepIndex)
            return;
        var targetId = _steps[index].Id;
        if (IsStepWaiting(_steps[index]))
        {
            if (!ConfirmLeave("view " + _steps[index].Title))
                return;
        }
        else if (index > _stepIndex)
        {
            var wasDirty = IntakeIsDirty();
            if (!SaveCurrentStep())
                return;
            if (wasDirty)
                ShowSaved("Saved", "What you typed on the step you left is in the lab file.");
        }
        else if (!ConfirmLeave("go back"))
            return;
        var landed = _steps.FindIndex(step => step.Id == targetId);
        if (landed >= 0 && landed != _stepIndex)
            ShowStep(landed);
    }

    /// <summary>
    /// Saves what the person typed on the current step. Moving between steps never records one.
    /// </summary>
    private bool SaveCurrentStep()
    {
        if (_project is null || _steps.Count == 0)
            return false;

        var step = _steps[_stepIndex];
        if (step.Section != "intake")
            return true;
        if (!ApplyIntake())
            return false;
        SaveProject();
        if (step.Id is "design-choices")
            RefitKeepingCurrent();
        return true;
    }

    /// <summary>The skip under a collection step. Checking it records an assumption, not an observation.</summary>
    private StackPanel SkipCollectionBox(string automationId, string questionId, string label, string tooltip)
    {
        var on = string.Equals(DesignAnswers.Value(_project!, questionId), "yes", StringComparison.Ordinal);
        var skip = new CheckBox
        {
            Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            IsChecked = on,
            Margin = new Thickness(0, 4, 0, 0),
            ToolTip = tooltip
        };
        AutomationProperties.SetAutomationId(skip, automationId);
        skip.Checked += (_, _) => SetCollectionSkipped(questionId, true);
        skip.Unchecked += (_, _) => SetCollectionSkipped(questionId, false);
        var box = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        box.Children.Add(skip);
        box.Children.Add(new TextBlock
        {
            Text = "A skip does not read anything. Later checks still say it was not read.",
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(21, 2, 0, 0)
        });
        return box;
    }

    /// <summary>Says when the lab works on D: but nothing in it adds that drive. It goes away once either choice is made.</summary>
    private void AddDataDriveNotice()
    {
        if (_project is null || !LabWorkspace.NeedsOwnDataDrive(_project))
            return;
        var folder = LabWorkspace.Folder(_project);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "This lab needs a D: drive", FontWeight = FontWeights.SemiBold, FontSize = 14 });
        var text = new TextBlock
        {
            Text = "Its commands use " + folder + ", but Foundry adds no data disk to these machines. Use " + LabWorkspace.SystemDriveFolder
                + ", or keep D: if every machine has that drive. A change affects new commands only. Files already on a machine are not moved.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8)
        };
        AutomationProperties.SetAutomationId(text, "DataDriveNotice");
        stack.Children.Add(text);
        var actions = new WrapPanel();
        Add("Use " + LabWorkspace.SystemDriveFolder, "DataDriveUseC", "ChipButtonPrimary", keep: false);
        Add("Keep D:", "DataDriveKeep", "ChipButtonAccent", keep: true);
        stack.Children.Add(actions);
        JourneyHost.Children.Add(new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack
        });

        void Add(string label, string id, string style, bool keep)
        {
            var button = new Button { Content = label, Style = Chip(style), Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) =>
            {
                var before = _project!.Answers.ToList();
                var now = DateTimeOffset.Now;
                LabWorkspace.SettleDataDrive(_project, keep, now);
                if (string.IsNullOrEmpty(_projectPath) || ApplyAnswerChanges(before, now) is not null)
                    SaveProject();
                ShowStep(_stepIndex);
            };
            actions.Children.Add(button);
        }
    }

    private void SetCollectionSkipped(string questionId, bool skipped)
    {
        if (_project is null)
            return;
        var on = string.Equals(DesignAnswers.Value(_project, questionId), "yes", StringComparison.Ordinal);
        if (on == skipped)
            return;

        var before = _project.Answers.ToList();
        var now = DateTimeOffset.Now;
        _project.Answers.RemoveAll(answer => answer.QuestionId == questionId);
        _project.Answers.Add(new Answer
        {
            QuestionId = questionId,
            Value = skipped ? "yes" : "no",
            Provenance = "human",
            AnsweredAt = now
        });
        if (!string.IsNullOrEmpty(_projectPath) && ApplyAnswerChanges(before, now) is null)
        {
            ShowStep(_stepIndex);
            return;
        }

        SaveProject();
        ShowStep(_stepIndex);
    }

    private void RecordStep_Click(object sender, RoutedEventArgs e)
    {
        // In a witnessed ceremony a step is sealed through Witness and seal, never recorded directly.
        if (_steps.Count > 0 && Planned(_steps[_stepIndex]) is { Availability: ModuleAvailability.Active } planned && SealsThroughDialog(planned))
        {
            WitnessAndSealCurrent();
            return;
        }

        RecordCurrentStep();
    }

    /// <summary>
    /// Shown only when the step's gate already passes. The person still chooses it; Continue alone never records.
    /// </summary>
    private void RecordContinue_Click(object sender, RoutedEventArgs e)
    {
        var recorded = RecordCurrentStep();
        if (recorded is null)
            return;

        var index = _steps.FindIndex(step => step.Id == recorded.Id);
        if (index < 0 || index >= _steps.Count - 1)
            return;
        // The step that reached a stopping point is left at once, so the next page says so.
        if (_stopReached is { } reached)
            _stopReached = reached with { StepId = _steps[index + 1].Id };
        ShowStep(index + 1);
    }

    /// <summary>Records the current step. Returns the step when it was recorded, or null when it was refused.</summary>
    private WalkStep? RecordCurrentStep()
    {
        if (_project is null || _steps.Count == 0)
            return null;

        var step = _steps[_stepIndex];
        if (step.ModuleId is null || !SaveCurrentStep())
            return null;

        var errorText = step.Section == "intake" ? IntakeError : JourneyError;
        var errors = RecordModule(step.ModuleId);
        if (errors.Count > 0)
        {
            errorText.Text = string.Join(Environment.NewLine, errors);
            UpdateStepButtons();
            return null;
        }

        errorText.Text = "";
        AfterRecorded(step.ModuleId);
        SaveProject();
        if (LabSeals.Current(_project, step.ModuleId) is { } seal)
            ShowSaved("Sealed \"" + step.Title + "\" as #" + seal.Number, (seal.SoloDrill ? "Sealed in a solo dry run." : "Witnessed and sealed.") + " The step is read-only until its seal is broken.");
        else
            ShowSaved("Recorded \"" + step.Title + "\"", "Saved to the lab file. Foundry did not change any infrastructure.");
        RefitKeepingCurrent();
        // A sealed design turns Configure the lab read-only, so it is drawn again too.
        if (step.Section == "module" || CeremonyOn)
            ShowStep(_stepIndex);
        return step;
    }

    /// <summary>
    /// True when the step is active, not yet recorded, and its gate passes on what is saved now.
    /// </summary>
    private bool ReadyToRecord(PlannedModule planned)
    {
        if (_project is null || planned.Availability != ModuleAvailability.Active || SealsThroughDialog(planned))
            return false;
        return StepGates.Check(_project, planned.Module.Id).Count == 0;
    }

    private IReadOnlyList<string> RecordModule(string moduleId)
    {
        if (_project is null)
            return ["No lab is open."];

        // A lab that builds its forest keeps the directory as a target file the forest scripts read, written when
        // the design is recorded. The forest and child domain steps also show it as one paste.
        if (moduleId == "design-choices" && !string.IsNullOrEmpty(_projectPath)
            && JourneyPlanner.ForestMode(_project) is null or JourneyPlanner.ForestNew
            && StepGates.Check(_project, moduleId).Count == 0)
        {
            var written = DirectoryTarget.Write(_project, _projectPath, DateTimeOffset.Now);
            if (written.Count > 0)
                return written;
        }

        return JourneyPlanner.Record(_workspace.Journeys, _project, moduleId, DateTimeOffset.Now);
    }

    private PlannedModule? Planned(WalkStep step)
    {
        if (_project is null || step.ModuleId is null)
            return null;
        return JourneyPlanner.Plan(_workspace.Journeys, _project).FirstOrDefault(item => item.Module.Id == step.ModuleId);
    }

    /// <summary>A journey step that is still waiting. Intake steps are never waiting.</summary>
    private bool IsStepWaiting(WalkStep step)
    {
        if (step.ModuleId is null)
            return false;
        var planned = Planned(step);
        return planned is null || planned.Availability == ModuleAvailability.Waiting;
    }

    private string LockedMessage(WalkStep step)
    {
        var planned = Planned(step);
        var waiting = planned is null
            ? "a step that is not part of this journey"
            : JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), planned.WaitingOn);
        return step.Title + " is locked. It is waiting on " + waiting + ".";
    }

    /// <summary>The first step that is not recorded and not waiting, or the first step when the rest are waiting.</summary>
    private int FirstReachableStep()
    {
        for (var i = 0; i < _steps.Count; i++)
        {
            if (!IsDone(_steps[i]) && !IsStepWaiting(_steps[i]))
                return i;
        }

        return 0;
    }

    /// <summary>Where the open step is: "ECDSA hierarchy › Issuing CA · 2 of 4".</summary>
    private void WriteBreadcrumb()
    {
        StepBreadcrumb.Inlines.Clear();
        if (_steps.Count == 0)
            return;
        var step = _steps[_stepIndex];
        var title = step.RailTitle ?? step.Title;
        if (step.Group == LabStepGroups.Report)
        {
            StepBreadcrumb.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold });
            return;
        }

        var group = _steps.Where(item => item.Group == step.Group).ToList();
        StepBreadcrumb.Inlines.Add(new System.Windows.Documents.Run(LabStepGroups.Title(step.Group, AnswersOnScreen())) { Foreground = (Brush)FindResource("Muted") });
        StepBreadcrumb.Inlines.Add(new System.Windows.Documents.Run("  \u203A  ") { Foreground = (Brush)FindResource("Muted") });
        StepBreadcrumb.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold });
        StepBreadcrumb.Inlines.Add(new System.Windows.Documents.Run("  \u00B7  " + (group.IndexOf(step) + 1) + " of " + group.Count) { Foreground = (Brush)FindResource("Muted") });
    }

    private void UpdateStepButtons()
    {
        WriteBreadcrumb();
        var step = _steps.Count == 0 ? null : _steps[_stepIndex];
        var planned = step is null ? null : Planned(step);
        StepBackButton.IsEnabled = true;
        StepBackButton.ToolTip = _stepIndex == 0 ? "Back: leave this lab" : "Back to the previous step";
        StepNextButton.IsEnabled = step is not null && _stepIndex < _steps.Count - 1;
        StepNextButton.ToolTip = _stepIndex < _steps.Count - 1 && IsStepWaiting(_steps[_stepIndex + 1])
            ? "Next step is locked (read-only view). " + LockedMessage(_steps[_stepIndex + 1])
            : "Continue: save what you typed and go to the next step. Continue never records a step.";
        StepNextButton.Style = (Style)FindResource("ChipButtonPrimary");
        RecordContinueButton.Visibility = Visibility.Collapsed;

        var recordable = planned is not null && planned.Module.Work is "record" or "script";
        RecordStepButton.Visibility = recordable ? Visibility.Visible : Visibility.Collapsed;
        if (planned is null || !recordable)
            return;

        if (StepNextButton.IsEnabled && ReadyToRecord(planned))
        {
            // The step can be recorded now. Offer it as the main action; plain Continue stays beside it.
            RecordStepButton.Visibility = Visibility.Collapsed;
            RecordContinueButton.Visibility = Visibility.Visible;
            RecordContinueButton.Content = CeremonyCovers(planned.Module.Id) ? "Seal and continue \u203A" : "Record and continue \u203A";
            RecordContinueButton.ToolTip = CeremonyCovers(planned.Module.Id)
                ? "Seal this witnessed step, then go to the next one. A sealed step is read-only until its seal is broken."
                : "Record that you did this step, then go to the next one. Foundry checks the step again first.";
            StepNextButton.Style = (Style)FindResource("ChipButtonMuted");
            StepNextButton.ToolTip = "Continue without recording this step.";
            return;
        }

        switch (planned.Availability)
        {
            case ModuleAvailability.Recorded when SealedView(planned):
                RecordStepButton.IsEnabled = false;
                RecordStepButton.Content = "Sealed";
                RecordStepButton.ToolTip = "Witnessed and sealed in the ceremony. To change it, break its seal on the step's page.";
                break;
            case ModuleAvailability.Recorded:
                RecordStepButton.IsEnabled = false;
                RecordStepButton.Content = "Recorded";
                RecordStepButton.ToolTip = "This step is recorded. Changing an answer it depends on reopens it.";
                break;
            case ModuleAvailability.InPlace:
                RecordStepButton.IsEnabled = false;
                RecordStepButton.Content = "In place";
                RecordStepButton.ToolTip = "You stated that this was there already. To do the step and record it, choose Do this step instead on its page.";
                break;
            case ModuleAvailability.Waiting:
                RecordStepButton.IsEnabled = false;
                RecordStepButton.Content = "Locked";
                RecordStepButton.ToolTip = "Locked \u2014 waiting on " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), planned.WaitingOn) + ".";
                break;
            default:
                RecordStepButton.IsEnabled = true;
                RecordStepButton.Content = SealsThroughDialog(planned)
                    ? (planned.Module.Id == LabSeals.Closeout ? "Conclude…" : "Witness and seal…")
                    : "Record step";
                RecordStepButton.ToolTip = SealsThroughDialog(planned)
                    ? "Opens Witness and seal: who witnessed this step, then each person signs. Nothing is sealed until everyone has."
                    : "Record that you did this step. Foundry checks the answers or observations the step needs first.";
                break;
        }
    }

    /// <summary>
    /// The step rail: the lab's steps in groups (LabStepGroups), the shared foundation, each CA hierarchy, then finish and
    /// test, then the report. The group with the open step is open; a closed group shows its progress, and what it waits
    /// on or how many of its steps were reopened. A header opens or closes its group for as long as the lab is open.
    /// </summary>
    private void RenderStepper()
    {
        StepRailHost.Children.Clear();
        if (_steps.Count == 0)
        {
            StepRailCount.Text = "";
            return;
        }

        var answers = AnswersOnScreen();
        var recordable = _steps.Where(step => step.ModuleId is not null).ToList();
        var stated = recordable.Count(IsInPlace);
        StepRailCount.Text = (recordable.Count(IsDone) - stated) + "/" + recordable.Count + " done" + (stated > 0 ? " · " + stated + " in place" : "");
        FrameworkElement? currentRow = null;
        var parts = CurrentParts();
        var start = 0;
        while (start < _steps.Count)
        {
            var group = _steps[start].Group;
            var end = start;
            while (end + 1 < _steps.Count && _steps[end + 1].Group == group)
                end++;
            var indexes = Enumerable.Range(start, end - start + 1).ToList();
            start = end + 1;
            if (group == LabStepGroups.Report)
            {
                foreach (var index in indexes)
                {
                    var row = RailStep(index, inGroup: false);
                    StepRailHost.Children.Add(row);
                    if (index == _stepIndex)
                        currentRow = row;
                }

                continue;
            }

            var holdsCurrent = indexes.Contains(_stepIndex);
            var open = _railOpen.TryGetValue(group, out var chosen) ? chosen : holdsCurrent;
            StepRailHost.Children.Add(RailGroupHeader(group, indexes, holdsCurrent, open, answers));
            var ended = parts.FirstOrDefault(part => part.Steps[^1].Module.Id == _steps[end].ModuleId);
            if (!open)
            {
                AddStopMark(ended);
                continue;
            }

            var items = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var index in indexes)
            {
                var row = RailStep(index, inGroup: true);
                items.Children.Add(row);
                if (index == _stepIndex)
                    currentRow = row;
            }

            StepRailHost.Children.Add(items);
            AddStopMark(ended);
        }

        if (currentRow is not null)
            Dispatcher.BeginInvoke(() => currentRow.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly SolidColorBrush RailHover = Freeze("#EEF2F5");

    /// <summary>A group's header: open or closed, its state, how many of its steps are done, and one line under it.</summary>
    private Button RailGroupHeader(string group, IReadOnlyList<int> indexes, bool holdsCurrent, bool open, IReadOnlyDictionary<string, string> answers)
    {
        var title = LabStepGroups.Title(group, answers);
        var inPlace = indexes.Count(index => IsInPlace(_steps[index]));
        var done = indexes.Count(index => IsDone(_steps[index])) - inPlace;
        var left = indexes.Where(index => !IsDone(_steps[index])).ToList();
        var complete = left.Count == 0;
        var blocked = !complete && left.All(index => IsStepWaiting(_steps[index]));

        var state = new Grid { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        state.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 18,
            Height = 18,
            Fill = complete ? Teal : holdsCurrent ? StepBadge : Brushes.White,
            Stroke = complete ? Teal : holdsCurrent ? Teal : (Brush)FindResource("Line"),
            StrokeThickness = 1.5
        });
        state.Children.Add(new TextBlock
        {
            Text = complete ? "\u2713" : blocked ? "\uE72E" : holdsCurrent ? "\u25CF" : "",
            FontFamily = blocked && !complete ? IconFont : FontFamily,
            FontSize = blocked && !complete ? 9 : 10,
            Foreground = complete ? Brushes.White : holdsCurrent ? Teal : PendingInk,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        var line = new DockPanel();
        line.Children.Add(state);
        var chevron = new TextBlock
        {
            Text = open ? "\uE70D" : "\uE76C",
            FontFamily = IconFont,
            FontSize = 9,
            Foreground = PendingInk,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        DockPanel.SetDock(chevron, Dock.Right);
        line.Children.Add(chevron);
        var count = new TextBlock
        {
            Text = done + "/" + indexes.Count + (inPlace > 0 ? " · " + inPlace + " in place" : ""),
            FontSize = 11,
            Foreground = complete ? Teal : PendingInk,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(count, Dock.Right);
        line.Children.Add(count);
        line.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = holdsCurrent ? TealInk : (Brush)FindResource("Ink"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var body = new StackPanel();
        body.Children.Add(line);
        if (RailGroupNote(group, indexes, blocked, answers) is { } note)
        {
            var noteText = new TextBlock
            {
                Text = note.Text,
                FontSize = 11,
                Foreground = note.Warning ? DeclinedInk : PendingInk,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(26, 1, 0, 0)
            };
            AutomationProperties.SetAutomationId(noteText, "GroupNote-" + group);
            body.Children.Add(noteText);
        }

        var header = new Button
        {
            Style = (Style)FindResource("RailButton"),
            Margin = new Thickness(0, 4, 0, 1),
            Content = new Border { Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Child = body },
            ToolTip = (open ? "Close " : "Open ") + title + ". " + done + " of " + indexes.Count + " steps recorded" + (inPlace > 0 ? ", " + inPlace + " in place." : ".")
        };
        HoverRow(header, (Border)header.Content, null);
        AutomationProperties.SetAutomationId(header, "Group-" + group);
        AutomationProperties.SetName(header, title + ", " + done + " of " + indexes.Count + " done, " + (inPlace > 0 ? inPlace + " in place, " : "") + (open ? "expanded" : "collapsed"));
        header.Click += (_, _) =>
        {
            _railOpen[group] = !open;
            RenderStepper();
        };
        return header;
    }

    /// <summary>
    /// The line under a group: steps reopened by a changed answer, then what a locked group waits on outside itself,
    /// then, for a hierarchy, its two CAs and its key.
    /// </summary>
    private (string Text, bool Warning)? RailGroupNote(string group, IReadOnlyList<int> indexes, bool blocked, IReadOnlyDictionary<string, string> answers)
    {
        if (_project is null)
            return null;
        var reopened = indexes.Count(index => _steps[index].ModuleId is { } id && !IsDone(_steps[index])
            && JourneyPlanner.LatestProgress(_project, id) is { Mark: ModuleMark.Open, Reason: { Length: > 0 } cause } && cause != LabInPlace.TakenBack);
        var broken = indexes.Count(index => _steps[index].ModuleId is { } id && !IsDone(_steps[index])
            && JourneyPlanner.LatestProgress(_project, id) is { Mark: ModuleMark.Open, Reason: { } why } && why.StartsWith(LabSeals.BrokenReasonPrefix, StringComparison.Ordinal));
        if (broken > 0)
            return (broken == 1 ? "1 step reopened by a seal break" : broken + " steps reopened by a seal break", true);
        if (reopened > 0)
            return (reopened == 1 ? "1 step reopened by a changed answer" : reopened + " steps reopened by a changed answer", true);

        if (blocked)
        {
            var inGroup = indexes.Select(index => _steps[index].ModuleId).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var first = indexes.Select(index => Planned(_steps[index])).FirstOrDefault(planned => planned is { Availability: ModuleAvailability.Waiting });
            if (first is not null)
            {
                var outside = first.WaitingOn.Where(id => !inGroup.Contains(id)).ToList();
                return ("Waits on " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), outside.Count > 0 ? outside : first.WaitingOn), false);
            }

            // A group the design on screen adds is not in the saved lab yet.
            return ("Waits on saving the design", false);
        }

        var number = LabStepGroups.HierarchyNumber(group);
        if (number == 0 || LabHierarchies.ByNumber(answers, number) is not { } hierarchy)
            return null;
        var plan = LabInventory.Plan(answers, _project.MachineNames, _project.MachineAddresses, KeysFor(answers, false));
        var names = plan.Machines
            .Where(machine => machine.Key == hierarchy.RootKey || machine.Key == hierarchy.IssuingKey)
            .Select(machine => machine.Name)
            .Append(hierarchy.KeyAlgorithm);
        return (string.Join(" \u00B7 ", names), false);
    }

    /// <summary>One step in the rail: its number, a check or a lock; its title; and its state, as the step bar had them.</summary>
    private Button RailStep(int index, bool inGroup)
    {
        var step = _steps[index];
        var current = index == _stepIndex;
        var done = !current && IsDone(step);
        var waiting = IsStepWaiting(step);
        var inPlace = IsInPlace(step);
        // A witnessed ceremony shows a seal on a sealed step and a broken seal on one reopened by a break.
        var ceremony = CeremonyOn && step.ModuleId is not null;
        var sealedStep = ceremony && LabSeals.IsSealed(_project!, step.ModuleId!);
        var brokenStep = ceremony && !sealedStep && LabSeals.OpenBreak(_project!, step.ModuleId!) is not null;
        var iconGlyph = sealedStep && !current ? SealGlyph : brokenStep && !current ? BrokenGlyph : null;

        var circle = new Grid { Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        circle.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 20,
            Height = 20,
            Fill = brokenStep && !current ? BrokenFill : sealedStep && !current ? SealInk : waiting ? PendingFill : inPlace && !current ? StepBadge : done || current ? Teal : PendingFill,
            Stroke = brokenStep && !current ? BrokenLine : null,
            StrokeThickness = 1
        });
        circle.Children.Add(new TextBlock
        {
            Text = iconGlyph ?? (done ? "\u2713" : waiting ? "\uE72E" : (index + 1).ToString()),
            FontFamily = iconGlyph is not null || (waiting && !done) ? IconFont : FontFamily,
            Foreground = brokenStep && !current ? BrokenInk : sealedStep && !current ? Brushes.White : waiting ? PendingInk : inPlace && !current ? TealInk : done || current ? Brushes.White : PendingInk,
            FontWeight = FontWeights.SemiBold,
            FontSize = iconGlyph is not null ? 10 : waiting && !done ? 9 : 10.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        var statusText = waiting ? "Locked" : current ? "Current" : sealedStep ? "Sealed" : brokenStep ? "Seal broken" : inPlace ? "In place" : done ? "Done" : "Pending";
        var status = new TextBlock
        {
            Text = statusText,
            FontSize = 10.5,
            Foreground = waiting ? PendingInk : current ? TealInk : sealedStep ? SealInk : brokenStep ? BrokenInk : done ? Teal : PendingInk,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0)
        };
        AutomationProperties.SetAutomationId(status, "StepStatus-" + step.Id);
        DockPanel.SetDock(status, Dock.Right);

        var title = step.RailTitle ?? step.Title;
        var line = new DockPanel();
        line.Children.Add(circle);
        if (step.ModuleId is not null && NotesPane.RailBadge(_project!, step.ModuleId) is { } notes)
        {
            DockPanel.SetDock(notes, Dock.Right);
            line.Children.Add(notes);
        }

        line.Children.Add(status);
        line.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = current ? TealInk : waiting ? PendingInk : (Brush)FindResource("Ink"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });

        var currentLocked = current && waiting;
        var activeRowBg = currentLocked ? Freeze("#E2E8F0") : StepBadge;
        var row = new Border
        {
            Padding = new Thickness(inGroup ? 13 : 8, 4, 8, 4),
            Margin = new Thickness(0, 1, 0, 1),
            CornerRadius = new CornerRadius(6),
            Background = current ? activeRowBg : Brushes.Transparent,
            BorderBrush = currentLocked ? PendingInk : Teal,
            BorderThickness = new Thickness(current ? 3 : 0, 0, 0, 0),
            Child = line
        };
        if (!current && inGroup)
            row.Padding = new Thickness(16, 4, 8, 4);

        var button = new Button
        {
            Style = (Style)FindResource("RailButton"),
            Content = row,
            ToolTip = waiting ? LockedMessage(step) + " Click to view in read-only mode." : step.Title
        };
        HoverRow(button, row, current ? activeRowBg : null);
        var captured = index;
        button.Click += (_, _) => GoToStep(captured);
        AutomationProperties.SetAutomationId(button, StepAutomationId(step));
        AutomationProperties.SetName(button, title + ", " + statusText);
        return button;
    }

    /// <summary>A row lights up under the pointer, then goes back to its own fill.</summary>
    private static void HoverRow(Button button, Border row, Brush? resting)
    {
        button.MouseEnter += (_, _) => row.Background = resting ?? RailHover;
        button.MouseLeave += (_, _) => row.Background = resting ?? Brushes.Transparent;
    }

    private static string StepAutomationId(WalkStep step) => step.Id switch
    {
        "report" => "NavReport",
        _ => "Step-" + step.Id
    };

    private bool IsDone(WalkStep step)
    {
        if (_project is null)
            return false;
        if (step.ModuleId is not null)
            return JourneyPlanner.SettledIds(_project).Contains(step.ModuleId);
        return false;
    }

    /// <summary>Settled because the person stated it, not because it was recorded.</summary>
    private bool IsInPlace(WalkStep step) => _project is not null && step.ModuleId is { } id && LabInPlace.Is(_project, id);

    private void HideSections()
    {
        JourneyPanel.Visibility = Visibility.Collapsed;
        IntakePanel.Visibility = Visibility.Collapsed;
        SectionActionBar.Visibility = Visibility.Collapsed;
        ReportPanel.Visibility = Visibility.Collapsed;
        ProductionPanel.Visibility = Visibility.Collapsed;
    }

    private void LoadIntakeFields()
    {
        if (_project is null)
            return;
        OrganizationBox.Text = _project.Organization;
        ScopeBox.Text = _project.Scope;
        RenderQuestions();
    }

    private void ApplyChrome()
    {
        if (_project is null)
            return;

        var preset = PresetLabel(DesignAnswers.Value(_project, LabPresets.Question)) ?? "Lab";
        SubtitleText.Text = preset + " · for an isolated lab. Foundry writes the scripts and guides; you review and run them.";
    }

    private void RenderModule(WalkStep step)
    {
        if (_project is null || step.ModuleId is null)
            return;

        var planned = Planned(step);
        JourneyHeading.Text = step.Title;
        JourneyIntro.Text = planned?.Module.Summary ?? "";
        JourneyError.Text = "";
        JourneyHost.Children.Clear();
        if (planned is null)
        {
            var module = _workspace.Journeys.Modules.FirstOrDefault(item => item.Id == step.ModuleId);
            if (module is not null)
                JourneyIntro.Text = module.Summary;
            JourneyHost.Children.Add(LockedStepBanner(
                "Save your choices on Configure the lab first to include and unlock this step in your lab plan."));
            return;
        }
        AddStopReached(step);
        if (CeremonyOn)
            JourneyHost.Children.Add(CeremonyBanner());
        if (ConceptCard(planned.Module.Id) is { } concept)
            JourneyHost.Children.Add(concept);

        var latest = JourneyPlanner.LatestProgress(_project, planned.Module.Id);
        var sealedView = SealedView(planned);
        var reopened = latest is { Mark: ModuleMark.Open, Reason: { Length: > 0 } why } ? " Reopened: " + why : "";
        var readinessSkipped = planned.Module.Id == ObservationStore.ReadinessModule
            && ObservationStore.Assumed(_project)
            && !_project.Observations.Any(item => item.ModuleId == ObservationStore.ReadinessModule);
        var checkSkipped = planned.Module.Id == ObservationStore.DirectoryCheckModule
            && ObservationStore.CheckAssumed(_project)
            && !_project.Observations.Any(item => item.ModuleId == ObservationStore.DirectoryCheckModule);
        var status = planned.Availability switch
        {
            ModuleAvailability.Recorded when readinessSkipped => "Recorded without a collection. The servers were assumed to match the design. Nothing was observed.",
            ModuleAvailability.Recorded when checkSkipped => "Recorded without a check. The domain was assumed to match the target. Nothing was observed.",
            ModuleAvailability.Recorded when sealedView => (_project.AllowSoloRatificationDrill ? "Sealed in a solo dry run, not witnessed." : "Witnessed and sealed.") + " It is read-only until its seal is broken by agreement.",
            ModuleAvailability.Recorded => "Recorded. Changing an answer this step depends on reopens it.",
            ModuleAvailability.InPlace => LabInPlace.Label + ". Foundry did not check it, and it is not recorded.",
            ModuleAvailability.Waiting => "Locked. Waiting on " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), planned.WaitingOn) + "." + reopened,
            _ => planned.Module.Work switch
            {
                "later" => "Active. This version does not generate a script for this step, so there is nothing to record here.",
                "script" when planned.Module.Id == ObservationStore.ReadinessModule && readinessSkipped
                    => "Active. Collection is skipped. The servers are assumed to match the design, and nothing was observed. Record step records that assumption." + reopened,
                "script" when planned.Module.Id == ObservationStore.DirectoryCheckModule && checkSkipped
                    => "Active. The check is skipped. The domain is assumed to match the target, and nothing was observed. Record step records that assumption." + reopened,
                "script" when planned.Module.Id is ObservationStore.ReadinessModule or ObservationStore.DirectoryCheckModule
                    => "Active. This script only reads the computer. Run it yourself and import the JSON. Record step checks the imported observation first." + reopened,
                "script" when CeremonyCovers(planned.Module.Id) => "Active. Read the script and run it yourself with the witness watching. When it is done, Witness and seal at the bottom of the page records it and seals the step. Foundry does not run the script." + reopened,
                "script" => "Active. Read the script and run it yourself. Record step records that you did. Foundry does not run the script." + reopened,
                _ when CeremonyCovers(planned.Module.Id) => "Active. When it is done, Witness and seal at the bottom of the page records this step and seals it. Nothing is installed." + reopened,
                _ => "Active. Record step records this step. Nothing is installed." + reopened
            }
        };
        var statusBlock = new TextBlock { Text = status, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(statusBlock, "JourneyStatus-" + planned.Module.Id);
        JourneyHost.Children.Add(statusBlock);

        AddInPlace(planned);
        // Nothing to do on a step that is in place. Its commands stay readable.
        var isLocked = planned.Availability is ModuleAvailability.Waiting or ModuleAvailability.InPlace || sealedView;
        if (sealedView)
            JourneyHost.Children.Add(SealedStepBanner(planned.Module.Id, step.Title));
        else if (CeremonyOn && SealBrokenBanner(planned.Module.Id) is { } brokenSeal)
            JourneyHost.Children.Add(brokenSeal);
        if (planned.Availability == ModuleAvailability.Waiting)
        {
            JourneyHost.Children.Add(LockedStepBanner(
                "Waiting on " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), planned.WaitingOn)
                + ". You can view this step, expand its scripts, and preview its ceremony sheet or guides now, "
                + "but editing, importing, and recording are disabled until those earlier steps are recorded."));
        }

        var lockedContentStart = JourneyHost.Children.Count;

        if (planned.Module.Id == LabSeals.Charter)
            AddCharter(planned);
        else if (planned.Module.Id == LabSeals.Closeout)
            AddCloseout(planned);
        AddStepRatification(planned);
        AddCeremony(planned);

        if (planned.Module.Work == "script")
        {
            var moduleId = planned.Module.Id;
            var plan = LabInventory.Plan(_project);
            AddNeededAddresses(moduleId, plan);
            var observes = moduleId is ObservationStore.ReadinessModule or ObservationStore.DirectoryCheckModule;
            // A later design answer, such as the forest or an offline server, changes which readiness notes apply.
            if (!isLocked && moduleId == ObservationStore.ReadinessModule && _projectPath is not null && ObservationStore.Reassess(_project, _projectPath))
                SaveProject();
            // In a lab, each readiness row has its own Import, and the inventory shows what is imported.
            var rowRoles = moduleId == ObservationStore.ReadinessModule
                ? plan.ToRead.Select(machine => machine.ReadinessRole!).ToHashSet(StringComparer.Ordinal)
                : [];
            // With an inventory, readiness is a guided Collect per server, and the rest folds into Manual steps.
            var vmGuided = moduleId == "lab-vms"
                && DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv"
                && plan.ToBuild.Count > 0;
            var vmwareGuided = moduleId == LabVmware.Module && plan.ToBuild.Count > 0;
            var forestGuided = moduleId is "lab-ad-ds-dns" or "lab-child-domain"
                && DirectoryTarget.Json(_project) is not null
                && plan.Machines.Any(machine => machine.Key == (moduleId == "lab-child-domain" ? LabNames.ChildDomainController : LabNames.DomainController));
            var joinGuided = moduleId == LabJoin.Module && LabJoin.ToJoin(plan).Count > 0;
            var caGuided = LabCa.IsCaStep(moduleId) && LabCa.Machine(plan, moduleId) is not null;
            var genericGuided = !vmGuided && !vmwareGuided && !forestGuided && !joinGuided && !caGuided && rowRoles.Count == 0
                && IsGenericScriptGuided(moduleId, plan);
            var guided = rowRoles.Count > 0 || vmGuided || vmwareGuided || forestGuided || joinGuided || caGuided || genericGuided;
            var manualStart = JourneyHost.Children.Count;

            var scriptPath = Path.Combine(_workspace.ContentRoot, (planned.Module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
            var scriptText = File.Exists(scriptPath) ? File.ReadAllText(scriptPath) : null;
            var folder = Path.GetDirectoryName(scriptPath);
            var others = scriptText is null || folder is null
                ? []
                : Directory.EnumerateFiles(folder, "*.ps1")
                    .Select(Path.GetFileName)
                    .Where(name => !string.Equals(name, Path.GetFileName(scriptPath), StringComparison.OrdinalIgnoreCase))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            var alsoIn = others.Count > 0 ? " The folder also has " + string.Join(" and ", others) + "." : "";

            // One compact toolbar: read the script, keep a copy, open its folder, and import where there is no row.
            var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            FittedScroll? scriptScroller = null;
            if (scriptText is not null)
            {
                var scriptBox = new TextBox
                {
                    Text = scriptText,
                    IsReadOnly = true,
                    IsReadOnlyCaretVisible = true,
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.NoWrap,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent
                };
                scriptScroller = new FittedScroll
                {
                    Content = scriptBox,
                    MaxHeight = 280,
                    Margin = new Thickness(0, 0, 0, 8),
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Visibility = Visibility.Collapsed
                };
                var toggle = new Button { Content = "Show script", Style = Chip("ChipButtonAccent"), ToolTip = "Read " + Path.GetFileName(scriptPath) + " here." + alsoIn };
                AutomationProperties.SetAutomationId(toggle, "ToggleScript-" + moduleId);
                var scroller = scriptScroller;
                toggle.Click += (_, _) =>
                {
                    var openScript = scroller.Visibility != Visibility.Visible;
                    scroller.Visibility = openScript ? Visibility.Visible : Visibility.Collapsed;
                    toggle.Content = openScript ? "Hide script" : "Show script";
                };
                actions.Children.Add(toggle);
                // The code summary of the step's script, and of each other script its folder holds.
                if (CodeSummaryWindow.ForFile(Path.GetFileName(scriptPath), "Step-" + moduleId) is { } explain)
                    actions.Children.Add(explain);
                foreach (var other in others)
                {
                    if (CodeSummaryWindow.ForFile(other, "Step-" + moduleId + "-" + Path.GetFileNameWithoutExtension(other), other) is { } explainOther)
                        actions.Children.Add(explainOther);
                }
            }

            var copy = new Button
            {
                Content = "Keep a copy",
                Tag = moduleId,
                Style = Chip("ChipButtonAccent"),
                ToolTip = "Store the script" + (others.Count > 0 ? "s in its folder" : "") + " in this lab's folder, with a hash to compare on the server. Keep a copy again after an update to refresh it. It does not put the file on a lab server, and Foundry does not run it."
            };
            AutomationProperties.SetAutomationId(copy, "CopyScript-" + moduleId);
            copy.Click += CopyScript_Click;
            actions.Children.Add(copy);
            var open = new Button
            {
                Content = "Open folder",
                Tag = moduleId,
                Style = Chip("ChipButtonAccent"),
                ToolTip = "Open this step's folder in the lab, where its kept copy, imported files and outputs are. If no copy is kept yet, Foundry keeps one first."
            };
            AutomationProperties.SetAutomationId(open, "OpenScript-" + moduleId);
            open.Click += OpenScript_Click;
            actions.Children.Add(open);
            if (observes)
            {
                if (rowRoles.Count == 0)
                {
                    var import = new Button { Content = "Import observation", Tag = moduleId, Style = Chip("ChipButtonAccent") };
                    AutomationProperties.SetAutomationId(import, "ImportObservation-" + moduleId);
                    import.Click += ImportObservation_Click;
                    actions.Children.Add(import);
                }

                if (!guided)
                    actions.Children.Add(SampleButton(moduleId));
            }

            JourneyHost.Children.Add(actions);
            // "In place" replaced this skip. A lab that already used it keeps it, so it can be turned off.
            if (moduleId == ObservationStore.DirectoryCheckModule && ObservationStore.CheckAssumed(_project))
            {
                JourneyHost.Children.Add(SkipCollectionBox(
                    "SkipDirectoryCheck",
                    ObservationStore.QuestionCheckAssumed,
                    "Skip the check and assume the domain matches the target",
                    "Use this when you cannot get the JSON back yet and still want to see the rest of the lab. Nothing is observed. A file you import later is still checked, and a failing check still stops this step."));
            }
            if (scriptScroller is not null)
                JourneyHost.Children.Add(scriptScroller);
            if (others.Count > 0)
            {
                JourneyHost.Children.Add(new TextBlock
                {
                    Text = "This step also uses " + string.Join(" and ", others) + ". Open the folder to read " + (others.Count == 1 ? "it" : "them") + ".",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }

            var copied = _project.ScriptArtifacts.Where(item => item.ModuleId == moduleId && item.SupersededAt is null).ToList();
            if (copied.Count > 0)
            {
                var hashes = new TextBox
                {
                    Text = "Kept in this lab's folder. Foundry did not run them. Before you run a copy on a server, compare it with Get-FileHash <file> -Algorithm SHA256:"
                        + Environment.NewLine
                        + string.Join(Environment.NewLine, copied.Select(item => "  " + item.RelativePath + "  " + (item.Sha256 ?? "(copied before hashes were recorded; keep a new copy)"))),
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                AutomationProperties.SetAutomationId(hashes, "ScriptHashes-" + moduleId);
                JourneyHost.Children.Add(hashes);
            }

            var hint = CommandHint(moduleId);
            if (hint is not null)
            {
                var hintBlock = new TextBlock
                {
                    Text = hint,
                    TextWrapping = TextWrapping.Wrap,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                AutomationProperties.SetAutomationId(hintBlock, "CommandHint-" + moduleId);
                JourneyHost.Children.Add(hintBlock);
            }

            var observed = _project.Observations.Where(item => item.ModuleId == moduleId && ObservationStore.IsCurrent(item)).ToList();
            if (guided)
            {
                // The guide card lists them instead.
            }
            else
            {
                if (moduleId == ObservationStore.ReadinessModule)
                    RenderObservationTable(observed);
                else if (observed.Count > 0)
                {
                    JourneyHost.Children.Add(new TextBlock
                    {
                        Text = string.Join(Environment.NewLine, observed.Select(item =>
                            "Observation kept at " + item.RelativePath
                            + ", status " + (item.Status ?? "not evaluated")
                            + (item.Synthetic ? ", synthetic" : "")
                            + (string.IsNullOrWhiteSpace(item.TargetDomain) ? "" : ", target " + item.TargetDomain) + ".")),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 8)
                    });
                }

                RenderObservationAssessment(observed);
            }

            if (scriptText is not null)
            {
                var howTo = ScriptHowTo.Extract(scriptText);
                var tailored = DesignCommands(moduleId);
                // The commands for this design come first. The script's generic example lines give way to them.
                if (tailored is not null || howTo is not null)
                    JourneyHost.Children.Add(PasteWarning.Create(new Thickness(0, 0, 0, 10)));
                if (tailored is not null)
                    JourneyHost.Children.Add(tailored.Value.Card);
                if (howTo is not null)
                    RenderHowTo(howTo, tailored is null ? null : command => command.Contains(tailored.Value.GenericMarker, StringComparison.Ordinal));
            }

            if (guided)
            {
                var manual = JourneyHost.Children.Cast<UIElement>().Skip(manualStart).ToList();
                foreach (var element in manual)
                    JourneyHost.Children.Remove(element);
                if (genericGuided)
                {
                    JourneyHost.Children.Add(ScriptStepGuideCard(planned, plan, isLocked));
                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What the guide does, as separate steps: read or keep a copy of the script, check its hash, and copy the tailored commands for your design.",
                        manual));
                }
                else if (caGuided)
                {
                    JourneyHost.Children.Add(CaCard(moduleId));
                    if (CaPreflight.Problem(_project, moduleId) == null)
                        JourneyHost.Children.Add(ManualSection(
                            moduleId,
                            "Manual steps, commands and the script",
                            "Read the script, check its hash and copy the lines for your design.",
                            manual));
                }
                else if (forestGuided)
                {
                    JourneyHost.Children.Add(DirectoryCard(moduleId));
                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What the guide does, as separate steps: read or keep a copy of the script, check its hash, save lab-directory.target.json, and copy the promotion command.",
                        manual));
                }
                else if (joinGuided)
                {
                    JourneyHost.Children.Add(JoinCard());
                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What Join does, as separate steps: read or keep a copy of the script, check its hash, and copy each server's line.",
                        manual));
                }
                else if (vmwareGuided)
                {
                    AddDataDriveNotice();
                    JourneyHost.Children.Add(EnvironmentPrepCard(forHyperV: false));
                    JourneyHost.Children.Add(VmwareHostCard());
                    JourneyHost.Children.Add(ConfirmCard());
                    JourneyHost.Children.Add(BuildCard(vmware: true));
                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What Build does, as separate steps: read or keep a copy of the script, check its hash, clone several VMs in one line, and address each one.",
                        manual));
                }
                else if (vmGuided)
                {
                    AddDataDriveNotice();
                    JourneyHost.Children.Add(EnvironmentPrepCard(forHyperV: true));
                    JourneyHost.Children.Add(HostCard());
                    JourneyHost.Children.Add(ConfirmCard());
                    JourneyHost.Children.Add(BuildCard());
                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What Build does, as separate steps: read or keep a copy of the script, check its hash, build several VMs in one line, and address each one.",
                        manual));
                }
                else
                {
                    if (!LabEnvironment.IsVirtualized(LabEnvironment.Hosting(_project)))
                    {
                        AddDataDriveNotice();
                        // Servers that already run need no install media or templates. The readiness file reports their updates.
                        if (LabHave.Machines(DesignAnswers.Latest(_project.Answers)) != LabHave.Running)
                            JourneyHost.Children.Add(EnvironmentPrepCard(forHyperV: false));
                    }
                    JourneyHost.Children.Add(ReadinessGuideCard(observed, rowRoles));
                    var extra = observed.Where(item => item.Role is null || !rowRoles.Contains(item.Role)).ToList();
                    if (extra.Count > 0)
                    {
                        JourneyHost.Children.Add(new TextBlock
                        {
                            Text = "Also imported, for a role this design does not have: " + string.Join(", ", extra.Select(ObservationStore.Describe)) + ".",
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 0, 0, 4)
                        });
                        RenderObservationAssessment(extra);
                    }

                    JourneyHost.Children.Add(ManualSection(
                        moduleId,
                        "Manual steps, commands and the script",
                        "What Collect does, as separate steps: read or keep a copy of the script, check its hash, and copy each server's command.",
                        manual));
                }
            }
        }

        if (isLocked && JourneyHost.Children.Count > lockedContentStart)
        {
            var lockedItems = JourneyHost.Children.Cast<UIElement>().Skip(lockedContentStart).ToList();
            foreach (var element in lockedItems)
                JourneyHost.Children.Remove(element);

            var lockedStack = new StackPanel();
            foreach (var element in lockedItems)
                lockedStack.Children.Add(element);

            ApplyLockedReadOnly(lockedStack);
            if (sealedView)
            {
                JourneyHost.Children.Add(SealedFrame(lockedStack));
                return;
            }

            var lockedFrame = new Border
            {
                Background = Freeze("#F1F5F9"),
                BorderBrush = Freeze("#CBD5E1"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 14, 14, 6),
                Margin = new Thickness(0, 0, 0, 12),
                Opacity = 0.72,
                Child = lockedStack
            };
            AutomationProperties.SetAutomationId(lockedFrame, "LockedStepContent");
            JourneyHost.Children.Add(lockedFrame);
        }

        // In a ceremony the seal comes last, after everything the step asks for, and opens its own dialog.
        if (!isLocked && planned.Availability == ModuleAvailability.Active && SealsThroughDialog(planned))
            JourneyHost.Children.Add(SealCallout(planned.Module.Id, step.RailTitle ?? step.Title));
    }

    private Border LockedStepBanner(string detail)
    {
        var icon = new TextBlock
        {
            Text = "\uE72E",
            FontFamily = IconFont,
            FontSize = 15,
            Foreground = Freeze("#475569"),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 10, 0)
        };
        var text = new StackPanel();
        // A border has no place in the accessibility tree, so the heading carries the id.
        var heading = new TextBlock
        {
            Text = "Locked \u2014 Read-only view",
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
            Foreground = Freeze("#334155")
        };
        AutomationProperties.SetAutomationId(heading, "LockedStepBanner");
        text.Children.Add(heading);
        text.Children.Add(new TextBlock
        {
            Text = detail,
            Foreground = Freeze("#475569"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0)
        });
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        var banner = new Border
        {
            Background = Freeze("#F1F5F9"),
            BorderBrush = Freeze("#CBD5E1"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 12),
            Child = row
        };
        return banner;
    }

    /// <summary>
    /// Renders a locked step read-only while keeping scrolling, expanders, script inspection, and read-only guide
    /// previews usable. Every editing, saving, importing, or recording control is disabled.
    /// </summary>
    private static void ApplyLockedReadOnly(DependencyObject root)
    {
        if (root is TextBox textBox)
        {
            textBox.IsReadOnly = true;
            return;
        }

        if (root is ComboBox or CheckBox or RadioButton)
        {
            ((Control)root).IsEnabled = false;
            return;
        }

        if (root is Button button)
        {
            var id = AutomationProperties.GetAutomationId(button) ?? "";
            var viewOnly = id == "ManualSteps"
                || id.StartsWith("ToggleScript-", StringComparison.Ordinal)
                || id.StartsWith("StepGuide-", StringComparison.Ordinal)
                || id.StartsWith("CodeSummary-", StringComparison.Ordinal)
                || id.StartsWith("Section-", StringComparison.Ordinal)
                || id is "PrintCloseout" or "BreakSeal" or "RemoveCeremonyKeys";
            if (!viewOnly)
                button.IsEnabled = false;
            return;
        }

        if (root is Border border && ReferenceEquals(border.Background, Brushes.White))
            border.Background = Freeze("#F8FAFC");

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject dep)
                ApplyLockedReadOnly(dep);
        }
    }

    /// <summary>The steps whose Manual steps section is open. It stays open across re-renders of that step.</summary>
    private readonly HashSet<string> _openManual = new(StringComparer.Ordinal);

    private Button SampleButton(string moduleId)
    {
        var sample = new Button { Content = "Import labeled sample", Tag = moduleId, Style = Chip("ChipButtonMuted") };
        sample.ToolTip = "A synthetic observation for trying the journey without a lab server. The lab and its report are then labeled synthetic.";
        AutomationProperties.SetAutomationId(sample, "ImportSample-" + moduleId);
        sample.Click += ImportSample_Click;
        return sample;
    }

    /// <summary>The readiness command for one server, as the guide and the manual rows show it.</summary>
    private string ReadinessCommand(LabMachine machine) =>
        ".\\Get-LabServerReadiness.ps1 -IntendedRole " + machine.ReadinessRole + " -OutputPath " + LabHost.PathArg(ReadinessOutputPath(machine.Name));

    /// <summary>One card: each server to read, its import state and findings, and Collect, which opens the guide for it.</summary>
    private static void AddCompletedGroup(Panel parent, StackPanel rows, string title, string id)
    {
        if (rows.Children.Count == 0) return;
        var group = new Expander
        {
            Header = title + " (" + rows.Children.Count + ")",
            Content = rows, Margin = new Thickness(0, 10, 0, 4)
        };
        AutomationProperties.SetAutomationId(group, id);
        parent.Children.Add(group);
    }

    private Border ReadinessGuideCard(IReadOnlyList<Observation> observed, IReadOnlySet<string> roles)
    {
        var plan = LabInventory.Plan(_project!);
        var machines = plan.ToRead;
        var stack = new StackPanel();
        var imported = machines.Count(machine => ObservationStore.ReadinessFor(observed, machine, plan.Machines) is not null);
        stack.Children.Add(new TextBlock { Text = "Collect readiness from each server", FontSize = 15, FontWeight = FontWeights.SemiBold });
        var assumed = ObservationStore.Assumed(_project!);
        var progress = new TextBlock
        {
            Text = assumed
                ? "Collection skipped. " + imported + " of " + machines.Count + " servers imported. The rest are assumed to match the design, and nothing was observed for them."
                : imported + " of " + machines.Count + " servers imported. Collect walks you through one server: put the script on it, run it, and import what it wrote. Foundry does not run anything on the server.",
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(progress, "ReadinessProgress");
        stack.Children.Add(progress);
        var completed = new StackPanel();

        foreach (var machine in machines)
        {
            var observation = ObservationStore.ReadinessFor(observed, machine, plan.Machines);
            var blockers = observation?.Blockers.Count ?? 0;
            var notes = observation?.Notes.Count ?? 0;
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Margin = new Thickness(2, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = observation is null ? StepBadge : blockers > 0 ? (Brush)FindResource("ErrorInk") : notes > 0 ? Freeze("#C9A227") : Teal,
                ToolTip = observation is null ? "Not imported" : blockers > 0 ? "Has a blocker" : notes > 0 ? "Imported, with notes" : "Imported, nothing to note"
            };
            var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(new System.Windows.Documents.Run(machine.Name) { FontWeight = FontWeights.SemiBold });
            name.Inlines.Add(new System.Windows.Documents.Run("  " + machine.Title) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
            var state = new TextBlock
            {
                Text = observation is null
                    ? "Not imported yet"
                    : "Imported from " + (observation.Host ?? "a server") + (observation.Synthetic ? " (synthetic)" : "")
                        + (blockers > 0 ? " · " + blockers + (blockers == 1 ? " blocker" : " blockers") : ""),
                Foreground = blockers > 0 ? (Brush)FindResource("ErrorInk") : (Brush)FindResource("Muted"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0),
                TextWrapping = TextWrapping.NoWrap
            };
            AutomationProperties.SetAutomationId(state, "ReadinessFor-" + machine.ReadinessRole);
            var collect = new Button
            {
                Content = observation is null ? "Collect" : "Collect again",
                Style = Chip(observation is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Put the script on " + machine.Name + ", run it, and import what it wrote."
            };
            AutomationProperties.SetAutomationId(collect, "ImportFor-" + machine.ReadinessRole);
            var target = machine;
            collect.Click += (_, _) => CollectReadiness(target, plan);

            var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(state, 3);
            Grid.SetColumn(collect, 4);
            row.Children.Add(dot);
            row.Children.Add(name);
            if (GuidePipeline(LabActivity.Collect, machine.Name) is { } pipeline)
            {
                pipeline.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(pipeline, 2);
                row.Children.Add(pipeline);
            }

            row.Children.Add(state);
            row.Children.Add(collect);

            var entry = new StackPanel();
            entry.Children.Add(row);
            if (observation is not null)
            {
                var attention = observation.Status is null
                    ? observation.Blockers.Prepend("Imported before Foundry evaluated observations. Collect again.")
                    : observation.Blockers;
                foreach (var blocker in attention)
                    entry.Children.Add(new TextBlock
                    {
                        Text = "Blocker · " + blocker, TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource("ErrorInk"), Margin = new Thickness(24, 0, 0, 4)
                    });
                if (notes > 0)
                {
                    var details = new StackPanel();
                    foreach (var note in observation.Notes)
                        details.Children.Add(Muted(note, 12));
                    var more = new Expander
                    {
                        Header = notes + (notes == 1 ? " note" : " notes"), Content = details,
                        Margin = new Thickness(22, 0, 0, 6)
                    };
                    AutomationProperties.SetAutomationId(more, "Findings-ReadinessFor-" + machine.ReadinessRole);
                    entry.Children.Add(more);
                }
            }

            var clear = observation is { Status: "ok", Synthetic: false } && blockers == 0
                && string.Equals(observation.Host, machine.Name, StringComparison.OrdinalIgnoreCase);
            (clear ? completed : stack).Children.Add(new Border
            {
                BorderBrush = CommandLine,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = entry
            });
        }

        AddCompletedGroup(stack, completed, "Imported without blockers", "ReadyMachines");
        AddHostReadiness(stack);
        stack.Children.Add(SkipCollectionBox(
            "SkipReadinessCollection",
            ObservationStore.QuestionAssumed,
            "Skip collection and assume these servers match the design",
            "Use this when you cannot get the JSON back yet and still want to see the rest of the lab. Nothing is observed. A file you import later is still checked, and a blocker still stops this step."));

        var footer = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(SampleButton(ObservationStore.ReadinessModule));
        stack.Children.Add(footer);
        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 8),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack
        };
        AutomationProperties.SetAutomationId(card, "ReadinessGuide");
        return card;
    }

    private bool _editingHost;

    private static Border GuideCard(UIElement child, string automationId)
    {
        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 12),
            Margin = new Thickness(0, 0, 0, 12),
            Child = child
        };
        AutomationProperties.SetAutomationId(card, automationId);
        return card;
    }

    private const string HostPathHint = "Enter paths on the VM host. Browse shows files on this computer.";

    /// <summary>The Hyper-V host's switch, templates and VM folder: a form until saved, then a summary with Change.</summary>
    private Border HostCard()
    {
        var plan = LabInventory.Plan(_project!);
        var saved = _project!.HyperVHost;
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "1. The Hyper-V host", FontSize = 15, FontWeight = FontWeights.SemiBold });

        if (saved is not null && !_editingHost)
        {
            var switchSummary = saved.SwitchMode == HyperVHost.CreateSwitch
                ? "Internal switch " + LabNetwork.SwitchName + ", created by the first Build" + (plan.Subnet is { } subnet ? "; the host gets " + subnet.HostAddress : "")
                : "Existing switch " + LabHost.Switch(saved);
            var readyToBuild = LabActivity.Confirmed(_project, plan);
            var details = new StackPanel();
            details.Children.Add(new TextBlock
            {
                Text = "Every Build command uses these settings. " + HostPathHint,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 2, 0, 10)
            });
            void Fact(string label, string value, string? hint = null, string? id = null)
            {
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("Muted") });
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
                text.Inlines.Add(new System.Windows.Documents.Run(value));
                if (hint is not null)
                    text.Inlines.Add(new System.Windows.Documents.Run("  " + hint) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
                if (id is not null)
                    AutomationProperties.SetAutomationId(text, id);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                details.Children.Add(grid);
            }

            Fact("Network", switchSummary, id: readyToBuild ? null : "HostSwitch");
            foreach (var group in LabMedia.Groups(plan))
            {
                var (label, template, id) = group.Id switch
                {
                    LabMedia.GroupDesktop => ("Jump server Desktop", saved.JumpTemplate ?? LabHost.Suggested(plan).JumpTemplate ?? "", "HostJumpTemplate"),
                    LabMedia.GroupClient => ("Windows 11", saved.ClientTemplate ?? "", "HostClientTemplate"),
                    _ => ("Server", saved.ServerTemplate, "HostServerTemplate")
                };
                if (LabHost.MediaOf(saved, group.Id) == LabMedia.Iso)
                {
                    var iso = LabHost.IsoOf(saved, group);
                    Fact(label + " ISO", iso, null, id);
                }
                else
                    Fact(label + " template", template, null, id);
            }
            Fact("VM folder", saved.VmRoot, null, "HostVmRoot");
            Fact("Each VM", saved.MemoryGb + " GB memory, " + saved.Processors + (saved.Processors == 1 ? " processor" : " processors")
                + (LabWorkspace.UseDataDisk(_project) ? ", " + LabWorkspace.DataDiskGb(saved) + " GB D:\\ data disk" : ""));
            Fact("Working directory", LabWorkspace.Folder(_project));
            if (LabHost.Uplink(plan, saved) is { } uplink)
                Fact("Second adapter", uplink);
            var change = new Button { Content = "Change host settings", Style = Chip("ChipButtonAccent"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetAutomationId(change, "HostChange");
            change.Click += (_, _) =>
            {
                _editingHost = true;
                ShowStep(_stepIndex);
            };
            details.Children.Add(change);

            if (readyToBuild)
            {
                var collapsedHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                collapsedHeader.Children.Add(new TextBlock
                {
                    Text = "\u2713 1. The Hyper-V host",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TealInk,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                var switchRun = new TextBlock
                {
                    Text = switchSummary + " · " + saved.VmRoot,
                    FontSize = 12,
                    Foreground = (Brush)FindResource("Muted"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                AutomationProperties.SetAutomationId(switchRun, "HostSwitch");
                collapsedHeader.Children.Add(switchRun);
                details.Margin = new Thickness(0, 8, 0, 0);
                var collapsed = new Expander { Header = collapsedHeader, Content = details, IsExpanded = false };
                AutomationProperties.SetAutomationId(collapsed, "HostCardCollapse");
                return GuideCard(collapsed, "HostCard");
            }

            stack.Children.Add(details);
            return GuideCard(stack, "HostCard");
        }

        var draft = saved is null ? LabHost.Suggested(plan) : new HyperVHost
        {
            SwitchMode = saved.SwitchMode,
            SwitchName = saved.SwitchName,
            EarlierNames = saved.EarlierNames,
            ServerTemplate = saved.ServerTemplate,
            JumpTemplate = saved.JumpTemplate ?? LabHost.Suggested(plan).JumpTemplate,
            ClientTemplate = saved.ClientTemplate,
            ServerMedia = saved.ServerMedia,
            JumpMedia = saved.JumpMedia,
            ClientMedia = saved.ClientMedia,
            ServerIso = saved.ServerIso,
            JumpIso = saved.JumpIso,
            ClientIso = saved.ClientIso,
            VmRoot = saved.VmRoot,
            MemoryGb = saved.MemoryGb,
            Processors = saved.Processors,
            UplinkSwitchName = saved.UplinkSwitchName,
            IncludeDataDisk = saved.IncludeDataDisk ?? LabWorkspace.UseDataDisk(_project),
            DataDiskGb = saved.DataDiskGb ?? LabWorkspace.DefaultDataDiskGb
        };
        stack.Children.Add(new TextBlock
        {
            Text = "Set the switch, media and VM folder once. " + HostPathHint,
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 2, 0, 12)
        });

        TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };
        TextBlock Hint(string? text) => new()
        {
            Text = text ?? "",
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
            Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible
        };
        TextBox Box(string id, string? value, string name)
        {
            var box = new TextBox { Text = value ?? "", Padding = new Thickness(4, 3, 4, 3) };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, name);
            return box;
        }

        // Network
        stack.Children.Add(Label("Network"));
        var create = new RadioButton { GroupName = "HostSwitch", IsChecked = draft.SwitchMode == HyperVHost.CreateSwitch, Margin = new Thickness(0, 2, 0, 4) };
        create.Content = new TextBlock
        {
            Text = "Create the internal switch " + LabNetwork.SwitchName + " (recommended). The VMs reach each other and the host"
                + (plan.Subnet is { } net ? " at " + net.HostAddress : "") + ", and nothing else.",
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(create, "HostSwitchCreate");
        var existing = new RadioButton { GroupName = "HostSwitch", IsChecked = draft.SwitchMode == HyperVHost.ExistingSwitch, Margin = new Thickness(0, 2, 0, 4) };
        existing.Content = new TextBlock { Text = "Use a switch this host already has:", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(existing, "HostSwitchExisting");
        var switchName = Box("HostSwitchName", draft.SwitchName, "Existing switch name");
        switchName.Margin = new Thickness(22, 0, 0, 0);
        switchName.MaxWidth = 360;
        switchName.HorizontalAlignment = HorizontalAlignment.Left;
        switchName.MinWidth = 240;
        void SyncSwitch() => switchName.IsEnabled = existing.IsChecked == true;
        create.Checked += (_, _) => SyncSwitch();
        existing.Checked += (_, _) => SyncSwitch();
        SyncSwitch();
        stack.Children.Add(create);
        stack.Children.Add(existing);
        stack.Children.Add(switchName);
        var switchHint = Hint("An internal or private switch keeps the lab isolated. An external switch connects the VMs to your network. Get-VMSwitch lists the host's switches.");
        switchHint.Margin = new Thickness(22, 2, 0, 0);
        stack.Children.Add(switchHint);

        // A path box with Browse and guidance for the host.
        TextBox PathRow(string label, string id, string? value, bool file, string help)
        {
            stack.Children.Add(Label(label));
            var box = Box(id, value, label);
            var browse = new Button { Content = "Browse…", Style = Chip("ChipButtonMuted"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.Add(browse);
            row.Children.Add(box);
            stack.Children.Add(row);
            stack.Children.Add(Hint(help));
            browse.Click += (_, _) =>
            {
                if (file)
                {
                    var dialog = new OpenFileDialog { Filter = "Virtual hard disk (*.vhdx)|*.vhdx", Title = label };
                    if (dialog.ShowDialog(this) == true)
                        box.Text = dialog.FileName;
                }
                else
                {
                    var dialog = new OpenFolderDialog { Title = label };
                    if (dialog.ShowDialog(this) == true)
                        box.Text = dialog.FolderName;
                }
            };
            return box;
        }

        // One row per machine group: a template VHDX (recommended) or an ISO to install from.
        stack.Children.Add(Label("Where each group of VMs comes from"));
        var mediaRows = new List<MediaRowState>();
        Action refreshMediaNote = () => { };
        foreach (var group in LabMedia.Groups(plan))
        {
            var (templateValue, templateHelp, legacyId) = group.Id switch
            {
                LabMedia.GroupDesktop => (draft.JumpTemplate ?? LabHost.Suggested(plan).JumpTemplate,
                    "A sysprepped Windows Server Desktop Experience VHDX for the Tier 0 PKI jump server (certsrv.msc, pkiview.msc, RSAT) while the other Tier 0 servers use Server Core.",
                    "HostJumpTemplate"),
                LabMedia.GroupClient => (draft.ClientTemplate ?? "D:\\Hyper-V\\Templates\\Win11.vhdx", "A sysprepped Windows 11 VHDX for the test client.", "HostClientTemplate"),
                _ => (draft.ServerTemplate,
                    "A sysprepped (generalized) " + group.Machines[0].Os + " VHDX. Keep it read-only. VMs copy it or share it, as the design chose.",
                    "HostServerTemplate")
            };
            var row = MediaRow(stack, "Host", group, LabHost.MediaOf(draft, group.Id), "template VHDX", templateValue,
                "Virtual hard disk (*.vhdx)|*.vhdx", templateHelp, LabHost.IsoOf(draft, group), changed: () => refreshMediaNote());
            // The template boxes keep the ids the UI checks have always used.
            AutomationProperties.SetAutomationId(row.TemplateBox, legacyId);
            mediaRows.Add(row);
        }

        var mediaNote = MediaNote(mediaRows);
        refreshMediaNote = mediaNote.Refresh;
        stack.Children.Add(mediaNote.Element);
        MediaRowState? MediaFor(string id) => mediaRows.FirstOrDefault(row => row.Group.Id == id);

        var vmRoot = PathRow("VM folder", "HostVmRoot", draft.VmRoot, false, "Each VM gets a folder here, with its disk and configuration. The build creates it when missing.");

        stack.Children.Add(Label("Each VM"));
        var sizes = new StackPanel { Orientation = Orientation.Horizontal };
        var memory = Box("HostMemory", draft.MemoryGb.ToString(System.Globalization.CultureInfo.InvariantCulture), "Memory in GB");
        memory.Width = 50;
        var processors = Box("HostProcessors", draft.Processors.ToString(System.Globalization.CultureInfo.InvariantCulture), "Processors");
        processors.Width = 50;
        sizes.Children.Add(memory);
        sizes.Children.Add(new TextBlock { Text = "GB memory", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 18, 0) });
        sizes.Children.Add(processors);
        sizes.Children.Add(new TextBlock { Text = "processors", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        stack.Children.Add(sizes);
        stack.Children.Add(Hint("4 GB and 2 processors suit every lab server. A domain controller or CA rarely needs more."));

        // Only a lab that already has the data disk shows it. New labs keep everything on C:.
        var hasDataDisk = plan.DataDisk || draft.IncludeDataDisk == true;
        var dataDiskRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var includeDataDisk = new CheckBox
        {
            Content = "Attach D:\\ data disk",
            IsChecked = draft.IncludeDataDisk ?? LabWorkspace.UseDataDisk(_project),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        AutomationProperties.SetAutomationId(includeDataDisk, "HostIncludeDataDisk");
        var dataDiskGb = Box("HostDataDiskGb", (draft.DataDiskGb ?? LabWorkspace.DefaultDataDiskGb).ToString(System.Globalization.CultureInfo.InvariantCulture), "Data disk GB");
        dataDiskGb.Width = 50;
        dataDiskGb.IsEnabled = includeDataDisk.IsChecked == true;
        includeDataDisk.Checked += (_, _) => dataDiskGb.IsEnabled = true;
        includeDataDisk.Unchecked += (_, _) => dataDiskGb.IsEnabled = false;
        dataDiskRow.Children.Add(includeDataDisk);
        dataDiskRow.Children.Add(dataDiskGb);
        dataDiskRow.Children.Add(new TextBlock { Text = "GB dynamic VHDX (working directory: " + LabWorkspace.Folder(_project) + ")", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        if (hasDataDisk)
        {
            stack.Children.Add(dataDiskRow);
            stack.Children.Add(Hint("Keeps scripts, updates, ceremony transcripts, and backups on D:\\ instead of C:\\. Change the working directory under Machines > More options."));
        }

        TextBox? uplinkBox = null;
        if (plan.UplinkSwitch == LabNetwork.ExternalSwitchPlaceholder)
        {
            stack.Children.Add(Label("External switch for the second adapter"));
            uplinkBox = Box("HostUplinkSwitch", draft.UplinkSwitchName, "External switch name");
            uplinkBox.MaxWidth = 360;
            uplinkBox.HorizontalAlignment = HorizontalAlignment.Left;
            uplinkBox.MinWidth = 240;
            stack.Children.Add(uplinkBox);
            stack.Children.Add(Hint("The design gives servers a second adapter on your external switch. Type its name as Get-VMSwitch shows it."));
        }

        var error = new TextBlock { Style = (Style)FindResource("ErrorText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        AutomationProperties.SetAutomationId(error, "HostError");
        stack.Children.Add(error);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        var save = new Button { Content = "Save host settings", Style = Chip("ChipButtonPrimary") };
        AutomationProperties.SetAutomationId(save, "HostSave");
        save.Click += (_, _) =>
        {
            var host = new HyperVHost
            {
                SwitchMode = existing.IsChecked == true ? HyperVHost.ExistingSwitch : HyperVHost.CreateSwitch,
                SwitchName = switchName.Text,
                EarlierNames = draft.EarlierNames ?? false,
                ServerTemplate = MediaFor(LabMedia.GroupServers)?.TemplateBox.Text ?? draft.ServerTemplate,
                JumpTemplate = MediaFor(LabMedia.GroupDesktop)?.TemplateBox.Text,
                ClientTemplate = MediaFor(LabMedia.GroupClient)?.TemplateBox.Text,
                ServerMedia = MediaFor(LabMedia.GroupServers)?.Media,
                JumpMedia = MediaFor(LabMedia.GroupDesktop)?.Media,
                ClientMedia = MediaFor(LabMedia.GroupClient)?.Media,
                ServerIso = MediaFor(LabMedia.GroupServers)?.IsoBox.Text,
                JumpIso = MediaFor(LabMedia.GroupDesktop)?.IsoBox.Text,
                ClientIso = MediaFor(LabMedia.GroupClient)?.IsoBox.Text,
                VmRoot = vmRoot.Text,
                MemoryGb = int.TryParse(memory.Text.Trim(), out var gb) ? gb : 0,
                Processors = int.TryParse(processors.Text.Trim(), out var count) ? count : 0,
                UplinkSwitchName = uplinkBox?.Text ?? draft.UplinkSwitchName,
                IncludeDataDisk = hasDataDisk ? includeDataDisk.IsChecked == true : draft.IncludeDataDisk,
                DataDiskGb = int.TryParse(dataDiskGb.Text.Trim(), out var dgb) ? dgb : LabWorkspace.DefaultDataDiskGb
            };
            var problems = LabHost.Check(host, plan);
            if (problems.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, problems);
                return;
            }

            LabHost.Normalize(host);
            _project!.HyperVHost = host;
            _editingHost = false;
            SaveProject();
            ShowSaved("Saved the host settings", "Every Build command uses them.");
            ShowStep(_stepIndex);
        };
        buttons.Children.Add(save);
        if (saved is not null)
        {
            var cancel = new Button { Content = "Cancel", Style = Chip("ChipButtonMuted") };
            cancel.Click += (_, _) =>
            {
                _editingHost = false;
                ShowStep(_stepIndex);
            };
            buttons.Children.Add(cancel);
        }

        stack.Children.Add(buttons);
        return GuideCard(stack, "HostCard");
    }

    private static string ReadOnlyTemplate(string template) =>
        "$template = " + LabHost.Quote(template) + Environment.NewLine + "Set-ItemProperty -LiteralPath $template -Name IsReadOnly -Value $true";

    /// <summary>
    /// Asks the person to settle the inventory's names and addresses before the first VM, since a built VM keeps its
    /// name. A later rename or address change asks again.
    /// </summary>
    private Border ConfirmCard(bool numbered = true)
    {
        var plan = LabInventory.Plan(_project!);
        var confirmation = _project!.InventoryConfirmed;
        var confirmed = LabActivity.Confirmed(_project, plan);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = (numbered ? "2. " : "") + "Confirm names and addresses", FontSize = 15, FontWeight = FontWeights.SemiBold });
        if (!confirmed)
        {
            var warnText = new TextBlock
            {
                Text = confirmation is null
                    ? "Before you build, rename servers and change static IPs as you need. A VM keeps its name once it is built."
                    : "A name or address changed since you confirmed them. Check them again before the next build.",
                Foreground = (Brush)FindResource("BannerInk"),
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetAutomationId(warnText, "ConfirmWarning");
            var warn = new Border
            {
                Background = (Brush)FindResource("Banner"),
                BorderBrush = Freeze("#E8D9A8"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 6, 0, 10),
                Child = warnText
            };
            stack.Children.Add(warn);
        }
        else
        {
            var when = new TextBlock
            {
                Text = "Confirmed " + ProjectOverviews.When(confirmation!.At, DateTimeOffset.Now) + ". A rename or address change asks you to confirm again.",
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 2, 0, 10)
            };
            AutomationProperties.SetAutomationId(when, "ConfirmState");
            stack.Children.Add(when);
        }

        var list = new WrapPanel();
        foreach (var machine in plan.ToBuild)
        {
            var chip = new Border
            {
                Background = Freeze("#F6F8FA"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 6)
            };
            var text = new TextBlock();
            text.Inlines.Add(new System.Windows.Documents.Run(machine.Name) { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new System.Windows.Documents.Run("  " + (machine.Offline ? "offline" : machine.KnownAddress ?? (plan.OwnNetwork ? "address from your network" : "no address"))) { Foreground = (Brush)FindResource("Muted") });
            chip.Child = text;
            list.Children.Add(chip);
        }

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (!confirmed)
        {
            var confirm = new Button { Content = "These names and addresses are right", Style = Chip("ChipButtonPrimary") };
            AutomationProperties.SetAutomationId(confirm, "ConfirmInventory");
            confirm.Click += (_, _) =>
            {
                LabActivity.Confirm(_project!, LabInventory.Plan(_project!), DateTimeOffset.Now);
                SaveProject();
                ShowSaved("Confirmed the names and addresses", "The inventory is saved.");
                ShowStep(_stepIndex);
            };
            buttons.Children.Add(confirm);
        }

        void Open(string label, string id, InventoryEdit edit)
        {
            var button = new Button { Content = label, Style = Chip("ChipButtonAccent") };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) =>
            {
                _sidePaneChosen = true;
                _sidePaneOpen = true;
                ApplySidePaneState();
                _inventoryEdit = edit;
                RenderSidePane(_sidePaneAnswers);
            };
            buttons.Children.Add(button);
        }

        if (LabNames.AnyNameOpen(_project, plan))
            Open("Rename servers", "ConfirmRename", InventoryEdit.Names);
        if (LabNames.AnyAddressOpen(_project, plan))
            Open("Change static IPs", "ConfirmChangeIps", InventoryEdit.Addresses);

        if (confirmed && !_editingHost && !_editingVmwareHost)
        {
            var body = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(new TextBlock
            {
                Text = "Confirmed " + ProjectOverviews.When(confirmation!.At, DateTimeOffset.Now) + ". A rename or address change asks you to confirm again.",
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 0, 0, 8)
            });
            body.Children.Add(list);
            body.Children.Add(buttons);
            var collapsedHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            collapsedHeader.Children.Add(new TextBlock
            {
                Text = "\u2713 2. Confirm names and addresses",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = TealInk,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            var stateText = new TextBlock
            {
                Text = "Confirmed " + ProjectOverviews.When(confirmation.At, DateTimeOffset.Now) + " · " + plan.ToBuild.Count + " VMs",
                FontSize = 12,
                Foreground = (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetAutomationId(stateText, "ConfirmState");
            collapsedHeader.Children.Add(stateText);
            var collapsed = new Expander { Header = collapsedHeader, Content = body, IsExpanded = false };
            AutomationProperties.SetAutomationId(collapsed, "ConfirmCardCollapse");
            return GuideCard(collapsed, "ConfirmCard");
        }

        stack.Children.Add(list);
        stack.Children.Add(buttons);
        return GuideCard(stack, "ConfirmCard");
    }

    /// <summary>The short names of a guide's pages, in order, for the pipeline on a row.</summary>
    private static readonly IReadOnlyDictionary<string, (string Step, string Short)[]> GuidePages = new Dictionary<string, (string, string)[]>
    {
        [LabActivity.Build] = [("Prepare the host", "Host"), ("Create the VM", "Create"), ("Set it up", "Set up")],
        [LabActivity.Collect] = [("Put the script on it", "Script"), ("Run it", "Run"), ("Import", "Import")],
        [LabActivity.Forest] = [("Put the script and target on it", "Script"), ("Promote the DC", "Promote"), ("Restart and verify", "Verify")],
        [LabActivity.Guide] = [("Put the script on it", "Script"), ("Run it", "Run"), ("Verify", "Verify")],
        [LabActivity.Join] = [("Put the script on it", "Script"), ("Join the domain", "Join"), ("Restart and check", "Check")],
        [LabActivity.Install] = [("Put the script on it", "Script"), ("Install the CA", "Install"), ("Check it", "Check")],
        [LabActivity.Subordinate] =
        [
            ("Put the script on it", "Script"), ("Write the request", "Request"), ("Issue it on the root", "Issue"),
            ("Install and start", "Install"), ("Check it", "Check")
        ]
    };

    /// <summary>
    /// The last guide for a machine as a small numbered pipeline: each page done (a check), skipped (a dash), stopped at
    /// (an amber !), or not reached (its number). Null before the first guide.
    /// </summary>
    private FrameworkElement? GuidePipeline(string activity, string subject, (string Step, string Short)[]? buildPages = null)
    {
        var run = LabActivity.LatestRun(_project!, activity, subject);
        if (run.Count == 0)
            return null;
        var ending = run.LastOrDefault(entry => entry.Step.Length == 0)?.Outcome;
        var pages = buildPages ?? GuidePages[activity];
        var states = pages.Select(page =>
        {
            var marked = run.LastOrDefault(entry => entry.Step == page.Step)?.Outcome;
            if (marked is null && page.Step == "Import" && ending == "imported")
                marked = "done";
            if (marked is null && ending is "already-built" or "already-promoted" or "already-joined" or "already-installed" or "already-done")
                marked = "skipped";
            return marked;
        }).ToList();
        if (states.All(state => state is null))
            return null;

        var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var index = 0; index < pages.Length; index++)
        {
            var state = states[index];
            if (index > 0)
                strip.Children.Add(new Border { Width = 10, Height = 1, Background = CommandLine, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
            var fill = state switch
            {
                "done" => Teal,
                "stopped" => Freeze("#B26B00"),
                _ => Freeze("#E6EAEE")
            };
            var badge = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = fill,
                Margin = new Thickness(0, 0, 4, 0),
                Child = new TextBlock
                {
                    Text = state switch { "done" => "\u2713", "skipped" => "\u2013", "stopped" => "!", _ => (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    Foreground = state is "done" or "stopped" ? Brushes.White : (Brush)FindResource("Muted"),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var label = new TextBlock
            {
                Text = pages[index].Short,
                FontSize = 11.5,
                Foreground = state == "stopped" ? (Brush)FindResource("BannerInk") : (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var meaning = state switch { "done" => "done", "skipped" => "skipped", "stopped" => "stopped here", _ => "not reached" };
            AutomationProperties.SetAutomationId(label, "Pipeline-" + subject + "-" + (index + 1));
            AutomationProperties.SetName(label, pages[index].Short + ": " + meaning);
            var chip = new StackPanel { Orientation = Orientation.Horizontal, ToolTip = pages[index].Step + ": " + meaning };
            chip.Children.Add(badge);
            chip.Children.Add(label);
            strip.Children.Add(chip);
        }

        var opened = run.FirstOrDefault()?.At ?? _project!.Activity.LastOrDefault(entry => entry.Activity == activity && entry.Subject == subject && entry.Outcome == "opened")?.At;
        strip.ToolTip = "The last guide" + (opened is { } at ? ", " + ProjectOverviews.When(at, DateTimeOffset.Now) : "") + ". Foundry records what you marked; it ran nothing.";
        return strip;
    }

    /// <summary>Notes the guide's opening, each page's outcome, and how it ended, in the project's activity.</summary>
    private void LogGuide(string activity, string subject, ImportObservationWindow window, DateTimeOffset opened)
    {
        // The step the guide was opened from, so its notes thread shows what the guide did.
        var step = _steps.Count > 0 ? _steps[_stepIndex].ModuleId : null;
        LabActivity.Add(_project!, opened, activity, subject, "", "opened", moduleId: step);
        var now = DateTimeOffset.Now;
        foreach (var (page, outcome) in window.Outcomes)
            LabActivity.Add(_project!, now, activity, subject, page, outcome, moduleId: step);
        var ending = window.Ending switch
        {
            GuideEnding.Finished => activity switch
            {
                LabActivity.Build => "built",
                LabActivity.Forest => "promoted",
                LabActivity.Guide => "done",
                "prepare" => "reviewed",
                LabActivity.Join => "joined",
                LabActivity.Install or LabActivity.Subordinate => "installed",
                _ => "imported"
            },
            GuideEnding.AlreadyDone => activity switch
            {
                LabActivity.Forest => "already-promoted",
                LabActivity.Guide => "already-done",
                LabActivity.Join => "already-joined",
                LabActivity.Install or LabActivity.Subordinate => "already-installed",
                _ => "already-built"
            },
            GuideEnding.Stopped => "stopped",
            _ => "cancelled"
        };
        LabActivity.Add(_project!, now, activity, subject, "", ending, moduleId: step);
        OfferIssue(window, opened);
    }

    /// <summary>Each machine to build, whether it is marked built, and Build, which opens the guide for it.</summary>
    private Border BuildCard(bool vmware = false)
    {
        var project = _project!;
        var plan = LabInventory.Plan(project);
        // VMware keeps its host settings in the design answers; they are ready once they pass the check.
        var settings = vmware ? VmwareSettingsNow(plan) : null;
        var hostReady = settings != null
            ? LabVmware.Check(settings, plan).Count == 0 && !_editingVmwareHost
            : project.HyperVHost is not null && !_editingHost;
        var machines = plan.ToBuild;
        var built = machines.Count(machine => LabHost.IsBuilt(project, machine.Key));
        var stack = new StackPanel();
        var confirmed = LabActivity.Confirmed(project, plan);
        stack.Children.Add(new TextBlock { Text = "3. Build each VM", FontSize = 15, FontWeight = FontWeights.SemiBold });
        var progress = new TextBlock
        {
            Text = built + " of " + machines.Count + " built. Open Build for the next machine.",
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(progress, "BuildProgress");
        stack.Children.Add(progress);
        var completed = new StackPanel();

        foreach (var machine in machines)
        {
            var mark = LabHost.Built(project, machine.Key);
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Margin = new Thickness(2, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = mark is null ? StepBadge : Teal,
                ToolTip = mark is null ? "Not built" : "Built"
            };
            var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(new System.Windows.Documents.Run(machine.Name) { FontWeight = FontWeights.SemiBold });
            name.Inlines.Add(new System.Windows.Documents.Run("  " + machine.Title) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
            name.Inlines.Add(new System.Windows.Documents.Run(
                "  · " + (machine.Offline ? "not connected" : machine.KnownAddress ?? (plan.OwnNetwork ? "address from your network" : "no address")) + (machine.Uplink ? " + uplink" : "") + (machine.NeedsTpm ? " · vTPM" : ""))
            { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
            var state = new TextBlock
            {
                Text = mark is null ? "Not built" : "Built " + ProjectOverviews.When(mark.BuiltAt, DateTimeOffset.Now),
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0),
                TextWrapping = TextWrapping.NoWrap
            };
            AutomationProperties.SetAutomationId(state, "BuildState-" + machine.Key);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var target = machine;
            var open = new Button
            {
                Content = mark is null ? "Build" : "Guide",
                Style = Chip(mark is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
                Margin = new Thickness(0),
                IsEnabled = hostReady && (confirmed || mark is not null),
                ToolTip = !hostReady ? "Save the host settings first."
                    : !confirmed && mark is null ? "Confirm the names and addresses first."
                    : vmware && machine.IsClient ? "Create " + machine.Name + " in Workstation, install Windows and configure the guest."
                    : "Check the host, create " + machine.Name + ", and set it up."
            };
            AutomationProperties.SetAutomationId(open, "BuildFor-" + machine.Key);
            open.Click += (_, _) =>
            {
                if (vmware)
                    VmwareBuildMachine(target, plan);
                else
                    BuildMachine(target, plan);
            };
            buttons.Children.Add(open);
            if (mark is not null)
            {
                var undo = new Button { Content = "Not built", Style = Chip("ChipButtonMuted"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Clear the mark, for example after you delete the VM. Its name can then change." };
                AutomationProperties.SetAutomationId(undo, "UnbuildFor-" + machine.Key);
                undo.Click += (_, _) =>
                {
                    LabHost.Unmark(project, target.Key);
                    SaveProject();
                    StatusText.Text = target.Name + " is no longer marked built.";
                    ShowStep(_stepIndex);
                };
                buttons.Children.Add(undo);
            }

            var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(state, 3);
            Grid.SetColumn(buttons, 4);
            row.Children.Add(dot);
            row.Children.Add(name);
            var pages = settings == null ? null : VmwareBuildPages(machine, LabVmware.IsoFor(settings, machine, plan) != null);
            if (GuidePipeline(LabActivity.Build, machine.Name, pages) is { } pipeline)
            {
                pipeline.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(pipeline, 2);
                row.Children.Add(pipeline);
            }

            row.Children.Add(state);
            row.Children.Add(buttons);
            var entry = new StackPanel();
            entry.Children.Add(row);
            (mark is null ? stack : completed).Children.Add(new Border { BorderBrush = CommandLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = entry });
        }

        AddCompletedGroup(stack, completed, "Built machines", "BuiltMachines");
        if (!hostReady || !confirmed)
        {
            stack.Children.Add(new TextBlock
            {
                Text = !hostReady ? "Save the host settings above to turn on Build." : "Confirm the names and addresses above to turn on Build.",
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        return GuideCard(stack, "BuildCard");
    }

    /// <summary>
    /// The guide for one VM: check the host and save the script there, create the VM, then finish Windows setup and
    /// name and address it. The last page marks it built. Foundry runs none of it.
    /// </summary>
    /// <summary>Each server that joins the domain, whether it is marked joined, and Join, which opens the guide for it.</summary>
    private Border JoinCard()
    {
        var plan = LabInventory.Plan(_project!);
        var machines = LabJoin.ToJoin(plan);
        var domain = DirectoryTarget.Domain(_project!) ?? "the lab domain";
        var joined = machines.Count(machine => LabJoin.Joined(_project!, machine.Key) is not null || LabJoin.Observed(_project!, machine) is not null);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Join each server to " + domain, FontSize = 15, FontWeight = FontWeights.SemiBold });
        var progress = new TextBlock
        {
            Text = joined + " of " + machines.Count + " joined. The domain exists now, so the member servers and the client can join it, one at a time. "
                + (LabSetup.Existing(DesignAnswers.Latest(_project!.Answers)) ? "The domain has its own domain controller" : "The domain controller made the forest") + (plan.ToBuild.Any(machine => machine.Offline) ? ", and an offline CA stays in a workgroup." : "."),
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(progress, "JoinProgress");
        stack.Children.Add(progress);
        if (joined < machines.Count)
            stack.Children.Add(JoinAccountRow());
        var completed = new StackPanel();

        foreach (var machine in machines)
        {
            // A mark is the person's word. A readiness file that shows the server in the domain is as good.
            var observed = LabJoin.Observed(_project!, machine);
            var mark = LabJoin.Joined(_project!, machine.Key);
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Margin = new Thickness(2, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = mark is null && observed is null ? StepBadge : Teal,
                ToolTip = mark is null && observed is null ? "Not joined" : "Joined"
            };
            var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            name.Inlines.Add(new System.Windows.Documents.Run(machine.Name) { FontWeight = FontWeights.SemiBold });
            name.Inlines.Add(new System.Windows.Documents.Run("  " + machine.Title) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
            var state = new TextBlock
            {
                Text = mark is null ? observed is null ? "Not joined" : "Joined, as its readiness file shows" : "Joined " + ProjectOverviews.When(mark.JoinedAt, DateTimeOffset.Now),
                Foreground = (Brush)FindResource("Muted"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0),
                TextWrapping = TextWrapping.NoWrap
            };
            AutomationProperties.SetAutomationId(state, "JoinState-" + machine.Key);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var target = machine;
            var open = new Button
            {
                Content = mark is null && observed is null ? "Join" : "Guide",
                Style = Chip(mark is null && observed is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
                Margin = new Thickness(0),
                ToolTip = "Put the script on " + machine.Name + ", join it to " + domain + ", restart it, and check."
            };
            AutomationProperties.SetAutomationId(open, "JoinFor-" + machine.Key);
            open.Click += (_, _) => JoinMachine(target, plan);
            buttons.Children.Add(open);
            if (mark is null && observed is null)
            {
                var already = new Button { Content = "Already joined", Style = Chip("ChipButtonMuted"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "You joined " + machine.Name + " to " + domain + " another way, such as your own build process." };
                AutomationProperties.SetAutomationId(already, "AlreadyJoinedFor-" + machine.Key);
                already.Click += (_, _) =>
                {
                    LabJoin.MarkJoined(_project!, target, DirectoryTarget.Domain(_project!) ?? domain, DateTimeOffset.Now);
                    SaveProject();
                    StatusText.Text = target.Name + " is marked joined.";
                    ShowStep(_stepIndex);
                };
                buttons.Children.Add(already);
            }

            if (mark is not null)
            {
                var undo = new Button { Content = "Not joined", Style = Chip("ChipButtonMuted"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Clear the mark, for example after you remove it from the domain." };
                AutomationProperties.SetAutomationId(undo, "UnjoinFor-" + machine.Key);
                undo.Click += (_, _) =>
                {
                    LabJoin.Unmark(_project!, target.Key);
                    SaveProject();
                    StatusText.Text = target.Name + " is no longer marked joined.";
                    ShowStep(_stepIndex);
                };
                buttons.Children.Add(undo);
            }

            var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(state, 3);
            Grid.SetColumn(buttons, 4);
            row.Children.Add(dot);
            row.Children.Add(name);
            if (GuidePipeline(LabActivity.Join, machine.Name) is { } pipeline)
            {
                pipeline.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(pipeline, 2);
                row.Children.Add(pipeline);
            }

            row.Children.Add(state);
            row.Children.Add(buttons);
            (mark is null && observed is null ? stack : completed).Children.Add(new Border { BorderBrush = CommandLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
        }

        AddCompletedGroup(stack, completed, "Joined machines", "JoinedMachines");
        return GuideCard(stack, "JoinGuide");
    }

    /// <summary>
    /// A three-page guide for one server: put the join script on it, run it, then restart and check. The last page
    /// marks it joined.
    /// </summary>
    private void JoinMachine(LabMachine machine, LabInventoryPlan plan)
    {
        if (_project is null)
            return;
        var module = _workspace.Journeys.Modules.First(item => item.Id == LabJoin.Module);
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The join script is missing from this build.";
            return;
        }

        var domain = DirectoryTarget.Domain(_project) ?? "the lab domain";
        var folder = LabWorkspace.Folder(_project);
        var hyperV = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv";
        var first = new List<GuideCommand>();
        if (hyperV)
        {
            var console = "vmconnect.exe localhost " + machine.Name;
            first.Add(new GuideCommand(GuideActions.Console(machine), "On the Hyper-V host: open its console", console, console,
                "Sign in as the local Administrator. Turn on View > Enhanced session so a paste reaches the VM; otherwise use " + LabHost.TypedPaste));
        }

        first.Add(SaveScriptCommand([GuideActions.Destination(machine)], scriptPath, folder, "To read it first, open Manual steps on the step and use Show script."));
        var run = LabHost.Location(folder) + "; " + LabJoin.Line(_project, plan, machine);
        var account = LabJoin.Account(_project) ?? "an account that can join computers";
        var steps = new List<GuideStep>
        {
            new("Put the script on it",
                "Open " + machine.Name + (hyperV ? "'s console on the Hyper-V host" : "") + ", sign in, open Windows PowerShell as an administrator, and paste each block.",
                first),
            new("Join the domain",
                "In the same window, join " + machine.Name + " to " + domain + ". The script checks the name, the DNS server and the domain controller first, asks you to type CONFIRM, then asks for " + (LabJoin.Account(_project) is { } known ? known + "'s password." : account + "."),
                [new GuideCommand(GuideActions.On(machine, "Join-LabDomain"), "Join " + machine.Name + " to " + domain, run, run,
                    "If Windows says running scripts is disabled, run Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned first. The password goes to Windows; the script does not keep it.")],
                new GuideStop(
                    "Did it say \"Refusing to continue\"? Fix what it names and run it again. If it says " + machine.Name + " is already joined to " + domain + ", mark it joined instead.",
                    "It is already joined: mark it joined",
                    "It refused: stop here")),
            new("Restart and check",
                "Restart " + machine.Name + " to finish the join, sign in with a domain account, and check it. Then mark it joined.",
                [
                    new GuideCommand(GuideActions.On(machine, "Restart-Computer", GuideKind.Restart), "Restart it", "Restart-Computer", "Restart-Computer", "The join takes effect after the restart."),
                    new GuideCommand(GuideActions.On(machine, "Test-DomainJoin", GuideKind.Check), "After it restarts: check the join (reads only)", LabJoin.Verify, LabJoin.Verify,
                        "Domain should be " + domain + " and PartOfDomain True.")
                ])
        };

        var window = new ImportObservationWindow("Join " + machine.Name, machine.Name, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, "join-" + machine.Key, "Join " + machine.Name, machine.Name);
        window.UseFinish("Mark " + machine.Name + " joined");
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        LogGuide(LabActivity.Join, machine.Name, window, opened);
        if (!finished)
        {
            SaveProject();
            StatusText.Text = machine.Name + " is not marked joined.";
            ShowStep(_stepIndex);
            return;
        }

        LabJoin.MarkJoined(_project, machine, DirectoryTarget.Domain(_project) ?? domain, DateTimeOffset.Now);
        SaveProject();
        ShowSaved(machine.Name + " is marked joined", "Joined to " + domain + ".");
        ShowStep(_stepIndex);
    }

    /// <summary>Guided setup card for New forest (lab-ad-ds-dns) and Child domain (lab-child-domain).</summary>
    private Border DirectoryCard(string moduleId)
    {
        var plan = LabInventory.Plan(_project!);
        var child = moduleId == "lab-child-domain";
        var dc = plan.Machines.First(machine => machine.Key == (child ? LabNames.ChildDomainController : LabNames.DomainController));
        var domain = child ? DirectoryTarget.Domain(_project!) ?? "the child domain" : DirectoryTarget.ForestRoot(_project!) ?? "the lab domain";
        var netbios = child ? DirectoryTarget.Netbios(_project!) : DirectoryTarget.ForestRootNetbios(_project!);
        var run = LabActivity.LatestRun(_project!, LabActivity.Forest, dc.Name);
        var finishedEntry = run.LastOrDefault(entry => entry.Step.Length == 0 && entry.Outcome is "promoted" or "already-promoted");
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = child ? "Build the child domain" : "Build the new forest",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        var summary = "One guide for " + dc.Name + ": put lab-directory.target.json and " + (child ? "New-LabChildDomain.ps1" : "New-LabDirectory.ps1")
            + " in " + LabWorkspace.Folder(_project!) + ", promote " + dc.Name + " for " + domain
            + (string.IsNullOrWhiteSpace(netbios) ? "" : " (" + netbios + ")")
            + ", then restart and verify AD DS and DNS.";
        var progress = new TextBlock
        {
            Text = summary,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(progress, "ForestProgress-" + moduleId);
        stack.Children.Add(progress);

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 10,
            Height = 10,
            Margin = new Thickness(2, 6, 12, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Fill = finishedEntry is null ? StepBadge : Teal,
            ToolTip = finishedEntry is null ? "Guide not finished yet" : "Guide finished"
        };
        var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
        name.Inlines.Add(new System.Windows.Documents.Run(dc.Name) { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new System.Windows.Documents.Run("  " + dc.Title + " · " + domain) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
        var state = new TextBlock
        {
            Text = finishedEntry is null ? "Ready to promote" : "Guide done " + ProjectOverviews.When(finishedEntry.At, DateTimeOffset.Now),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 3, 12, 3),
            TextWrapping = TextWrapping.NoWrap
        };
        AutomationProperties.SetAutomationId(state, "ForestState-" + moduleId);
        var open = new Button
        {
            Content = finishedEntry is null ? (child ? "Build child domain" : "Build forest") : "Guide",
            Style = Chip(finishedEntry is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
            Margin = new Thickness(0),
            ToolTip = summary
        };
        AutomationProperties.SetAutomationId(open, "ForestGuide-" + moduleId);
        open.Click += (_, _) => BuildForestGuide(moduleId, dc, plan);

        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(dot);
        var parts = new WrapPanel { Orientation = Orientation.Horizontal };
        parts.Children.Add(name);
        if (GuidePipeline(LabActivity.Forest, dc.Name) is { } pipeline)
        {
            pipeline.Margin = new Thickness(12, 3, 0, 3);
            parts.Children.Add(pipeline);
        }

        parts.Children.Add(state);
        parts.Children.Add(open);
        row.Children.Add(parts);
        stack.Children.Add(new Border { BorderBrush = CommandLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
        return GuideCard(stack, "DirectoryGuide-" + moduleId);
    }

    /// <summary>
    /// A three-page guided popup for New forest (lab-ad-ds-dns) or Child domain (lab-child-domain):
    /// put the target file and script on the DC, promote it, then restart and verify AD DS + DNS.
    /// Supports both Copy/Paste and Manual Offline File Transfer delivery modes.
    /// </summary>
    private void BuildForestGuide(string moduleId, LabMachine dc, LabInventoryPlan plan)
    {
        if (_project is null)
            return;
        var module = _workspace.Journeys.Modules.First(item => item.Id == moduleId);
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The directory script is missing from this build.";
            return;
        }

        if (DirectoryTarget.Json(_project) is not { } json)
        {
            JourneyError.Text = "Finish the domain name answers in Design a lab first.";
            return;
        }

        var child = moduleId == "lab-child-domain";
        var scriptName = child ? "New-LabChildDomain.ps1" : "New-LabDirectory.ps1";
        var domain = child ? DirectoryTarget.Domain(_project) ?? "the child domain" : DirectoryTarget.ForestRoot(_project) ?? "the lab domain";
        var netbios = child ? DirectoryTarget.Netbios(_project) : DirectoryTarget.ForestRootNetbios(_project);
        var folder = LabWorkspace.Folder(_project);
        var hyperV = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv";

        var first = new List<GuideCommand>();
        if (hyperV)
        {
            var console = "vmconnect.exe localhost " + dc.Name;
            first.Add(new GuideCommand(GuideActions.Console(dc), "On the Hyper-V host: open " + dc.Name + "'s console", console, console,
                "Sign in as the local Administrator. Turn on View > Enhanced session so a paste reaches the VM; otherwise switch delivery mode to Manual offline file transfer."));
        }

        var saveTarget = "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(folder) + " | Out-Null; " + LabHost.Location(folder) + Environment.NewLine
            + "@'" + Environment.NewLine + json + Environment.NewLine + "'@ | Set-Content -LiteralPath " + LabHost.Quote(folder + "\\lab-directory.target.json") + " -Encoding ASCII";
        first.Add(new GuideCommand(GuideActions.Support(GuideActions.Destination(dc)), "Save lab-directory.target.json in " + folder, saveTarget, saveTarget,
            "Writes the recorded domain target (" + domain + ") so " + scriptName + " reads it directly.",
            Support: new GuideSupport("lab-directory.target.json", System.Text.Encoding.UTF8.GetBytes(json), folder, [GuideActions.Destination(dc)])));
        first.Add(SaveScriptCommand([GuideActions.Destination(dc)], scriptPath, folder, "To read it first, open Manual steps on this step and use Show script."));

        var promote = LabHost.Location(folder) + "; .\\" + scriptName + " -Lab -TargetPath " + LabHost.PathArg(folder + "\\lab-directory.target.json");
        var account = string.IsNullOrWhiteSpace(netbios) ? "Administrator" : netbios + "\\Administrator";
        var verify = "Get-ADDomain | Select-Object DNSRoot, NetBIOSName, Forest; Get-Service NTDS, DNS, Netlogon | Format-Table Name, Status -AutoSize";
        var steps = new List<GuideStep>
        {
            new("Put the script and target on it",
                "Open " + dc.Name + (hyperV ? "'s console on the Hyper-V host" : "") + ", sign in as the local Administrator, open Windows PowerShell as an administrator, and run each block.",
                first),
            new("Promote the DC",
                "In the same elevated window on " + dc.Name + ", run " + scriptName + " to create " + domain
                    + (child ? " as a child of " + DirectoryTarget.ForestRoot(_project) + ". It asks for a forest root Enterprise Admin and a DSRM password." : " and install AD DS + DNS. It asks you to confirm the domain name and enter a DSRM password.")
                    + " It does not restart automatically.",
                [new GuideCommand(GuideActions.On(dc, child ? "Install-ChildDomain" : "Install-ADForest"), "Run " + scriptName + " on " + dc.Name, promote, promote,
                    "If Windows says running scripts is disabled, run Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned first. Passwords go straight to Windows; Foundry never stores them.")],
                new GuideStop(
                    "Did it say \"Refusing to continue\"? Fix what it names and run it again. If " + dc.Name + " is already promoted for " + domain + ", finish the guide instead.",
                    "It is already promoted: finish guide",
                    "It refused: stop here")),
            new("Restart and verify",
                "Restart " + dc.Name + " to complete domain controller promotion, sign back in as " + account + ", and confirm AD DS and DNS are running. Then record the step and run Check the forest.",
                [
                    new GuideCommand(GuideActions.On(dc, "Restart-Computer", GuideKind.Restart), "Restart " + dc.Name, "Restart-Computer", "Restart-Computer",
                        "First boot after promotion takes a couple of minutes while Active Directory and SYSVOL initialize."),
                    new GuideCommand(GuideActions.On(dc, "Test-DomainController", GuideKind.Check), "After restart: verify AD DS and DNS (reads only)", verify, verify,
                        "DNSRoot should be " + domain + " and NTDS, DNS, and Netlogon should all be Running.")
                ])
        };

        var title = (child ? "Build child domain on " : "Build new forest on ") + dc.Name;
        var window = new ImportObservationWindow(title, dc.Name, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, (child ? "child-" : "forest-") + dc.Key, title, dc.Name);
        window.UseFinish("Done on " + dc.Name);
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        LogGuide(LabActivity.Forest, dc.Name, window, opened);
        SaveProject();
        if (finished || window.Ending == GuideEnding.AlreadyDone)
            ShowSaved("Finished the " + (child ? "child domain" : "forest") + " guide on " + dc.Name, "Click Record step when you are ready to move on to Check the forest.");
        else
            StatusText.Text = "Closed the " + (child ? "child domain" : "forest") + " guide on " + dc.Name + ".";
        ShowStep(_stepIndex);
    }

    /// <summary>The CA a CA step installs, the key the design gives it, whether it is marked installed, and its guide.</summary>
    private Border CaCard(string moduleId)
    {
        var plan = LabInventory.Plan(_project!);
        var machine = LabCa.Machine(plan, moduleId)!;
        var key = LabCa.KeyAlgorithm(_project!, moduleId);
        var mark = LabCa.Installed(_project!, moduleId);
        var stale = mark is null ? LabCa.Latest(_project!, moduleId) : null;
        var root = LabCa.Machine(plan, LabCa.RootOf(moduleId));
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = LabCa.Hierarchy(moduleId) > 1 && LabHierarchies.ByNumber(_project!, LabCa.Hierarchy(moduleId)) is { } hierarchy
                ? "Install the " + hierarchy.FamilyTitle + (LabCa.IsRoot(moduleId) ? " root CA" : " issuing CA")
                : moduleId switch
                {
                    LabCa.EnterpriseRoot => "Install the enterprise root CA",
                    LabCa.Root => "Install the root CA",
                    _ => "Install the enterprise issuing CA"
                },
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        var what = moduleId switch
        {
            LabCa.EnterpriseRoot => "One guide: put the script on " + machine.Name + ", install " + LabCa.CaName(_project!, moduleId) + " as an Enterprise Admin, and check its key.",
            LabCa.Root when LabCa.IssuesDirectly(plan) => "One guide: put the script on " + machine.Name + ", install " + LabCa.CaName(_project!, moduleId) + ", check its key, and issue a test certificate from it. No CA sits under this root: it issues certificates itself.",
            _ when LabCa.IsRoot(moduleId) => "One guide: put the script on " + machine.Name + (machine.Offline ? ", which has no network," : "") + " install " + LabCa.CaName(_project!, moduleId) + ", and check its key." + (LabRootCeremony.IsOn(_project!) ? " The next steps sign a sample request and a CRL with it." : " Its certificate and CRL go to the enterprise CA later."),
            _ => "One guide across two machines: " + machine.Name + " writes a request, " + (root?.Name ?? "the root") + " issues it, and " + machine.Name + " installs it and starts."
        };
        var progress = new TextBlock
        {
            Text = key is null ? "Record the design with RSA, ECDSA, or ML-DSA first." : "Your design: " + LabCa.Describe(key) + ". " + what,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 10)
        };
        AutomationProperties.SetAutomationId(progress, "CaProgress");
        stack.Children.Add(progress);

        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 10,
            Height = 10,
            Margin = new Thickness(2, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Fill = mark is null ? StepBadge : Teal
        };
        var name = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        name.Inlines.Add(new System.Windows.Documents.Run(machine.Name) { FontWeight = FontWeights.SemiBold });
        name.Inlines.Add(new System.Windows.Documents.Run("  " + machine.Title) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
        var state = new TextBlock
        {
            Text = mark is not null
                ? "Installed " + ProjectOverviews.When(mark.InstalledAt, DateTimeOffset.Now) + " · " + mark.KeyAlgorithm
                : stale is not null
                    ? LabCa.StaleReason(_project!, moduleId) ?? "Review installation."
                    : "Not installed",
            Foreground = stale is not null ? (Brush)FindResource("BannerInk") : (Brush)FindResource("Muted"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
            MaxWidth = 420, TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(state, "CaState-" + moduleId);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var open = new Button
        {
            Content = mark is null ? "Install" : "Guide",
            Style = Chip(mark is null ? "ChipButtonPrimary" : "ChipButtonAccent"),
            Margin = new Thickness(0),
            IsEnabled = key is not null,
            ToolTip = what
        };
        AutomationProperties.SetAutomationId(open, "CaInstallFor-" + moduleId);
        AddPreflight(stack, open, moduleId);
        open.Click += (_, _) => InstallCa(moduleId);
        buttons.Children.Add(open);
        if (mark is not null || stale is not null)
        {
            var undo = new Button { Content = "Not installed", Style = Chip("ChipButtonMuted"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Clear the mark, for example after you rebuild the VM." };
            AutomationProperties.SetAutomationId(undo, "CaUnmark-" + moduleId);
            undo.Click += (_, _) =>
            {
                LabCa.Unmark(_project!, moduleId);
                JourneyPlanner.ReopenStaleCas(_workspace.Journeys, _project!, DateTimeOffset.Now, moduleId);
                SaveProject();
                StatusText.Text = machine.Name + " is no longer marked installed.";
                ShowStep(_stepIndex);
            };
            buttons.Children.Add(undo);
        }

        // One line on a wide page. On a narrow one, beside the step rail, the progress and buttons wrap under the name.
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        dot.VerticalAlignment = VerticalAlignment.Top;
        dot.Margin = new Thickness(2, 6, 12, 0);
        row.Children.Add(dot);
        var parts = new WrapPanel { Orientation = Orientation.Horizontal };
        name.Margin = new Thickness(0, 3, 0, 3);
        parts.Children.Add(name);
        if (GuidePipeline(CaActivity(moduleId), machine.Name) is { } pipeline)
        {
            pipeline.Margin = new Thickness(12, 3, 0, 3);
            parts.Children.Add(pipeline);
        }

        state.Margin = new Thickness(12, 3, 12, 3);
        parts.Children.Add(state);
        buttons.Margin = new Thickness(0, 2, 0, 2);
        parts.Children.Add(buttons);
        row.Children.Add(parts);
        stack.Children.Add(new Border { BorderBrush = CommandLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
        return GuideCard(stack, "CaGuide");
    }

    private static string CaActivity(string moduleId) => LabCa.IsEnterprise(moduleId) ? LabActivity.Subordinate : LabActivity.Install;

    /// <summary>
    /// The guide for a CA step, with the lines for the recorded design. A root installs in three pages. The enterprise
    /// CA takes five: its request, the root issuing it, and the install. The last page marks the CA installed.
    /// </summary>
    private void InstallCa(string moduleId)
    {
        if (_project is null)
            return;
        var plan = LabInventory.Plan(_project);
        if (LabCa.Machine(plan, moduleId) is not { } machine || LabCa.KeyAlgorithm(_project, moduleId) is not { } key)
            return;
        if (CaPreflight.Problem(_project, moduleId) is { } problem)
        {
            JourneyError.Text = problem;
            return;
        }
        var module = _workspace.Journeys.Modules.First(item => item.Id == moduleId);
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        var rootModule = _workspace.Journeys.Modules.First(item => item.Id == LabCa.Root);
        var approvePath = Path.Combine(Path.GetDirectoryName(Path.Combine(_workspace.ContentRoot, (rootModule.Script ?? "").Replace('/', Path.DirectorySeparatorChar)))!, LabCa.ApproveScriptName);
        if (!File.Exists(scriptPath) || LabCa.IsEnterprise(moduleId) && !File.Exists(approvePath))
        {
            JourneyError.Text = "The CA scripts are missing from this build.";
            return;
        }

        var folder = LabWorkspace.Folder(_project);
        var go = LabHost.Location(folder) + "; ";
        var hyperV = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv";
        var vmware = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == LabEnvironment.HostingVmware;
        // An Enterprise Admin is the forest root's Administrator, which with a child domain is not the servers' domain.
        var rootNetbios = DirectoryTarget.ForestRootNetbios(_project);
        var enterpriseAdmin = rootNetbios is { Length: > 0 } ? rootNetbios + "\\Administrator (an Enterprise Admin)" : "an Enterprise Admin";
        var pqc = key.StartsWith("ML-DSA-", StringComparison.Ordinal)
            ? " For ML-DSA it first checks that Windows lists the ML-DSA provider (Windows Server 2025 with the 2026-05 update or later)."
            : "";

        GuideCommand Console(LabMachine target, string signIn) =>
            new(GuideActions.Console(target), "On the Hyper-V host: open " + target.Name + "'s console", "vmconnect.exe localhost " + target.Name, "vmconnect.exe localhost " + target.Name,
                "Sign in as " + signIn + ". Turn on View > Enhanced session so a paste reaches the VM; otherwise use " + LabHost.TypedPaste);

        string Opening(LabMachine target, string signIn) =>
            "Open " + target.Name + (hyperV ? "'s console on the Hyper-V host" : "") + ", sign in as " + signIn + ", open Windows PowerShell as an administrator, and paste each block.";

        var verify = new GuideCommand(GuideActions.On(machine, "Test-CAInstallation", GuideKind.Check), "Check " + LabCa.CaName(_project!, moduleId) + " (reads only)", LabCa.Verify(_project!, moduleId), LabCa.Verify(_project!, moduleId),
            "CertSvc should be Running. " + LabCa.Expect(key));
        var signInHere = LabCa.IsRoot(moduleId) ? "the local Administrator" : enterpriseAdmin;
        var already = "It is already installed with " + key + ": mark it";
        var mlDsa = LabTransfer.NeedsMlDsaUpdate(_project, moduleId);
        // CA auditing, when the lab design has it, goes on before the check, which restarts CertSvc; the check then reads it running.
        var audit = LabDesigner.Has(LabDesigner.CaAudit, _project);
        var auditLines = audit
            ? new List<GuideCommand>
            {
                new(GuideActions.On(machine, "Enable-CAAuditing"), "Turn on CA auditing", LabCa.AuditLine, LabCa.AuditLine,
                    "It audits every CA event (AuditFilter 127), turns on Certification Services success and failure in the audit policy, and restarts CertSvc. The events go to the Security log."),
                new(GuideActions.On(machine, "Test-CAAuditing", GuideKind.Check), "Read it back (reads only)", LabCa.AuditCheck, LabCa.AuditCheck, "The filter should read 0x7f (127), and Certification Services should say Success and Failure.")
            }
            : [];
        var auditIntro = audit ? " The lab design turns on CA auditing first." : "";
        // The root key ceremony: a transcript opens before the install and closes, with its hash, after the check.
        var ceremonyOn = LabCa.IsRoot(moduleId) && LabDesigner.Has(LabDesigner.KeyCeremony, _project);
        var ceremonyMode = ceremonyOn ? LabCeremony.DesignMode(_project) : LabCeremony.ModeWitnessed;
        var ceremony = !ceremonyOn ? "" : ceremonyMode switch
        {
            LabCeremony.ModeSingleOperator =>
                " This is a single-operator key ceremony: record the start time, end time, and transcript hash on the ceremony sheet.",
            LabCeremony.ModeDualControl =>
                " This is a dual-control key ceremony: both authorized controllers remain present for every command, confirm the transcript hash, and log media custody on the ceremony sheet.",
            LabCeremony.ModeSplitKnowledge =>
                " This is a split-knowledge key ceremony: witness each command, and if taking a backup, have each custodian enter only their own password segment and seal it in a separate tamper-evident envelope in a distinct storage location (never record secret components in Foundry).",
            LabCeremony.ModeQuorum =>
                " This is an M-of-N quorum key ceremony: witness each command and document custodian share or HSM card seal IDs and distinct storage locations on the ceremony sheet (software AD CS does not natively enforce M-of-N quorum; real enforcement requires an HSM or external threshold secret sharing).",
            _ =>
                " This is the key ceremony: the witness reads each line aloud before you paste it, and initials it on the ceremony sheet."
        };
        var templatePatched = hyperV && _project.HyperVHost is { } caHost
            && LabHost.IsoFor(caHost, machine, plan) is null
            && LabHost.BuiltFromPatched(_project, LabHost.TemplateFor(caHost, machine, plan), machine);

        var updateFolder = LabWorkspace.UpdatesFolder(_project!);
        var installUpdate = LabTransfer.InstallUpdateInVmFrom(_project!);

        // ML-DSA needs the 2026-05 update. A patched template already has it; the check says so before the install.
        GuideStep MlDsaStep(LabMachine target, bool carried) =>
            new("Check for ML-DSA",
                "Windows Server 2025 lists ML-DSA only with the 2026-05 cumulative update (" + LabTransfer.MlDsaUpdate + ", " + LabTransfer.MlDsaBuild + ") or later. "
                    + "In the same window on " + target.Name + ", check. If it says OK, go on. If it says STOP, install the update, restart, sign in again, and check again.",
                [
                    new GuideCommand(GuideActions.On(target, "Test-MLDSA", GuideKind.Check), "Check for ML-DSA (reads only)", LabTransfer.MlDsaCheck, LabTransfer.MlDsaCheck,
                        templatePatched ? "The operator marked the template patched. Check the installed guest here." : null),
                    new GuideCommand(GuideActions.On(target, "Install-WindowsUpdate", optional: true), "Only if it said STOP: install the update", installUpdate, installUpdate,
                        carried
                            ? "It installs the .msu files the first page put on the disk, now in " + updateFolder + ". It can take 20 minutes or more, and it does not restart."
                            : target.Offline
                                ? "Stage the verified .msu files in " + updateFolder + " using controlled media. Keep the root offline. It does not restart."
                                : "Windows Update installs it through an uplink. Without one, copy the .msu files into " + updateFolder + " first. It does not restart."),
                    new GuideCommand(GuideActions.On(target, "Restart-Computer", GuideKind.Restart, optional: true), "Then restart it", "Restart-Computer", "Restart-Computer",
                        "Sign in again, open Windows PowerShell as an administrator, and run the check again." + (carried ? " The transfer disk stays attached." : ""))
                ]);

        var rootMachine = LabCa.Machine(plan, LabCa.RootOf(moduleId));
        var rawTransfer = LabCa.IsEnterprise(moduleId) && rootMachine is not null ? Transfer(rootMachine, plan) : Transfer(machine, plan);
        var hasOfflineCarrier = rawTransfer.Carrier is not null;
        var initialDelivery = !string.IsNullOrWhiteSpace(_project.EnvironmentPrep?.DeliveryMode)
            ? LabEnvironment.DeliveryMode(_project)
            : hasOfflineCarrier ? LabGuideExport.ModeOfflineTransfer : LabGuideExport.ModeCopyPaste;
        var usedCarrierOnFinish = false;
        var collector = Path.Combine(_workspace.ContentRoot, "discovery", "ca-key-evidence", RootEvidenceHandoff.Collector);
        if (LabCa.IsRoot(moduleId) && machine.Offline && !File.Exists(collector))
        {
            JourneyError.Text = "The offline root key collector is missing from this build.";
            return;
        }

        List<GuideStep> BuildCaSteps(string deliveryMode)
        {
            var steps = new List<GuideStep>();
            // Only emit VHDX / USB transfer steps when Manual (Offline File Transfer) mode is active.
            // Console transfers depend on the platform and its guest integration tools.
            var useCarrier = deliveryMode == LabGuideExport.ModeOfflineTransfer && hasOfflineCarrier;
            var carrier = useCarrier ? rawTransfer.Carrier : null;
            var transferHost = useCarrier ? rawTransfer.Host : null;
            usedCarrierOnFinish = carrier is not null;
            var evidence = LabCa.IsRoot(moduleId) && machine.Offline
                ? new RootEvidenceHandoff(folder, machine.Name, LabCa.CaName(_project, moduleId),
                    CaPreflight.Applies(_project) ? LabCa.ReviewId(_project, moduleId) : null)
                : null;

            if (LabCa.IsRoot(moduleId) && carrier is not null)
        {
            // No network and no clipboard to count on: the scripts go in on the transfer disk or the USB drive.
            var hostFolder = LabGuideExport.NewHandoffFolder(folder, machine.Name);
            var fill = new List<GuideCommand> { TransferReady(carrier, transferHost) };
            fill.Add(SaveScriptCommand([transferHost is null ? "ADMIN" : "HOST"], scriptPath, hostFolder, "It goes to " + machine.Name + " on the disk. To read it first, open Manual steps on the step and use Show script.", GuideActions.Destination(machine)));
            if (evidence != null)
                fill.Add(SaveScriptCommand([transferHost is null ? "ADMIN" : "HOST"], collector, hostFolder,
                    "Carry the read-only key collector with the installation script.", GuideActions.Destination(machine)));
            if (mlDsa)
            {
                var updates = "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(hostFolder + "\\Updates") + " | Out-Null; "
                    + "Copy-Item -Path " + LabHost.Quote(updateFolder + "\\*.msu") + " -Destination " + LabHost.Quote(hostFolder + "\\Updates");
                fill.Add(new GuideCommand(new GuideAction(transferHost is null ? "ADMIN" : "HOST", "Copy-WindowsUpdate", GuideKind.Transfer, machine.Name, true), "ML-DSA, only if the template was not patched: add the update", updates, updates,
                    "Skip it when the VM guide patched the template with " + LabTransfer.MlDsaUpdate + ". Otherwise it adds the .msu files from " + updateFolder + ", about 2.4 GB, so they travel too.",
                    templatePatched));
            }

            if (TransferIn(carrier, transferHost, hostFolder, machine) is { } put)
                fill.Add(put);
            steps.Add(new GuideStep("Put the scripts on the disk",
                HostSide(transferHost) + ", open Windows PowerShell as an administrator. " + machine.Name + " has no network, so its scripts travel on " + LabTransfer.Describe(carrier) + ".",
                fill));

            var open = new List<GuideCommand>();
            if (hyperV)
                open.Add(Console(machine, signInHere));
            open.Add(TransferOpen(machine, hyperV, [Path.GetFileName(scriptPath), RootEvidenceHandoff.Collector], mlDsa));
            steps.Add(new GuideStep("Open it on " + machine.Name,
                (hyperV ? "Open " + machine.Name + "'s console on the Hyper-V host" : "Plug the USB drive into " + machine.Name + ", sign in at its console")
                    + ", sign in as " + signInHere + ", open Windows PowerShell as an administrator, and copy the scripts in.",
                open));
        }
        else
        {
            var first = new List<GuideCommand>();
            if (hyperV)
                first.Add(Console(machine, signInHere));
            first.Add(SaveScriptCommand([GuideActions.Destination(machine)], scriptPath, folder, "To read it first, open Manual steps on the step and use Show script."));
            if (evidence != null)
                first.Add(SaveScriptCommand([GuideActions.Destination(machine)], collector, folder, "For the installed root check."));
            steps.Add(new GuideStep("Put the script on it",
                Opening(machine, signInHere) + (!machine.Offline ? "" : deliveryMode == LabGuideExport.ModeOfflineTransfer
                    ? " Transfer the files using controlled media." : vmware ? " " + LabVmware.ConsoleTransfer : " Keep the root offline and use its console."),
                first));
        }

        if (mlDsa)
            steps.Add(MlDsaStep(machine, LabCa.IsRoot(moduleId) && carrier is not null));

        if (!LabCa.IsEnterprise(moduleId))
        {
            var installLine = LabCa.InstallLine(_project, plan, moduleId) ?? "";
            var run = go + installLine;
            // With no web server and no forest, issued certificates carry no CRL location; the script asks first.
            var noCrl = LabCa.IsRoot(moduleId) && LabCa.NoCrlLocation(installLine)
                ? " This lab publishes no CRL, so it warns that issued certificates carry no CRL location and asks you to type CONTINUE: type it."
                : "";
            var direct = LabCa.IsRoot(moduleId) && LabCa.IssuesDirectly(plan);
            var installCommands = new List<GuideCommand>();
            if (ceremonyOn)
                installCommands.Add(new GuideCommand(GuideActions.On(machine, "Start-CeremonyRecord"), "Open the ceremony record", LabCa.CeremonyStartFor(_project!), LabCa.CeremonyStartFor(_project!),
                    "Before anything else, with the witness present: it starts a transcript of this window in " + LabWorkspace.CeremonyFolder(_project) + ". Write the start time and both names on the ceremony sheet."));
            installCommands.Add(new GuideCommand(GuideActions.On(machine, "Install-RootCA"), "Install " + LabCa.CaName(_project!, moduleId) + " on " + machine.Name, run, run,
                "If Windows says running scripts is disabled, run Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned first."));
            steps.Add(new GuideStep("Install the CA",
                "In the same window, install " + LabCa.CaName(_project!, moduleId) + " with " + LabCa.Describe(key) + ". The script shows what it will do and asks you to type CONFIRM." + noCrl + pqc + " It does not restart." + ceremony,
                installCommands,
                new GuideStop("Did it say \"Refusing to continue\"? Fix what it names and run it again. If " + machine.Name + " already has this CA with " + key + ", mark it instead.", already, "It refused: stop here")));
            var check = new List<GuideCommand>(auditLines) { verify };
            if (evidence != null)
            {
                var collect = evidence.Collect();
                check.Add(new GuideCommand(GuideActions.On(machine, "Get-CAKeyEvidence", GuideKind.Collection, optional: true),
                    evidence.PreflightId == null ? "Collect the installed root key observation" : "Recommended · Collect root key evidence with the witness",
                    collect, collect,
                    "Use 64-bit Windows PowerShell. Record the displayed hashes. "
                    + (evidence.PreflightId == null ? "Retain the observation for review." : "The completed installation event must match this certificate and key. Independent device evidence is still required.")
                    + (carrier == null ? " Return the JSON files from " + evidence.LocalFolder + " using controlled media." : "")));
            }
            if (ceremonyOn)
                check.Add(new GuideCommand(GuideActions.On(machine, "Stop-CeremonyRecord"), "Close the ceremony record", LabCa.CeremonyEndFor(_project!), LabCa.CeremonyEndFor(_project!),
                    "It stops the transcript and prints its SHA-256. Both of you write the hash and the end time on the ceremony sheet and sign it. The transcript stays on " + machine.Name + "."));
            if (carrier != null && evidence != null)
            {
                var export = evidence.Export();
                check.Add(new GuideCommand(GuideActions.On(machine, "Export-CeremonyEvidence", GuideKind.Transfer),
                    "Return collected evidence and release the disk", export, export,
                    "Only the selected JSON files travel back. The transcript stays on the root. If collection was skipped, this only releases the disk."));
                var receive = LabTransfer.FromVm(carrier, transferHost, machine.Name, evidence.ReturnFolder, evidence.Files, optional: true)!;
                check.Add(new GuideCommand(new GuideAction(transferHost == null ? "ADMIN" : "HOST", "Receive-CeremonyEvidence", GuideKind.Transfer, machine.Name),
                    transferHost == null ? "Reconnect the USB drive and retrieve evidence" : "Detach and retrieve the root evidence",
                    receive, receive, "Compare the returned files in " + evidence.ReturnFolder + " with the recorded hashes."
                    + (evidence.PreflightId == null ? "" : " After marking the CA installed, open Check installed root and select " + evidence.Installation + " and " + evidence.Observation + ".")));
            }

            if (LabCa.IsRoot(moduleId) && machine.Offline)
            {
                var offlineAct = LabEnvironment.OfflineActivationCommands();
                check.Add(new GuideCommand(GuideActions.On(machine, "Start-OfflineActivation", GuideKind.Instruction, optional: true),
                    "Optional: activate this offline Root CA without network access (slmgr.vbs /dti, then visualsupport.microsoft.com)",
                    offlineAct,
                    offlineAct,
                    "Optional for short-lived labs; required for long-lived or production offline Root/Policy CAs. " + LabEnvironment.MemberActivationNote,
                    Done: false));
            }

            steps.Add(new GuideStep("Check it",
                auditIntro.TrimStart() + (audit ? " " : "") + "Check the CA's key against the design."
                    + (LabCa.IsRoot(moduleId) && !direct ? " The script also printed the root certificate (.crt) and CRL (.crl) in CertEnroll; the Enterprise CA step carries them over." : "")
                    + (LabCa.IsRoot(moduleId) && carrier is not null ? " Then take the disk offline and back, so the next guide can use it." : "")
                    + (direct ? " Then issue a test certificate." : " Then mark it installed."),
                check));
            if (direct)
            {
                // A standalone CA holds every request until an operator issues it: the lesson of this lab.
                var testRequest = LabWorkspace.CreateFolderCommand(folder) + "; " + LabCa.TestRequestLine(folder);
                var testSubmit = LabCa.TestSubmitLine(LabCaNames.Root(_project!), folder);
                var testRetrieve = LabCa.TestRetrieveLine(LabCaNames.Root(_project!), folder);
                var testCheck = LabCa.TestCheck(folder);
                steps.Add(new GuideStep("Issue a test certificate",
                    "In the same window on " + machine.Name + ", make a request with a new ECDSA P-256 key, submit it, and issue it yourself: a standalone CA holds each request until an operator issues it. "
                        + "Compare the ECDSA public key with the CA’s " + key + " signature. You can reopen pqc-test.cer in Inspect a certificate.",
                    [
                        new GuideCommand(GuideActions.On(machine, "New-TestRequest"), "Make the request", go + testRequest, go + testRequest,
                            "It writes " + LabCa.TestInf(folder) + " and a request for CN=pqc-test.lab, a TLS server certificate. The key stays in the machine store."),
                        new GuideCommand(GuideActions.On(machine, "Submit-TestRequest"), "Submit it to " + LabCaNames.Root(_project!), testSubmit, testSubmit,
                            "It should say the request is pending (taken under submission) and print its request ID."),
                        new GuideCommand(GuideActions.On(machine, "Approve-TestRequest"), "Issue it (as the CA operator)", LabCa.TestIssueLine, LabCa.TestIssueLine,
                            "It uses the request ID from the line above, in the same window. It should say the certificate was issued."),
                        new GuideCommand(GuideActions.On(machine, "Install-TestCertificate"), "Retrieve and install it", testRetrieve, testRetrieve,
                            "It writes " + LabCa.TestCertificate(folder) + " and puts the certificate with its key in the computer's Personal store."),
                        new GuideCommand(GuideActions.On(machine, "Test-Certificate", GuideKind.Check), "Read the certificate (reads only)", testCheck, testCheck,
                            "Issuer should be CN=" + LabCaNames.Root(_project!) + " and Key ECC. " + LabCa.SignatureExpect(key))
                    ]));
            }
        }
        else
        {
            var root = LabCa.Machine(plan, LabCa.RootOf(moduleId))!;
            var hierarchy = LabCa.Hierarchy(moduleId);
            var request = go + LabCa.RequestLine(_project, moduleId);
            var approve = go + LabCa.ApproveLineFor(_project!, hierarchy);
            var carryFolder = LabGuideExport.NewHandoffFolder(folder, machine.Name);
            var response = LabCa.ResponseFiles(_project!, root, hierarchy);
            var gather = LabCa.GatherLine(_project!, machine, hierarchy, carryFolder);
            var requestFile = LabCa.RequestFileFor(_project!, hierarchy);
            var issuedFile = LabCa.IssuedFileFor(_project!, hierarchy);
            var install = go + LabCa.InstallSubordinateLine(_project!, root, moduleId);
            var hardenedRequest = CaPreflight.Applies(_project!);
            var approvalNote = (hardenedRequest ? "Enter the SHA-256 recorded separately on the issuer. " : "")
                + "Check the subject and type the issuing CA common name (" + LabCa.CaName(_project!, moduleId) + ").";
            steps.Add(new GuideStep("Write the request",
                "In the same window, write " + LabCa.CaName(_project!, moduleId) + "'s request with " + LabCa.Describe(key) + ". The script shows what it will do and asks you to type CONFIRM." + pqc,
                [new GuideCommand(GuideActions.On(machine, "New-SubordinateCARequest"), "Write the request on " + machine.Name, request, request,
                    "It installs the role and writes " + requestFile + ". The CA does not start until the second run, and it does not publish the default certificate templates."
                    + (hardenedRequest ? " Keep the original request and .evidence.json on the issuer. Record the displayed SHA-256 separately for the root." : ""))],
                new GuideStop("Did it say \"Refusing to continue\"? Fix what it names and run it again. If " + machine.Name + " already runs this CA with " + key + ", mark it instead.", already, "It refused: stop here")));

            var issue = new List<GuideCommand>();
            if (hyperV)
                issue.Add(Console(root, "the local Administrator"));
            if (carrier is not null)
            {
                // The request goes in on the disk, and the three files come back on it.
                var carryOut = new List<GuideCommand>();
                if (TransferAttach(carrier, transferHost, machine) is { } attach)
                    carryOut.Add(attach);
                carryOut.Add(SaveScriptCommand([GuideActions.Destination(machine)], approvePath, folder, "Carry the current approval script to the root with this request.", GuideActions.Destination(root)));
                carryOut.Add(TransferClose(machine, [Path.GetFileName(requestFile), LabCa.ApproveScriptName], "the request and approval script"));
                if (TransferMove(carrier, transferHost, machine, root) is { } toRoot)
                    carryOut.Add(toRoot);
                steps.Add(new GuideStep("Carry the request",
                    root.Name + " has no network, so the request travels on " + LabTransfer.Describe(carrier) + ". "
                        + (transferHost is null
                            ? "Plug the drive into " + machine.Name + ", put the request on it, then move it to " + root.Name + "."
                            : "On the Hyper-V host, give it to " + machine.Name + "; in " + machine.Name + ", put the request on it; then, on the host, move it to " + root.Name + "."),
                    carryOut));
                issue.Add(TransferOpen(root, hyperV, [Path.GetFileName(requestFile), LabCa.ApproveScriptName]));
                issue.Add(new GuideCommand(GuideActions.On(root, "Approve-SubordinateCARequest"), "Issue " + LabCa.CaName(_project!, moduleId) + "'s request", approve, approve,
                    approvalNote));
                issue.Add(new GuideCommand(GuideActions.On(root, "Export-CertificateChain"), "Gather the three files for " + machine.Name, gather, gather,
                    "The issued certificate, the root certificate (.crt) and the root CRL (.crl), in one folder."));
                issue.Add(TransferClose(root, response.Select(f => Path.GetRelativePath(folder, Path.Combine(carryFolder, f))).ToList(), "the three files"));
                if (TransferMove(carrier, transferHost, root, machine) is { } back)
                    issue.Add(back);
                steps.Add(new GuideStep("Issue it on the root",
                    "On " + root.Name + ", signed in as the local Administrator: copy the request in, issue it, gather the three files, and put them on the disk. Then move it back to " + machine.Name + ".",
                    issue,
                    new GuideStop("Did it say \"Refusing to continue\"? Fix what it names, such as a request that is not in " + folder + ", and run it again.", null, "It refused: stop here")));
                steps.Add(new GuideStep("Install and start",
                    "Back on " + machine.Name + ", copy the three files in, then run the second line. It publishes the root to the forest, installs the certificate, and starts the CA.",
                    [
                        TransferOpen(machine, hyperV, response),
                        new GuideCommand(GuideActions.On(machine, "Install-IssuingCACertificate"), "Install " + LabCa.CaName(_project!, moduleId) + " on " + machine.Name, install, install, "It asks you to type CONFIRM. It does not restart.")
                    ],
                    new GuideStop("Did it say \"Refusing to continue\"? Check the three file names in " + folder + " and run it again.", null, "It refused: stop here")));
            }
            else
            {
                var carry = deliveryMode == LabGuideExport.ModeOfflineTransfer ? "Use controlled transfer media."
                    : vmware ? LabVmware.ConsoleTransfer
                    : hyperV ? "Use the host and Enhanced session if available, or use controlled media." : "Use controlled media. Keep the root offline.";
                issue.Add(SaveScriptCommand([GuideActions.Destination(root)], approvePath, folder, "Use the current approval script with the reviewed issuance policy."));
                issue.Add(new GuideCommand(GuideActions.On(root, "Approve-SubordinateCARequest"), "Issue " + LabCa.CaName(_project!, moduleId) + "'s request", approve, approve,
                    approvalNote));
                issue.Add(new GuideCommand(GuideActions.On(root, "Export-CertificateChain"), "Gather the three files for " + machine.Name, gather, gather,
                    "The issued certificate, the root certificate (.crt) and the root CRL (.crl), in one folder to carry back."));
                steps.Add(new GuideStep("Issue it on the root",
                    "Copy " + requestFile + " from " + machine.Name + " to the same folder on " + root.Name + ". " + carry + " Then, on " + root.Name + ":",
                    issue,
                    new GuideStop("Did it say \"Refusing to continue\"? Fix what it names, such as a request that is not in " + folder + ", and run it again.", null, "It refused: stop here")));
                steps.Add(new GuideStep("Install and start",
                    "Copy the three files from " + carryFolder + " on " + root.Name + (vmware && deliveryMode == LabGuideExport.ModeCopyPaste ? " via the Workstation host" : "") + " into " + folder + " on " + machine.Name + ". Then run the installation command. It publishes the root to the forest, installs the certificate, and starts the CA.",
                    [new GuideCommand(GuideActions.On(machine, "Install-IssuingCACertificate"), "Install " + LabCa.CaName(_project!, moduleId) + " on " + machine.Name, install, install,
                        "It asks you to type CONFIRM. It does not restart.")],
                    new GuideStop("Did it say \"Refusing to continue\"? Check the three file names in " + folder + " and run it again.", null, "It refused: stop here")));
            }

            var chain = "certutil -verify -urlfetch " + LabHost.PathArg(issuedFile);
            var checks = new List<GuideCommand>(auditLines)
            {
                verify,
                new(GuideActions.On(machine, "Test-ChainAndRevocation", GuideKind.Check), "Check the chain and revocation (reads only)", chain, chain,
                    "It should end with \"CertUtil: -verify command completed successfully.\" A CRL that cannot be fetched yet is fine until the publishing step.")
            };
            if (carrier is not null)
            {
                checks.Add(TransferClose(machine, [], ""));
                if (TransferDetach(carrier, transferHost, machine) is { } detach)
                    checks.Add(detach);
            }

            steps.Add(new GuideStep("Check it",
                auditIntro.TrimStart() + (audit ? " " : "") + "Check the CA's key against the design, and its chain." + (carrier is not null ? " Then take the disk offline and back." : "") + " Then mark it installed.",
                checks));
        }

            return steps;
        }

        var window = new ImportObservationWindow("Install " + LabCa.CaName(_project!, moduleId), machine.Name, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.ReleaseProblem = () => CaPreflight.Problem(_project, moduleId);
        window.AddGuide(BuildCaSteps(initialDelivery), "");
        AttachGuideDelivery(window, moduleId + "-" + machine.Key, "Install " + LabCa.CaName(_project!, moduleId), machine.Name, initialDelivery, BuildCaSteps,
            LabHierarchies.ByNumber(_project, LabCa.Hierarchy(moduleId))?.FamilyTitle ?? "Primary");
        window.UseFinish("Mark " + machine.Name + " installed");
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        LogGuide(CaActivity(moduleId), machine.Name, window, opened);
        if (!finished && window.Ending != GuideEnding.AlreadyDone)
        {
            SaveProject();
            StatusText.Text = machine.Name + " is not marked installed.";
            ShowStep(_stepIndex);
            return;
        }

        if (CaPreflight.Problem(_project, moduleId) is { } blocked)
        {
            JourneyError.Text = blocked;
            return;
        }
        LabCa.MarkInstalled(_project, moduleId, machine, key, DateTimeOffset.Now, auditLines: audit && window.Ending == GuideEnding.Finished);
        JourneyPlanner.ReopenStaleCas(_workspace.Journeys, _project, DateTimeOffset.Now);
        if (LabCa.IsRoot(moduleId) && usedCarrierOnFinish && window.Ending == GuideEnding.Finished && window.CompletedTransfer)
            LabHost.MarkTransferDisk(_project, DateTimeOffset.Now);
        SaveProject();
        ShowSaved(machine.Name + " is marked installed", LabCa.CaName(_project!, moduleId) + " with " + key + "."
            + (CaPreflight.Applies(_project) && LabCa.IsRoot(moduleId) ? " Next, check the installed root with the installation event and a fresh key observation." : ""));
        ShowStep(_stepIndex);
    }

    private void BuildMachine(LabMachine machine, LabInventoryPlan plan)
    {
        if (_project?.HyperVHost is not { } host)
            return;
        var module = _workspace.Journeys.Modules.First(item => item.Id == "lab-vms");
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The VM script is missing from this build.";
            return;
        }

        var fileName = Path.GetFileName(scriptPath);
        var folder = LabWorkspace.Folder(_project);
        var updateFolder = LabWorkspace.UpdatesFolder(_project);
        var template = LabHost.TemplateFor(host, machine, plan);
        // A machine installed from an ISO has no template: no read-only line, no offline patch, and it installs Windows.
        var iso = LabHost.IsoFor(host, machine, plan);
        // The folder, the script and the read-only template are one-time: once a guide went through them, later guides
        // fold them away. A new script version or a new template, such as the client's, shows its line again.
        var scriptSha = Hashing.FileSha256(scriptPath);
        var scriptSaved = LabHost.ScriptSaved(_project, scriptSha);
        var templateDone = iso is not null || LabHost.TemplateReadOnly(_project, template);
        // ML-DSA on Windows Server 2025 needs the 2026-05 update, and the offline root cannot get it from Windows Update.
        // Patched into the template before the first VM, every VM starts with it. Once a VM shares the template,
        // patching it would break that VM's differencing disk, so the lines are left out and each VM checks instead.
        var mlDsa = LabTransfer.NeedsMlDsaUpdate(_project) && LabMedia.GroupOf(plan, machine)?.Id == LabMedia.GroupServers;
        var templatePatched = LabHost.TemplatePatched(_project, template);
        var patchShown = iso is null && mlDsa && !templatePatched && !LabDisks.TemplateInUse(_project);
        var hostSteps = new List<GuideCommand>
        {
            new(GuideActions.Host("Test-HyperVHost", GuideKind.Check),
                "Check the host (reads only)",
                LabCommands.HostCheck(plan, host, machine),
                LabCommands.HostCheck(plan, host, machine),
                "The values it checks are at the top. It prints one table with OK or STOP on each line, then a verdict. Run it for every VM."),
            SaveScriptCommand(["HOST"], scriptPath, folder, scriptSaved
                ? "An earlier VM saved this version. Open it only if " + folder + " on the host lost the file."
                : _project.HostPrepared is null ? "Once per host. Later VMs fold this away."
                : _project.HostPrepared.ScriptSha256 is null ? "Foundry does not know which version an earlier VM saved, so save it once more. Later VMs fold this away."
                : "This version of " + fileName + " is new since the last VM, so save it again.") with { Done = scriptSaved }
        };
        GuideCommand? patch = null;
        GuideCommand? protect = null;
        var updateScript = Path.Combine(Path.GetDirectoryName(scriptPath)!, "Update-LabTemplate.ps1");
        if (patchShown && File.Exists(updateScript))
        {
            var patchLine = LabHost.Location(folder) + "; .\\Update-LabTemplate.ps1 -Lab -TemplateVhdx " + LabHost.Quote(template) + " -UpdateFolder " + LabHost.Quote(updateFolder);
            patch = new GuideCommand(GuideActions.Host("Update-HyperVTemplate", optional: true), "Only for an unpatched template that no VM shares", patchLine, patchLine,
                "Stage " + LabTransfer.MlDsaUpdate + " or later and its prerequisites in " + updateFolder + ". Never change a template that a VM shares.",
                Confirmation: "I confirmed the ML-DSA update on this template.");
            hostSteps.Add(SaveScriptCommand(["HOST"], updateScript, folder, "Optional offline update for " + LabTransfer.MlDsaUpdate + " or later."));
            hostSteps.Add(patch);
        }

        if (iso is null)
        {
            protect = new GuideCommand(GuideActions.Host("Protect-HyperVTemplate", GuideKind.Run), "Protect the template if it is still writable", ReadOnlyTemplate(template), ReadOnlyTemplate(template),
                "Check the read-only flag after patching. Changing a template breaks every VM that shares it.",
                templateDone, "I confirmed this template is read-only.");
            hostSteps.Add(protect);
        }
        var hostIntro = "On the Hyper-V host, check this VM in elevated Windows PowerShell. Reopen earlier instructions if the host or template changed.";
        var create = LabHost.Location(folder) + "; " + LabCommands.VmLine(plan, host, [machine], setUpSwitch: true) + " -Start";
        var setup = new List<GuideCommand>
        {
            new(GuideActions.Console(machine), "On the host: open its console", "vmconnect.exe localhost " + machine.Name, "vmconnect.exe localhost " + machine.Name,
                (iso is not null
                    ? "It boots " + Path.GetFileName(iso) + ": press a key when asked, and install Windows. Then install its latest cumulative update. "
                    : "")
                + "Finish Windows setup (region, keyboard, " + (machine.IsClient ? "a local administrator" : "the local Administrator password") + "), then sign in. Turn on View > Enhanced session so a paste reaches the VM; otherwise use " + LabHost.TypedPaste)
        };
        if (mlDsa && LabMedia.CheckMlDsaGuest(_project, plan, machine))
        {
            setup.Add(new GuideCommand(GuideActions.Guest(machine, check: true),
                "In " + machine.Name + ": check for ML-DSA (reads only)",
                LabTransfer.MlDsaCheck,
                LabTransfer.MlDsaCheck,
                "If the check says STOP, install " + LabTransfer.MlDsaUpdate + " or later from verified media, restart and check again."
                + (machine.Offline ? " Use the offline transfer guide for this CA." : "")));
        }

        var address = LabCommands.Addresses(plan, "hyperv", initDataDisk: LabWorkspace.UseDataDisk(_project), workDir: folder)?.Lines.FirstOrDefault(line => line.AutomationId == "AddressFor-" + machine.Key);
        if (address?.Command is { } addressCommand)
        {
            setup.Add(new GuideCommand(GuideActions.Guest(machine),
                machine.Address is null ? "In " + machine.Name + ": name it" : "In " + machine.Name + ": set its address and name",
                addressCommand,
                addressCommand,
                "Paste in Windows PowerShell as an administrator inside the VM. It restarts as " + machine.Name + "."
                    + (machine.Offline ? " It has no network: copy files in from the host with Copy-VMFile -Name " + machine.Name + " -FileSource Host." : "")));
        }

        var steps = new List<GuideStep>
        {
            new("Prepare the host",
                hostIntro,
                hostSteps,
                new GuideStop(
                    "Did the check end with \"Stop here\"? Fix each STOP line before you create the VM. If " + machine.Name + " already exists because you built it before, mark it built instead.",
                    "It already exists: mark it built")),
            new("Create the VM",
                "In the same window, create " + machine.Name + " and start it. The script shows what it will do and asks you to type CONFIRM."
                    + (!machine.Offline && host.SwitchMode == HyperVHost.CreateSwitch && plan.Subnet is { } subnet ? " The first time, it also creates " + LabNetwork.SwitchName + " and gives the host " + subnet.HostAddress + "." : ""),
                [new GuideCommand(GuideActions.Create(machine), "Create " + machine.Name, create, create,
                    machine.Title + ". " + host.MemoryGb + " GB, " + host.Processors + " processors"
                    + (machine.Offline ? ", no network adapter" : ", on " + LabHost.Switch(host))
                    + (machine.Uplink && LabHost.Uplink(plan, host) is { } uplink ? ", second adapter on " + uplink : "")
                    + (machine.NeedsTpm ? ", virtual TPM" : "") + ".")]),
            new("Set it up",
                "Finish Windows setup in " + machine.Name + ", then give it its name" + (machine.Address is null ? "" : " and address") + ". When it has restarted, mark it built.",
                setup,
                Instructions: machine.IsClient ? [(LabEnvironment.Win11AccountTitle, LabEnvironment.Win11LocalAccountHyperV)] : null)
        };

        var window = new ImportObservationWindow("Build " + machine.Name, machine.Name, null, _ => ParseResult<string>.Fail(["Nothing to import."]), askForNote: false) { Owner = this };
        window.AddGuide(steps, "");
        AttachGuideDelivery(window, "build-" + machine.Key, "Build " + machine.Name, machine.Name);
        window.UseFinish("Mark " + machine.Name + " built");
        var opened = DateTimeOffset.Now;
        var finished = window.ShowDialog() == true;
        LogGuide(LabActivity.Build, machine.Name, window, opened);
        if (!finished)
        {
            SaveProject();
            StatusText.Text = window.Ending == GuideEnding.Stopped
                ? "Stopped at " + (window.Outcomes.LastOrDefault().Step ?? "the host check") + ". " + machine.Name + " is not marked built."
                : machine.Name + " is not marked built.";
            ShowStep(_stepIndex);
            return;
        }

        // One time for both: a guide that patched the template did so before it created this VM.
        var now = DateTimeOffset.Now;
        LabHost.MarkBuilt(_project, machine, now, existed: window.Ending == GuideEnding.AlreadyDone);
        if (window.Ending == GuideEnding.Finished && window.Outcomes.Contains(("Prepare the host", "done")))
            LabHost.MarkPrepared(_project, scriptSha, iso is null ? template : null, now,
                patched: patch != null && window.Confirmed(patch), readOnly: protect != null && window.Confirmed(protect));
        SaveProject();
        ShowSaved(machine.Name + " is marked built", "Its name stays. Collect its readiness on Read the servers when you are ready.");
        ShowStep(_stepIndex);
    }

    /// <summary>
    /// How this lab carries files to and from an offline machine: the disk, the USB drive, or null for copy and paste,
    /// with the Hyper-V host when the VMs are built there.
    /// </summary>
    private (string? Carrier, HyperVHost? Host) Transfer(LabMachine machine, LabInventoryPlan plan)
    {
        if (_project is null || !machine.Offline || LabTransfer.Method(_project) is not ({ } method and (LabTransfer.Vhd or LabTransfer.Usb)))
            return (null, null);
        var hyperV = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild) == "hyperv";
        return (method, hyperV ? _project.HyperVHost ?? LabHost.Suggested(plan) : null);
    }

    /// <summary>Where the lines that fill and move the disk or drive run.</summary>
    private static string HostSide(HyperVHost? host) => host is null ? "On the computer with the USB drive" : "On the Hyper-V host";

    /// <summary>The once-only line that readies the disk or labels the drive.</summary>
    private GuideCommand TransferReady(string carrier, HyperVHost? host)
    {
        if (carrier == LabTransfer.Vhd && host is not null)
        {
            var create = LabTransfer.CreateDisk(host);
            return new GuideCommand(GuideActions.Host("New-TransferDisk", GuideKind.Transfer), "On the host: create the transfer disk", create, create,
                "Once per lab: an 8 GB dynamic VHDX labeled " + LabTransfer.Label + ", " + LabTransfer.DiskPath(host) + ". If it is there, the line says so and changes nothing.",
                _project?.HostPrepared?.TransferDiskCreated == true);
        }

        return new GuideCommand(new GuideAction(host is null ? "ADMIN" : "HOST", "Set-TransferLabel", GuideKind.Input, Optional: true), "Label the USB drive " + LabTransfer.Label, LabTransfer.LabelUsb, LabTransfer.LabelUsb,
            "If already labeled " + LabTransfer.Label + ", skip this action. Otherwise replace E with the intended USB drive letter.",
            false);
    }

    /// <summary>The host line that fills the disk or drive from a folder and hands it to a VM, or null when it is plugged in by hand.</summary>
    private static GuideCommand? TransferIn(string carrier, HyperVHost? host, string folder, LabMachine target)
    {
        if (LabTransfer.ToVm(carrier, host, folder, target.Name) is not { } put)
            return null;
        var what = carrier == LabTransfer.Vhd ? "the transfer disk" : "the USB drive";
        return new GuideCommand(new GuideAction(host is null ? "ADMIN" : "HOST", "Send-TransferFiles", GuideKind.Transfer, target.Name),
            host is null ? "Put them on the USB drive" : "On the host: put them on " + what + " and give it to " + target.Name,
            put,
            put,
            "It replaces what " + what + " carried with " + folder + (host is null ? ". Then move the drive to " + target.Name + "." : ", then attaches it to " + target.Name + ". Only one machine has it at a time."));
    }

    /// <summary>The host line that moves the disk or drive from one VM to the next, or null when it moves by hand.</summary>
    private static GuideCommand? TransferMove(string carrier, HyperVHost? host, LabMachine from, LabMachine to)
    {
        if (LabTransfer.Between(carrier, host, from.Name, to.Name) is not { } move)
            return null;
        return new GuideCommand(GuideActions.Host("Move-DiskTo" + to.Name, GuideKind.Transfer, to.Name), "On the host: move it from " + from.Name + " to " + to.Name, move, move,
            "It detaches it from " + from.Name + ", which took it offline, and attaches it to " + to.Name + ".");
    }

    /// <summary>The host line that gives the disk or drive to a VM that wants to put files on it.</summary>
    private static GuideCommand? TransferAttach(string carrier, HyperVHost? host, LabMachine target)
    {
        var attach = carrier == LabTransfer.Vhd && host is not null ? LabTransfer.Attach(host, target.Name)
            : carrier == LabTransfer.Usb && host is not null ? LabTransfer.UsbAttach(target.Name)
            : null;
        return attach is null ? null : new GuideCommand(GuideActions.Host("Connect-TransferDisk", GuideKind.Transfer, target.Name), "On the host: give it to " + target.Name, attach, attach,
            "If another VM still has it, take it offline there and detach it first.");
    }

    /// <summary>The host line that takes the disk or drive back, or null when it is unplugged by hand.</summary>
    private static GuideCommand? TransferDetach(string carrier, HyperVHost? host, LabMachine target)
    {
        var detach = carrier == LabTransfer.Vhd && host is not null ? LabTransfer.Detach(host, target.Name)
            : carrier == LabTransfer.Usb && host is not null ? LabTransfer.UsbDetach(target.Name)
            : null;
        return detach is null ? null : new GuideCommand(GuideActions.Host("Disconnect-TransferDisk", GuideKind.Transfer, target.Name), "On the host: take it back from " + target.Name, detach, detach,
            "Run it after the line in " + target.Name + " took it offline. The next guide attaches it again.");
    }

    /// <summary>The line inside a VM that brings the disk or drive online and copies its files into the working directory.</summary>
    private GuideCommand TransferOpen(LabMachine target, bool hyperV, string[] expected, bool updates = false)
    {
        var dest = LabWorkspace.Folder(_project);
        var open = LabTransfer.OpenInVmTo(dest, expected, updates);
        return new(GuideActions.Exchange(target, false), "In " + target.Name + ": copy what it carries into " + dest, open, open,
            (hyperV ? "Paste it with Enhanced session, or use " + LabHost.TypedPaste + " " : "Type or paste it. ")
            + "If needed, bring only the verified " + LabTransfer.Label + " disk online in Disk Management. The command copies the expected files and lists " + dest + ".");
    }

    /// <summary>The line inside a VM that puts files on the disk or drive and takes it offline.</summary>
    private GuideCommand TransferClose(LabMachine target, IReadOnlyList<string> files, string what)
    {
        var close = LabTransfer.CloseInVmFrom(LabWorkspace.Folder(_project), files);
        return new GuideCommand(GuideActions.Exchange(target, true, files),
            files.Count == 0 ? "In " + target.Name + ": take it offline" : "In " + target.Name + ": put " + what + " on it and take it offline",
            close,
            close,
            files.Count == 0
                ? "Take it offline before the host detaches it, so nothing is left half-written."
                : "It replaces what it carried with " + what + ", lists them, and takes it offline before the host detaches it.");
    }

    /// <summary>One paste that creates the folder and writes a script there from a here-string.</summary>
    private static GuideCommand SaveScriptCommand(string[] destinations, string scriptPath, string folder, string note, string? receiveOn = null)
    {
        var script = File.ReadAllText(scriptPath).TrimEnd();
        var fileName = Path.GetFileName(scriptPath);
        var lineCount = script.Split('\n').Length;
        var prepare = "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(folder) + " | Out-Null; " + LabHost.Location(folder);
        var save = "'@ | Set-Content -LiteralPath " + LabHost.Quote(Path.Combine(folder, fileName)) + " -Encoding ASCII" + Environment.NewLine
            + "Write-Host 'Saved " + folder + "\\" + fileName + "'";
        return new GuideCommand(GuideActions.Support(destinations),
            "Create " + folder + " and save " + fileName + " there",
            prepare + Environment.NewLine + "@'" + Environment.NewLine + "    ... the " + lineCount + " lines of " + fileName + " ..." + Environment.NewLine + save,
            prepare + Environment.NewLine + "@'" + Environment.NewLine + script + Environment.NewLine + save,
            "Copy puts the whole script between @' and '@, so one paste writes the file. " + note,
            Support: new GuideSupport(fileName, File.ReadAllBytes(scriptPath), folder, destinations, receiveOn));
    }

    /// <summary>A collapsed section at the bottom of a step. It stays open across re-renders once opened.</summary>
    private UIElement ManualSection(string key, string title, string detail, IReadOnlyList<UIElement> content)
    {
        var open = _openManual.Contains(key);
        var body = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        foreach (var element in content)
            body.Children.Add(element);
        var chevron = new TextBlock
        {
            Text = open ? "\uE70D" : "\uE76C",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = detail, Foreground = (Brush)FindResource("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var header = new DockPanel();
        DockPanel.SetDock(chevron, Dock.Left);
        header.Children.Add(chevron);
        header.Children.Add(text);
        var toggle = new Button
        {
            Content = header,
            Style = (Style)FindResource("RowButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10, 14, 10)
        };
        AutomationProperties.SetAutomationId(toggle, "ManualSteps");
        AutomationProperties.SetName(toggle, title);
        toggle.Click += (_, _) =>
        {
            var opening = body.Visibility != Visibility.Visible;
            if (opening)
                _openManual.Add(key);
            else
                _openManual.Remove(key);
            body.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = opening ? "\uE70D" : "\uE76C";
        };
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(toggle);
        panel.Children.Add(body);
        return panel;
    }

    /// <summary>
    /// The guide for one server: put the script on it (and name and address it, if that is not done), run it with the
    /// JSON left on the clipboard, then import. Foundry runs none of it.
    /// </summary>
    private void CollectReadiness(LabMachine machine, LabInventoryPlan plan)
    {
        if (_project is null)
            return;
        var module = _workspace.Journeys.Modules.First(item => item.Id == ObservationStore.ReadinessModule);
        var scriptPath = Path.Combine(_workspace.ContentRoot, (module.Script ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(scriptPath))
        {
            JourneyError.Text = "The readiness script is missing from this build.";
            return;
        }

        var fileName = Path.GetFileName(scriptPath);
        var folder = LabWorkspace.Folder(_project);
        var putScript = SaveScriptCommand([GuideActions.Destination(machine)], scriptPath, folder, "To read it first, open Manual steps on the step and use Show script.");
        var first = new List<GuideCommand>();
        var vmBuild = DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild);
        var hyperV = vmBuild == "hyperv" && machine.Source == MachineSource.Build;
        if (hyperV)
        {
            // Create the VMs named and addressed it. Here the console is the way in, and for an offline VM the only one.
            var console = "vmconnect.exe localhost " + machine.Name;
            first.Add(new GuideCommand(GuideActions.Console(machine),
                "On the Hyper-V host: open its console",
                console,
                console,
                (machine.Offline ? machine.Name + " is offline, so its console is the only way in. " : "")
                    + "Turn on View > Enhanced session so a paste reaches the VM; otherwise use " + LabHost.TypedPaste));
        }
        else if (!LabEnvironment.IsVirtualized(vmBuild))
        {
            // Only a lab on your own machines lacks a separate VM setup step.
            var address = LabCommands.Addresses(plan, vmBuild, workDir: folder)?.Lines
                .FirstOrDefault(line => line.AutomationId == "AddressFor-" + machine.Key);
            if (address?.Command is { } addressCommand)
            {
                first.Add(new GuideCommand(GuideActions.On(machine, machine.Offline ? "Set-ComputerName" : "Set-NetworkAndComputerName", GuideKind.Restart, optional: true),
                    "Set its address and name, if you have not yet",
                    addressCommand,
                    addressCommand,
                    "It restarts the server; sign in again afterwards."));
            }
        }

        var output = ReadinessOutputPath(machine.Name);
        var rawTransfer = Transfer(machine, plan);
        var hasOfflineCarrier = rawTransfer.Carrier is not null;
        var initialDelivery = !string.IsNullOrWhiteSpace(_project.EnvironmentPrep?.DeliveryMode)
            ? LabEnvironment.DeliveryMode(_project)
            : hasOfflineCarrier ? LabGuideExport.ModeOfflineTransfer : LabGuideExport.ModeCopyPaste;
        var from = Path.Combine(folder, "from-" + machine.Name, Guid.NewGuid().ToString("N")[..12]);
        var hostJson = from + "\\" + Path.GetFileName(output);

        List<GuideStep> BuildReadinessSteps(string deliveryMode)
        {
            var useCarrier = deliveryMode == LabGuideExport.ModeOfflineTransfer && hasOfflineCarrier;
            if (useCarrier && rawTransfer.Carrier is { } carrier)
            {
                var transferHost = rawTransfer.Host;
                var into = LabGuideExport.NewHandoffFolder(folder, machine.Name);
                var fill = new List<GuideCommand>
                {
                    TransferReady(carrier, transferHost),
                    SaveScriptCommand([transferHost is null ? "ADMIN" : "HOST"], scriptPath, into, "Carry the readiness collector to " + machine.Name + ".", GuideActions.Destination(machine))
                };
                if (TransferIn(carrier, transferHost, into, machine) is { } put)
                    fill.Add(put);
                var inVm = new List<GuideCommand>();
                if (hyperV)
                    inVm.Add(first[0]);
                inVm.Add(TransferOpen(machine, hyperV, [fileName]));
                var collect = LabWorkspace.CreateFolderCommand(folder) + "; " + LabHost.Location(folder) + "; " + ReadinessCommand(machine);
                var back = LabTransfer.FromVm(carrier, transferHost, machine.Name, from, [Path.GetFileName(output)]);
                var runCommands = new List<GuideCommand>
                {
                    new(GuideActions.On(machine, "Get-ServerReadiness", GuideKind.Collection), "Run " + fileName, collect, collect,
                        "It writes " + output + ". If Windows says running scripts is disabled, run Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned first."),
                    TransferClose(machine, [Path.GetFileName(output)], "the JSON")
                };
                if (back is not null)
                {
                    runCommands.Add(new GuideCommand(new GuideAction(transferHost is null ? "ADMIN" : "HOST", "Receive-Readiness", GuideKind.Transfer, machine.Name),
                        transferHost is null ? "Copy it off the USB drive" : "On the host: retrieve the JSON",
                        back,
                        back,
                        (transferHost is null ? "Plug the drive into this computer first. " : "") + "Bring " + hostJson + " to Foundry and choose the file on the next page."));
                }

                return
                [
                    new GuideStep("Put the script on the disk",
                        HostSide(transferHost) + ", open Windows PowerShell as an administrator. " + machine.Name + " has no network, so the script travels on " + LabTransfer.Describe(carrier) + ".",
                        fill),
                    new GuideStep("Open it on " + machine.Name,
                        (hyperV ? "Open " + machine.Name + "'s console on the Hyper-V host" : "Plug the USB drive into " + machine.Name + ", sign in at its console")
                            + ", sign in, open Windows PowerShell as an administrator, and copy the script in.",
                        inVm),
                    new GuideStep("Run it",
                        "In the same window, run the collection as " + ObservationStore.RoleLabel(machine.ReadinessRole) + ". It only reads the computer. Then put the JSON on the disk and bring it to the host.",
                        runCommands)
                ];
            }

            var manual = deliveryMode == LabGuideExport.ModeOfflineTransfer;
            var copyFirst = new List<GuideCommand>(first) { putScript };
            var run = LabWorkspace.CreateFolderCommand(folder) + "; " + LabHost.Location(folder) + "; " + ReadinessCommand(machine)
                + (manual ? "" : "; if ($?) { Get-Content -LiteralPath " + LabHost.Quote(output) + " -Raw | Set-Clipboard; Write-Host 'The JSON is on the clipboard. Paste it into Foundry.' }");
            return
            [
                new(
                    "Put the script on it",
                    (hyperV
                        ? "Open " + machine.Name + "'s console on the Hyper-V host" + (machine.Offline ? "" : " (or use Remote Desktop)") + ", sign in, open Windows PowerShell as an administrator, and paste each block."
                        : "Sign in to " + machine.Name + (machine.Offline ? " at its console" : " from its console or Remote Desktop") + ", open Windows PowerShell as an administrator, and paste each block."
                            + (machine.Offline && !manual && vmBuild == LabEnvironment.HostingVmware ? " " + LabVmware.ConsoleTransfer : "")),
                    copyFirst),
                new(
                    "Run it",
                    "In the same window, run the collection as " + ObservationStore.RoleLabel(machine.ReadinessRole) + ". It only reads the computer. "
                        + (manual ? "Bring " + output + " to Foundry and choose the file on the next page." : "When it finishes, the JSON is on the clipboard."),
                    [new GuideCommand(GuideActions.On(machine, "Get-ServerReadiness", GuideKind.Collection),
                        "Run " + fileName + (manual ? " and return the JSON file" : " and copy what it wrote"),
                        run,
                        run,
                        "If Windows says running scripts is disabled (the Windows 11 default), run Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned first. It lasts only for that window.")])
            ];
        }

        ImportObservation(
            ObservationStore.ReadinessModule,
            "Collect readiness for " + machine.Name,
            machine.Name,
            output,
            machine.ReadinessRole,
            guide: BuildReadinessSteps(initialDelivery),
            activitySubject: machine.Name,
            hasOfflineCarrier: hasOfflineCarrier,
            initialDeliveryMode: initialDelivery,
            rebuildSteps: BuildReadinessSteps);
    }

    /// <summary>Where the readiness command on a server writes its file.</summary>
    private string ReadinessOutputPath(string serverName) => LabWorkspace.Folder(_project) + "\\server-readiness-" + serverName + ".json";

    private void ImportObservation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string moduleId)
            return;
        var directoryCheck = moduleId == ObservationStore.DirectoryCheckModule;
        ImportObservation(
            moduleId,
            directoryCheck ? "Import the directory check" : "Import readiness",
            directoryCheck ? "the domain controller" : null,
            directoryCheck ? LabWorkspace.Folder(_project) + "\\directory-check.json" : null);
    }

    private void ImportSample_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string moduleId)
            return;

        var path = moduleId == ObservationStore.ReadinessModule
            ? _workspace.SyntheticReadinessPath
            : _workspace.SyntheticDirectoryCheckPath;
        ImportObservation(moduleId, "Import a labeled sample", null, null, samplePath: path);
    }

    /// <summary>Opens the import window, where the JSON is pasted or its file chosen, then keeps it.</summary>
    /// <param name="serverName">The server the file comes from, or null.</param>
    /// <param name="serverPath">Where the script wrote the file on that server, for the clipboard command, or null.</param>
    /// <param name="expectedRole">The readiness row the import came from, or null. A file for another role is kept for its own role, and the status says so.</param>
    /// <param name="samplePath">A file to open the window with, as the labeled sample does.</param>
    private void ImportObservation(
        string moduleId,
        string title,
        string? serverName,
        string? serverPath,
        string? expectedRole = null,
        string? samplePath = null,
        IReadOnlyList<GuideStep>? guide = null,
        string? activitySubject = null,
        bool hasOfflineCarrier = false,
        string? initialDeliveryMode = null,
        Func<string, IReadOnlyList<GuideStep>>? rebuildSteps = null)
    {
        if (_project is null || _projectPath is null)
            return;

        var project = _project;
        var askForNote = moduleId == ObservationStore.ReadinessModule;
        var window = new ImportObservationWindow(title, serverName, serverPath, json =>
        {
            var preview = ObservationStore.Preview(json, project);
            // A row expects its own role. Say so before Import when the file was collected for another.
            if (preview.IsSuccess && expectedRole is not null
                && DocumentReader.Read<ServerReadinessDocument>(json, ServerReadinessDocument.Version).Value?.IntendedRole is { } role
                && role != expectedRole)
            {
                return ParseResult<string>.Ok("Heads up: this file was collected for " + ObservationStore.RoleLabel(role) + ", not "
                    + ObservationStore.RoleLabel(expectedRole) + ". Import keeps it for " + ObservationStore.RoleLabel(role) + ".\n" + preview.Value);
            }

            return preview;
        }, askForNote) { Owner = this };
        if (samplePath is not null)
            window.LoadFile(samplePath);
        if (guide is not null)
        {
            window.SetCopyStep("If the JSON is not on the clipboard, run this on " + (serverName ?? "the server"));
            window.AddGuide(guide, "Import");
            AttachGuideDelivery(window, "collect-" + moduleId, title, activitySubject ?? serverName, initialDeliveryMode, rebuildSteps);
        }
        var opened = DateTimeOffset.Now;
        var accepted = window.ShowDialog() == true;
        if (activitySubject is not null)
        {
            LogGuide(LabActivity.Collect, activitySubject, window, opened);
            SaveProject();
        }

        if (!accepted)
        {
            StatusText.Text = "Import cancelled.";
            if (activitySubject is not null)
                ShowStep(_stepIndex);
            return;
        }

        var json = window.Json;
        var errors = ObservationStore.Keep(_project, json, _projectPath, moduleId, DateTimeOffset.Now, askForNote ? window.Note : null);
        if (errors.Count > 0)
        {
            JourneyError.Text = string.Join(" ", errors);
            return;
        }

        if (moduleId == ObservationStore.ReadinessModule)
            JourneyPlanner.ReopenStaleCas(_workspace.Journeys, _project, DateTimeOffset.Now);
        // The guide that carried the JSON out went through creating the transfer disk.
        if (hasOfflineCarrier && window.CompletedTransfer)
            LabHost.MarkTransferDisk(_project, DateTimeOffset.Now);
        SaveProject();
        JourneyError.Text = "";
        var imported = _project.Observations.LastOrDefault(item => item.ModuleId == moduleId);
        StatusText.Text = imported?.Host is { Length: > 0 }
            ? "Imported " + imported.Host + " (" + ObservationStore.RoleLabel(imported.Role) + "). The step is not recorded."
            : "Observation imported. The step is not recorded.";
        if (expectedRole is not null && imported?.Role is { } role && role != expectedRole)
        {
            StatusText.Text = "That file was collected for " + ObservationStore.RoleLabel(role) + ", not " + ObservationStore.RoleLabel(expectedRole)
                + ", so it is kept for " + ObservationStore.RoleLabel(role) + ". The step is not recorded.";
        }
        ShowStep(_stepIndex);
    }

    private void RenderForestChoice(IReadOnlyDictionary<string, string> answers)
    {
        if (_project is null)
            return;

        var (left, right) = QuestionRow();
        _questionTarget = left;
        AddQuestionHeader(
            "lab-directory-mode",
            "Where does this lab's Active Directory come from?",
            "Existing skips the forest build. No AD integration also hides the AD-integrated CA steps.",
            "Existing uses the directory that is already there. With no AD integration, a one-tier design uses a standalone root and a two-tier design uses a standalone issuing CA. Server readiness still runs either way. Foundry never contacts a domain.",
            required: false);
        _questionTarget = right;
        var combo = new ComboBox { Tag = JourneyPlanner.QuestionForest, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(combo, "Question-lab-directory-mode");
        var newForest = new ComboBoxItem
        {
            Content = "New lab AD: build the forest in this lab  \u2605 lab default",
            Tag = JourneyPlanner.ForestNew,
            FontWeight = FontWeights.SemiBold,
            Foreground = Teal
        };
        AutomationProperties.SetName(newForest, "New lab AD: build the forest in this lab");
        AutomationProperties.SetHelpText(newForest, "The lab default");
        combo.Items.Add(newForest);
        combo.Items.Add(new ComboBoxItem
        {
            Content = "Existing lab AD: the forest is already there",
            Tag = JourneyPlanner.ForestExisting
        });
        combo.Items.Add(new ComboBoxItem
        {
            Content = "No AD integration: CAs stay off the domain",
            Tag = JourneyPlanner.ForestNone
        });
        // The shown value wins over the saved one, so a re-render keeps what the person just picked.
        var selected = answers.TryGetValue(JourneyPlanner.QuestionForest, out var shown) ? shown : JourneyPlanner.ForestNew;
        foreach (ComboBoxItem item in combo.Items)
        {
            if (item.Tag is string tag && tag == selected)
            {
                combo.SelectedItem = item;
                break;
            }
        }

        combo.SelectionChanged += QuestionChanged;
        _questionTarget.Children.Add(combo);
        EndQuestionRow();
    }

    private void WriteDesignIntro()
    {
        if (_project is null)
            return;

        var mode = CurrentForestMode() ?? JourneyPlanner.ForestMode(_project);
        IntakeIntro.Text = mode switch
        {
            JourneyPlanner.ForestExisting =>
                "Finish each section, then record the design. Forest steps are hidden because the lab already has AD. Nothing here installs a CA.",
            JourneyPlanner.ForestNone =>
                "Finish each section, then record the design. AD-integrated steps are hidden. Nothing here installs a CA.",
            _ =>
                "Finish each section, then record the design. Nothing here creates a domain or installs a CA."
        };
    }

    private void RenderObservationTable(IReadOnlyList<Observation> rows)
    {
        JourneyHost.Children.Add(new TextBlock
        {
            Text = "Imported servers",
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Margin = new Thickness(0, 4, 0, 4)
        });
        JourneyHost.Children.Add(new TextBlock
        {
            Text = "Import each server once for its role. Importing the same computer and role again replaces that row. A short description is optional. Import does not record the step.",
            Foreground = (Brush)FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        if (rows.Count == 0)
            return;

        var ordered = rows
            .OrderBy(item => item.Role switch
            {
                "domain-controller" => 0,
                "root-ca" => 1,
                "enterprise-ca" => 2,
                "publication" => 3,
                _ => 4
            })
            .ThenBy(item => item.Host, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(grid, "ObservationTable");
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        AddObservationRow(grid, 0, "Server", "Role", "Description", header: true);
        for (var index = 0; index < ordered.Count; index++)
        {
            var row = ordered[index];
            AddObservationRow(
                grid,
                index + 1,
                string.IsNullOrWhiteSpace(row.Host) ? "—" : row.Host,
                ObservationStore.RoleLabel(row.Role),
                string.IsNullOrWhiteSpace(row.Note) ? "—" : row.Note,
                header: false);
        }

        JourneyHost.Children.Add(new Border
        {
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.White,
            Child = grid,
            Margin = new Thickness(0, 0, 0, 8)
        });
    }

    private static void AddObservationRow(Grid grid, int row, string server, string role, string note, bool header)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var cells = new[] { server, role, note };
        for (var column = 0; column < cells.Length; column++)
        {
            var block = new TextBlock
            {
                Text = cells[column],
                FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(10, 6, 10, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            var cell = new Border
            {
                Background = header ? StepBadge : Brushes.Transparent,
                BorderBrush = CommandLine,
                BorderThickness = new Thickness(0, 0, column == cells.Length - 1 ? 0 : 1, 1),
                Child = block
            };
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
    }

    private void RenderObservationAssessment(IReadOnlyList<Observation> rows)
    {
        foreach (var row in rows)
        {
            var who = ObservationStore.Describe(row) + (row.Synthetic ? " (synthetic)" : "");
            if (row.Status is null)
            {
                JourneyHost.Children.Add(new TextBlock
                {
                    Text = who + " was imported before Foundry evaluated observations. Import it again.",
                    TextWrapping = TextWrapping.Wrap,
                    Style = (Style)FindResource("ErrorText")
                });
                continue;
            }

            foreach (var blocker in row.Blockers)
            {
                JourneyHost.Children.Add(new TextBlock
                {
                    Text = "Blocker: " + blocker,
                    TextWrapping = TextWrapping.Wrap,
                    Style = (Style)FindResource("ErrorText")
                });
            }

            foreach (var note in row.Notes)
            {
                JourneyHost.Children.Add(new TextBlock
                {
                    Text = "Note: " + note,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }
        }
    }

    private readonly record struct TailoredCommands(Border Card, string GenericMarker);

    /// <summary>
    /// Commands built from the design inventory: one readiness command per server, or the Hyper-V script lines.
    /// Null when the step has none.
    /// </summary>
    private TailoredCommands? DesignCommands(string moduleId)
    {
        if (_project is null)
            return null;

        var plan = LabInventory.Plan(_project);
        var stack = new StackPanel();
        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 6),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack
        };
        AutomationProperties.SetAutomationId(card, "DesignCommands-" + moduleId);

        void Heading(string text, string note)
        {
            stack.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                FontSize = 15,
                Margin = new Thickness(0, stack.Children.Count > 0 ? 12 : 0, 0, 0)
            });
            stack.Children.Add(new TextBlock
            {
                Text = note,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 10)
            });
        }

        void Label(string text, string automationId)
        {
            var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 4) };
            AutomationProperties.SetAutomationId(label, automationId);
            stack.Children.Add(label);
        }

        void AddLines(LabCommandSet set)
        {
            foreach (var line in set.Lines)
            {
                Label(line.Label, line.AutomationId);
                if (line.Command is null && !string.IsNullOrWhiteSpace(line.Detail))
                    stack.Children.Add(Muted(line.Detail, 12));
                if (line.Command is not null)
                    stack.Children.Add(CommandBlock(line.Command));
            }
        }

        // Fixed addresses come before readiness: the readiness file then shows them, and DNS and the CAs rely on them.
        void AddAddresses()
        {
            if (LabCommands.Addresses(plan, DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild), initDataDisk: LabWorkspace.UseDataDisk(_project), workDir: LabWorkspace.Folder(_project)) is not { } addresses)
                return;
            Heading("Name and address each machine", addresses.Note);
            AddServerRows("addresses", addresses.Lines
                .Where(line => line.Command is not null)
                .Select(line => (line.Label, line.Detail, line.AutomationId, line.Command!))
                .ToList());
        }

        // One collapsed row per server, with Copy on the row, and Expand all above them.
        void AddServerRows(string group, IReadOnlyList<(string Label, string? Detail, string AutomationId, string Command)> rows, Func<int, (Button? Extra, Observation? Observed)>? more = null)
        {
            var setters = new List<Action<bool>>();
            var toggle = new Button
            {
                Content = "Expand all",
                Style = Chip("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(28, 0, 0, 6)
            };
            AutomationProperties.SetAutomationId(toggle, "ExpandAll-" + group);
            var expanded = false;
            toggle.Click += (_, _) =>
            {
                expanded = !expanded;
                foreach (var set in setters)
                    set(expanded);
                toggle.Content = expanded ? "Collapse all" : "Expand all";
            };
            if (rows.Count > 1)
                stack.Children.Add(toggle);
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var (extra, observed) = more?.Invoke(index) ?? (null, null);
                var (element, setExpanded) = ServerCommandRow(row.Label, row.Detail, row.AutomationId, row.Command, extra, observed);
                setters.Add(setExpanded);
                stack.Children.Add(element);
            }
        }

        switch (moduleId)
        {
            case ObservationStore.ReadinessModule:
            {
                var machines = plan.ToRead;
                if (machines.Count == 0)
                    return null;
                // The VM steps show the address lines for Hyper-V and VMware; a machine built another way gets them here.
                if (!LabEnvironment.IsVirtualized(DesignAnswers.Value(_project, DesignAnswers.QuestionVmBuild)))
                {
                    if (LabCommands.BuildSheet(plan, DesignAnswers.Latest(_project.Answers)) is { } sheet)
                    {
                        Heading("Machine build sheet", sheet.Note);
                        AddLines(sheet);
                    }

                    AddAddresses();
                }
                Heading("Commands for your design", "Run each server's line on that server, in " + LabWorkspace.Folder(_project) + ". Then import its JSON with Collect, step 3.");
                AddServerRows("readiness", machines.Select(machine => (
                    machine.Name,
                    (string?)machine.Title,
                    "ReadinessCommand-" + machine.ReadinessRole!,
                    ReadinessCommand(machine))).ToList());

                return new TailoredCommands(card, "-IntendedRole");
            }
            case LabJoin.Module:
            {
                var members = LabJoin.ToJoin(plan);
                if (members.Count == 0)
                    return null;
                var workDir = LabWorkspace.Folder(_project);
                Heading("Commands for your design", "Run each server's line on that server, in " + workDir + ", as an administrator. Restart it afterwards, then check it with the last line.");
                AddServerRows("join", members.Select(machine => (
                    machine.Name,
                    (string?)machine.Title,
                    "JoinCommand-" + machine.Key,
                    LabHost.Location(workDir) + "; " + LabJoin.Line(_project, plan, machine))).ToList());
                stack.Children.Add(CommandBlock(LabJoin.Verify));
                return new TailoredCommands(card, "-DomainName lab.example");
            }
            case "lab-ad-ds-dns" or "lab-child-domain":
            {
                // The forest scripts read the directory from a target file. One paste writes it, then the next runs the script.
                if (DirectoryTarget.Json(_project) is not { } json)
                    return null;
                var workDir = LabWorkspace.Folder(_project);
                var child = moduleId == "lab-child-domain";
                var dc = plan.Machines.FirstOrDefault(machine => machine.Key == (child ? LabNames.ChildDomainController : LabNames.DomainController));
                var made = child ? DirectoryTarget.Domain(_project) : DirectoryTarget.ForestRoot(_project);
                Heading("Commands for your design", "On " + (dc?.Name ?? "the domain controller") + ", in an elevated Windows PowerShell: save the target file, then run the script. It creates "
                    + made + (child ? ", a child of " + DirectoryTarget.ForestRoot(_project) + ", and asks for a forest root Enterprise Admin." : DirectoryTarget.HasChild(_project) ? ", the forest root. The child domain comes next, on LAB-DC02." : ", the lab's only domain.")
                    + " It does not restart; restart it yourself.");
                var save = "New-Item -ItemType Directory -Force -Path " + LabHost.Quote(workDir) + " | Out-Null; " + LabHost.Location(workDir) + Environment.NewLine
                    + "@'" + Environment.NewLine + json + Environment.NewLine + "'@ | Set-Content -LiteralPath " + LabHost.Quote(workDir + "\\lab-directory.target.json") + " -Encoding ASCII";
                Label("Save lab-directory.target.json", "TargetFile-" + moduleId);
                stack.Children.Add(CommandBlock(save));
                Label("Run " + (child ? "New-LabChildDomain.ps1" : "New-LabDirectory.ps1"), "DirectoryCommand-" + moduleId);
                stack.Children.Add(CommandBlock(LabHost.Location(workDir) + "; .\\" + (child ? "New-LabChildDomain.ps1" : "New-LabDirectory.ps1") + " -Lab -TargetPath " + LabHost.PathArg(workDir + "\\lab-directory.target.json")));
                return new TailoredCommands(card, "-TargetPath ");
            }
            case LabCa.EnterpriseRoot or LabCa.Root or LabCa.Enterprise or LabCa.Root2 or LabCa.Enterprise2 or LabCa.Root3 or LabCa.Enterprise3:
            {
                if (LabCa.Machine(plan, moduleId) is not { } ca || LabCa.KeyAlgorithm(_project, moduleId) is not { } key)
                    return null;
                if (CaPreflight.Problem(_project, moduleId) is { } problem)
                {
                    Heading("CA installation blocked", problem);
                    return new TailoredCommands(card, LabCa.ScriptName(moduleId) + " -Lab");
                }
                var folder = LabWorkspace.Folder(_project);
                var go = LabHost.Location(folder) + "; ";
                var issuing = LabCa.Machine(plan, LabCa.EnterpriseOf(moduleId));
                var root = LabCa.Machine(plan, LabCa.RootOf(moduleId));
                if (LabCa.IsEnterprise(moduleId))
                {
                    if (root is null)
                        return null;
                    Heading("Commands for your design", "The design uses " + LabCa.Describe(key) + ". Run each line elevated, as an Enterprise Admin on " + ca.Name + ", on the machine named above it.");
                    Label(ca.Name + " · first run: write the request", "CaCommand-request");
                    stack.Children.Add(CommandBlock(go + LabCa.RequestLine(_project, moduleId)));
                    Label(root.Name + " · after copying " + LabCa.RequestFileFor(_project!, LabCa.Hierarchy(moduleId)) + " there: issue it, then gather the files for " + ca.Name, "CaCommand-approve");
                    stack.Children.Add(CommandBlock(go + LabCa.ApproveLineFor(_project!, LabCa.Hierarchy(moduleId))));
                    stack.Children.Add(CommandBlock(LabCa.GatherLine(_project!, ca, LabCa.Hierarchy(moduleId))));
                    Label(ca.Name + " · after copying those files into " + folder + ": second run", "CaCommand-install");
                    stack.Children.Add(CommandBlock(go + LabCa.InstallSubordinateLine(_project!, root, moduleId)));
                }
                else
                {
                    Heading("Commands for your design", "The design uses " + LabCa.Describe(key) + ". Run on " + ca.Name + " in an elevated Windows PowerShell"
                        + (moduleId == LabCa.EnterpriseRoot ? ", as an Enterprise Admin." : ", signed in as the local Administrator."));
                    Label(ca.Name + " · " + ca.Title, "CaCommand-" + moduleId);
                    stack.Children.Add(CommandBlock(go + LabCa.InstallLine(_project, plan, moduleId)));
                    if (LabCa.IsRoot(moduleId) && issuing is not null && !CaPreflight.Applies(_project)
                        && CaPreflight.Problem(_project, LabCa.EnterpriseOf(moduleId)) == null)
                    {
                        Label(ca.Name + " · later, on the Enterprise CA step: issue " + issuing.Name + "'s request, then gather its files", "CaCommand-approve");
                        stack.Children.Add(CommandBlock(go + LabCa.ApproveLineFor(_project!, LabCa.Hierarchy(moduleId))));
                        stack.Children.Add(CommandBlock(LabCa.GatherLine(_project!, issuing, LabCa.Hierarchy(moduleId))));
                    }
                }

                Label("Check it (reads only). " + LabCa.Expect(key), "CaCommand-verify");
                stack.Children.Add(CommandBlock(LabCa.Verify(_project!, moduleId)));
                return new TailoredCommands(card, LabCa.ScriptName(moduleId) + " -Lab");
            }
            case LabVmware.Module:
            {
                var vmware = LabVmware.Commands(DesignAnswers.Latest(_project.Answers), plan);
                if (vmware is null)
                    return null;
                Heading("Commands for your design", vmware.Note);
                AddLines(vmware);
                AddAddresses();
                return new TailoredCommands(card, vmware.GenericMarker);
            }
            case "lab-vms":
            {
                var vms = LabCommands.Vms(plan, _project.HyperVHost);
                if (vms is null)
                    return null;
                Heading("Commands for your design", vms.Note);
                AddLines(vms);
                AddAddresses();
                return new TailoredCommands(card, vms.GenericMarker);
            }
            case "lab-tier0-hardening" or "lab-pki-jump" or "lab-adcs-roles" or "lab-ca-backup" or "lab-ndes" or "lab-cep-ces"
                or "lab-certificate-templates" or "lab-security-baseline" or "lab-network-ports" or "lab-ksp" or "lab-hw-key-protection" or "lab-virtual-smart-card"
                or "lab-server-tls" or "lab-key-archival" or "lab-nps" or "lab-kdc-check" or "lab-templates-2" or "lab-templates-3" or "lab-pqc-test"
                or LabRootCeremony.SignStep or LabRootCeremony.CrlStep or LabHsm.Module or LabHsm.PqcModule:
            {
                var commands = LabExercises.For(moduleId, _project, plan);
                if (commands is null)
                    return null;
                Heading("Commands for your design", commands.Note);
                AddLines(commands);
                return new TailoredCommands(card, commands.GenericMarker);
            }
            case "lab-pki-web" or "lab-ca-publishing" or "lab-ca-publishing-2" or "lab-ca-publishing-3" or "lab-online-responder" or "lab-online-responder-pqc":
            {
                var commands = BuildRevocationCommands(moduleId, plan);
                if (commands is null)
                    return null;
                Heading("Commands for your design", commands.Note);
                AddLines(commands);

                return new TailoredCommands(card, commands.GenericMarker);
            }
            default:
                return null;
        }
    }

    private string? CommandHint(string moduleId)
    {
        // The CA steps' commands come from the design, in the card above; a design without a lab key says so here.
        if (_project is null || !LabCa.IsCaStep(moduleId) || DesignAnswers.LabKeyAlgorithm(_project) is not null)
            return null;
        return "Record the design with RSA, ECDSA, or ML-DSA first. These scripts require -KeyAlgorithm.";
    }

    private void RenderHowTo(string howTo, Func<string, bool>? skipCommand = null)
    {
        var pieces = ScriptHowTo.Parse(howTo)
            .Where(piece => piece.Kind != "command" || skipCommand is null || !skipCommand(piece.Text))
            .ToList();
        if (pieces.Count == 0)
            return;

        JourneyHost.Children.Add(new TextBlock
        {
            Text = "How to use",
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Margin = new Thickness(0, 2, 0, 8)
        });

        var stack = new StackPanel();
        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 6),
            Margin = new Thickness(0, 0, 0, 12),
            Child = stack
        };
        foreach (var piece in pieces)
        {
            stack.Children.Add(piece.Kind switch
            {
                "step" => StepRow(piece.Text),
                "command" => CommandBlock(piece.Text),
                _ => new TextBlock
                {
                    Text = piece.Text,
                    Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 0, 0, 8)
                }
            });
        }

        JourneyHost.Children.Add(card);
    }

    private UIElement StepRow(string text)
    {
        var number = "";
        var body = text;
        var dot = text.IndexOf(". ", StringComparison.Ordinal);
        if (dot is > 0 and <= 2 && text[..dot].All(char.IsDigit))
        {
            number = text[..dot];
            body = text[(dot + 2)..];
        }

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var badge = new Grid { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        badge.Children.Add(new System.Windows.Shapes.Ellipse { Width = 22, Height = 22, Fill = StepBadge });
        badge.Children.Add(new TextBlock
        {
            Text = number,
            Foreground = TealInk,
            FontWeight = FontWeights.SemiBold,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var label = new TextBlock { Text = body, Margin = new Thickness(4, 2, 0, 0) };
        Grid.SetColumn(label, 1);
        grid.Children.Add(badge);
        grid.Children.Add(label);
        return grid;
    }

    /// <summary>
    /// A server's commands as one compact row: a chevron, the label and a short detail, and Copy. Clicking the row
    /// shows the commands. Returns the row and a way to open or close it.
    /// </summary>
    private (UIElement Row, Action<bool> SetExpanded) ServerCommandRow(
        string label,
        string? detail,
        string automationId,
        string command,
        Button? extra = null,
        Observation? observed = null)
    {
        var chevron = new TextBlock
        {
            Text = "\uE76C",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        var title = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(title, automationId);
        var headerContent = new StackPanel { Orientation = Orientation.Horizontal };
        headerContent.Children.Add(chevron);
        headerContent.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            headerContent.Children.Add(new TextBlock
            {
                Text = "· " + detail,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        var header = new Button
        {
            Content = headerContent,
            Style = (Style)FindResource("RowButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 8, 6),
            ToolTip = "Show or hide the commands"
        };
        AutomationProperties.SetAutomationId(header, "Row-" + automationId);
        AutomationProperties.SetName(header, label);

        var copy = new Button
        {
            Content = "Copy",
            Style = Chip("ChipButtonAccent"),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Copy this server's commands"
        };
        AutomationProperties.SetAutomationId(copy, "Copy-" + automationId);
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(command);
            StatusText.Text = "Copied the commands for " + label.Split(" · ")[0] + ". Foundry did not run them.";
        };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        copy.Margin = new Thickness(6, 0, 0, 0);
        // The code summary of the script or generated lines this row copies, such as a VM's address lines.
        if (CodeSummaryWindow.ForCommand(label, command, command, automationId) is { } explain)
        {
            explain.Margin = new Thickness(6, 0, 0, 0);
            explain.VerticalAlignment = VerticalAlignment.Center;
            buttons.Children.Add(explain);
        }

        buttons.Children.Add(copy);
        if (extra is not null)
            buttons.Children.Add(extra);
        Grid.SetColumn(buttons, 1);
        top.Children.Add(header);
        top.Children.Add(buttons);

        // An imported file's blockers and notes stay visible on its row, collapsed or not.
        var findings = new StackPanel { Margin = new Thickness(34, 0, 10, 0) };
        if (observed is not null)
        {
            var lines = observed.Status is null
                ? [("Imported before Foundry evaluated observations. Import it again.", true)]
                : observed.Blockers.Select(text => ("Blocker: " + text, true)).Concat(observed.Notes.Select(text => ("Note: " + text, false))).ToList();
            foreach (var (text, blocker) in lines)
            {
                var finding = new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = blocker ? (Brush)FindResource("ErrorInk") : (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 0, 0, 4)
                };
                // A panel has no automation element, so the first finding carries the id.
                if (findings.Children.Count == 0)
                    AutomationProperties.SetAutomationId(finding, "Findings-" + automationId);
                findings.Children.Add(finding);
            }
        }

        var body = CommandBlock(command, withCopy: false);
        ((FrameworkElement)body).Margin = new Thickness(8, 0, 8, 8);
        body.Visibility = Visibility.Collapsed;

        void SetExpanded(bool open)
        {
            body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = open ? "\uE70D" : "\uE76C";
        }

        header.Click += (_, _) => SetExpanded(body.Visibility != Visibility.Visible);

        var panel = new StackPanel();
        panel.Children.Add(top);
        if (findings.Children.Count > 0)
            panel.Children.Add(findings);
        panel.Children.Add(body);
        return (new Border
        {
            Background = Brushes.White,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(28, 0, 0, 6),
            Child = panel
        }, SetExpanded);
    }

    private UIElement CommandBlock(string command, bool withCopy = true)
    {
        var step = _steps.Count > _stepIndex && _stepIndex >= 0 ? _steps[_stepIndex].Id : null;
        bool Blocked()
        {
            if (_project == null || step == null || CaPreflight.Problem(_project, step) is not { } reason) return false;
            JourneyError.Text = reason;
            return true;
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var box = new TextBox
        {
            Text = command,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12.5,
            Padding = new Thickness(10, 7, 8, 7),
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0),
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        var line = new FittedScroll
        {
            Content = box,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        var copy = new Button
        {
            Content = "Copy",
            Style = Chip("ChipButtonAccent"),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Copy this command"
        };
        var border = new Border
        {
            Background = CommandFill,
            BorderBrush = CommandLine,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(28, 0, 0, 8),
            Child = grid
        };
        DataObject.AddCopyingHandler(box, (_, e) => { if (Blocked()) e.CancelCommand(); });
        copy.Click += (_, _) =>
        {
            if (Blocked()) return;
            Clipboard.SetText(command);
            copy.Content = "Copied \u2713";
            copy.Background = new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69));
            copy.BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55));
            copy.Foreground = Brushes.White;
            border.Background = new SolidColorBrush(Color.FromRgb(0xEB, 0xF0, 0xF5));
            border.BorderBrush = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            StatusText.Text = "Copied the command. Foundry did not run it.";
        };
        grid.Children.Add(line);
        if (withCopy)
        {
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // The code summary, when this block saves or runs a script or is a generated command Foundry explains.
            if (CodeSummaryWindow.ForCommand(null, command, command, null) is { } explain)
            {
                explain.Margin = new Thickness(0, 0, 6, 0);
                explain.VerticalAlignment = VerticalAlignment.Center;
                tools.Children.Add(explain);
            }

            tools.Children.Add(copy);
            Grid.SetColumn(tools, 1);
            grid.Children.Add(tools);
        }

        return border;
    }

    private void CopyScript_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || _projectPath is null || sender is not Button button || button.Tag is not string moduleId)
            return;

        var errors = ScriptCopy.CopyIntoProject(
            _project,
            _workspace.Journeys,
            moduleId,
            _workspace.ContentRoot,
            _projectPath,
            DateTimeOffset.Now);
        if (errors.Count > 0)
        {
            JourneyError.Text = string.Join(" ", errors);
            return;
        }

        SaveProject();
        JourneyError.Text = "";
        StatusText.Text = "Kept a copy in this lab's folder. Foundry did not run it.";
        ShowStep(_stepIndex);
    }

    /// <summary>Opens this step's folder in the project, keeping a copy of its scripts first when there is none.</summary>
    private void OpenScript_Click(object sender, RoutedEventArgs e)
    {
        if (_project is null || _projectPath is null || sender is not Button button || button.Tag is not string moduleId)
            return;

        var folder = ProjectArtifacts.Folder(_project, _projectPath, moduleId);
        if (folder is null)
            return;

        var copiedNow = false;
        if (!_project.ScriptArtifacts.Any(item => item.ModuleId == moduleId) || !Directory.Exists(folder))
        {
            var errors = ScriptCopy.CopyIntoProject(_project, _workspace.Journeys, moduleId, _workspace.ContentRoot, _projectPath, DateTimeOffset.Now);
            if (errors.Count > 0)
            {
                JourneyError.Text = string.Join(" ", errors);
                return;
            }

            SaveProject();
            copiedNow = true;
        }

        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        JourneyError.Text = "";
        StatusText.Text = (copiedNow ? "Kept a copy in this lab's folder and opened it." : "Opened this step's folder in the lab.") + " Foundry did not run the script.";
        if (copiedNow)
            ShowStep(_stepIndex);
    }

    /// <param name="shown">Answers to show instead of the ones on screen, such as a preset's. Null shows what is on screen.</param>
    private void RenderQuestions(IReadOnlyDictionary<string, string>? shown = null)
    {
        if (_project is null)
            return;

        var stepId = _steps.Count == 0 ? null : _steps[_stepIndex].Id;
        var answers = shown is null ? AnswersOnScreen() : new Dictionary<string, string>(shown, StringComparer.Ordinal);
        // Keep preset answers for sections that are not built, so the next draw and the stepper still see them.
        if (stepId == "design-choices")
            _designDraft = new Dictionary<string, string>(answers, StringComparer.Ordinal);

        _rendering = true;
        QuestionsHost.Children.Clear();
        SectionActionHost.Children.Clear();
        SectionActionBar.Visibility = Visibility.Collapsed;
        // The organization and description fields belong to Before you build. They are placed there when it is open.
        if (IntakeFields.Parent is Panel parent)
            parent.Children.Remove(IntakeFields);
        _questionTarget = QuestionsHost;
        _assuranceHost = null;
        var hasKeyCards = LabCaChoices.Applies(answers) || KeysFor(answers, false) != null;
        var visible = CatalogInterpreter.Visible(_workspace.Catalog, answers)
            .Where(question => !hasKeyCards || question.Id is not
                (LabKeyStorage.Question or LabKeyStorage.QuestionApi or LabKeyStorage.QuestionName or LabKeyStorage.QuestionCspName or LabKeyStorage.QuestionMlDsa
                or LabCa.QuestionRootValidity or LabCa.QuestionIssuingValidity or "ca-key-size-rsa" or "ca-key-size-ecc" or "ca-key-size-pqc"))
            // The architecture sets the hierarchy. Only a Custom lab chooses it on this page.
            .Where(question => question.Id != DesignAnswers.QuestionHierarchy || LabDesigner.Architecture(answers) == LabPresets.Custom)
            .ToList();
        var sections = stepId == "design-choices" ? DesignSections.All : [];
        if (stepId == "design-choices" && ConceptCard(stepId) is { } concept)
            QuestionsHost.Children.Add(concept);
        if (sections.Count == 0)
        {
            foreach (var question in visible.Where(question => question.Section != LabDesigner.Section))
                RenderQuestion(question, answers);
        }
        else
        {
            var sectionQuestions = visible.Where(question => question.Section != LabDesigner.Section).ToList();
            for (var index = 0; index < sections.Count; index++)
            {
                // The lab design sits above CA design, and only after the acknowledgment is saved.
                if (sections[index] == DesignSections.Ca && DesignSections.IsUnlocked(_project, DesignSections.Ca))
                    RenderDesignCard(answers);

                RenderSection(sections, index, sectionQuestions, answers);
            }
            if (_assuranceHost is { } host)
            {
                _questionTarget = host;
                RenderAssuranceCard(answers);
            }
        }

        _questionTarget = QuestionsHost;
        _rendering = false;
        if (stepId == "design-choices")
        {
            DecorateDesignForCeremony();
            RenderSidePane(answers);
        }
    }

    private void RenderQuestion(Question question, IReadOnlyDictionary<string, string> answers)
    {
        if (question.Type == QuestionType.Confirm)
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = question.Prompt, FontWeight = FontWeights.SemiBold },
                Tag = question.Id,
                IsChecked = answers.TryGetValue(question.Id, out var confirmed) && confirmed == "yes",
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(box, "Question-" + question.Id);
            AutomationProperties.SetName(box, question.Prompt);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 2) };
            row.Children.Add(box);
            if (!string.IsNullOrWhiteSpace(question.Details))
                row.Children.Add(InfoButton(question.Id, question.Prompt, question.Details));
            _questionTarget.Children.Add(row);
            var hint = question.Hint;
            if (!string.IsNullOrWhiteSpace(hint))
            {
                _questionTarget.Children.Add(new TextBlock
                {
                    Text = hint,
                    Foreground = (Brush)FindResource("Muted"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24, 0, 0, 6)
                });
            }

            return;
        }

        var (left, right) = QuestionRow();
        _questionTarget = left;
        AddQuestionHeader(question.Id, question.Prompt, question.Hint, question.Details, question.Required);
        _questionTarget = right;

        if (question.Type == QuestionType.Text)
        {
            // A URL that follows the domain shows the suggestion; it is saved only once the person changes it.
            var suggestion = UrlSuggestion(question.Id, answers) ?? NameSuggestion(question.Id, answers);
            var stored = answers.TryGetValue(question.Id, out var value) && value.Length > 0 ? value : null;
            // Manual address space shows the range the lab already uses, so the box is not blank.
            var shown = stored ?? suggestion ?? CatalogInterpreter.Default(question, answers)
                ?? (question.Id == DesignAnswers.QuestionNetwork ? LabNetwork.DefaultCidr : null);
            var box = new TextBox { Text = shown ?? "", Tag = question.Id, Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetAutomationId(box, "Question-" + question.Id);
            _questionTarget.Children.Add(box);
            // A provider name is searched in the CSP/KSP catalog, so nobody has to know the exact vendor string.
            if (question.Id is LabKeyStorage.QuestionName or LabKeyStorage.QuestionCspName)
                _questionTarget.Children.Add(ProviderSearch(box, question.Id, AnswersOnScreen));
            if (suggestion is not null)
            {
                var name = question.Id is LabCaNames.QuestionRoot or LabCaNames.QuestionIssuing;
                var follows = new TextBlock
                {
                    Text = value is null || value == suggestion
                        ? (name
                            ? "\u2605 Suggested: " + suggestion + ". Type a name to keep your own."
                            : "\u2605 Follows the forest root. Type another URL to keep your own.")
                        : (name
                            ? "Your name. Clear the box to follow the suggestion again (" + suggestion + ")."
                            : "Your own URL. Clear the box to follow the forest root again (" + suggestion + ")."),
                    Foreground = Teal,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, -4, 0, 8)
                };
                AutomationProperties.SetAutomationId(follows, "Follows-" + question.Id);
                _questionTarget.Children.Add(follows);
            }
            EndQuestionRow();
            return;
        }

        var combo = new ComboBox { Tag = question.Id, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(combo, "Question-" + question.Id);
        // The lab default replaces "Not answered": it shows selected, marked as the default. A recorded design that left
        // the question unanswered keeps "Not answered", so opening it does not change what was recorded.
        var fallback = CatalogInterpreter.Default(question);
        var answered = answers.TryGetValue(question.Id, out var saved);
        var useDefault = fallback is not null && (answered || !JourneyPlanner.RecordedIds(_project!).Contains("design-choices"));
        if (!useDefault)
            combo.Items.Add(new ComboBoxItem { Content = "Not answered", Tag = "" });
        string? ruledOut = null;
        foreach (var option in question.Options)
        {
            if (option.Retired && !(answered && saved == option.Value))
                continue;
            // Another answer can rule an option out, such as Windows Server 2022 with an ML-DSA CA. It stays listed, turned off,
            // with the reason, so the person sees why. A saved answer that is ruled out stays selected and says so below.
            var reason = CatalogInterpreter.Unavailable(option, answers)
                ?? CaTerm.OptionReason(answers, question.Id, option.Value, DateOnly.FromDateTime(DateTime.UtcNow));
            var chosen = answers.TryGetValue(question.Id, out var current) && current == option.Value;
            var text = reason is null ? option.Label : option.Label + " (" + reason + ")";
            var isDefault = useDefault && option.Value == fallback;
            var item = new ComboBoxItem
            {
                Content = isDefault ? text + "  \u2605 lab default" : text,
                Tag = option.Value,
                IsEnabled = reason is null || chosen
            };
            if (reason != null && question.Id.StartsWith("ca-key-size-", StringComparison.Ordinal))
                Explain(item, reason);
            if (isDefault)
            {
                item.FontWeight = FontWeights.SemiBold;
                item.Foreground = Teal;
            }

            AutomationProperties.SetAutomationId(item, "Option-" + question.Id + "-" + option.Value);
            AutomationProperties.SetName(item, text);
            AutomationProperties.SetHelpText(item, reason ?? (isDefault ? "The lab default" : ""));
            combo.Items.Add(item);
            if (reason is not null && chosen)
                ruledOut = option.Label + " is ruled out: " + reason + ". Choose another answer here, or change the answer that rules it out.";
        }

        combo.SelectedIndex = 0;
        if ((answered ? saved : useDefault ? fallback : null) is { } selected)
        {
            foreach (ComboBoxItem item in combo.Items)
            {
                if (item.Tag is string tag && tag == selected)
                {
                    combo.SelectedItem = item;
                    break;
                }
            }
        }

        combo.SelectionChanged += QuestionChanged;
        if (question.Id == LabCeremony.QuestionMode)
        {
            combo.Visibility = Visibility.Collapsed;
            _questionTarget.Children.Add(combo);
            var activeMode = (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? LabCeremony.ModeWitnessed;
            var (modeCards, syncCards) = BuildCeremonyModeCards(activeMode, selectedId =>
            {
                foreach (ComboBoxItem item in combo.Items)
                {
                    if (item.Tag is string tag && tag == selectedId)
                    {
                        combo.SelectedItem = item;
                        break;
                    }
                }
            }, compact: true);
            combo.SelectionChanged += (_, _) =>
            {
                if ((combo.SelectedItem as ComboBoxItem)?.Tag is string tag && tag.Length > 0)
                    syncCards(tag);
            };
            _questionTarget.Children.Add(modeCards);
        }
        else if (question.Id == LabKeyStorage.Question)
        {
            combo.Visibility = Visibility.Collapsed;
            _questionTarget.Children.Add(combo);
            _questionTarget.Children.Add(BuildAuthorKeyCommentaryCard(defaultExpanded: false, automationId: "DesignAuthorKeyCommentary"));
            var activeKsp = (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? LabKeyStorage.Software;
            var (kspCards, syncKspCards) = BuildKeyProtectionModeCards(activeKsp, selectedId =>
            {
                foreach (ComboBoxItem item in combo.Items)
                {
                    if (item.Tag is string tag && tag == selectedId)
                    {
                        combo.SelectedItem = item;
                        break;
                    }
                }
            }, compact: true);
            combo.SelectionChanged += (_, _) =>
            {
                if ((combo.SelectedItem as ComboBoxItem)?.Tag is string tag && tag.Length > 0)
                    syncKspCards(tag);
            };
            _questionTarget.Children.Add(kspCards);
        }
        else
        {
            _questionTarget.Children.Add(combo);
        }
        if (ruledOut is not null)
        {
            var conflict = new TextBlock
            {
                Text = ruledOut,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("BannerInk"),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, -4, 0, 8)
            };
            AutomationProperties.SetAutomationId(conflict, "Conflict-" + question.Id);
            _questionTarget.Children.Add(conflict);
        }

        AddOptionNote(question.Id, CatalogInterpreter.SelectedNote(question, answers));
        EndQuestionRow();
    }

    /// <summary>Where the question row being built is added; EndQuestionRow returns to it.</summary>
    private Panel? _questionRowParent;

    /// <summary>Below this width a question row stacks its control under the prompt.</summary>
    private const double QuestionRowStackWidth = 640;

    /// <summary>
    /// A question in two columns: the prompt, Required marker, info button and hint on the left, and the control with
    /// its option note on the right. A narrow row stacks the two, as the form did before.
    /// </summary>
    private (StackPanel Left, StackPanel Right) QuestionRow()
    {
        var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        var right = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(left);
        grid.Children.Add(right);

        void Arrange(double width)
        {
            var stacked = width > 0 && width < QuestionRowStackWidth;
            Grid.SetColumnSpan(left, stacked ? 2 : 1);
            Grid.SetColumn(right, stacked ? 0 : 1);
            Grid.SetRow(right, stacked ? 1 : 0);
            Grid.SetColumnSpan(right, stacked ? 2 : 1);
            left.Margin = new Thickness(0, 0, stacked ? 0 : 20, 0);
            right.Margin = new Thickness(0, stacked ? 2 : 10, 0, 0);
        }

        Arrange(0);
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                Arrange(e.NewSize.Width);
        };
        _questionTarget.Children.Add(grid);
        _questionRowParent = _questionTarget;
        return (left, right);
    }

    private void EndQuestionRow()
    {
        if (_questionRowParent is not null)
            _questionTarget = _questionRowParent;
        _questionRowParent = null;
    }

    /// <summary>The earliest section that still has to be finished before this one can open.</summary>
    private static string EarlierBlocker(LabProject project, IReadOnlyList<string> sections, int index)
    {
        for (var i = 0; i < index; i++)
        {
            if (DesignSections.NotNeeded(project, sections[i]))
                continue;
            if (DesignSections.Missing(project, sections[i]).Count > 0)
                return DesignSections.Title(sections[i]);
        }

        return DesignSections.Title(sections[index - 1]);
    }

    /// <summary>
    /// One design section. A section that is not ready is a grey card with no questions.
    /// The open section is editable. Done saves it, checks it, and opens the next.
    /// A finished section collapses to its summary. Its header opens it again; it is not locked.
    /// </summary>
    private void RenderSection(IReadOnlyList<string> sections, int index, IReadOnlyList<Question> visible, IReadOnlyDictionary<string, string> answers)
    {
        var project = _project!;
        var section = sections[index];
        // A standalone hierarchy, or an explicit "no AD" choice, has no directory to design. The card stays listed.
        var notNeeded = section == DesignSections.Directory && DesignSections.DirectorySkipped(answers);
        var unlocked = !notNeeded && DesignSections.IsUnlocked(project, section);
        // A later section can be complete from the lab defaults alone; it still waits for the sections before it.
        var complete = unlocked && DesignSections.Missing(project, section).Count == 0;
        var open = unlocked && _openSection == section;
        var questions = visible.Where(question => question.Section == section).ToList();

        var status = notNeeded
            ? "Not needed: this lab has no AD integration, so the CAs stay off any domain."
            : complete
                ? "Complete"
                : unlocked
                    ? "To do"
                    : "Finish " + EarlierBlocker(project, sections, index) + " first";

        var badge = new Grid { Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.Children.Add(new System.Windows.Shapes.Ellipse { Width = 26, Height = 26, Fill = complete ? Teal : StepBadge });
        badge.Children.Add(new TextBlock
        {
            Text = complete ? "✓" : notNeeded ? "\u2013" : (index + 1).ToString(),
            Foreground = complete ? Brushes.White : TealInk,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = DesignSections.Title(section), FontWeight = FontWeights.SemiBold, FontSize = 15 });
        if (!open)
        {
            var summary = new TextBlock
            {
                Text = complete ? SectionSummary(section, questions, answers) : status,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetAutomationId(summary, "SectionSummary-" + section);
            titleStack.Children.Add(summary);
        }

        var chevron = new TextBlock
        {
            Text = open ? "" : "",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = unlocked ? Visibility.Visible : Visibility.Hidden
        };
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleStack, 1);
        Grid.SetColumn(chevron, 2);
        headerGrid.Children.Add(badge);
        headerGrid.Children.Add(titleStack);
        headerGrid.Children.Add(chevron);

        var header = new Button
        {
            Content = headerGrid,
            Style = (Style)FindResource("RowButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 6, 8, 6),
            Cursor = unlocked ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
            IsEnabled = unlocked,
            ToolTip = unlocked ? (open ? "Collapse this section" : "Open this section") : status
        };
        ToolTipService.SetShowOnDisabled(header, true);
        AutomationProperties.SetAutomationId(header, "Section-" + section);
        AutomationProperties.SetName(header, DesignSections.Title(section));
        AutomationProperties.SetHelpText(header, status);
        header.Click += (_, _) =>
        {
            _openSection = _openSection == section ? null : section;
            RenderQuestions();
        };

        var content = new StackPanel
        {
            Margin = new Thickness(36, 4, 0, 0),
            Visibility = open ? Visibility.Visible : Visibility.Collapsed
        };
        var card = new StackPanel();
        card.Children.Add(header);
        card.Children.Add(content);
        var border = new Border
        {
            Background = Brushes.White,
            BorderBrush = open ? CommandLine : (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 10, 0, 0),
            Opacity = notNeeded ? 0.6 : unlocked ? 1 : 0.55,
            Child = card
        };
        AutomationProperties.SetAutomationId(border, "SectionCard-" + section);
        QuestionsHost.Children.Add(border);

        // A locked or collapsed section does not build its questions. Its answers stay in the draft.
        // A finished section stays collapsed until its header is opened. It is not locked.
        if (!open)
            return;

        _questionTarget = content;
        if (section == DesignSections.Disclaimer)
            _questionTarget.Children.Add(IntakeFields);
        foreach (var question in questions.Where(question => question.Id == DesignSections.QuestionIsolated))
            RenderQuestion(question, answers);
        if (section == DesignSections.Directory)
            RenderForestChoice(answers);
        // Domain controller RPC only applies when the lab has a domain controller. The catalog can ask only one condition.
        var asked = questions.Where(question => question.Id != DesignSections.QuestionIsolated
            && !((question.Id is LabFirewall.QuestionDcRpc or LabFirewall.QuestionDcRange) && !LabFirewall.HasDomainController(answers))).ToList();
        foreach (var question in asked.Where(question => !question.Advanced))
            RenderQuestion(question, answers);
        if (asked.Where(question => question.Advanced).ToList() is { Count: > 0 } folded)
            RenderMoreOptions(section, folded, answers, content);

        // Done stays at the bottom of the page, so a long section does not scroll it away.
        var errorText = _sectionErrors.TryGetValue(section, out var errors) ? errors : "";
        var error = new TextBlock
        {
            Text = errorText,
            Style = (Style)FindResource("ErrorText"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = errorText.Length == 0 ? Visibility.Collapsed : Visibility.Visible
        };
        AutomationProperties.SetAutomationId(error, "SectionError-" + section);
        SectionActionHost.Children.Add(error);

        var next = NextSection(sections, index);
        var done = new Button
        {
            Content = next is null ? "Done" : "Done, continue to " + DesignSections.Title(next),
            Style = Chip("ChipButtonPrimary"),
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = section == DesignSections.Disclaimer
                ? "Save this acknowledgment. This records the lab boundary. Foundry still does not run a script."
                : "Save this section and check it. Nothing is recorded until you record the design."
        };
        AutomationProperties.SetAutomationId(done, "SectionDone-" + section);
        done.Click += (_, _) => FinishSection(section);
        SectionActionHost.Children.Add(done);
        SectionActionBar.Visibility = Visibility.Visible;
        _questionTarget = QuestionsHost;
    }

    /// <summary>
    /// A section's advanced questions, under More options. They are built either way, so their answers are read and
    /// saved with the section. More options is open when the section failed its check, when the person opened it, or,
    /// until they choose, when an answer in it is not the lab default or suggestion.
    /// </summary>
    private void RenderMoreOptions(string section, IReadOnlyList<Question> folded, IReadOnlyDictionary<string, string> answers, Panel content)
    {
        var changed = folded.Where(question => DesignSections.Changed(question, answers, UrlSuggestion(question.Id, answers) ?? NameSuggestion(question.Id, answers))).ToList();
        var failing = _sectionErrors.TryGetValue(section, out var errors) && errors.Length > 0;
        var open = failing || (_moreOpen.TryGetValue(section, out var chosen) ? chosen : changed.Count > 0);

        var panel = new StackPanel { Visibility = open ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        var chevron = new TextBlock { FontFamily = IconFont, FontSize = 10, Width = 18, VerticalAlignment = VerticalAlignment.Center, Foreground = TealInk };
        var label = new TextBlock { Text = "More options", FontWeight = FontWeights.SemiBold, Foreground = TealInk, VerticalAlignment = VerticalAlignment.Center };
        var count = new TextBlock
        {
            Text = "  ·  " + folded.Count + (folded.Count == 1 ? " setting" : " settings")
                + (changed.Count == 0 ? " at the lab defaults" : ", " + changed.Count + " not at the lab default"),
            Foreground = (Brush)FindResource("Muted"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(count, "MoreCount-" + section);
        var row = new DockPanel();
        row.Children.Add(chevron);
        row.Children.Add(label);
        row.Children.Add(count);
        var header = new Button
        {
            Content = row,
            Style = (Style)FindResource("RowButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 5, 4, 5),
            Margin = new Thickness(0, 4, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = string.Join(Environment.NewLine, folded.Select(question => question.Prompt))
        };
        AutomationProperties.SetAutomationId(header, "More-" + section);
        AutomationProperties.SetHelpText(header, string.Join(", ", changed.Select(question => question.Prompt)));
        void Show()
        {
            var expanded = panel.Visibility == Visibility.Visible;
            chevron.Text = expanded ? "\uE70D" : "\uE76C";
            AutomationProperties.SetName(header, "More options, " + folded.Count + " settings, " + (expanded ? "expanded" : "collapsed"));
        }

        Show();
        header.Click += (_, _) =>
        {
            panel.Visibility = panel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _moreOpen[section] = panel.Visibility == Visibility.Visible;
            Show();
        };
        content.Children.Add(header);
        content.Children.Add(new Border
        {
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Margin = new Thickness(6, 0, 0, 0),
            Child = panel
        });

        var previous = _questionTarget;
        _questionTarget = panel;
        foreach (var question in folded)
            RenderQuestion(question, answers);
        _questionTarget = previous;
    }

    private string SectionSummary(string section, IReadOnlyList<Question> questions, IReadOnlyDictionary<string, string> answers)
    {
        var parts = new List<string>();
        if (section == DesignSections.Disclaimer)
        {
            var organization = string.IsNullOrWhiteSpace(OrganizationBox.Text) ? _project?.Organization : OrganizationBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(organization))
                parts.Add(organization);
        }

        if (section == DesignSections.Ca && _project is not null)
        {
            var organization = string.IsNullOrWhiteSpace(OrganizationBox.Text) ? _project.Organization : OrganizationBox.Text.Trim();
            parts.Add(LabCaNames.Chosen(answers, organization, LabCaNames.QuestionRoot, issuing: false));
            if (answers.TryGetValue("hierarchy-intent", out var hierarchy) && hierarchy is "ad-2" or "ad-3" or "standalone-2")
                parts.Add(LabCaNames.Chosen(answers, organization, LabCaNames.QuestionIssuing, issuing: true));
        }
        if (section == DesignSections.Directory)
        {
            parts.Add((answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest) ? forest : JourneyPlanner.ForestNew) switch
            {
                JourneyPlanner.ForestExisting => "Existing lab AD",
                JourneyPlanner.ForestNone => "No AD",
                _ => "New lab AD"
            });
        }

        foreach (var question in questions)
        {
            if (!answers.TryGetValue(question.Id, out var value) || value.Length == 0 || question.Type == QuestionType.Confirm)
                continue;
            var label = question.Options.FirstOrDefault(option => option.Value == value)?.Label ?? value;
            var cut = label.IndexOf(" (", StringComparison.Ordinal);
            parts.Add(cut > 0 ? label[..cut] : label);
        }

        return string.Join(" · ", parts);
    }

    private void FinishSection(string section)
    {
        if (_project is null || !ApplyIntake())
            return;
        SaveProject();

        var errors = DesignSections.Missing(_project, section);
        if (errors.Count > 0)
        {
            _sectionErrors[section] = string.Join(Environment.NewLine, errors);
            _openSection = section;
            RenderQuestions();
            UpdateStepButtons();
            RefreshDirty();
            return;
        }

        _sectionErrors.Remove(section);
        if (section == DesignSections.Disclaimer && !JourneyPlanner.RecordedIds(_project).Contains("lab-boundary"))
        {
            // Finishing the acknowledgment is the human record of the lab boundary.
            if (JourneyPlanner.Record(_workspace.Journeys, _project, "lab-boundary", DateTimeOffset.Now).Count == 0)
                SaveProject();
        }

        // The next section opens even when its defaults already complete it, so the person reviews them before recording.
        // A section the design does not use, such as Directory for a standalone CA, is skipped.
        var order = DesignSections.All.ToList();
        var at = order.IndexOf(section);
        _openSection = at >= 0 ? NextSection(order, at) ?? DesignSections.FirstIncomplete(_project) : DesignSections.FirstIncomplete(_project);
        StatusText.Text = _openSection is null
            ? "Saved. Every design section is complete. Record the design when you are ready."
            : "Saved. " + DesignSections.Title(section) + " is complete. Continue with " + DesignSections.Title(_openSection) + ".";
        RefitKeepingCurrent();
        WriteDesignIntro();
        RenderQuestions();
        UpdateStepButtons();
        RefreshDirty();
    }

    /// <summary>
    /// The lab inventory in the right-hand pane, on every step of a lab project. On the design page it follows the
    /// answers on screen. Elsewhere it follows the saved answers and marks the roles whose readiness file is imported.
    /// </summary>
    private void RenderSidePane(IReadOnlyDictionary<string, string>? shownAnswers = null)
    {
        if (_project is null || _steps.Count == 0)
        {
            SidePane.Visibility = Visibility.Collapsed;
            return;
        }

        SidePane.Visibility = Visibility.Visible;
        SidePaneHost.Children.Clear();
        InventoryActionHost.Children.Clear();
        _sidePaneAnswers = shownAnswers;
        var plan = shownAnswers is null
            ? LabInventory.Plan(_project)
            : LabInventory.Plan(shownAnswers, _project.MachineNames, _project.MachineAddresses, KeysFor(shownAnswers, false));
        // Each machine locks on its own, once built, read, joined or hosting AD CS; a machine added later stays open.
        var namesOpen = LabNames.AnyNameOpen(_project, plan);
        var addressesOpen = LabNames.AnyAddressOpen(_project, plan);
        if ((_inventoryEdit == InventoryEdit.Names && !namesOpen)
            || (_inventoryEdit == InventoryEdit.Addresses && !addressesOpen))
        {
            _inventoryEdit = InventoryEdit.None;
        }

        if (_inventoryEdit == InventoryEdit.None)
        {
            SidePaneHost.Children.Add(new TextBlock
            {
                Text = "Follows the design. Readiness, the VM script and the commands use these names and addresses.",
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }
        var boxes = new Dictionary<string, TextBox>(StringComparer.Ordinal);

        foreach (var machine in plan.Machines)
        {
            // The second hierarchy's CAs are listed under their own heading, so they do not read as spares of the first.
            if (machine.Key is LabNames.RootCa2 or LabNames.RootCa3)
            {
                var number = machine.Key == LabNames.RootCa3 ? 3 : 2;
                if (LabHierarchies.ByNumber(AnswersOnScreen(), number) is { } extra)
                {
                    var heading = new TextBlock
                    {
                        Text = "HIERARCHY " + number + " · " + extra.KeyAlgorithm,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = TealInk,
                        Margin = new Thickness(0, 2, 0, 6)
                    };
                    AutomationProperties.SetAutomationId(heading, "InventoryHierarchy" + number);
                    SidePaneHost.Children.Add(heading);
                }
            }

            var placement = machine.Source == MachineSource.Existing
                ? "existing"
                : machine.Offline
                    ? "offline, workgroup"
                    : machine.DomainJoined ? "domain-joined" : "workgroup";
            var observed = ObservationStore.CurrentReadinessFor(_project, machine, plan.Machines);
            var read = observed is null
                ? ""
                : observed.Blockers.Count > 0
                    ? "  ✓ read · " + observed.Blockers.Count + (observed.Blockers.Count == 1 ? " blocker" : " blockers")
                    : observed.Notes.Count > 0
                        ? "  ✓ read · " + observed.Notes.Count + (observed.Notes.Count == 1 ? " note" : " notes")
                        : "  ✓ read";
            var built = LabHost.IsBuilt(_project, machine.Key);
            if (built)
                read = "  ✓ built" + read.Replace("  ✓ read", " · ✓ read", StringComparison.Ordinal);
            if (LabJoin.Joined(_project, machine.Key) is not null)
                read += read.Length == 0 ? "  ✓ joined" : " · ✓ joined";
            if (_project.CaInstalls.LastOrDefault(item => item.Key == machine.Key) is { } ca)
                read += (read.Length == 0 ? "  " : " · ") + "✓ CA " + ca.KeyAlgorithm;
            var card = new Border
            {
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var stack = new StackPanel();
            if (_inventoryEdit == InventoryEdit.Names && machine.Source == MachineSource.Build)
            {
                var nameLock = LabNames.NameLock(_project, machine);
                var box = new TextBox
                {
                    Text = machine.Name,
                    MaxLength = LabNames.MaxLength,
                    CharacterCasing = CharacterCasing.Upper,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 4),
                    IsEnabled = nameLock is null,
                    ToolTip = nameLock
                };
                ToolTipService.SetShowOnDisabled(box, true);
                AutomationProperties.SetHelpText(box, nameLock ?? "");
                AutomationProperties.SetAutomationId(box, "InventoryName-" + machine.Key);
                AutomationProperties.SetName(box, "Host name for " + machine.Title);
                boxes[machine.Key] = box;
                stack.Children.Add(box);
            }
            else
            {
                var name = new TextBlock
                {
                    Text = machine.Name + read,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    ToolTip = observed is null ? null : "Readiness imported from " + (observed.Host ?? "a server") + (observed.Synthetic ? " (synthetic)" : "") + ". The readiness step lists its blockers and notes."
                };
                AutomationProperties.SetAutomationId(name, "Inventory-" + machine.Name.Trim('(', ')'));
                stack.Children.Add(name);
            }
            stack.Children.Add(new TextBlock { Text = machine.Title, TextWrapping = TextWrapping.Wrap });
            var editable = machine.Address is not null || plan.OwnNetwork && machine.Source == MachineSource.Build && !machine.Offline;
            if (_inventoryEdit == InventoryEdit.Addresses && editable)
            {
                var addressLock = plan.OwnNetwork ? null : LabNames.AddressLock(_project, machine);
                var box = new TextBox { Text = machine.KnownAddress ?? "", MaxLength = 15, Margin = new Thickness(0, 2, 0, 2), IsEnabled = addressLock is null, ToolTip = addressLock };
                ToolTipService.SetShowOnDisabled(box, true);
                AutomationProperties.SetHelpText(box, addressLock ?? "");
                AutomationProperties.SetAutomationId(box, "InventoryIp-" + machine.Key);
                AutomationProperties.SetName(box, (plan.OwnNetwork ? "Address of " : "Fixed address for ") + machine.Name);
                boxes[machine.Key] = box;
                stack.Children.Add(box);
            }

            // The address of one server, not a range: the prefix length belongs to the lab network in the notes.
            var address = new TextBlock
            {
                Text = (_inventoryEdit == InventoryEdit.Addresses && editable ? "" : machine.KnownAddress ?? (editable ? "Address from your network" : ""))
                    + (machine.Address is not null && machine.Uplink ? (_inventoryEdit == InventoryEdit.Addresses ? "" : " · ") + "second adapter on " + plan.UplinkSwitch : "")
                    + (machine.Address is null && machine.Source == MachineSource.Build && machine.Offline ? "Offline · no network connection" : ""),
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetAutomationId(address, "InventoryAddress-" + machine.Key);
            if (address.Text.Length > 0)
                stack.Children.Add(address);
            stack.Children.Add(new TextBlock
            {
                Text = machine.Os + " · " + placement,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap
            });
            card.Child = stack;
            SidePaneHost.Children.Add(card);
        }

        RenderInventoryEditor(plan, namesOpen, addressesOpen, boxes);

        foreach (var note in plan.Notes)
        {
            SidePaneHost.Children.Add(new TextBlock
            {
                Text = note,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6)
            });
        }

        // The design page shows the full checklist under the profile; the other steps show where it stands.
        if (shownAnswers is null)
            RenderAssuranceSide();
        ApplySidePaneState();
    }

    /// <summary>
    /// Rename servers and Change static IPs, with their resets, or Save and Cancel while names or addresses are being
    /// edited. A lock message replaces what can no longer change.
    /// </summary>
    private void RenderInventoryEditor(LabInventoryPlan plan, bool namesOpen, bool addressesOpen, Dictionary<string, TextBox> boxes)
    {
        if (_project is null || !plan.Machines.Any(machine => machine.Source == MachineSource.Build))
            return;

        if (_inventoryEdit == InventoryEdit.Names)
            InventoryActionHost.Children.Add(ActionNote("Type a host name for each machine: up to " + LabNames.MaxLength + " letters, digits and hyphens. Clear a box to use the suggestion."));
        else if (_inventoryEdit == InventoryEdit.Addresses)
            InventoryActionHost.Children.Add(ActionNote(plan.OwnNetwork
                ? "Type the address your network gives a server. Clear a box to use the one its readiness file reports."
                : "Type a fixed address for each online server, inside " + plan.Subnet?.Cidr + ". Not " + plan.Subnet?.HostAddress + ", which is the Hyper-V host's. Clear a box to use the planned address."));

        var row = new WrapPanel();
        Button Chip(string text, string id, bool primary, RoutedEventHandler click)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource(primary ? "ChipButtonPrimary" : "ChipButtonMuted"),
                Margin = new Thickness(0, 0, 8, 4)
            };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += click;
            row.Children.Add(button);
            return button;
        }

        void Edit(InventoryEdit edit)
        {
            _inventoryEdit = edit;
            RenderSidePane(_sidePaneAnswers);
        }

        if (_inventoryEdit == InventoryEdit.None)
        {
            if (LabNames.Summary(_project, plan) is { } locked)
            {
                var why = ActionNote(locked);
                AutomationProperties.SetAutomationId(why, "InventoryNamesLocked");
                InventoryActionHost.Children.Add(why);
            }

            if (namesOpen)
                Chip("Rename servers", "InventoryRename", false, (_, _) => Edit(InventoryEdit.Names));
            if (addressesOpen)
                Chip(plan.OwnNetwork ? "Enter addresses" : "Change static IPs", "InventoryChangeIps", false, (_, _) => Edit(InventoryEdit.Addresses));
            if (LabNames.HasOpenCustom(_project, plan, names: true))
            {
                Chip("Use suggested names", "InventoryResetNames", false, (_, _) =>
                {
                    // Locked machines keep their names; only the open ones go back to the suggestions.
                    LabNames.ResetOpen(_project, plan, names: true);
                    NamesChanged("Machine names reset to the suggestions.");
                });
            }

            if (LabNames.HasOpenCustom(_project, plan, names: false))
            {
                Chip(plan.OwnNetwork ? "Clear typed addresses" : "Use planned IPs", "InventoryResetIps", false, (_, _) =>
                {
                    LabNames.ResetOpen(_project, plan, names: false);
                    NamesChanged(plan.OwnNetwork ? "Typed addresses cleared." : "Fixed addresses reset to the plan.");
                });
            }

            if (row.Children.Count > 0)
                InventoryActionHost.Children.Add(row);
            return;
        }

        var names = _inventoryEdit == InventoryEdit.Names;
        var error = new TextBlock
        {
            Foreground = (Brush)FindResource("ErrorInk"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };
        AutomationProperties.SetAutomationId(error, "InventoryNameError");
        InventoryActionHost.Children.Add(error);
        Chip(names ? "Save names" : "Save IPs", names ? "InventorySaveNames" : "InventorySaveIps", true, (_, _) =>
        {
            // On the person's own network a box that still shows the readiness file's address is not a typed one.
            var typed = boxes.ToDictionary(pair => pair.Key, pair => !names && plan.OwnNetwork
                && !_project.MachineAddresses.Any(item => item.Key == pair.Key)
                && plan.Machines.FirstOrDefault(machine => machine.Key == pair.Key)?.KnownAddress == pair.Value.Text.Trim() ? "" : pair.Value.Text, StringComparer.Ordinal);
            var problems = names
                ? LabNames.Apply(_project, typed)
                : LabNames.ApplyAddresses(_project, typed, _sidePaneAnswers);
            if (problems.Count > 0)
            {
                error.Text = string.Join(Environment.NewLine, problems);
                error.Visibility = Visibility.Visible;
                return;
            }

            _inventoryEdit = InventoryEdit.None;
            NamesChanged(names ? "Machine names saved." : plan.OwnNetwork ? "Addresses saved." : "Fixed addresses saved.");
        });
        Chip("Cancel", names ? "InventoryCancelNames" : "InventoryCancelIps", false, (_, _) => Edit(InventoryEdit.None));
        InventoryActionHost.Children.Add(row);
    }

    private TextBlock ActionNote(string text) => new()
    {
        Text = text,
        Foreground = (Brush)FindResource("Muted"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 8)
    };

    /// <summary>Saves new machine names and redraws what shows them. On the design page the unsaved answers stay.</summary>
    private void NamesChanged(string status)
    {
        SaveProject();
        StatusText.Text = status;
        if (_stepIndex < _steps.Count && _steps[_stepIndex].Id != "design-choices")
            ShowStep(_stepIndex);
        else
            RenderSidePane(_sidePaneAnswers);
    }

    private void ApplySidePaneState()
    {
        SidePaneScroller.Visibility = _sidePaneOpen ? Visibility.Visible : Visibility.Collapsed;
        SidePaneTitle.Visibility = _sidePaneOpen ? Visibility.Visible : Visibility.Collapsed;
        InventoryActionBar.Visibility = _sidePaneOpen && InventoryActionHost.Children.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        SidePane.Width = _sidePaneOpen ? 360 : double.NaN;
        SidePaneToggle.Content = _sidePaneOpen ? "Hide" : "Inventory";
        SidePaneToggle.ToolTip = _sidePaneOpen ? "Hide the inventory pane" : "Show the proposed lab inventory";
    }

    /// <summary>
    /// Until the person opens or hides the inventory, it is open when the page is at least 1440 units wide (after the
    /// scale), so a laptop keeps the room for the step.
    /// </summary>
    private void FitSidePane()
    {
        if (_sidePaneChosen || Content is not FrameworkElement root || root.ActualWidth <= 0)
            return;
        var open = root.ActualWidth >= WideLayout;
        if (open == _sidePaneOpen)
            return;
        _sidePaneOpen = open;
        ApplySidePaneState();
    }

    private const double WideLayout = 1440;

    private bool _sidePaneChosen;

    private void SidePaneToggle_Click(object sender, RoutedEventArgs e)
    {
        _sidePaneChosen = true;
        _sidePaneOpen = !_sidePaneOpen;
        ApplySidePaneState();
    }

    /// <summary>Selects the saved scale and draws the window at that size. The first selection does not save again.</summary>
    private void LoadScale()
    {
        var scale = UiScale.Load();
        foreach (var item in ScaleBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag
                && double.TryParse(tag, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var choice)
                && Math.Abs(choice - scale) < 0.001)
            {
                ScaleBox.SelectedItem = item;
                break;
            }
        }

        UiScale.Apply(this);
        _scaleReady = true;
    }

    private void Scale_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_scaleReady || ScaleBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
            return;
        if (!UiScale.TrySet(tag))
            return;
        UiScale.Apply(this);
        UiScale.Save();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.S && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            e.Handled = true;
            if (_project is not null && ProjectActions.Visibility == Visibility.Visible)
                Save_Click(this, new RoutedEventArgs());
            return;
        }

        if (e.Key != System.Windows.Input.Key.F11)
            return;
        e.Handled = true;
        if (!_fullScreen)
        {
            _restoreState = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            _fullScreen = true;
            StatusText.Text = "Full screen. Press F11 to leave.";
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _restoreState;
            _fullScreen = false;
            StatusText.Text = "Left full screen.";
        }
    }

    /// <summary>Every question control on the page, inside sections too: combo boxes, text boxes, and check boxes with a question id.</summary>
    private IEnumerable<Control> QuestionControls() => QuestionControlsUnder(QuestionsHost);

    private static IEnumerable<Control> QuestionControlsUnder(DependencyObject node)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is ComboBox or TextBox or CheckBox)
            {
                if (((Control)child).Tag is string)
                    yield return (Control)child;
                continue;
            }

            foreach (var nested in QuestionControlsUnder(child))
                yield return nested;
        }
    }

    /// <summary>
    /// A question's prompt, an optional Required marker, an info button for reference text, and one visible hint line.
    /// </summary>
    private void AddQuestionHeader(string questionId, string prompt, string hint, string details, bool required)
    {
        // A wrap panel, so a long prompt in the narrower left column moves Required and the info button to a new line.
        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 2) };
        row.Children.Add(new TextBlock { Text = prompt, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (required)
        {
            row.Children.Add(new TextBlock
            {
                Text = "Required",
                FontSize = 11,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        if (!string.IsNullOrWhiteSpace(details))
            row.Children.Add(InfoButton(questionId, prompt, details));
        _questionTarget.Children.Add(row);

        if (!string.IsNullOrWhiteSpace(hint))
        {
            var hintText = new TextBlock
            {
                Text = hint,
                Foreground = (Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4)
            };
            Gloss(hintText, hint);
            AutomationProperties.SetAutomationId(hintText, "Hint-" + questionId);
            _questionTarget.Children.Add(hintText);
        }

    }

    /// <summary>
    /// An (i) button. Hover, keyboard focus, or a click opens the text; it stays open while the pointer or focus is on it.
    /// Screen readers get the same text as help text.
    /// </summary>
    private Button InfoButton(string questionId, string prompt, string details)
    {
        var tip = new ToolTip
        {
            Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        var button = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13 },
            Foreground = (Brush)FindResource("Muted"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = tip
        };
        ToolTipService.SetInitialShowDelay(button, 150);
        ToolTipService.SetShowDuration(button, int.MaxValue);
        ToolTipService.SetPlacement(button, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        AutomationProperties.SetAutomationId(button, "Info-" + questionId);
        AutomationProperties.SetName(button, "More about: " + prompt);
        AutomationProperties.SetHelpText(button, details);
        button.Click += (_, _) =>
        {
            tip.PlacementTarget = button;
            tip.IsOpen = !tip.IsOpen;
        };
        button.LostKeyboardFocus += (_, _) => tip.IsOpen = false;
        return button;
    }

    /// <summary>A short note for the selected option, such as a platform requirement. Nothing is shown when it has none.</summary>
    private void AddOptionNote(string questionId, string note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return;
        var text = new TextBlock
        {
            Text = note,
            Foreground = (Brush)FindResource("BannerInk"),
            Background = (Brush)FindResource("Banner"),
            Padding = new Thickness(8, 4, 8, 4),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, -4, 0, 8)
        };
        AutomationProperties.SetAutomationId(text, "OptionNote-" + questionId);
        _questionTarget.Children.Add(text);
    }

    private void QuestionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || sender is not ComboBox combo)
            return;
        var refit = Equals(combo.Tag, DesignAnswers.QuestionHierarchy)
            || Equals(combo.Tag, DesignAnswers.QuestionVmBuild)
            || Equals(combo.Tag, JourneyPlanner.QuestionForest)
            || Equals(combo.Tag, LabFirewall.QuestionMode);
        // A standalone hierarchy has no directory. An AD hierarchy restores one only when the lab had none.
        if (Equals(combo.Tag, DesignAnswers.QuestionHierarchy)
            && combo.SelectedItem is ComboBoxItem { Tag: string hierarchy }
            && _designDraft is not null)
            DesignSections.AlignDirectory(_designDraft, hierarchy);
        RenderQuestions();
        if (!refit)
            return;
        RefitKeepingCurrent();
        if (Equals(combo.Tag, JourneyPlanner.QuestionForest) || Equals(combo.Tag, DesignAnswers.QuestionHierarchy))
            WriteDesignIntro();
    }

    /// <summary>The next section Done opens. One the design does not use, such as Directory for a standalone CA, is skipped.</summary>
    private string? NextSection(IReadOnlyList<string> sections, int index)
    {
        if (_project is null)
            return null;
        for (var i = index + 1; i < sections.Count; i++)
        {
            if (!DesignSections.NotNeeded(_project, sections[i]))
                return sections[i];
        }

        return null;
    }

    /// <summary>The URL a CRL or OCSP question suggests from the domain on screen, or null for any other question.</summary>
    private string? UrlSuggestion(string questionId, IReadOnlyDictionary<string, string> answers)
    {
        if (_project is null || questionId is not (LabUrls.QuestionHttp or LabUrls.QuestionOcsp))
            return null;
        var plan = LabInventory.Plan(answers, _project.MachineNames, _project.MachineAddresses, KeysFor(answers, false));
        return questionId == LabUrls.QuestionHttp ? LabUrls.SuggestedHttp(answers, plan) : LabUrls.SuggestedOcsp(answers, plan);
    }

    /// <summary>The CA common name to show when the person has not typed one. Null for any other question.</summary>
    private string? NameSuggestion(string questionId, IReadOnlyDictionary<string, string> answers)
    {
        if (_project is null || questionId is not (LabCaNames.QuestionRoot or LabCaNames.QuestionIssuing))
            return null;
        var organization = string.IsNullOrWhiteSpace(OrganizationBox.Text) ? _project.Organization : OrganizationBox.Text.Trim();
        return LabCaNames.Suggest(answers, organization, questionId == LabCaNames.QuestionIssuing);
    }

    private Dictionary<string, string> ReadQuestionControlsAsShown()
    {
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var child in QuestionControls())
        {
            switch (child)
            {
                case CheckBox check when check.Tag is string checkId && check.IsChecked == true:
                    answers[checkId] = "yes";
                    break;
                case TextBox box when box.Tag is string textId && !string.IsNullOrWhiteSpace(box.Text):
                    answers[textId] = box.Text.Trim();
                    break;
                case ComboBox combo when combo.Tag is string comboId
                    && combo.SelectedItem is ComboBoxItem item
                    && item.Tag is string value
                    && value.Length > 0:
                    answers[comboId] = value;
                    break;
            }
        }

        return answers;
    }

    private bool ApplyIntake()
    {
        if (_project is null)
            return false;

        IntakeError.Text = "";
        if (string.IsNullOrWhiteSpace(OrganizationBox.Text) || string.IsNullOrWhiteSpace(ScopeBox.Text))
        {
            IntakeError.Text = "Add an organization and a lab description.";
            if (_steps.Count > 0 && _steps[_stepIndex].Id == "design-choices")
            {
                _openSection = DesignSections.Disclaimer;
                RenderQuestions();
            }

            return false;
        }

        var now = DateTimeOffset.Now;
        var stepId = _steps.Count == 0 ? null : _steps[_stepIndex].Id;
        var catalogIds = _workspace.Catalog.Questions
            .Select(question => question.Id)
            .ToHashSet(StringComparer.Ordinal);
        // The draft keeps answers for sections that are not on screen, so saving one section does not drop the others.
        var shown = AnswersOnScreen();
        // Resolve new families against the previous design before replacing the recorded answers.
        var keysToSave = stepId == "design-choices" ? KeysFor(shown, false) : null;
        if (stepId == "design-choices")
            _designDraft = new Dictionary<string, string>(shown, StringComparer.Ordinal);
        var before = _project.Answers.ToList();
        var kept = before.Where(answer =>
            !catalogIds.Contains(answer.QuestionId) && !shown.ContainsKey(answer.QuestionId));
        // An unchanged answer keeps the time it was first given.
        var current = shown
            .Where(pair => DesignAnswers.IsKept(pair.Key, _workspace.Catalog))
            .Select(pair => new Answer
        {
            QuestionId = pair.Key,
            Value = pair.Value,
            Provenance = "human",
            AnsweredAt = before.LastOrDefault(answer => answer.QuestionId == pair.Key && answer.Value == pair.Value)?.AnsweredAt ?? now
        });
        var organizationBefore = _project.Organization;
        var scopeBefore = _project.Scope;
        _project.Organization = OrganizationBox.Text.Trim();
        _project.Scope = ScopeBox.Text.Trim();
        _project.Answers = kept.Concat(current).ToList();
        _project.UpdatedAt = now;
        var reopened = ApplyAnswerChanges(before, now);
        if (reopened is null)
        {
            // The ceremony refused the change: what is on screen goes back to what is sealed.
            _project.Organization = organizationBefore;
            _project.Scope = scopeBefore;
            _designDraft = null;
            _draftKeys = null;
            OrganizationBox.Text = organizationBefore;
            ScopeBox.Text = scopeBefore;
            if (stepId == "design-choices")
                RenderQuestions(DesignAnswers.Latest(_project.Answers));
            return false;
        }

        if (stepId == "design-choices" && LabDesigner.Architecture(shown) != LabPresets.Hardened)
            _draftKeys = null;
        if (keysToSave != null && (keysToSave != _project.Hardened?.Design || _draftKeys != null))
        {
            var changed = HardenedLab.Apply(_project, _workspace.Journeys, keysToSave, now);
            reopened = reopened.Concat(changed).Distinct().ToList();
            _draftKeys = null;
        }
        if (reopened.Count > 0)
        {
            StatusText.Text = "Reopened " + JourneyPlanner.WaitingTitles(_workspace.Journeys, AnswersOnScreen(), reopened)
                + " because an answer they depend on changed. Review them and record them again.";
        }

        return true;
    }

    private void RefreshReport()
    {
        if (_project is null)
            return;
        var plan = JourneyPlanner.Plan(_workspace.Journeys, _project);
        ReportNotesBox.Visibility = LabNotes.Count(_project) > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReportBox.Text = ReportWriter.Write(_project, _workspace.Citations, DateTimeOffset.Now, plan, ReportHasNotes);
        RenderReportDashboard(plan);
        RenderLessons(plan);
    }

    /// <summary>On the report page of a lab started from a ready-made lab: its lessons, and which are learned.</summary>
    private void RenderLessons(IReadOnlyList<PlannedModule> plan)
    {
        LessonsHost.Children.Clear();
        if (_project is null || LabScenarios.Of(DesignAnswers.Latest(_project.Answers)) is not { } scenario)
            return;
        var lessons = LabScenarios.Progress(_project, plan);
        var learned = lessons.Count(item => item.State == LessonState.Learned);
        var stack = new StackPanel();
        var heading = new TextBlock
        {
            Text = "WHAT THIS LAB TEACHES · " + learned + " OF " + lessons.Count + " LEARNED",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = TealInk
        };
        AutomationProperties.SetAutomationId(heading, "LessonsHeading");
        stack.Children.Add(heading);
        stack.Children.Add(Muted(scenario.Title + ". A lesson is learned when the steps that teach it are recorded.", 12.5));
        for (var index = 0; index < lessons.Count; index++)
        {
            var lesson = lessons[index];
            var mark = new TextBlock
            {
                Text = lesson.State == LessonState.Learned ? "\u2713" : "\u25CB",
                Width = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = lesson.State == LessonState.Learned ? TealInk : (Brush)FindResource("Muted")
            };
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            Gloss(text, lesson.Lesson.Text);
            var where = Muted(lesson.State switch
            {
                LessonState.Learned => "Learned in " + string.Join(", ", lesson.StepTitles) + ".",
                LessonState.Open => "Taught in " + string.Join(", ", lesson.StepTitles) + ".",
                _ => "Not in this design: the steps that teach it were removed."
            }, 12);
            var body = new StackPanel();
            body.Children.Add(text);
            body.Children.Add(where);
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            row.Children.Add(mark);
            row.Children.Add(body);
            AutomationProperties.SetAutomationId(text, "Lesson-" + index);
            AutomationProperties.SetHelpText(text, lesson.State.ToString());
            stack.Children.Add(row);
        }

        LessonsHost.Children.Add(new Border
        {
            Background = StepBadge,
            BorderBrush = LineDone,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 8, 12, 10),
            Child = stack
        });
    }

    private void SaveProject()
    {
        if (_project is null || _projectPath is null)
            return;
        ProjectStore.Save(_projectPath, _project, DateTimeOffset.Now);
        RefreshDirty();
    }
}
