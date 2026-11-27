using Microsoft.UI.Xaml;

namespace PhotoViewer;

public partial class App : Application
{
    private MainWindow? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();

        // Поддержка «Открыть с помощью…» / запуска с путём к файлу или папке
        var cli = Environment.GetCommandLineArgs();
        if (cli.Length > 1)
            _ = _window.OpenPathAsync(cli[1]);
    }
}
