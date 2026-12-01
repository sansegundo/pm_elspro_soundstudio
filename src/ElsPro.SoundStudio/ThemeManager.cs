using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace ElsPro.SoundStudio;

/// <summary>Colour scheme selected by the user.</summary>
public enum AppTheme { System, Light, Dark }

/// <summary>
/// Switches between the light and dark palette (<c>Themes/Light.xaml</c>, <c>Themes/Dark.xaml</c>) at run time.
/// In <see cref="AppTheme.System"/> mode it follows the Windows setting "app mode" and reacts to changes.
/// The choice is stored in <c>%APPDATA%\ElsPro.SoundStudio\settings.json</c>.
/// </summary>
public static class ThemeManager
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ElsPro.SoundStudio", "settings.json");

    private static ResourceDictionary? _palette;

    public static AppTheme Mode { get; private set; } = AppTheme.System;

    /// <summary>True when the dark palette is active.</summary>
    public static bool IsDark { get; private set; }

    /// <summary>Raised after the active palette changed (e.g. to recolour the title bar).</summary>
    public static event Action? Changed;

    /// <summary>Loads the saved mode, applies it and starts listening for Windows theme changes.</summary>
    public static void Initialize()
    {
        Mode = LoadMode();
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Mode == AppTheme.System)
                Application.Current?.Dispatcher.BeginInvoke(Apply);
        };
    }

    public static void SetMode(AppTheme mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        SaveMode();
        Apply();
    }

    private static void Apply()
    {
        bool dark = Mode switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemUsesDark(),
        };
        if (_palette != null && dark == IsDark) return;
        IsDark = dark;

        var dicts = Application.Current.Resources.MergedDictionaries;
        var next = new ResourceDictionary { Source = new Uri($"Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (_palette != null) dicts.Remove(_palette);
        dicts.Insert(0, next);
        _palette = next;
        Changed?.Invoke();
    }

    /// <summary>Windows setting "Choose your default app mode" (AppsUseLightTheme = 0 means dark).</summary>
    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class Settings
    {
        public AppTheme Theme { get; set; } = AppTheme.System;
    }

    private static AppTheme LoadMode()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return AppTheme.System;
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
            return s != null && Enum.IsDefined(s.Theme) ? s.Theme : AppTheme.System;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return AppTheme.System;
        }
    }

    private static void SaveMode()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings { Theme = Mode }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not being able to remember the choice is not worth an error message
        }
    }
}
