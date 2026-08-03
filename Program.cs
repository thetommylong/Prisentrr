namespace Prisentrr;

using System;
using Avalonia;
using Avalonia.Themes.Fluent;

class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var duplicator = new ScreenDuplicator();

        var builder = AppBuilder.Configure<Application>()
            .UsePlatformDetect();

        var lifetime = new Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime
        {
            Args = args
        };

        builder.SetupWithLifetime(lifetime);

        if (Application.Current != null)
        {
            Application.Current.Styles.Add(new FluentTheme());
            
            var window = new PreviewWindow(duplicator);
            lifetime.MainWindow = window;

            _ = new TrayIconManager(window);
        }

        lifetime.Start(args);
    }
}