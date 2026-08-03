namespace Prisentrr;

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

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
    public readonly ScreenDuplicator Duplicator;
    private readonly Image _previewImage;
    private WriteableBitmap? _bitmap;
    private bool _isClickThroughApplied;
    public bool IsMouseOnExternal;

    private Location _dockedLocation;

    public Location DockedLocation
    {
        get => _dockedLocation;
        set
        {
            _dockedLocation = value;
            PositionWindowOnIntegratedEdge();
        }
    }

    // Active semi-transparent target opacity (80% opaque)
    private const double ActiveOpacity = 0.80;
    
    public event EventHandler? StateChanged;

    public PreviewWindow(ScreenDuplicator duplicator)
    {
        Duplicator = duplicator;

        Title = "TV Preview";
        Width = 480;
        Height = 270;
        Topmost = true;

        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        
        // Transparency & Styling
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent, WindowTransparencyLevel.Mica };
        Background = Avalonia.Media.Brushes.Black;
        Opacity = 0.0; // Start hidden / faded out

        DockedLocation = Location.Auto;
        
        // Configure smooth opacity transition for fancy fading effect
        Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Window.OpacityProperty,
                Duration = TimeSpan.FromMilliseconds(300)
            }
        };

        _previewImage = new Image();
        Content = _previewImage;

        Duplicator.FrameCaptured += OnFrameCaptured;

        if (Duplicator.Initialize())
        {
            PositionWindowOnIntegratedEdge();
            Duplicator.Start();
        }
    }
    
    public void ToggleVisibility()
    {
        if (IsVisible)
            Hide();
        else
            Show();
        
        OnStateChanged();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        MakeClickThrough();
        PositionWindowOnIntegratedEdge();
    }
    private void PositionWindowOnIntegratedEdge()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return;

        var workArea = screen.WorkingArea;
        var intBounds = Duplicator.InternalBounds;
        var extBounds = Duplicator.ExternalBounds;

        int windowWidth = (int)(Width > 0 ? Width : 480);
        int windowHeight = (int)(Height > 0 ? Height : 270);

        double scaling = RenderScaling;

        int waLeft = workArea.X;
        int waTop = workArea.Y;
        int waRight = workArea.X + workArea.Width;
        int waBottom = workArea.Y + workArea.Height;

        int centerX = waLeft + (workArea.Width - windowWidth) / 2;
        int centerY = waTop + (workArea.Height - windowHeight) / 2;

        var (targetX, targetY) = DockedLocation switch
        {
            Location.Left         => (waLeft, centerY),
            Location.Right        => (waRight - windowWidth, centerY),
            Location.Top          => (centerX, waTop),
            Location.Bottom       => (centerX, waBottom - windowHeight),
            Location.TopLeft      => (waLeft, waTop),
            Location.TopRight     => (waRight - windowWidth, waTop),
            Location.BottomLeft   => (waLeft, waBottom - windowHeight),
            Location.BottomRight  => (waRight - windowWidth, waBottom - windowHeight),
            _ => extBounds switch 
            {
                _ when extBounds.Right <= intBounds.Left => (waLeft, centerY),
                _ when extBounds.Left >= intBounds.Right  => (waRight - windowWidth, centerY),
                _ when extBounds.Bottom <= intBounds.Top  => (centerX, waTop),
                _ when extBounds.Top >= intBounds.Bottom   => (centerX, waBottom - windowHeight),
                _ => (waLeft, centerY)
            }
        };

        Position = new PixelPoint(targetX, targetY);
    }
    private void OnFrameCaptured(object? sender, CapturedFrame frame)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (GetCursorPos(out POINT cursorPt))
            {
                IsMouseOnExternal = Duplicator.ExternalBounds.Contains(cursorPt.X, cursorPt.Y);

                double targetOpacity = IsMouseOnExternal ? ActiveOpacity : 0.0;
                
                if (Math.Abs(Opacity - targetOpacity) > 0.001)
                {
                    Opacity = targetOpacity;
                    OnStateChanged(); 
                }
            }

            UpdatePreviewBitmap(frame);
        });
    }

    private unsafe void UpdatePreviewBitmap(CapturedFrame frame)
    {
        if (_bitmap == null || _bitmap.PixelSize.Width != frame.Width || _bitmap.PixelSize.Height != frame.Height)
        {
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
            byte* src = (byte*)frame.DataPointer;
            byte* dest = (byte*)lockedBitmap.Address;
            int bytesPerRow = frame.Width * 4;

            for (int y = 0; y < frame.Height; y++)
            {
                NativeMemory.Copy(src + (y * frame.RowPitch), dest + (y * lockedBitmap.RowBytes), (nuint)bytesPerRow);
            }

            if (frame is { CursorVisible: true, CursorX: >= 0, CursorY: >= 0 })
            {
                DrawCursorCircle(
                    destPtr: dest,
                    rowBytes: lockedBitmap.RowBytes,
                    width: frame.Width,
                    height: frame.Height,
                    centerX: frame.CursorX,
                    centerY: frame.CursorY,
                    radius: 16,
                    colorBgra: 0x0AFFFF00
                );
            }
        }

        _previewImage.InvalidateVisual();
    }

    private unsafe void DrawCursorCircle(byte* destPtr, int rowBytes, int width, int height, int centerX, int centerY, int radius, uint colorBgra)
    {
        int rSquared = radius * radius;

        for (int y = -radius; y <= radius; y++)
        {
            int targetY = centerY + y;
            if (targetY < 0 || targetY >= height) continue;

            for (int x = -radius; x <= radius; x++)
            {
                int targetX = centerX + x;
                if (targetX < 0 || targetX >= width) continue;

                int distSquared = (x * x) + (y * y);

                uint* pixelPtr = (uint*)(destPtr + (targetY * rowBytes) + (targetX * 4));

                if (distSquared <= rSquared)
                {
                    *pixelPtr = colorBgra;
                }
            }
        }
    }

    private void MakeClickThrough()
    {
        if (_isClickThroughApplied) return;

        var handle = TryGetPlatformHandle()?.Handle;
        if (handle != null && handle != IntPtr.Zero)
        {
            int exStyle = GetWindowLong(handle.Value, GWL_EXSTYLE);
            SetWindowLong(handle.Value, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_LAYERED);
            _isClickThroughApplied = true;
        }
    }
    
    private void OnStateChanged() 
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Duplicator.Stop();
        Duplicator.Dispose();
    }
    
    // ReSharper disable InconsistentNaming
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;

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
