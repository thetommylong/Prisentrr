namespace PresentationNeckFix;

using System;
using Avalonia;
using Avalonia.Themes.Fluent;

using Duplicator;
using Interface;

class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var duplicator = new Duplicator.ScreenDuplicator();

        // 1. Configure AppBuilder
        var builder = AppBuilder.Configure<Application>()
            .UsePlatformDetect();

        // 2. Explicitly build and setup the desktop lifetime FIRST
        var lifetime = new Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime
        {
            Args = args
        };

        builder.SetupWithLifetime(lifetime); // Registers IWindowingPlatform in Avalonia!

        // 3. Add styles to Application.Current
        if (Application.Current != null)
        {
            Application.Current.Styles.Add(new FluentTheme());
            
            // 4. NOW create your window safely after platform is fully loaded
            lifetime.MainWindow = new PreviewWindow(duplicator);
        }

        // 5. Start the event loop
        lifetime.Start(args);
    }
}