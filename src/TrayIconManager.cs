// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Serilog;

namespace Prisentrr;

public class TrayIconManager : IDisposable
{
    private readonly List<NativeMenuItem> _positionItems = new();
    private readonly PreviewWindow _targetWindow;
    private readonly NativeMenuItem _toggleItem;
    private readonly NativeMenuItem _curtainToggleItem;
    private readonly TrayIcon _trayIcon;

    public TrayIconManager(PreviewWindow targetWindow)
    {
        Log.Information("Initializing TrayIconManager...");
        _targetWindow = targetWindow;

        var menu = new NativeMenu();

        menu.Items.Add(new NativeMenuItem("Prisentrr") { IsEnabled = false });
        menu.Items.Add(new NativeMenuItemSeparator());

        _toggleItem = new NativeMenuItem("Pause Prisentrr");
        _toggleItem.Click += (_, _) =>
        {
            Log.Debug("Tray menu requested to pause Prisentrr.");
            _targetWindow.ToggleVisibility();
        };
        menu.Items.Add(_toggleItem);

        _curtainToggleItem = new NativeMenuItem("Enable Privacy Curtain");
        _curtainToggleItem.Click += (_, _) =>
        {
            Log.Debug("Tray menu requested to toggle privacy curtain.");
            _targetWindow.IsCurtainActive = !_targetWindow.IsCurtainActive;
        };
        menu.Items.Add(_curtainToggleItem);
        
        var snapMenu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem { Header = "Position", Menu = snapMenu });
        
        AddRadioGroup(snapMenu, _positionItems, ["Auto", "Left", "Right", "Top", "Bottom", "Top Left", "Top Right", "Bottom Left", "Bottom Right"], "Auto", val =>
        {
            if (Enum.TryParse<Location>(val.Replace(" ", ""), out var loc))
            {
                _targetWindow.DockedLocation = loc;
                Log.Information("Docked location changed via tray menu to: {Location}", loc);
            }
        });

        var fpsMenu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem { Header = "Frame Rate", Menu = fpsMenu });
        
        AddRadioGroup(fpsMenu, [], ["60", "48", "30", "15", "5", "1"], "30", val =>
        {
            if (double.TryParse(val, out var fps))
            {
                _targetWindow.Duplicator.TargetFps = fps;
                Log.Information("Target FPS changed via tray menu to: {Fps}", fps);
            }
        }, labelSuffix: " FPS");

        var scaleMenu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem { Header = "Window Scale", Menu = scaleMenu });
        
        AddRadioGroup(scaleMenu, [], ["0.25", "0.5", "0.75", "1", "1.25", "1.5", "2", "2.5", "3", "4", "5"], "1", val =>
        {
            if (double.TryParse(val, out var scale))
            {
                _targetWindow.Scale = scale;
                Log.Information("Window scale changed via tray menu to: {Scale}x", scale);
            }
        }, labelSuffix: "x");

        menu.Items.Add(new NativeMenuItemSeparator());

        var exitItem = new NativeMenuItem("Exit App");
        exitItem.Click += (_, _) => ExitApp();
        menu.Items.Add(exitItem);

        _targetWindow.StateChanged += (_, _) => UpdateState();

        _trayIcon = new TrayIcon
        {
            ToolTipText = "Prisentrr",
            Menu = menu,
            IsVisible = true,
            Icon = LoadIcon("unavailable.ico")
        };

        UpdateState();

        if (Application.Current != null)
        {
            var trayIcons = TrayIcon.GetIcons(Application.Current) ?? new TrayIcons();
            if (TrayIcon.GetIcons(Application.Current) == null)
                TrayIcon.SetIcons(Application.Current, trayIcons);

            trayIcons.Add(_trayIcon);
            Log.Information("TrayIcon successfully attached to application.");
        }
    }

    private static void AddRadioGroup(
        NativeMenu targetMenu, 
        List<NativeMenuItem> trackingList, 
        string[] options, 
        string defaultValue, 
        Action<string> onSelected, 
        string labelSuffix = "")
    {
        foreach (var option in options)
        {
            var item = new NativeMenuItem
            {
                Header = $"{option}{labelSuffix}",
                ToggleType = NativeMenuItemToggleType.Radio,
                IsChecked = option == defaultValue
            };

            item.Click += (_, _) =>
            {
                foreach (var sibling in trackingList) 
                    sibling.IsChecked = sibling == item;
                
                onSelected(option);
            };

            trackingList.Add(item);
            targetMenu.Items.Add(item);
        }
    }
    public void Dispose()
    {
        Log.Information("Disposing TrayIconManager.");
        _trayIcon.IsVisible = false;
        _trayIcon.Dispose();
    }

    private void UpdateState()
    {
        var iconName = "idle.ico";
        if (!_targetWindow.Duplicator.IsAvailable) iconName = "unavailable.ico";
        else if (!_targetWindow.IsVisible) iconName = _targetWindow.IsCurtainActive ? "unavailable.ico" : "inactive.ico";
        else if (_targetWindow.IsMouseOnExternal) iconName = "active.ico";

        _trayIcon.Icon = LoadIcon(iconName);
        _toggleItem.Header = _targetWindow.IsVisible ? "Pause Prisentrr" : "Unpause Prisentrr";
        _curtainToggleItem.Header = _targetWindow.IsCurtainActive ? "Disable Privacy Curtain" : "Enable Privacy Curtain";
    }

    private WindowIcon LoadIcon(string iconName)
    {
        try
        {
            return new WindowIcon(AssetLoader.Open(new Uri($"avares://Prisentrr/Assets/{iconName}")));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load tray icon asset: {IconName}", iconName);
            throw;
        }
    }

    private void ExitApp()
    {
        Log.Information("Exit requested via tray icon menu.");
        _trayIcon.IsVisible = false;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}