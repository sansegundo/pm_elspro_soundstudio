using System.IO;
using System.Text.Json;

namespace ElsPro.SoundStudio;

/// <summary>Per-user settings of the app, stored in <c>%APPDATA%\ElsPro.SoundStudio\settings.json</c>.</summary>
public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ElsPro.SoundStudio", "settings.json");

    private static AppSettings? _current;

    /// <summary>Selected colour scheme.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>The first-start walkthrough was finished or skipped.</summary>
    public bool TourSeen { get; set; }

    public static AppSettings Current => _current ??= Load();

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    if (!Enum.IsDefined(s.Theme)) s.Theme = AppTheme.System;
                    return s;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // unreadable settings: start with defaults
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not being able to remember a setting is not worth an error message
        }
    }
}
