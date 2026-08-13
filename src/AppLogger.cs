// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Prisentrr;

public static class AppLogger
{
    private static ServiceProvider? _serviceProvider;
    
    private static void Initialize()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Console(
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"
            )
            .WriteTo.File(
                "logs/app_log.txt", 
                rollingInterval: RollingInterval.Day, 
                outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"
            )
            .CreateLogger();

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog();
        });

        _serviceProvider = services.BuildServiceProvider();
    }

    public static ILogger<T> GetLogger<T>()
    {
        if (_serviceProvider == null)
        {
            Initialize();
        }
        return _serviceProvider!.GetRequiredService<ILogger<T>>();
    }

    public static void Info(string message) => Log.Information(message);
    public static void Warn(string message) => Log.Warning(message);
    public static void Error(Exception ex, string message) => Log.Error(ex, message);
    public static void Fatal(Exception ex, string message) => Log.Fatal(ex, message);

    public static void Shutdown()
    {
        Log.CloseAndFlush();
    }
}