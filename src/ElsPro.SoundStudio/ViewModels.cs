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
            Raise(nameof(Display));
        };
    }

    public SoundGroup Model { get; }
    public ObservableCollection<SoundRow> Sounds { get; }

    public string Id
    {
        get => Model.Id;
        set { Model.Id = value; Raise(); Raise(nameof(Display)); }
    }

    public string Label
    {
        get => Model.Label;
        set { Model.Label = value; Raise(); Raise(nameof(Display)); }
    }

    public string Display => $"{(string.IsNullOrWhiteSpace(Label) ? Id : Label)}  ({Id}, {Sounds.Count} Töne)";
}

/// <summary>Wraps a <see cref="SoundEntry"/> plus the result of the loop check.</summary>
public sealed class SoundRow : Observable
{
    private string _loopStatus = "";
    private bool _loopWarning;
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
    public bool LoopWarning { get => _loopWarning; set => SetField(ref _loopWarning, value); }

    /// <summary>The loop check found a click that a (longer) cross-fade can remove.</summary>
    public bool LoopFixable { get => _loopFixable; set => SetField(ref _loopFixable, value); }

    /// <summary>Raised when settings change that influence the loop check.</summary>
    public event Action<SoundRow>? LoopChanged;
}
