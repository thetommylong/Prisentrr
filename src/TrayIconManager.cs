namespace Prisentrr;

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

public class TrayIconManager : IDisposable
{
    private readonly TrayIcon _trayIcon;
    private readonly PreviewWindow _targetWindow;
    private readonly NativeMenuItem _toggleItem;
    private readonly List<NativeMenuItem> _positionItems = new();

    public TrayIconManager(PreviewWindow targetWindow)
    {
        _targetWindow = targetWindow;

        var menu = new NativeMenu();

        var headerItem = new NativeMenuItem("Prisentrr") { IsEnabled = false };
        menu.Items.Add(headerItem);
        
        menu.Items.Add(new NativeMenuItemSeparator());
        
        _toggleItem = new NativeMenuItem("Pause Prisentrr");
        _toggleItem.Click += (_, _) => _targetWindow.ToggleVisibility(); 
        menu.Items.Add(_toggleItem);
       
        var snapMenu = new NativeMenu();
        var snapMenuItem = new NativeMenuItem { Header = "Position", Menu = snapMenu };

        void SelectPosition(NativeMenuItem selectedItem, Location loc)
        {
            foreach (var item in _positionItems)
            {
                item.IsChecked = (item == selectedItem);
            }
            _targetWindow.DockedLocation = loc;
        }

        var autoBtn = new NativeMenuItem
        { 
            Header = "Auto", 
            ToggleType = MenuItemToggleType.Radio, 
            IsChecked = true 
        };
        autoBtn.Click += (_, _) => SelectPosition(autoBtn, Location.Auto);
        _positionItems.Add(autoBtn);
        snapMenu.Items.Add(autoBtn);
        
        string[] locations = [ "Left", "Right", "Top", "Bottom", "Top Left", "Top Right", "Bottom Left", "Bottom Right" ];
        foreach (string loc in locations)
        {
            var item = new NativeMenuItem 
            { 
                Header = loc, 
                ToggleType = MenuItemToggleType.Radio, 
                IsChecked = false 
            };
            
            if (Enum.TryParse<Location>(loc.Replace(" ", ""), out var parsedLocation))
            {
                item.Click += (_, _) => SelectPosition(item, parsedLocation);
            }

            _positionItems.Add(item);
            snapMenu.Items.Add(item);
        }
       
        menu.Items.Add(snapMenuItem);
        
        menu.Items.Add(new NativeMenuItemSeparator());
        
        var exitItem = new NativeMenuItem("Exit App");
        exitItem.Click += (s, e) => ExitApp();
        menu.Items.Add(exitItem);
        
        _targetWindow.StateChanged += (s, e) => UpdateState();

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
            var trayIcons = TrayIcon.GetIcons(Application.Current);
            if (trayIcons == null)
            {
                trayIcons = new TrayIcons();
                TrayIcon.SetIcons(Application.Current, trayIcons);
            }
            trayIcons.Add(_trayIcon);
        }
    }

    private void UpdateState()
    {
        string iconName = "idle.ico";
        if (!_targetWindow.Duplicator.IsAvailable) iconName = "unavailable.ico";
        else if (!_targetWindow.IsVisible) iconName = "inactive.ico";
        else if (_targetWindow.IsMouseOnExternal) iconName = "active.ico";

        _trayIcon.Icon = LoadIcon(iconName);
        
        _toggleItem.Header = _targetWindow.IsVisible ? "Pause Prisentrr" : "Unpause Prisentrr";
    }
    
    private WindowIcon LoadIcon(string iconName)
    {
        return new WindowIcon(AssetLoader.Open(new Uri($"avares://Prisentrr/Assets/{iconName}")));
    }
    
    private void ExitApp()
    {
        _trayIcon.IsVisible = false;
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
    
    public void Dispose()
    {
        _trayIcon.IsVisible = false;
        _trayIcon.Dispose();
    }
}
