// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Prisentrr;

public class CurtainWindow : Window
{
    private bool _isClickThroughApplied;

    public CurtainWindow(ScreenBounds externalBounds)
    {
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brush.Parse("#50699A");

        Position = new PixelPoint(externalBounds.Left, externalBounds.Top);

        Content = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://Prisentrr/Assets/background.png"))),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch
        };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        var targetScreen = Screens.ScreenFromPoint(Position);
        if (targetScreen != null)
        {
            var scaling = targetScreen.Scaling;
            Width = targetScreen.Bounds.Width / scaling;
            Height = targetScreen.Bounds.Height / scaling;
            Position = targetScreen.Bounds.Position;
        }

        MakeClickThrough();
        ExcludeFromCapture();
    }
    
    private void ExcludeFromCapture()
    {
        var handle = TryGetPlatformHandle()?.Handle;
        if (handle != null && handle != IntPtr.Zero)
        {
            // WDA_EXCLUDEFROMCAPTURE = 0x00000011 (Windows 10 version 2004 and newer)
            // Completely removes the window from screen capture streams
            SetWindowDisplayAffinity(handle.Value, WDA_EXCLUDEFROMCAPTURE);
        }
    }
    
    private void MakeClickThrough()
    {
        if (_isClickThroughApplied) return;

        var handle = TryGetPlatformHandle()?.Handle;
        if (handle != null && handle != IntPtr.Zero)
        {
            var exStyle = GetWindowLong(handle.Value, GWL_EXSTYLE);
            SetWindowLong(handle.Value, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_LAYERED);
            _isClickThroughApplied = true;
        }
    }
    
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
    
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}