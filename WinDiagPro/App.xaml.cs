using Microsoft.UI.Xaml;
using WinDiagPro.Models;

namespace WinDiagPro;

public partial class App : Application
{
    public static MainWindow? MainWindowInstance { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindowInstance = new MainWindow();

        // Optional CLI route e.g. WinDiagPro.exe --page=Keyboard
        var cmdArgs = Environment.GetCommandLineArgs();
        var pageArg = cmdArgs.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
        if (pageArg is not null &&
            Enum.TryParse<ModuleKey>(pageArg["--page=".Length..], true, out var target))
        {
            MainWindowInstance.NavigateToModule(target);
        }

        MainWindowInstance.Activate();
    }
}
