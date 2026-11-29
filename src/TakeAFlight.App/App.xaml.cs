using System.Windows;

namespace TakeAFlight.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))?.Stream;
        if (stream is not null)
            window.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(stream);
        window.Show();
        MainWindow = window;
    }
}
