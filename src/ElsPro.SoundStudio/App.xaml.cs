using System.Windows;

namespace ElsPro.SoundStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeManager.Initialize(); // before the main window is created (StartupUri)
        base.OnStartup(e);
    }
}
