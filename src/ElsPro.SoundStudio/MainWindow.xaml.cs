using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ElsPro.Audio.Build;
using Microsoft.Win32;

namespace ElsPro.SoundStudio;

public partial class MainWindow : Window
{
    private const string FileFilter = "ELSPro Sound-Pack (*.elsproj)|*.elsproj|Alle Dateien (*.*)|*.*";

    private PackProject _project = new();
    private readonly ObservableCollection<GroupRow> _groups = new();
    private readonly PreviewPlayer _player = new();
    private bool _dirty;
    private bool _loading;
    private bool _building;

    public MainWindow()
    {
        InitializeComponent();
        VersionText.Text = AppVersion;
        ThemeBox.SelectedIndex = (int)ThemeManager.Mode;
        ThemeManager.Changed += ApplyTitleBarTheme;
        GroupList.ItemsSource = _groups;
        LoadProject(NewProject(), null);
        Loaded += (_, _) => ShowTourOnFirstStart();
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(args[1])) OpenFile(args[1]);
    }

    // ---------- project handling ----------

    private static PackProject NewProject() => new()
    {
        Pack = "pm_elspro_sounds_de",
        Groups = { new SoundGroup { Id = "polizei", Label = "Polizei" } },
    };

    private void LoadProject(PackProject p, string? path)
    {
        _loading = true;
        _player.Stop();
        _project = p;
        _project.FilePath = path;
        PackBox.Text = p.Pack;
        PrefixBox.Text = p.Prefix ?? "";
        RateBox.Text = p.SampleRate.ToString(CultureInfo.InvariantCulture);
        MaxSizeBox.Text = (p.MaxContainerBytes / 1024).ToString(CultureInfo.InvariantCulture);
        OutputBox.Text = "";
        _groups.Clear();
        foreach (var g in p.Groups) _groups.Add(WrapGroup(g));
        GroupList.SelectedIndex = _groups.Count > 0 ? 0 : -1;
        UpdateGroupEditCaption();
        _loading = false;
        _dirty = false;
        UpdateTitle();
        foreach (var r in _groups.SelectMany(g => g.Sounds)) CheckLoop(r);
    }

    private GroupRow WrapGroup(SoundGroup g)
    {
        var row = new GroupRow(g);
        foreach (var s in row.Sounds) HookRow(s);
        row.PropertyChanged += (_, _) => MarkDirty();
        return row;
    }

    private void HookRow(SoundRow row)
    {
        row.LoopChanged += CheckLoop;
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(SoundRow.LoopStatus) or nameof(SoundRow.LoopSummary) or nameof(SoundRow.LoopState) or nameof(SoundRow.LoopFixable))) MarkDirty();
        };
    }

    private void SyncGroupsToProject()
    {
        _project.Groups = _groups.Select(g => g.Model).ToList();
    }

    private bool ApplySettings(bool showErrors)
    {
        _project.Pack = PackBox.Text.Trim();
        _project.Prefix = string.IsNullOrWhiteSpace(PrefixBox.Text) ? null : PrefixBox.Text.Trim();
        if (int.TryParse(RateBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate)) _project.SampleRate = rate;
        else if (showErrors) { Error("Samplerate ist keine Zahl."); return false; }
        if (int.TryParse(MaxSizeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int kib)) _project.MaxContainerBytes = kib * 1024;
        else if (showErrors) { Error("Maximale AWC-Größe ist keine Zahl."); return false; }
        SyncGroupsToProject();
        return true;
    }

    private void Settings_Changed(object sender, EventArgs e)
    {
        if (_loading) return;
        ApplySettings(false);
        MarkDirty();
    }

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        string name = _project.FilePath != null ? Path.GetFileName(_project.FilePath) : "Unbenannt";
        Title = $"ELSPro Sound Studio – {name}{(_dirty ? " *" : "")}";
        ProjectNameText.Text = (_dirty ? "● Ungespeichert  ·  " : "") + (_project.FilePath ?? name);
        ProjectNameText.ToolTip = _project.FilePath;
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var r = MessageBox.Show(this, "Ungespeicherte Änderungen speichern?", "ELSPro Sound Studio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return false;
        return r == MessageBoxResult.No || Save(false);
    }

    private bool Save(bool saveAs)
    {
        CommitGridEdits();
        if (!ApplySettings(true)) return false;
        string? path = _project.FilePath;
        if (saveAs || path == null)
        {
            var dlg = new SaveFileDialog { Filter = FileFilter, FileName = (_project.Pack.Length > 0 ? _project.Pack : "pack") + ".elsproj" };
            if (dlg.ShowDialog(this) != true) return false;
            path = dlg.FileName;
        }
        try
        {
            _project.Save(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error("Speichern fehlgeschlagen: " + ex.Message);
            return false;
        }
        // relative paths may have changed
        foreach (var r in _groups.SelectMany(g => g.Sounds)) r.File = r.Model.File;
        _dirty = false;
        UpdateTitle();
        Log($"Gespeichert: {path}");
        return true;
    }

    private void OpenFile(string path)
    {
        try
        {
            LoadProject(PackProject.Load(path), Path.GetFullPath(path));
            Log($"Geöffnet: {path}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            Error("Öffnen fehlgeschlagen: " + ex.Message);
        }
    }

    private void New_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (ConfirmDiscard()) LoadProject(NewProject(), null);
    }

    private void Open_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Filter = FileFilter };
        if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
    }

    private void Save_Executed(object sender, ExecutedRoutedEventArgs e) => Save(false);
    private void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e) => Save(true);

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_building || !ConfirmDiscard()) { e.Cancel = true; return; }
        _player.Dispose();
        ThemeManager.Changed -= ApplyTitleBarTheme;
    }

    // ---------- groups ----------

    private GroupRow? SelectedGroup => GroupList.SelectedItem as GroupRow;

    private void GroupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CommitGridEdits();
        SoundGrid.ItemsSource = SelectedGroup?.Sounds;
        UpdateGroupEditCaption();
    }

    /// <summary>Without a selected group the ID/name fields are the input for the next new group.</summary>
    private void UpdateGroupEditCaption()
    {
        GroupEditCaption.Text = SelectedGroup == null
            ? "Keine Gruppe ausgewählt: ID und Name eingeben und mit + (oder Enter) als neue Gruppe anlegen."
            : "Ausgewählte Gruppe";
    }

    private void GroupDraft_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SelectedGroup == null)
        {
            AddGroup_Click(sender, e);
            e.Handled = true;
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e) => PositionTour();

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var taken = _groups.Select(g => g.Id).ToHashSet();
        string id = "gruppe", label = "Neue Gruppe";
        string draftId = GroupIdBox.Text.Trim(), draftName = GroupNameBox.Text.Trim();
        if (SelectedGroup == null && (draftId.Length > 0 || draftName.Length > 0))
        {
            // take over what was typed into the fields while no group was selected
            id = Naming.Sanitize(draftId.Length > 0 ? draftId : draftName);
            label = draftName.Length > 0 ? draftName : draftId;
        }
        string uniqueId = Naming.MakeUnique(id, taken);
        if (draftId.Length > 0 && SelectedGroup == null && uniqueId != draftId)
            Log($"Gruppen-ID '{draftId}' angepasst zu '{uniqueId}' (erlaubt: a-z, 0-9, _, eindeutig).");
        var g = new SoundGroup { Id = uniqueId, Label = label };
        var row = WrapGroup(g);
        _groups.Add(row);
        GroupList.SelectedItem = row;
        SyncGroupsToProject();
        MarkDirty();
    }

    private void RemoveGroup_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } g) return;
        if (g.Sounds.Count > 0 &&
            MessageBox.Show(this, $"Gruppe '{g.Id}' mit {g.Sounds.Count} Tönen entfernen?", "Gruppe entfernen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _groups.Remove(g);
        SyncGroupsToProject();
        MarkDirty();
    }

    // ---------- sounds ----------

    private void SoundGrid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void SoundGrid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files);
    }

    private void AddWav_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "WAV-Dateien (*.wav)|*.wav", Multiselect = true };
        if (dlg.ShowDialog(this) == true) AddFiles(dlg.FileNames);
    }

    private void AddFiles(IEnumerable<string> files)
    {
        if (SelectedGroup is not { } g)
        {
            Error("Bitte zuerst eine Gruppe anlegen oder auswählen.");
            return;
        }
        var taken = _groups.SelectMany(x => x.Sounds).Select(s => s.Id).ToHashSet();
        foreach (var f in files)
        {
            if (Directory.Exists(f))
            {
                AddFiles(Directory.GetFiles(f, "*.wav"));
                continue;
            }
            if (!f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                Log($"Übersprungen (keine WAV-Datei): {f}");
                continue;
            }
            string name = Path.GetFileNameWithoutExtension(f);
            string id = Naming.MakeUnique(Naming.Sanitize(name), taken);
            taken.Add(id);
            string lower = name.ToLowerInvariant();
            var kind = lower.Contains("horn") ? SoundKind.Horn : lower.Contains("rumbl") ? SoundKind.Rumbler : SoundKind.Siren;
            var entry = new SoundEntry
            {
                Id = id,
                Label = name,
                File = _project.FilePath != null ? Path.GetRelativePath(_project.BaseDirectory, f) : Path.GetFullPath(f),
                Kind = kind,
                Loop = true,
            };
            var row = new SoundRow(entry);
            HookRow(row);
            g.Sounds.Add(row);
            CheckLoop(row);
            Log($"Hinzugefügt: {id} ← {f}");
        }
        MarkDirty();
    }

    private void RemoveSound_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup is not { } g) return;
        foreach (var r in SoundGrid.SelectedItems.OfType<SoundRow>().ToList()) g.Sounds.Remove(r);
        MarkDirty();
    }

    private void CommitGridEdits()
    {
        SoundGrid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private void CheckLoops_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _groups.SelectMany(g => g.Sounds)) CheckLoop(r);
    }

    private void FixLoop_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SoundRow row) FixLoop(row);
    }

    private void FixAllLoops_Click(object sender, RoutedEventArgs e)
    {
        CommitGridEdits();
        var rows = _groups.SelectMany(g => g.Sounds).Where(r => r.LoopFixable).ToList();
        if (rows.Count == 0) { Log("Keine klickende Schleife zu beheben (ggf. zuerst „Loops prüfen“)."); return; }
        foreach (var r in rows) FixLoop(r);
    }

    /// <summary>Sets a loop cross-fade (or doubles an existing one); the change re-runs the check.</summary>
    private void FixLoop(SoundRow row)
    {
        int ms = row.LoopCrossfadeMs <= 0 ? LoopFixer.DefaultFadeMs : Math.Min(row.LoopCrossfadeMs * 2, LoopFixer.MaxFadeMs);
        if (ms == row.LoopCrossfadeMs) { Log($"{row.Id}: Überblendung ist bereits maximal ({ms} ms)."); return; }
        row.LoopCrossfadeMs = ms;
        Log($"{row.Id}: Loop-Überblendung {ms} ms gesetzt (WAV bleibt unverändert, wird beim Build angewendet).");
    }

    /// <summary>Converts a sound as the build does, including the loop cross-fade.</summary>
    private static short[] PrepareSamples(string path, int rate, double gainDb, bool loop, int fadeMs)
    {
        var samples = AudioConverter.Convert(path, rate, gainDb).Samples;
        return loop ? LoopFixer.Apply(samples, rate, fadeMs) : samples;
    }

    /// <summary>Runs the loop check in the background on the converted samples.</summary>
    private void CheckLoop(SoundRow row)
    {
        if (!row.Loop)
        {
            row.LoopStatus = row.LoopSummary = "Keine Schleife";
            row.LoopState = LoopState.None;
            row.LoopFixable = false;
            return;
        }
        string path = _project.ResolvePath(row.File);
        int rate = _project.SampleRate;
        double gain = row.VolumeDb;
        int fade = row.LoopCrossfadeMs;
        row.LoopStatus = row.LoopSummary = "Prüfe …";
        row.LoopState = LoopState.Checking;
        row.LoopFixable = false;
        Task.Run(() =>
        {
            try
            {
                var lc = LoopAnalyzer.Analyze(PrepareSamples(path, rate, gain, true, fade));
                string suffix = fade > 0 ? $" · überblendet {fade} ms" : "";
                string summary = (lc.Clicks ? "Klickt" : "Sauber") + (fade > 0 ? $" · {fade} ms" : "");
                return (State: lc.Clicks ? LoopState.Warning : LoopState.Ok, Fixable: lc.Clicks && fade < LoopFixer.MaxFadeMs, Summary: summary, Text: lc.Message + suffix);
            }
            catch (Exception ex)
            {
                return (State: LoopState.Error, Fixable: false, Summary: "Fehler", Text: "Fehler: " + ex.Message);
            }
        }).ContinueWith(t =>
        {
            // a newer check may have started meanwhile (settings changed); only the latest result counts
            if (row.LoopCrossfadeMs != fade || row.VolumeDb != gain || !row.Loop) return;
            row.LoopState = t.Result.State;
            row.LoopFixable = t.Result.Fixable;
            row.LoopStatus = t.Result.Text;
            row.LoopSummary = t.Result.Summary;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void SoundGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: SoundRow } fe && fe.Parent is not DataGridCell { IsEditing: true })
            Play_Click(sender, e);
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (SoundGrid.SelectedItem is not SoundRow row) return;
        ApplySettings(false);
        string path = _project.ResolvePath(row.File);
        int rate = _project.SampleRate;
        try
        {
            double gain = row.VolumeDb;
            bool loop = row.Loop;
            int fade = row.LoopCrossfadeMs;
            var samples = await Task.Run(() => PrepareSamples(path, rate, gain, loop, fade));
            _player.Play(samples, rate, loop);
            string fadeInfo = loop && fade > 0 ? $", überblendet {fade} ms" : "";
            SetStatus($"Vorschau: {row.Id} ({samples.Length / (double)rate:0.00} s{(loop ? ", Schleife" : "")}{fadeInfo})", StatusKind.Busy);
        }
        catch (Exception ex)
        {
            Error("Vorschau fehlgeschlagen: " + ex.Message);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _player.Stop();
        SetStatus("Bereit", StatusKind.Ready);
    }

    // ---------- build ----------

    private void ChooseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Ausgabeordner wählen" };
        if (dlg.ShowDialog(this) == true) OutputBox.Text = dlg.FolderName;
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        if (_building) return;
        CommitGridEdits();
        if (!ApplySettings(true)) return;
        if (_project.FilePath == null || _dirty)
        {
            if (MessageBox.Show(this, "Vor dem Build muss das Projekt gespeichert werden. Jetzt speichern?", "Build",
                    MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK || !Save(false))
                return;
        }

        string output = string.IsNullOrWhiteSpace(OutputBox.Text) ? Path.Combine(_project.BaseDirectory, "build") : OutputBox.Text.Trim();
        _building = true;
        SetStatus("Build läuft …", StatusKind.Busy);
        Log("---- Build ----");
        try
        {
            var builder = new PackBuilder(msg => Dispatcher.BeginInvoke(() => Log(msg)));
            var project = _project;
            var result = await Task.Run(() => builder.Build(project, output));
            SetStatus($"Build fertig: {result.OutputDirectory} ({result.Warnings.Count} Warnung(en))", StatusKind.Ready);
        }
        catch (BuildException ex)
        {
            Log("Build fehlgeschlagen:");
            foreach (var err in ex.Errors) Log("  - " + err);
            SetStatus("Build fehlgeschlagen", StatusKind.Error);
        }
        catch (Exception ex)
        {
            Log("Build fehlgeschlagen: " + ex.Message);
            SetStatus("Build fehlgeschlagen", StatusKind.Error);
        }
        finally
        {
            _building = false;
        }
    }

    // ---------- helpers ----------

    private enum StatusKind { Ready, Busy, Error }

    private void SetStatus(string text, StatusKind kind)
    {
        StatusText.Text = text;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, kind switch
        {
            StatusKind.Busy => "Accent",
            StatusKind.Error => "DangerFg",
            _ => "SuccessFg",
        });
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    /// <summary>Version shown in the header, e.g. <c>1.0.0-beta</c> (without the source revision suffix).</summary>
    private static string AppVersion
    {
        get
        {
            var asm = typeof(MainWindow).Assembly;
            string? v = ((System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion;
            v ??= asm.GetName().Version?.ToString(3) ?? "";
            int plus = v.IndexOf('+');
            return plus >= 0 ? v[..plus] : v;
        }
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedIndex >= 0) ThemeManager.SetMode((AppTheme)ThemeBox.SelectedIndex);
    }

    private void Window_SourceInitialized(object? sender, EventArgs e) => ApplyTitleBarTheme();

    /// <summary>Colours the Windows 11 title bar like the window background (ignored on older Windows).</summary>
    private void ApplyTitleBarTheme()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = ThemeManager.IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
        int caption = ThemeManager.IsDark ? 0x00202020 : 0x00F6F4F3; // COLORREF (BGR) of WindowBg
        _ = DwmSetWindowAttribute(hwnd, 35 /* DWMWA_CAPTION_COLOR */, ref caption, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void Log(string msg)
    {
        LogBox.AppendText($"{DateTime.Now:HH:mm:ss} {msg}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    private void Error(string msg)
    {
        Log("FEHLER: " + msg);
        MessageBox.Show(this, msg, "ELSPro Sound Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
