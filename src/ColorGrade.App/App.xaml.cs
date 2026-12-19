using System.Windows;
using ColorGrade.App.Services;

namespace ColorGrade.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Settings = AppSettingsService.Load();
        ThemeManager.ApplyTheme(Settings);
    }
}
