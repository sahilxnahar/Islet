using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Islet.Core;
using Microsoft.Win32;

namespace Islet.Modules.TextReplace;

/// <summary>
/// The list, and the editor for one entry, in one window.
///
/// The editor is a pane rather than a dialog: adding a replacement is two fields,
/// and making that modal would cost a click and a context switch for nothing.
/// Nothing is written to disk until Save, and every save goes through the store so
/// the matcher's index can never drift from what is on screen.
/// </summary>
public partial class ReplacementsWindow : Window
{
    private readonly ReplacementStore _store;

    /// <summary>The entry being edited, or null when the editor holds a new one.</summary>
    private Replacement? _editing;

    private bool _suppressSelectionHandling;

    internal ReplacementsWindow(ReplacementStore store)
    {
        _store = store;

        InitializeComponent();

        SearchBox.TextChanged += (_, _) => RefreshList();
        EntryList.SelectionChanged += OnSelectionChanged;
        EntryList.KeyDown += OnListKeyDown;

        AddButton.Click += (_, _) => StartNewEntry();
        SaveButton.Click += (_, _) => SaveEditor();
        DeleteButton.Click += (_, _) => DeleteSelected();
        RevertButton.Click += (_, _) => LoadEditor(_editing);
        ImportButton.Click += (_, _) => Import();
        ExportButton.Click += (_, _) => Export();

        TriggerBox.TextChanged += (_, _) => UpdateEditorHint();
        ExpansionBox.TextChanged += (_, _) => UpdateEditorHint();

        // Every rule control feeds the same two things: the hint under the editor,
        // and the unsaved-changes test. Wiring them individually is how one of them
        // ends up forgotten and a rule is silently lost on close.
        foreach (var toggle in new ToggleButton[]
                 {
                     EntryEnabledCheck,
                     ModeWordRadio, ModeInstantRadio, ModeAnywhereRadio,
                     CaseDefaultRadio, CaseSmartRadio, CaseVerbatimRadio, CaseExactRadio,
                 })
        {
            toggle.Checked += (_, _) => UpdateEditorHint();
            toggle.Unchecked += (_, _) => UpdateEditorHint();
        }

        OnlyInBox.TextChanged += (_, _) => UpdateEditorHint();
        NeverInBox.TextChanged += (_, _) => UpdateEditorHint();

        RefreshList();
        StartNewEntry();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // WPF draws the client area and Windows draws the frame, so without this a
        // dark window gets a light title bar and looks like a mistake.
        var handle = new WindowInteropHelper(this).Handle;
        DarkTitleBar.Apply(handle);
        DarkTitleBar.ApplyRoundedCorners(handle);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        // Unsaved text in the editor is the one thing that can be lost by closing,
        // so say so rather than discard it quietly.
        if (!e.Cancel && HasUnsavedChanges())
        {
            var answer = MessageBox.Show(this,
                "The editor has changes that have not been saved. Close anyway?",
                "Islet text replacements", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes) e.Cancel = true;
        }
    }

    // ---- list ------------------------------------------------------------

    private void RefreshList()
    {
        var query = SearchBox.Text.Trim();

        var visible = query.Length == 0
            ? _store.Items.ToList()
            : _store.Items.Where(r =>
                  r.Trigger.Contains(query, StringComparison.OrdinalIgnoreCase)
               || r.Expansion.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        SearchPlaceholder.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        _suppressSelectionHandling = true;
        EntryList.ItemsSource = visible;
        EntryList.SelectedItem = _editing is not null && visible.Contains(_editing) ? _editing : null;
        _suppressSelectionHandling = false;

        CountText.Text = _store.Count == visible.Count
            ? Plural(_store.Count, "replacement")
            : string.Create(CultureInfo.CurrentCulture, $"{visible.Count} of {Plural(_store.Count, "replacement")}");

        if (visible.Count == 0)
        {
            EmptyText.Text = _store.Count == 0
                ? "No replacements yet.\nAdd one on the right, or import a list."
                : "Nothing matches that search.";
            EmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyText.Visibility = Visibility.Collapsed;
        }
    }

    private static string Plural(int count, string noun) =>
        string.Create(CultureInfo.CurrentCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionHandling) return;
        if (EntryList.SelectedItem is not Replacement selected) return;
        if (ReferenceEquals(selected, _editing)) return;

        if (HasUnsavedChanges() && !ConfirmDiscard())
        {
            _suppressSelectionHandling = true;
            EntryList.SelectedItem = _editing;
            _suppressSelectionHandling = false;
            return;
        }

        LoadEditor(selected);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete) return;

        DeleteSelected();
        e.Handled = true;
    }

    // ---- editor ----------------------------------------------------------

    private void StartNewEntry()
    {
        if (HasUnsavedChanges() && !ConfirmDiscard()) return;

        LoadEditor(null);

        _suppressSelectionHandling = true;
        EntryList.SelectedItem = null;
        _suppressSelectionHandling = false;

        TriggerBox.Focus();
    }

    private void LoadEditor(Replacement? entry)
    {
        _editing = entry;

        TriggerBox.Text = entry?.Trigger ?? string.Empty;
        ExpansionBox.Text = entry?.Expansion ?? string.Empty;

        EntryEnabledCheck.IsChecked = entry?.Enabled ?? true;

        var mode = entry?.Mode ?? TriggerMode.WordBoundary;
        ModeWordRadio.IsChecked = mode == TriggerMode.WordBoundary;
        ModeInstantRadio.IsChecked = mode == TriggerMode.Immediate;
        ModeAnywhereRadio.IsChecked = mode == TriggerMode.Anywhere;

        // "As set" is not SmartCase: it means the entry has no opinion and the
        // module-wide setting decides, which is a fourth state, not a default value.
        CaseDefaultRadio.IsChecked = entry?.Case is null;
        CaseSmartRadio.IsChecked = entry?.Case == CaseMode.SmartCase;
        CaseVerbatimRadio.IsChecked = entry?.Case == CaseMode.Verbatim;
        CaseExactRadio.IsChecked = entry?.Case == CaseMode.ExactOnly;

        OnlyInBox.Text = entry?.OnlyInApps ?? string.Empty;
        NeverInBox.Text = entry?.NeverInApps ?? string.Empty;

        EditorHeading.Text = entry is null ? "NEW REPLACEMENT" : "EDIT REPLACEMENT";
        DeleteButton.IsEnabled = entry is not null;
        RevertButton.IsEnabled = entry is not null;

        UpdateEditorHint();
    }

    /// <summary>
    /// What the editor currently describes, rules included. One place builds a
    /// Replacement from the controls, so saving and the unsaved-changes test can
    /// never disagree about what "changed" means.
    /// </summary>
    private Replacement ComposeFromEditor(string trigger, string expansion) =>
        new(trigger,
            expansion,
            EntryEnabledCheck.IsChecked == true,
            SelectedCase(),
            SelectedMode(),
            BlankAsNull(OnlyInBox.Text),
            BlankAsNull(NeverInBox.Text));

    private CaseMode? SelectedCase() =>
        CaseSmartRadio.IsChecked == true ? CaseMode.SmartCase
        : CaseVerbatimRadio.IsChecked == true ? CaseMode.Verbatim
        : CaseExactRadio.IsChecked == true ? CaseMode.ExactOnly
        : null;

    private TriggerMode SelectedMode() =>
        ModeInstantRadio.IsChecked == true ? TriggerMode.Immediate
        : ModeAnywhereRadio.IsChecked == true ? TriggerMode.Anywhere
        : TriggerMode.WordBoundary;

    private static string? BlankAsNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private bool HasUnsavedChanges()
    {
        if (_editing is null)
            return TriggerBox.Text.Length > 0 || ExpansionBox.Text.Length > 0;

        // Record value equality covers the rules as well as the two text fields, so
        // flipping a rule and closing the window counts as an unsaved change.
        return ComposeFromEditor(TriggerBox.Text, ExpansionBox.Text) != _editing;
    }

    private bool ConfirmDiscard() =>
        MessageBox.Show(this, "Discard the unsaved changes in the editor?",
            "Islet text replacements", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>
    /// Warns about the ways a trigger can be written and then never fire, and
    /// explains what the chosen rules will actually do.
    /// </summary>
    private void UpdateEditorHint()
    {
        UpdateRuleHint();

        var trigger = TriggerBox.Text;

        if (trigger.Length == 0)
        {
            EditorHint.Text = "A trigger can be a word or a whole phrase.";
            return;
        }

        if (trigger.Trim().Length != trigger.Length)
        {
            EditorHint.Text = "Leading or trailing spaces in a trigger are removed when it is saved.";
            return;
        }

        // Only a trigger that ENDS in a boundary character is unreachable: typing
        // that character is what asks the matcher to look, and at that moment the
        // trigger is not yet complete. One in the middle is fine — that is exactly
        // what a multi-word trigger is made of.
        if (SelectedMode() == TriggerMode.WordBoundary
            && ExpansionEngine.IsBoundaryChar(trigger[^1]))
        {
            EditorHint.Text = string.Create(CultureInfo.CurrentCulture,
                $"A trigger ending in '{trigger[^1]}' can never finish being typed, so it will " +
                $"never fire. Remove it, or set Fires to Instantly.");
            return;
        }

        if (ExpansionBox.Text.EndsWith(' '))
        {
            EditorHint.Text = "This expansion ends with a space, which is kept.";
            return;
        }

        // Placeholders have no control of their own, so this line is the only place
        // a user can discover that they exist at all.
        EditorHint.Text = Placeholders.Any(ExpansionBox.Text)
            ? "{date} {time} {clipboard} {cursor}  ·  {date:ddd d MMM} sets a format, "
              + "{date+1} shifts by days, {cursor} is where the caret ends up."
            : "The text can contain {date}, {time}, {clipboard} or {cursor}.";
    }

    /// <summary>
    /// Says in words what the rule controls add up to, including the one case a
    /// user cannot otherwise see: a longer trigger that starts with this one.
    /// </summary>
    private void UpdateRuleHint()
    {
        var parts = new List<string>();

        parts.Add(SelectedMode() switch
        {
            TriggerMode.Immediate =>
                "Fires the moment the last character is typed — no space needed.",
            TriggerMode.Anywhere =>
                "Fires immediately, even in the middle of a word. The loosest rule.",
            _ =>
                "Fires when the word ends: space, Return or punctuation.",
        });

        var trigger = TriggerBox.Text.Trim();

        if (trigger.Length > 0 && _store.HasLongerTriggerStartingWith(trigger + " "))
        {
            parts.Add("A longer trigger begins with this one, so this entry waits to see " +
                      "whether you are typing that instead.");
        }

        if (EntryEnabledCheck.IsChecked != true) parts.Add("Switched off: it will not fire at all.");

        RuleHint.Text = string.Join(" ", parts);
    }

    private void SaveEditor()
    {
        var trigger = TriggerBox.Text.Trim();
        var expansion = ExpansionBox.Text;

        if (trigger.Length == 0)
        {
            MessageBox.Show(this, "A replacement needs something to replace.",
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
            TriggerBox.Focus();
            return;
        }

        if (_store.TriggerExists(trigger, _editing))
        {
            MessageBox.Show(this,
                string.Create(CultureInfo.CurrentCulture,
                    $"'{trigger}' is already in the list. Edit that entry instead, or choose another trigger."),
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
            TriggerBox.Focus();
            return;
        }

        var saved = ComposeFromEditor(trigger, expansion);

        if (_editing is null) _store.Add(saved);
        else _store.Replace(_editing, saved);

        if (!Persist()) return;

        _editing = saved;
        LoadEditor(saved);
        RefreshList();
        Status(string.Create(CultureInfo.CurrentCulture, $"Saved '{trigger}'."));
    }

    private void DeleteSelected()
    {
        var target = _editing ?? EntryList.SelectedItem as Replacement;
        if (target is null) return;

        var answer = MessageBox.Show(this,
            string.Create(CultureInfo.CurrentCulture, $"Delete the replacement for '{target.Trigger}'?"),
            "Islet text replacements", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) return;

        _store.Remove(target);
        if (!Persist()) return;

        LoadEditor(null);
        RefreshList();
        Status(string.Create(CultureInfo.CurrentCulture, $"Deleted '{target.Trigger}'."));
    }

    // ---- import and export ------------------------------------------------

    private void Import()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import replacements",
            Filter = "Replacement lists (*.csv;*.plist)|*.csv;*.plist|" +
                     "CSV files (*.csv)|*.csv|" +
                     "Apple property lists (*.plist)|*.plist|" +
                     "All files (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true) return;

        List<Replacement> incoming;
        int skipped;

        try
        {
            if (ApplePlist.LooksLikePlist(dialog.FileName))
            {
                if (ApplePlist.IsBinaryPlist(dialog.FileName))
                {
                    MessageBox.Show(this,
                        "That is a binary property list, which this cannot read.\n\n" +
                        "On a Mac, run:  plutil -convert xml1 yourfile.plist\n" +
                        "and import the converted file.",
                        "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                incoming = ApplePlist.ReadFile(dialog.FileName, out skipped);
            }
            else
            {
                incoming = CsvFile.ReadFile(dialog.FileName, out skipped);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            MessageBox.Show(this,
                string.Create(CultureInfo.CurrentCulture, $"That file could not be read.\n\n{ex.Message}"),
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (incoming.Count == 0)
        {
            MessageBox.Show(this, "There were no replacements in that file.",
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var overwrite = MessageBox.Show(this,
            string.Create(CultureInfo.CurrentCulture,
                $"{Plural(incoming.Count, "replacement")} found.\n\n" +
                $"Where a trigger is already in your list, replace what it expands to?\n\n" +
                $"Yes  —  the imported text wins\n" +
                $"No   —  your existing text is kept"),
            "Islet text replacements", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            MessageBoxResult.No);

        if (overwrite == MessageBoxResult.Cancel) return;

        _store.Merge(incoming, overwrite == MessageBoxResult.Yes, out var added, out var updated, out var unchanged);

        if (!Persist()) return;

        LoadEditor(null);
        RefreshList();

        var note = skipped > 0
            ? string.Create(CultureInfo.CurrentCulture, $", {skipped} skipped")
            : string.Empty;

        Status(string.Create(CultureInfo.CurrentCulture,
            $"Imported: {added} added, {updated} changed, {unchanged} left alone{note}."));

        WarnAboutCaseCollisions();
        WarnAboutPrefixShadows();
    }

    private void Export()
    {
        if (_store.Count == 0)
        {
            MessageBox.Show(this, "There is nothing to export yet.",
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export replacements",
            Filter = "CSV file (*.csv)|*.csv|Apple property list (*.plist)|*.plist",
            FileName = "replacements.csv",
            DefaultExt = ".csv",
            AddExtension = true,
        };

        if (dialog.ShowDialog(this) != true) return;

        var asPlist = Path.GetExtension(dialog.FileName)
                          .Equals(".plist", StringComparison.OrdinalIgnoreCase);

        try
        {
            var text = asPlist ? ApplePlist.Write(_store.Items) : CsvFile.Write(_store.Items);
            AtomicFile.WriteAllText(dialog.FileName, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,
                string.Create(CultureInfo.CurrentCulture, $"That file could not be written.\n\n{ex.Message}"),
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // The file holds whatever the list holds, which here means bank details and
        // addresses. Say where it went rather than let it be forgotten.
        Status(string.Create(CultureInfo.CurrentCulture,
            $"Exported {Plural(_store.Count, "replacement")} to {Path.GetFileName(dialog.FileName)}."));
    }

    private void WarnAboutCaseCollisions()
    {
        var collisions = _store.FindCaseCollisions();
        if (collisions.Count == 0) return;

        MessageBox.Show(this,
            "These triggers differ only by case, so one of them decides what the other " +
            "expands to:\n\n" + string.Join("\n", collisions.Take(10)),
            "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>
    /// Points out triggers where one is a prefix of another. This is not an error —
    /// it is what "prefer longer triggers" exists for — but it changes when the
    /// shorter one fires, and an import is the moment it becomes true without
    /// anybody deciding it.
    /// </summary>
    private void WarnAboutPrefixShadows()
    {
        var shadows = _store.FindPrefixShadows();
        if (shadows.Count == 0) return;

        MessageBox.Show(this,
            "One trigger now begins another:\n\n" + string.Join("\n", shadows.Take(10)) +
            "\n\nWith \"let a longer trigger win\" on, the shorter one waits until you type " +
            "the next word. With it off, the shorter one always fires and the longer one " +
            "never will.",
            "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---- plumbing ----------------------------------------------------------

    /// <summary>
    /// Writes the list out. Returns false when it could not be written, having
    /// already told the user: a silent failure here means edits that vanish at the
    /// next restart.
    /// </summary>
    private bool Persist()
    {
        try
        {
            _store.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"text-replace: could not save the list: {ex.Message}");

            MessageBox.Show(this,
                string.Create(CultureInfo.CurrentCulture,
                    $"The list could not be saved to disk, so this change will be lost " +
                    $"when Islet restarts.\n\n{ex.Message}"),
                "Islet text replacements", MessageBoxButton.OK, MessageBoxImage.Warning);

            return false;
        }
    }

    private void Status(string message) => StatusText.Text = message;
}
