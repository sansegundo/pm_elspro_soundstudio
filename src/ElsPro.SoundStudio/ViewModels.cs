using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using ElsPro.Audio.Build;

namespace ElsPro.SoundStudio;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>Wraps a <see cref="SoundGroup"/>; edits go straight into the model.</summary>
public sealed class GroupRow : Observable
{
    public GroupRow(SoundGroup model)
    {
        Model = model;
        Sounds = new ObservableCollection<SoundRow>(model.Sounds.Select(s => new SoundRow(s)));
        Sounds.CollectionChanged += (_, _) =>
        {
            Model.Sounds.Clear();
            Model.Sounds.AddRange(Sounds.Select(r => r.Model));
            RaiseDisplay();
        };
    }

    public SoundGroup Model { get; }
    public ObservableCollection<SoundRow> Sounds { get; }

    public string Id
    {
        get => Model.Id;
        set { Model.Id = value; Raise(); RaiseDisplay(); }
    }

    public string Label
    {
        get => Model.Label;
        set { Model.Label = value; Raise(); RaiseDisplay(); }
    }

    public string Display => $"{Title}  ({Id}, {Sounds.Count} Töne)";
    public string Title => string.IsNullOrWhiteSpace(Label) ? Id : Label;
    public string Subtitle => $"{Id} · {Sounds.Count} {(Sounds.Count == 1 ? "Ton" : "Töne")}";

    private void RaiseDisplay()
    {
        Raise(nameof(Display));
        Raise(nameof(Title));
        Raise(nameof(Subtitle));
    }
}

/// <summary>Result of the loop check, drives the coloured status pill.</summary>
public enum LoopState { None, Checking, Ok, Warning, Error }

/// <summary>Wraps a <see cref="SoundEntry"/> plus the result of the loop check.</summary>
public sealed class SoundRow : Observable
{
    private string _loopStatus = "";
    private string _loopSummary = "";
    private LoopState _loopState;
    private bool _loopFixable;

    public SoundRow(SoundEntry model) => Model = model;

    public SoundEntry Model { get; }

    public string Id { get => Model.Id; set { Model.Id = value; Raise(); } }
    public string Label { get => Model.Label; set { Model.Label = value; Raise(); } }
    public string File { get => Model.File; set { Model.File = value; Raise(); } }
    public SoundKind Kind { get => Model.Kind; set { Model.Kind = value; Raise(); } }
    public bool Loop { get => Model.Loop; set { Model.Loop = value; Raise(); LoopChanged?.Invoke(this); } }
    public double VolumeDb { get => Model.VolumeDb; set { Model.VolumeDb = value; Raise(); LoopChanged?.Invoke(this); } }
    public int Range { get => Model.Range; set { Model.Range = value; Raise(); } }

    public int LoopCrossfadeMs
    {
        get => Model.LoopCrossfadeMs;
        set
        {
            value = Math.Clamp(value, 0, LoopFixer.MaxFadeMs);
            if (value == Model.LoopCrossfadeMs) return;
            Model.LoopCrossfadeMs = value;
            Raise();
            LoopChanged?.Invoke(this);
        }
    }

    public string LoopStatus { get => _loopStatus; set => SetField(ref _loopStatus, value); }

    /// <summary>Short text for the status pill; <see cref="LoopStatus"/> holds the full message (tooltip).</summary>
    public string LoopSummary { get => _loopSummary; set => SetField(ref _loopSummary, value); }
    public LoopState LoopState { get => _loopState; set => SetField(ref _loopState, value); }

    /// <summary>The loop check found a click that a (longer) cross-fade can remove.</summary>
    public bool LoopFixable { get => _loopFixable; set => SetField(ref _loopFixable, value); }

    /// <summary>Raised when settings change that influence the loop check.</summary>
    public event Action<SoundRow>? LoopChanged;
}

/// <summary>German display names for <see cref="SoundKind"/> (the project file keeps the enum names).</summary>
public sealed class KindLabelConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value switch
    {
        SoundKind.Siren => "Sirene",
        SoundKind.Horn => "Horn",
        SoundKind.Rumbler => "Rumbler",
        SoundKind.Other => "Sonstiges",
        _ => value?.ToString() ?? "",
    };

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.DependencyProperty.UnsetValue;
}
