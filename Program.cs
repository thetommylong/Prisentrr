// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Serilog;

namespace Prisentrr;

internal abstract class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .WriteTo.File("logs/app_log.txt", rollingInterval: RollingInterval.Day, outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}", retainedFileCountLimit:7)
            .CreateLogger();

        try
        {
            Log.Information("Prisentrr is starting up...");

            var duplicator = new ScreenDuplicator();

            var builder = AppBuilder.Configure<Application>()
                .UsePlatformDetect()
                .LogToTrace(); // Optional: captures internal Avalonia framework logs if needed

            var lifetime = new ClassicDesktopStyleApplicationLifetime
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
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application terminated unexpectedly.");
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }
}