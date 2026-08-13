// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Serilog;

namespace Prisentrr;

public enum Location
{
    Auto,
    Left,
    Right,
    Top,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public class PreviewWindow : Window
{
    private const double ActiveOpacity = 0.80;
    public readonly ScreenDuplicator Duplicator;
    private CurtainWindow? _curtainWindow;
    private readonly Image _previewImage;
    private readonly DispatcherTimer _cursorTimer;
    public bool IsMouseOnExternal;
    private WriteableBitmap? _bitmap;

    public bool ForcedVisibility
    {
        get;
        set
        {
            field = value;
            Log.Information("Forced visibility toggled: {Visibility}", ForcedVisibility);
            UpdateVisibilityState();
        }
    }

    public bool IsCurtainActive
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            Log.Information("Curtain status set to: {IsCurtainActive}", value);

            if (value)
            {
                if (_curtainWindow != null)
                {
                    _curtainWindow.Close();
                    _curtainWindow = null;
                }

                _curtainWindow = new CurtainWindow(Duplicator.ExternalBounds);
                _curtainWindow.Closed += (_, _) => _curtainWindow = null;
                _curtainWindow.Show();
            }
            else
            {
                _curtainWindow?.Close();
                _curtainWindow = null;
            }

            UpdateVisibilityState();
        }
    }
    
    private bool _isClickThroughApplied;

    private const uint OriginalWidth = 480;
    private const uint OriginalHeight = 270;

    public double Scale
    {
        get;
        set
        {
            field = value;
            Settings.Write("Scale", value.ToString(CultureInfo.InvariantCulture));
            PositionWindowOnIntegratedEdge();
        }
    }

    public Location DockedLocation
    {
        get;
        set
        {
            field = value;
            Settings.Write("Location", value.ToString());
            PositionWindowOnIntegratedEdge();
        }
    }

    public event EventHandler? StateChanged;
    
    public PreviewWindow(ScreenDuplicator duplicator)
    {
        Duplicator = duplicator;
        if (Enum.TryParse<Location>(Settings.Read("Location", "Auto").Replace(" ", ""), out var parsedLoc))
            DockedLocation = parsedLoc;
        
        Log.Information("Initializing PreviewWindow...");

        try
        {
            var hotkeyManager = new GlobalHotkeyManager(this);

            hotkeyManager.Register(1, GlobalHotkeyManager.Modifiers.Control | GlobalHotkeyManager.Modifiers.Alt, Key.F);
            hotkeyManager.Register(2, GlobalHotkeyManager.Modifiers.Control | GlobalHotkeyManager.Modifiers.Alt, Key.C);
            hotkeyManager.HotkeyPressed += id =>
            {
                switch (id) {
                    case 1:
                        ForcedVisibility = !ForcedVisibility;
                        break;
                    case 2:
                        IsCurtainActive = !IsCurtainActive;
                        break;
                }
            };

            Title = "TV Preview";

            if (double.TryParse(Settings.Read("Scale", "1"), out var scale))
            {
                Scale = scale;
                Width = OriginalWidth * scale;
                Height = OriginalHeight * scale;
            }

            Topmost = true;

            SystemDecorations = SystemDecorations.None;
            ShowInTaskbar = false;

            TransparencyLevelHint = [WindowTransparencyLevel.Transparent, WindowTransparencyLevel.Mica];
            Background = Brushes.Black;
            Opacity = 0.0;
            
            DockedLocation = Location.Auto;

            Transitions =
            [
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(300)
                }
            ];

            _previewImage = new Image();
            Content = _previewImage;

            Duplicator.FrameCaptured += OnFrameCaptured;

            _cursorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _cursorTimer.Tick += (_, _) => UpdateVisibilityState();
            _cursorTimer.Start();

            if (Duplicator.Initialize())
            {
                PositionWindowOnIntegratedEdge();
                Duplicator.Start();
                Log.Information("ScreenDuplicator started successfully.");
            }
            else
            {
                Log.Warning("ScreenDuplicator initialization returned false.");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize PreviewWindow.");
            throw;
        }
    }
    
    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
            Log.Debug("PreviewWindow hidden.");
        }
        else
        {
            Show();
            Log.Debug("PreviewWindow shown.");
        }

        OnStateChanged();
    }
    
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        MakeClickThrough();
        PositionWindowOnIntegratedEdge();
        Log.Information("PreviewWindow opened and position set.");
    }

    private void PositionWindowOnIntegratedEdge()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null)
        {
            Log.Warning("Could not determine screen bounds for positioning PreviewWindow.");
            return;
        }

        Width = OriginalWidth * Scale;
        Height = OriginalHeight * Scale;
        
        var workArea = screen.WorkingArea;
        var intBounds = Duplicator.InternalBounds;
        var extBounds = Duplicator.ExternalBounds;

        var windowWidth = (int)((Width > 0 ? Width : 480) * screen.Scaling);
        var windowHeight = (int)((Height > 0 ? Height : 270) * screen.Scaling);

        var waLeft = workArea.X;
        var waTop = workArea.Y;
        var waRight = workArea.X + workArea.Width;
        var waBottom = workArea.Y + workArea.Height;

        var centerX = waLeft + (workArea.Width - windowWidth) / 2;
        var centerY = waTop + (workArea.Height - windowHeight) / 2;
        
        var (targetX, targetY) = DockedLocation switch
        {
            Location.Left => (waLeft, centerY),
            Location.Right => (waRight - windowWidth, centerY),
            Location.Top => (centerX, waTop),
            Location.Bottom => (centerX, waBottom - windowHeight),
            Location.TopLeft => (waLeft, waTop),
            Location.TopRight => (waRight - windowWidth, waTop),
            Location.BottomLeft => (waLeft, waBottom - windowHeight),
            Location.BottomRight => (waRight - windowWidth, waBottom - windowHeight),
            _ => extBounds switch
            {
                _ when extBounds.Right <= intBounds.Left => (waLeft, centerY),
                _ when extBounds.Left >= intBounds.Right => (waRight - windowWidth, centerY),
                _ when extBounds.Bottom <= intBounds.Top => (centerX, waTop),
                _ when extBounds.Top >= intBounds.Bottom => (centerX, waBottom - windowHeight),
                _ => (waLeft, centerY)
            }
        };

        Position = new PixelPoint(targetX, targetY);
    }

    private void UpdateVisibilityState()
    {
        try
        {
            bool isCursorInside = GetCursorPos(out var cursorPt) && Duplicator.ExternalBounds.Contains(cursorPt.X, cursorPt.Y);
            
            IsMouseOnExternal = ForcedVisibility || isCursorInside;

            var targetOpacity = IsMouseOnExternal ? ActiveOpacity : 0.0;

            if (Math.Abs(Opacity - targetOpacity) > 0.001)
            {
                Opacity = targetOpacity;
                OnStateChanged();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating cursor visibility state.");
        }
    }

    private void OnFrameCaptured(object? sender, CapturedFrame frame)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                UpdatePreviewBitmap(frame);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error processing captured frame.");
            }
        });
    }

    private unsafe void UpdatePreviewBitmap(CapturedFrame frame)
    {
        if (_bitmap == null || _bitmap.PixelSize.Width != frame.Width || _bitmap.PixelSize.Height != frame.Height)
        {
            Log.Information("Creating new WriteableBitmap with dimensions {Width}x{Height}", frame.Width, frame.Height);
            _bitmap = new WriteableBitmap(
                new PixelSize(frame.Width, frame.Height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul
            );
            _previewImage.Source = _bitmap;
        }

        using (var lockedBitmap = _bitmap.Lock())
        {
            var src = (byte*)frame.DataPointer;
            var dest = (byte*)lockedBitmap.Address;
            var bytesPerRow = frame.Width * 4;

            for (var y = 0; y < frame.Height; y++)
                NativeMemory.Copy(src + y * frame.RowPitch, dest + y * lockedBitmap.RowBytes, (nuint)bytesPerRow);

            if (frame is { CursorVisible: true, CursorX: >= 0, CursorY: >= 0 })
                OverlayNativeCursor(
                    dest,
                    lockedBitmap.RowBytes,
                    frame.Width,
                    frame.Height,
                    frame.CursorX,
                    frame.CursorY
                );
        }

        _previewImage.InvalidateVisual();
    }
    
    private unsafe void OverlayNativeCursor(byte* destPtr, int rowBytes, int width, int height, int cursorScreenX, int cursorScreenY)
    {
        var cursorInfo = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref cursorInfo) || cursorInfo.flags != CURSOR_SHOWING)
            return;

        if (!GetIconInfo(cursorInfo.hCursor, out var iconInfo))
            return;

        if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
        if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);

        int renderX = cursorScreenX - iconInfo.xHotspot;
        int renderY = cursorScreenY - iconInfo.yHotspot;

        int cursorSize = (int)(128 * (Screens.ScreenFromWindow(this)?.Scaling ?? Screens.Primary?.Scaling ?? 1.0)); 

        IntPtr hdcMem = CreateCompatibleDC(IntPtr.Zero);
        if (hdcMem == IntPtr.Zero) return;

        var bmi = new BITMAPINFO
        {
            biSize = Marshal.SizeOf<BITMAPINFO>(),
            biWidth = cursorSize,
            biHeight = -cursorSize,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 
        };

        IntPtr hBitmap = CreateDIBSection(hdcMem, ref bmi, 0, out IntPtr pBits, IntPtr.Zero, 0);
        if (hBitmap == IntPtr.Zero)
        {
            DeleteDC(hdcMem);
            return;
        }

        IntPtr hOldBmp = SelectObject(hdcMem, hBitmap);

        if (DrawIconEx(hdcMem, 0, 0, cursorInfo.hCursor, cursorSize, cursorSize, 0, IntPtr.Zero, DI_NORMAL))
        {
            byte* cursorPixels = (byte*)pBits;

            for (int y = 0; y < cursorSize; y++)
            {
                int targetY = renderY + y;
                if (targetY < 0 || targetY >= height) continue;

                for (int x = 0; x < cursorSize; x++)
                {
                    int targetX = renderX + x;
                    if (targetX < 0 || targetX >= width) continue;

                    int srcIndex = (y * cursorSize + x) * 4;
                    byte b = cursorPixels[srcIndex];
                    byte g = cursorPixels[srcIndex + 1];
                    byte r = cursorPixels[srcIndex + 2];
                    byte a = cursorPixels[srcIndex + 3];

                    if (a == 0) continue;

                    byte* destPixel = destPtr + (targetY * rowBytes) + (targetX * 4);

                    if (a == 255)
                    {
                        destPixel[0] = b;
                        destPixel[1] = g;
                        destPixel[2] = r;
                        destPixel[3] = 255;
                    }
                    else
                    {
                        float alpha = a / 255.0f;
                        destPixel[0] = (byte)(b * alpha + destPixel[0] * (1 - alpha));
                        destPixel[1] = (byte)(g * alpha + destPixel[1] * (1 - alpha));
                        destPixel[2] = (byte)(r * alpha + destPixel[2] * (1 - alpha));
                        destPixel[3] = 255;
                    }
                }
            }
        }

        SelectObject(hdcMem, hOldBmp);
        DeleteObject(hBitmap);
        DeleteDC(hdcMem);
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
            Log.Debug("Click-through styles successfully applied to PreviewWindow handle.");
        }
        else
        {
            Log.Warning("Failed to retrieve platform handle for making window click-through.");
        }
    }
    
    private void OnStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        _curtainWindow?.Close();
        base.OnClosed(e);
        Log.Information("PreviewWindow closing. Stopping timer, stopping, and disposing duplicator.");
        
        _cursorTimer.Stop();
        
        Duplicator.FrameCaptured -= OnFrameCaptured;
        Duplicator.Stop();
        Duplicator.Dispose();
    }

    // ReSharper disable InconsistentNaming
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    
    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    private const int CURSOR_SHOWING = 0x00000001;
    private const int DI_NORMAL = 0x0003;

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }
    
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    // ReSharper restore InconsistentNaming
}