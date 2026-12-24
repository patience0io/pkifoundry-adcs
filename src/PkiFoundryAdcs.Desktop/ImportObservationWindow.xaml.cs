using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PkiFoundryAdcs.Domain;

namespace PkiFoundryAdcs.Desktop;

/// <summary>
/// Imports an observation by pasting its JSON or choosing its file. Pasting suits a lab server reached over
/// Remote Desktop: put the file on the shared clipboard there, then paste it here. The JSON is checked as it arrives,
/// and Import is offered only when it reads.
/// </summary>
/// <summary>One command to copy on a guide page. Display is what the card shows; Copy is what goes on the clipboard.</summary>
/// <remarks>Done marks a one-time line already done in an earlier guide: it is shown folded, and can still be opened.</remarks>
public sealed record GuideCommand(GuideAction Action, string Label, string Display, string Copy, string? Note = null,
    bool Done = false, string? Confirmation = null, GuideSupport? Support = null);

/// <summary>
/// A stop box at the end of a page, for a check whose result can mean "do not go on", such as a VM that already exists.
/// AlreadyDone, when set, labels a button that finishes the guide as if it were done, such as "It already exists: mark it built".
/// </summary>
public sealed record GuideStop(string Note, string? AlreadyDone = null, string StopText = "It said STOP: stop here");

/// <summary>A page of the guide before the import page.</summary>
public sealed record GuideStep(
    string Title,
    string Intro,
    IReadOnlyList<GuideCommand> Commands,
    GuideStop? Stop = null,
    string? Acknowledge = null,
    IReadOnlyList<(string Title, string Detail)>? Instructions = null,
    bool FieldLayout = false)
{
    public bool HasDelivery => Commands.Any(c => LabGuideExport.HasDelivery(c.Action, c.Copy, c.Done, c.Support));
}

/// <summary>Context for offering Copy/Paste (RDP Enhanced Session) vs. Manual Offline File Transfer (numbered .ps1 scripts) inside a guide window.</summary>
public sealed record GuideDeliveryContext(
    string GuideTitle,
    string? TargetName,
    string WorkDir,
    string ExportFolder,
    string PackagePath,
    string Identity,
    string? TransferHint,
    string InitialMode,
    Action<string>? OnModeChanged,
    Func<string, IReadOnlyList<GuideStep>>? RebuildSteps = null);

/// <summary>How a guide window ended.</summary>
public enum GuideEnding
{
    Cancelled,
    Finished,
    Stopped,
    AlreadyDone
}

public partial class ImportObservationWindow : Window
{
    public Func<string?>? ReleaseProblem { get; set; }

    private bool ReleaseBlocked()
    {
        if (ReleaseProblem?.Invoke() is not { } reason) return false;
        MessageBox.Show(this, reason, "CA preflight");
        return true;
    }
    /// <summary>A pasted or chosen file larger than this is refused. Observations are a few kilobytes.</summary>
    private const int MaxLength = 2 * 1024 * 1024;

    private static readonly Brush Good = Freeze("#0F5C5A");
    private static readonly Brush Teal = Freeze("#347A78");
    private readonly bool _askForNote;
    private string _importSubtitle = "";
    private readonly Func<string, ParseResult<string>> _preview;
    private string? _fileJson;
    private IReadOnlyList<GuideStep> _guide = [];
    private string _importTitle = "Import";
    private int _page;
    private string? _finishText;
    private readonly Dictionary<int, string> _outcomes = [];
    private readonly HashSet<int> _acknowledged = [];
    private readonly HashSet<GuideCommand> _confirmedCommands = [];
    public bool Confirmed(GuideCommand command) => _confirmedCommands.Contains(command);
    private readonly HashSet<(int Page, int Index)> _copiedCommands = [];
    private GuideDeliveryContext? _deliveryContext;
    private string _deliveryMode = LabGuideExport.ModeCopyPaste;
    private IReadOnlyList<GuideExportFile> _exportedFiles = [];
    private string? _exportedFolder;
    private string? _exportError;
    private int _previouslyReviewed;
    private Button? _alreadyDoneButton;

    private bool AcknowledgementsMet => Enumerable.Range(0, _guide.Count)
        .All(n => string.IsNullOrWhiteSpace(_guide[n].Acknowledge) || _acknowledged.Contains(n));

    private bool ConfirmationsMet(int page) =>
        (string.IsNullOrWhiteSpace(_guide[page].Acknowledge) || _acknowledged.Contains(page))
        && _guide[page].Commands.All(cmd => cmd.Done || cmd.Action.Optional || cmd.Confirmation == null || Confirmed(cmd));

    public bool CompletedTransfer => ManualTransfer && _guide.Count > 0 && _exportedFolder != null
        && _guide.SelectMany(step => step.Commands).Any(c => c.Action.Operation == "New-TransferDisk")
        && Enumerable.Range(0, _guide.Count).All(n => _outcomes.GetValueOrDefault(n) == "done" && ConfirmationsMet(n));

    // The step strip permits inspection in any order. Recording progress still requires the applicable steps.
    private int FirstMissingPage()
    {
        for (var n = 0; n < _page; n++)
            if ((n >= _previouslyReviewed || _outcomes.ContainsKey(n))
                && (_outcomes.GetValueOrDefault(n) != "done" || !ConfirmationsMet(n))) return n;
        return -1;
    }

    private bool PageReady => ConfirmationsMet(_page)
        && (!ManualTransfer || !_guide[_page].HasDelivery || _exportedFolder != null);

    private void UpdateNavigation()
    {
        var ready = PageReady;
        NextButton.IsEnabled = ready;
        if (_alreadyDoneButton != null)
            _alreadyDoneButton.IsEnabled = AcknowledgementsMet;
        if (!OnFinishPage) return;
        var missing = FirstMissingPage();
        ImportButton.IsEnabled = ready && missing < 0;
        if (missing >= 0)
            FooterText.Text = $"Return to step {missing + 1} and complete it before finishing.";
    }

    /// <summary>How the window ended. Cancelled until Import, the finish button, or a stop button closes it.</summary>
    public GuideEnding Ending { get; private set; } = GuideEnding.Cancelled;

    /// <summary>Each guide page the person marked, in page order: done or skipped, or stopped.</summary>
    public IReadOnlyList<(string Step, string Outcome)> Outcomes =>
        _outcomes.Where(item => item.Key >= 0 && item.Key < _guide.Count).OrderBy(item => item.Key).Select(item => (_guide[item.Key].Title, item.Value)).ToList();

    /// <param name="serverName">The server the file comes from, for the title, or null.</param>
    /// <param name="serverPath">Where the script wrote the file on that server, for the clipboard command, or null.</param>
    /// <param name="preview">Reads the JSON and describes it, or says why it cannot be imported.</param>
    public ImportObservationWindow(
        string title,
        string? serverName,
        string? serverPath,
        Func<string, ParseResult<string>> preview,
        bool askForNote)
    {
        InitializeComponent();
        UiScale.Apply(this);
        FitToWorkArea();
        _preview = preview;
        TitleText.Text = title;
        Title = title;
        _askForNote = askForNote;
        _serverName = serverName;
        Loaded += (_, _) => (Owner as MainWindow)?.AttachNotes(this);
        NoteHost.Visibility = askForNote ? Visibility.Visible : Visibility.Collapsed;
        if (serverPath is null)
        {
            CopyCard.Visibility = Visibility.Collapsed;
            PasteStepText.Text = "Paste the JSON here (Ctrl+V)";
        }
        else
        {
            CommandBox.Text = "Get-Content -LiteralPath " + LabHost.PathArg(serverPath) + " -Raw | Set-Clipboard";
            CopyStepText.Text = "1. On " + (serverName ?? "the server") + ", put the file on the clipboard";
        }

        PasteMode.IsChecked = true;
        _importSubtitle = SubtitleText.Text;
    }

    /// <summary>
    /// Keeps the window on the screen. At 820 DIP it is taller than a laptop or a high-DPI screen, and centered on a
    /// maximized owner its title bar went above the top edge, where it could not be dragged. The pages scroll inside.
    /// </summary>
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, area.Height);
        MinWidth = Math.Min(MinWidth, area.Width);
        Height = Math.Min(Height, area.Height);
        Width = Math.Min(Width, area.Width);
        Loaded += (_, _) =>
        {
            // Only on the primary screen, whose work area this is; another screen keeps where WPF put it.
            var center = Left + ActualWidth / 2;
            if (center < area.Left || center > area.Right)
                return;
            if (Top + ActualHeight > area.Bottom)
                Top = area.Bottom - ActualHeight;
            if (Top < area.Top)
                Top = area.Top;
        };
    }

    /// <summary>The label above the clipboard command on the import page.</summary>
    public void SetCopyStep(string text) => CopyStepText.Text = text;

    /// <summary>The JSON to import, once Import is chosen.</summary>
    public string Json { get; private set; } = "";

    public string Note => NoteBox.Text.Trim();

    /// <summary>Opens on Choose a file with this file already read, as the labeled sample does.</summary>
    public void LoadFile(string path)
    {
        FileMode.IsChecked = true;
        ReadFile(path);
    }

    /// <summary>
    /// Puts pages before the import page, such as putting the script on a server and running it.
    /// The window opens on the first page, and the step strip moves between them.
    /// </summary>
    /// <param name="importTitle">The import page's name in the step strip.</param>
    public void AddGuide(IReadOnlyList<GuideStep> steps, string importTitle, int startPage = 0)
    {
        _guide = steps;
        _previouslyReviewed = startPage;
        _importTitle = importTitle;
        StepStrip.Visibility = steps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPage(Math.Clamp(startPage, 0, steps.Count));
    }

    /// <summary>
    /// Makes the guide end on its last page with a button that closes the window with a yes, such as
    /// "Mark LAB-DC01 built", instead of an import page.
    /// </summary>
    public void UseFinish(string text)
    {
        _finishText = text;
        ImportButton.Content = text;
        ShowPage(Math.Min(_page, Math.Max(0, _guide.Count - 1)));
    }

    /// <summary>
    /// Enables the Copy/Paste (RDP Enhanced Session) vs. Manual Offline File Transfer prerequisite selector
    /// and automatic numbered .ps1 script bundle generation for this guide.
    /// </summary>
    public void ConfigureDelivery(GuideDeliveryContext context)
    {
        _deliveryContext = context;
        _deliveryMode = LabGuideExport.NormalizeMode(context.InitialMode);
        if (context.RebuildSteps is { } rebuild)
        {
            _guide = rebuild(_deliveryMode);
            _page = Math.Clamp(_page, 0, Math.Max(0, _guide.Count - 1));
        }

        ShowPage(_page);
    }

    private void EnsureBundleExported(string? targetDirectory = null)
    {
        _exportedFiles = [];
        _exportedFolder = null;
        _exportError = null;
        if (ReleaseBlocked() || _deliveryContext is not { } ctx || _guide.Count == 0) return;
        try
        {
            var steps = _guide.Select((step, page) => new GuideExportStep(page + 1, step.Title,
                step.Commands.Select((cmd, index) => new GuideExportCommand(page + 1, index + 1, cmd.Action,
                    cmd.Label, cmd.Copy, cmd.Note, cmd.Done, cmd.Confirmation, cmd.Support)).ToList(),
                step.Instructions?.Select(item => item.Title + " - " + item.Detail).ToList(),
                step.Intro, step.Stop?.Note, step.Acknowledge)).ToList();
            var files = LabGuideExport.BuildPackage(ctx.GuideTitle, ctx.TargetName, ctx.WorkDir, ctx.TransferHint, steps, ctx.Identity);
            var parent = Path.Combine(targetDirectory ?? ctx.ExportFolder, ctx.PackagePath);
            _exportedFolder = LabGuideExport.WritePackage(parent, files);
            _exportedFiles = files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            _exportError = "Package unavailable. " + ex.Message;
        }
    }

    private GuideExportFile? ExportedFileFor(int pageIndex, int commandIndex) =>
        _exportedFiles.FirstOrDefault(file => file.StepNumber == pageIndex + 1 && file.CommandNumber == commandIndex + 1);

    private bool OnImportPage => _finishText is null && _page >= _guide.Count;

    private bool OnFinishPage => _finishText is not null && _page == _guide.Count - 1;

    private NotesSource? _notesSource;
    private NotesPane? _notes;
    private string _notesStep = "";
    private readonly string? _serverName;
    private (int Page, string Label)? _lastCopied;

    /// <summary>Where a note written now belongs: the machine, the page, and the command last copied on it.</summary>
    public NotePlace NotePlace => new(_notesStep, _serverName, _page < _guide.Count ? _guide[_page].Title : _importTitle,
        _lastCopied is { } copied && copied.Page == _page ? copied.Label : null);

    /// <summary>Adds the notes button. The thread is the one the main window shows for the step.</summary>
    public void UseNotes(NotesSource source, string moduleId)
    {
        _notesSource = source;
        _notesStep = moduleId;
        NotesButton.Visibility = Visibility.Visible;
        ShowNoteCount();
    }

    private void ShowNoteCount() => NotesPane.ShowCount(NotesButton, _notesSource!.Lab(), _notesStep.Length > 0 ? _notesStep : null);

    private void Notes_Changed(object sender, RoutedEventArgs e) => ShowNotes(NotesButton.IsChecked == true);

    /// <summary>Opens the thread beside the guide. The window grows when the screen has room, so the commands stay readable.</summary>
    private void ShowNotes(bool open)
    {
        if (_notes is null)
        {
            var shared = _notesSource!;
            _notes = new NotesPane(new NotesSource
            {
                Lab = shared.Lab,
                Saved = shared.Saved,
                StepTitle = shared.StepTitle,
                Drafts = shared.Drafts,
                Changed = () =>
                {
                    shared.Changed();
                    ShowNoteCount();
                }
            }, () => NotePlace);
            _notes.CloseRequested += () => ShowNotes(false);
            NotesDock.Child = _notes;
        }

        if (open == (NotesDock.Visibility == Visibility.Visible))
            return;
        NotesDock.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        NotesButton.IsChecked = open;
        if (WindowState == WindowState.Normal)
        {
            var area = SystemParameters.WorkArea;
            var pane = _notes.Width * UiScale.Current;
            Width = open ? Math.Min(area.Width, ActualWidth + pane) : Math.Max(MinWidth, ActualWidth - pane);
            if (open && Left >= area.Left && Left + Width > area.Right)
                Left = Math.Max(area.Left, area.Right - Width);
        }

        if (open)
            _notes.Refresh();
    }

    private void ShowPage(int page)
    {
        if (ReleaseBlocked()) return;
        _page = page;
        _notes?.ShowWhere();
        if (OnImportPage && _guide.Count > 0)
        {
            if (ManualTransfer) FileMode.IsChecked = true;
            else PasteMode.IsChecked = true;
        }
        RenderStepStrip();
        var import = OnImportPage;
        GuideScroller.Visibility = import ? Visibility.Collapsed : Visibility.Visible;
        ModePills.Visibility = import ? Visibility.Visible : Visibility.Collapsed;
        PastePanel.Visibility = import && Pasting ? Visibility.Visible : Visibility.Collapsed;
        FilePanel.Visibility = import && !Pasting ? Visibility.Visible : Visibility.Collapsed;
        CheckCard.Visibility = import ? Visibility.Visible : Visibility.Collapsed;
        NoteHost.Visibility = import && _askForNote ? Visibility.Visible : Visibility.Collapsed;
        var finish = OnFinishPage;
        ImportButton.Visibility = import || finish ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.IsDefault = import || finish;
        NextButton.Visibility = import || finish ? Visibility.Collapsed : Visibility.Visible;
        NextButton.IsDefault = !import && !finish;
        SkipButton.Visibility = import ? Visibility.Collapsed : Visibility.Visible;
        BackButton.Visibility = _guide.Count > 0 && page > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (import)
        {
            SubtitleText.Text = ManualTransfer ? "Choose the returned JSON file. Foundry checks it before saving it." : _importSubtitle;
            FooterText.Text = "Import keeps the file with this lab. It does not record the step or contact a CA.";
            if (Pasting)
                PasteBox.Focus();
            return;
        }

        var step = _guide[page];
        var needsAck = !string.IsNullOrWhiteSpace(step.Acknowledge);
        var hasDelivery = step.HasDelivery;
        var manual = hasDelivery && ManualTransfer;
        if (manual && _exportedFolder == null && _exportError == null)
            EnsureBundleExported();
        SubtitleText.Text = manual ? LabGuideExport.ManualText(step.Intro) : step.Intro;
        FooterText.Text = !hasDelivery ? "Follow the instructions on this page."
            : manual ? "Run files individually in the named local folder. Follow the sign-in instructions for each step."
            : "Review each command and paste it on the machine shown. Foundry never runs it.";
        _alreadyDoneButton = null;
        GuideHost.Children.Clear();
        if (step.FieldLayout && step.Instructions != null)
        {
            GuideHost.Children.Add(GuideFields(step.Instructions, page));
            if (!hasDelivery) FooterText.Text = "Select a value and press Ctrl+C to copy it.";
        }
        else if (step.Instructions != null)
        {
            var instructionNumber = 0;
            foreach (var (title, detail) in step.Instructions)
            {
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = title, Foreground = Teal, FontWeight = FontWeights.SemiBold, FontSize = 14 });
                var instruction = new TextBlock { Text = detail, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetAutomationId(instruction, $"GuideInstruction-{page + 1}-{++instructionNumber}");
                content.Children.Add(instruction);
                GuideHost.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = content, Margin = new Thickness(0, 0, 0, 10) });
            }
        }
        if (hasDelivery && _deliveryContext is not null)
            GuideHost.Children.Add(DeliveryModeCard(page));
        if (hasDelivery && !manual)
            GuideHost.Children.Add(PasteWarning.Create(new Thickness(0, 0, 0, 10)));
        for (var index = 0; index < step.Commands.Count; index++)
        {
            var card = CommandCard(step.Commands[index], index, manual);
            if (!step.Commands[index].Done)
            {
                GuideHost.Children.Add(card);
                var command = step.Commands[index];
                if (command.Confirmation is { } confirmation)
                {
                    var check = new CheckBox
                    {
                        Content = new TextBlock { Text = confirmation, TextWrapping = TextWrapping.Wrap },
                        IsChecked = Confirmed(command), Margin = new Thickness(0, 0, 0, 12)
                    };
                    AutomationProperties.SetAutomationId(check, "ConfirmCommand-" + (page + 1) + "-" + (index + 1));
                    check.Checked += (_, _) => { _confirmedCommands.Add(command); UpdateNavigation(); };
                    check.Unchecked += (_, _) => { _confirmedCommands.Remove(command); UpdateNavigation(); };
                    GuideHost.Children.Add(check);
                }
                continue;
            }

            // A one-time line done in an earlier guide: folded, with a check mark, so the page reads as what is left.
            card.Margin = new Thickness(0, 6, 0, 0);
            var folded = new Expander
            {
                Header = new TextBlock { Text = "\u2713 Done in an earlier guide: " + step.Commands[index].Label, Foreground = (Brush)FindResource("Muted") },
                Content = card,
                IsExpanded = false,
                Margin = new Thickness(0, 0, 0, 10)
            };
            AutomationProperties.SetAutomationId(folded, "GuideDone-" + (_page + 1) + "-" + (index + 1));
            AutomationProperties.SetName(folded, "Done in an earlier guide: " + step.Commands[index].Label);
            GuideHost.Children.Add(folded);
        }
        if (needsAck)
            GuideHost.Children.Add(AcknowledgeCard(step.Acknowledge!, page));
        if (step.Stop is { } stop)
            GuideHost.Children.Add(StopCard(stop));
        UpdateNavigation();
        GuideScroller.ScrollToTop();
    }

    // Keep the wizard choices in order and selectable without presenting them as runnable commands.
    private Border GuideFields(IReadOnlyList<(string Title, string Detail)> fields, int page)
    {
        var rows = new StackPanel();
        for (var i = 0; i < fields.Count; i++)
        {
            var (title, detail) = fields[i];
            var row = new DockPanel();
            row.Children.Add(new TextBlock
            {
                Text = title, Width = 190, Margin = new Thickness(0, 0, 12, 0),
                Foreground = Good, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
            });
            var value = new TextBox
            {
                Text = detail, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 0,
                Padding = new Thickness(0), Margin = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent
            };
            AutomationProperties.SetName(value, title);
            AutomationProperties.SetAutomationId(value, $"GuideInstruction-{page + 1}-{i + 1}");
            row.Children.Add(value);
            rows.Children.Add(new Border
            {
                BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, i == 0 ? 0 : 1, 0, 0),
                Padding = new Thickness(0, 6, 0, 6), Child = row
            });
        }
        return new Border { Style = (Style)FindResource("Card"), Child = rows, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 0, 10) };
    }

    /// <summary>Numbered chips for the guide's pages and the import page. A chip opens its page.</summary>
    private void RenderStepStrip()
    {
        StepStrip.Children.Clear();
        var titles = _finishText is null
            ? _guide.Select(step => step.Title).Append(_importTitle).ToList()
            : _guide.Select(step => step.Title).ToList();
        var compact = titles.Count >= 5;
        for (var index = 0; index < titles.Count; index++)
        {
            var current = index == _page;
            var outcome = _outcomes.TryGetValue(index, out var marked) ? marked : null;
            var done = !current && outcome == "done";
            var skipped = !current && outcome == "skipped";
            var number = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = current ? Teal : done ? Freeze("#E6F1F0") : Freeze("#EEF2F6"),
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = done ? "\u2713" : skipped ? "\u2013" : (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Foreground = current ? Brushes.White : done ? Teal : (Brush)FindResource("Muted"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(number);
            label.Children.Add(new TextBlock
            {
                Text = titles[index],
                FontSize = 13,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = current ? (Brush)FindResource("Ink") : (Brush)FindResource("Muted"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var target = index;
            var chip = new Button
            {
                Content = label,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, compact ? 6 : 18, 4),
                Cursor = System.Windows.Input.Cursors.Hand,
                Template = BareButton()
            };
            AutomationProperties.SetAutomationId(chip, "GuideStep-" + (index + 1));
            AutomationProperties.SetName(chip, (index + 1) + ". " + titles[index] + (done ? ", done" : skipped ? ", skipped" : ""));
            if (skipped)
                chip.ToolTip = "Skipped";
            chip.Click += (_, _) => ShowPage(target);
            StepStrip.Children.Add(chip);
            if (index < titles.Count - 1)
            {
                StepStrip.Children.Add(new Border
                {
                    Width = compact ? 10 : 24,
                    Height = 2,
                    Background = done ? Teal : Freeze("#D8DEE6"),
                    Margin = new Thickness(0, 0, compact ? 6 : 18, 4),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
        }
    }

    private static ControlTemplate BareButton()
    {
        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        template.VisualTree = presenter;
        return template;
    }

    /// <summary>
    /// Prerequisite card (full on Page 1, compact switcher on later pages) letting the operator choose between
    /// Copy/Paste (RDP Enhanced Session, default) and Manual Offline File Transfer (auto-generated numbered .ps1 bundle).
    /// </summary>
    private static Border Badge(string text) => new()
    {
        Background = Freeze("#E5F2F0"), CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 3, 8, 3),
        Margin = new Thickness(0, 1, 6, 2), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Good, TextWrapping = TextWrapping.Wrap }
    };

    private Border DeliveryModeCard(int page)
    {
        var ctx = _deliveryContext!;
        var manual = _deliveryMode == LabGuideExport.ModeOfflineTransfer;
        var stack = new StackPanel();
        var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        stack.Children.Add(choices);
        void Choice(string id, string mode, string title, string subtitle)
        {
            var selected = mode == _deliveryMode;
            var label = new StackPanel();
            label.Children.Add(new TextBlock { Text = (selected ? "✓  " : "") + title, FontWeight = FontWeights.SemiBold });
            if (page == 0) label.Children.Add(new TextBlock { Text = subtitle, FontSize = 11.5, FontWeight = FontWeights.Normal });
            var button = new Button
            {
                Content = label, Style = (Style)FindResource(selected ? "ChipButtonPrimary" : "ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 5, 0)
            };
            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, title + (selected ? ", selected" : ""));
            button.Click += (_, _) =>
            {
                if (selected || ReleaseBlocked()) return;
                _deliveryMode = mode;
                _copiedCommands.Clear();
                if (ctx.RebuildSteps is { } rebuild)
                {
                    _guide = rebuild(mode);
                    _outcomes.Clear();
                    _acknowledged.Clear();
                    _confirmedCommands.Clear();
                    _page = 0;
                }
                if (mode == LabGuideExport.ModeOfflineTransfer) EnsureBundleExported();
                ctx.OnModeChanged?.Invoke(mode);
                ShowPage(_page);
            };
            choices.Children.Add(button);
        }
        Choice("GuideDeliveryCopyPaste", LabGuideExport.ModeCopyPaste, "Copy / Paste", "Shared clipboard or RDP");
        Choice("GuideDeliveryOffline", LabGuideExport.ModeOfflineTransfer, "Manual transfer", "Local files, USB or transfer disk");

        if (manual)
        {
            var summary = new WrapPanel { Margin = new Thickness(0, 8, 0, 5) };
            stack.Children.Add(summary);
            var buttons = new WrapPanel();
            stack.Children.Add(buttons);
            void ActionButton(string id, string text, Action action)
            {
                var button = new Button { Content = text, Style = (Style)FindResource("ChipButtonMuted"),
                    Margin = new Thickness(0, 1, 6, 1), Padding = new Thickness(9, 4, 9, 4) };
                AutomationProperties.SetAutomationId(button, id);
                button.Click += (_, _) => { if (!ReleaseBlocked()) action(); };
                buttons.Children.Add(button);
            }
            if (_exportedFolder is { } folder)
            {
                var success = new TextBlock { Text = "✓  " + ctx.GuideTitle, FontWeight = FontWeights.SemiBold, Foreground = Good,
                    Margin = new Thickness(0, 3, 12, 0), ToolTip = folder, TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetAutomationId(success, "GuideGenerated");
                summary.Children.Add(success);
                var revision = new TextBlock { Text = "Revision " + Path.GetFileName(folder), ToolTip = folder,
                    Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, Margin = new Thickness(0, 4, 10, 0) };
                AutomationProperties.SetAutomationId(revision, "GuideRevision");
                summary.Children.Add(revision);
                foreach (var group in _exportedFiles.Where(f => f.StepNumber > 0 && !f.IsSupport).GroupBy(f => f.Destination))
                    summary.Children.Add(Badge(group.Key + " · " + group.Count()));
                var supportCount = _exportedFiles.Count(f => f.IsSupport);
                if (supportCount > 0) summary.Children.Add(Badge("Support · " + supportCount));

                void Open(string path)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
                    { MessageBox.Show(this, ex.Message, "Open package"); }
                }
                ActionButton("GuideOpenExportFolder", "Open folder", () => Open(folder));
                ActionButton("GuideViewInstructions", "View instructions", () => Open(Path.Combine(folder, LabGuideExport.ManifestFileName)));
                ActionButton("GuideCopyPath", "Copy path", () =>
                {
                    try { Clipboard.SetText(folder); }
                    catch (System.Runtime.InteropServices.ExternalException) { MessageBox.Show(this, "Clipboard busy. Try again."); }
                });
            }
            else
            {
                summary.Children.Add(new TextBlock { Text = _exportError ?? "Package unavailable.", TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("ErrorInk") });
                ActionButton("GuideRetryExport", "Retry", () => { EnsureBundleExported(); ShowPage(_page); });
            }
            ActionButton("GuideSaveExportBundle", "Save to USB or folder…", () =>
            {
                var dialog = new OpenFolderDialog { Title = "Choose a parent folder outside the temporary exchange directory" };
                if (dialog.ShowDialog(this) != true) return;
                EnsureBundleExported(dialog.FolderName);
                ShowPage(_page);
            });
            if (page == 0 && ctx.TransferHint != null)
                stack.Children.Add(new TextBlock { Text = ctx.TransferHint, FontSize = 11.5, Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap });
        }
        return new Border { Background = Freeze("#F8FAFC"), BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10), Child = stack };
    }

    private Border CommandCard(GuideCommand command, int index, bool manual)
    {
        var exported = manual ? ExportedFileFor(_page, index) : null;
        var support = exported?.IsSupport == true;
        var action = command.Action;
        var unavailable = manual && _exportedFolder == null;
        var instruction = action.Kind == GuideKind.Instruction || LabGuideExport.IsUrlOnly(command.Copy);
        var runLine = !manual ? command.Display : unavailable ? "Export failed. Retry or switch to Copy / Paste."
            : support ? "Included in Support. No separate installation required."
            : exported != null ? LabGuideExport.RunCommand(exported.FileName)
            : command.Done ? "Completed earlier. Switch to Copy / Paste to review."
            : instruction ? command.Display : "See the package instructions.";
        var copyPayload = manual ? runLine : command.Copy;
        var labelText = support ? Path.GetFileName(exported!.FileName)
            : (manual ? $"[{_page + 1:00}.{index + 1:00}]  " : "") + command.Label;

        var copiedBefore = _copiedCommands.Contains((_page, index));
        var copy = new Button { Content = copiedBefore ? "Copied \u2713" : exported != null ? "Copy command" : "Copy", Style = (Style)FindResource("ChipButtonPrimary"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        if (manual && (command.Done || support || unavailable || (exported == null && !instruction) || action.Operation == "Start-OfflineActivation")) copy.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(copy, "GuideCopy-" + (_page + 1) + "-" + (index + 1));
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 10) };

        void MarkCopiedStyle()
        {
            copy.Content = "Copied \u2713";
            copy.Background = Freeze("#475569");
            copy.BorderBrush = Freeze("#334155");
            copy.Foreground = Brushes.White;
            card.Background = Freeze("#F1F5F9");
            card.BorderBrush = Freeze("#94A3B8");
        }
        if (copiedBefore)
            MarkCopiedStyle();

        var capturedPage = _page;
        var capturedIndex = index;
        copy.Click += (_, _) =>
        {
            try
            {
                if (ReleaseBlocked()) return;
                Clipboard.SetText(copyPayload);
                _copiedCommands.Add((capturedPage, capturedIndex));
                _lastCopied = (capturedPage, command.Label);
                _notes?.ShowWhere();
                MarkCopiedStyle();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                copy.Content = "Clipboard busy";
            }
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        var destination = Badge(action.Destination);
        DockPanel.SetDock(destination, Dock.Right);
        AutomationProperties.SetAutomationId(destination, $"GuideTarget-{_page + 1}-{index + 1}");
        header.Children.Add(destination);
        // The code summary: what this card's script (built-in, or generated by Foundry) does, before it is copied.
        if (CodeSummaryWindow.ForCommand(command.Label, command.Display, command.Copy, (_page + 1) + "-" + (index + 1), offlineFile: exported is not null && !support) is { } explain)
        {
            explain.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(explain, Dock.Right);
            header.Children.Add(explain);
        }
        header.Children.Add(new TextBlock { Text = labelText, Style = (Style)FindResource("StepLabel"), TextWrapping = TextWrapping.Wrap });
        var box = new TextBox
        {
            Text = runLine,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Freeze("#F6F8FA"),
            Padding = new Thickness(8, 6, 8, 6),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(box, "GuideCommand-" + (_page + 1) + "-" + (index + 1));
        DataObject.AddCopyingHandler(box, (_, e) => { if (ReleaseBlocked()) e.CancelCommand(); });
        var stack = new StackPanel();
        stack.Children.Add(header);
        if (!support && !instruction && !command.Done)
            stack.Children.Add(new TextBlock { Text = action.Status + (action.AsTestUser ? "  ·  Test user" : manual ? "  ·  Administrator" : ""),
                Foreground = Good, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 4) });
        if (exported is not null)
        {
            var shortHash = exported.Sha256.Length >= 16 ? exported.Sha256[..16] + "…" : exported.Sha256;
            var meta = new TextBlock
            {
                Text = (support ? "Support\\" + Path.GetFileName(exported.FileName) : "SHA-256") + "  ·  " + shortHash
                    + (support ? "" : "  ·  Type .\\" + Path.GetFileName(exported.FileName)[..5] + " then Tab"),
                FontSize = 11.5,
                Foreground = Good,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = "Full SHA-256: " + exported.Sha256
            };
            stack.Children.Add(meta);
        }
        stack.Children.Add(box);
        var hasHiddenPayload = !string.Equals(command.Copy, command.Display, StringComparison.Ordinal);
        if (exported is not null || (!manual && hasHiddenPayload))
        {
            var fullText = exported?.Content ?? command.Copy;
            var lineCount = fullText.Split('\n').Length;
            var inspectPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var fullBox = new TextBox
            {
                Text = fullText,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = true,
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                Background = Freeze("#F8FAFC"),
                Padding = new Thickness(8, 6, 8, 6),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.NoWrap,
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            AutomationProperties.SetAutomationId(fullBox, "GuideFullPlaintext-" + (_page + 1) + "-" + (index + 1));
            DataObject.AddCopyingHandler(fullBox, (_, e) => { if (manual || ReleaseBlocked()) e.CancelCommand(); });
            var copyPlain = new Button
            {
                Content = "Copy full plaintext",
                Style = (Style)FindResource("ChipButtonMuted"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 0)
            };
            copyPlain.Click += (_, _) =>
            {
                if (ReleaseBlocked()) return;
                try { Clipboard.SetText(fullText); copyPlain.Content = "Copied plaintext \u2713"; }
                catch (System.Runtime.InteropServices.ExternalException) { copyPlain.Content = "Clipboard busy"; }
            };
            inspectPanel.Children.Add(fullBox);
            if (!manual) inspectPanel.Children.Add(copyPlain);
            var expanderHeader = exported != null ? "Inspect exported file (" + lineCount + " lines)" : hasHiddenPayload
                ? "Read the script (" + lineCount + " lines, exactly what is copied)"
                : "Inspect full script contents (" + lineCount + " lines)";
            var expander = new Expander
            {
                Header = new TextBlock { Text = expanderHeader, FontSize = 11.5, Foreground = (Brush)FindResource("Muted") },
                Content = inspectPanel,
                IsExpanded = false,
                Margin = new Thickness(0, 6, 0, 0)
            };
            AutomationProperties.SetAutomationId(expander, "GuideInspect-" + (_page + 1) + "-" + (index + 1));
            stack.Children.Add(expander);
        }
        var note = !manual ? command.Note : support || unavailable ? null : LabGuideExport.ManualNote(action, command.Note);
        if (note is not null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = note,
                FontSize = 12,
                Foreground = (Brush)FindResource("Muted"),
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        card.Child = stack;
        return card;
    }

    /// <summary>An operator confirmation card that unlocks "Done, next" once checked. Skip and Stop remain available.</summary>
    private Border AcknowledgeCard(string text, int page)
    {
        var box = new CheckBox
        {
            IsChecked = _acknowledged.Contains(page),
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Good },
            VerticalContentAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetAutomationId(box, "GuideAck-" + (page + 1));
        void Update()
        {
            if (box.IsChecked == true)
                _acknowledged.Add(page);
            else
                _acknowledged.Remove(page);
            UpdateNavigation();
        }
        box.Checked += (_, _) => Update();
        box.Unchecked += (_, _) => Update();
        var stack = new StackPanel();
        stack.Children.Add(box);
        stack.Children.Add(new TextBlock
        {
            Text = "Check this box to confirm completion and enable \"Done, next\" (or use Skip / Stop below if you are not ready yet).",
            FontSize = 11.5,
            Foreground = (Brush)FindResource("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(22, 4, 0, 0)
        });
        return new Border
        {
            Background = Freeze("#E6F1F0"),
            BorderBrush = Freeze("#99C5C3"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack
        };
    }

    /// <summary>An amber box: what a stop means, a button to stop here, and maybe one to finish because it is already done.</summary>
    private Border StopCard(GuideStop stop)
    {
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var halt = new Button { Content = stop.StopText, Style = (Style)FindResource("ChipButtonAccent") };
        AutomationProperties.SetAutomationId(halt, "GuideStop");
        halt.Click += (_, _) =>
        {
            _outcomes[_page] = "stopped";
            Ending = GuideEnding.Stopped;
            DialogResult = false;
        };
        buttons.Children.Add(halt);
        if (stop.AlreadyDone is { } already)
        {
            var done = new Button { Content = already, Style = (Style)FindResource("ChipButtonMuted") };
            _alreadyDoneButton = done;
            AutomationProperties.SetAutomationId(done, "GuideAlreadyDone");
            done.Click += (_, _) =>
            {
                if (ReleaseBlocked() || !AcknowledgementsMet) return;
                _outcomes[_page] = "done";
                Ending = GuideEnding.AlreadyDone;
                DialogResult = true;
            };
            buttons.Children.Add(done);
        }

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = stop.Note, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("BannerInk") });
        stack.Children.Add(buttons);
        return new Border
        {
            Background = (Brush)FindResource("Banner"),
            BorderBrush = Freeze("#E8D9A8"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 12),
            Child = stack
        };
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(Math.Max(0, _page - 1));

    private void Next_Click(object sender, RoutedEventArgs e) => Advance("done");

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (OnFinishPage)
        {
            // Skipping the last page closes the guide without finishing it.
            _outcomes[_page] = "skipped";
            DialogResult = false;
            return;
        }

        Advance("skipped");
    }

    private void Advance(string outcome)
    {
        if (outcome == "done" && !PageReady) return;
        if (_page < _guide.Count)
            _outcomes[_page] = outcome;
        ShowPage(Math.Min(_finishText is null ? _guide.Count : _guide.Count - 1, _page + 1));
    }

    public bool ManualTransfer => _deliveryMode == LabGuideExport.ModeOfflineTransfer;

    private bool Pasting => PasteMode.IsChecked == true;

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (PastePanel is null || FilePanel is null || CheckCard is null)
            return;
        if (!OnImportPage)
            return;
        PastePanel.Visibility = Pasting ? Visibility.Visible : Visibility.Collapsed;
        FilePanel.Visibility = Pasting ? Visibility.Collapsed : Visibility.Visible;
        Check();
        if (Pasting)
            PasteBox.Focus();
    }

    private void CopyCommand_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(CommandBox.Text);
            CheckText.Text = "Copied the command. Run it on the server, then paste here.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            CheckText.Text = "The clipboard is busy. Select the command and press Ctrl+C.";
        }
    }

    private void PasteClipboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
                PasteBox.Text = Clipboard.GetText();
            else
                CheckText.Text = "The clipboard has no text. Copy the JSON on the server first.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            CheckText.Text = "The clipboard is busy. Click in the box and press Ctrl+V.";
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        PasteBox.Clear();
        PasteBox.Focus();
    }

    private void PasteBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Check();

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Observation (*.json)|*.json|All files (*.*)|*.*", Title = Title };
        if (dialog.ShowDialog(this) == true)
            ReadFile(dialog.FileName);
    }

    private void DropTile_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Browse_Click(sender, e);

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            FileMode.IsChecked = true;
            ReadFile(files[0]);
        }
        else if (e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            PasteMode.IsChecked = true;
            PasteBox.Text = text;
        }

        e.Handled = true;
    }

    private void ReadFile(string path)
    {
        _fileJson = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxLength)
            {
                FileNameText.Text = info.Name;
                Show(false, info.Name + " is larger than an observation can be.", null);
                return;
            }

            _fileJson = File.ReadAllText(path);
            FileNameText.Text = info.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FileNameText.Text = Path.GetFileName(path);
            Show(false, ex.Message, null);
            return;
        }

        Check();
    }

    private void Check()
    {
        if (CheckText is null)
            return;
        var json = Pasting ? PasteBox.Text : _fileJson;
        if (string.IsNullOrWhiteSpace(json))
        {
            Show(null, Pasting ? "Nothing pasted yet." : "No file chosen yet.", null);
            return;
        }

        if (json.Length > MaxLength)
        {
            Show(false, "That is larger than an observation can be.", null);
            return;
        }

        // A copy from a console can carry a byte order mark or stray spaces around the JSON.
        json = json.Trim().TrimStart('﻿');
        var read = _preview(json);
        if (read.IsSuccess && read.Value is not null)
        {
            Json = json;
            // The preview can open with a warning line, such as a file collected for another server's role.
            var warning = read.Value.StartsWith("Heads up: ", StringComparison.Ordinal);
            Show(true, warning ? read.Value[..read.Value.IndexOf('\n')].Trim() : "Read. Check the details, then Import.", warning ? read.Value[(read.Value.IndexOf('\n') + 1)..].TrimStart() : read.Value);
            if (warning)
                CheckText.Foreground = (Brush)FindResource("BannerInk");
        }
        else
        {
            Show(false, "This cannot be imported: " + string.Join(" ", read.Errors), null);
        }
    }

    private void Show(bool? ok, string message, string? body)
    {
        CheckText.Text = message;
        CheckText.Foreground = ok switch
        {
            true => Good,
            false => (Brush)FindResource("ErrorInk"),
            null => (Brush)FindResource("Muted")
        };
        PreviewBox.Text = body ?? "";
        PreviewBox.Visibility = body is null ? Visibility.Collapsed : Visibility.Visible;
        ImportButton.IsEnabled = ok == true;
        if (ok != true)
            Json = "";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_finishText is not null)
        {
            if (ReleaseBlocked() || FirstMissingPage() >= 0 || !PageReady) return;
            _outcomes[_page] = "done";
            Ending = GuideEnding.Finished;
            DialogResult = true;
            return;
        }

        if (Json.Length > 0)
        {
            Ending = GuideEnding.Finished;
            DialogResult = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private static SolidColorBrush Freeze(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
