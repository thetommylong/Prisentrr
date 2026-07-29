namespace Interface;

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Duplicator;

public class PreviewWindow : Window
{
    private readonly ScreenDuplicator _duplicator;
    private readonly Image _previewImage;
    private WriteableBitmap? _bitmap;

    public PreviewWindow(ScreenDuplicator duplicator)
    {
        _duplicator = duplicator;

        Title = "TV Preview";
        Width = 640;
        Height = 360;
        Topmost = true;

        _previewImage = new Image();
        Content = _previewImage;

        _duplicator.FrameCaptured += OnFrameCaptured;

        if (_duplicator.Initialize())
        {
            _duplicator.Start();
        }
    }

    private void OnFrameCaptured(object? sender, CapturedFrame frame)
    {
        // Keep Dispatcher.UIThread as fast as possible
        Dispatcher.UIThread.Post(() =>
        {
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

            if (frame.CursorVisible && frame.CursorX >= 0 && frame.CursorY >= 0)
            {
                DrawCursorCircle(
                    destPtr: dest,
                    rowBytes: lockedBitmap.RowBytes,
                    width: frame.Width,
                    height: frame.Height,
                    centerX: frame.CursorX,
                    centerY: frame.CursorY,
                    radius: 12,                  // Adjust radius size here
                    colorBgra: 0xFF00FFFF        // Bright Magenta/Yellow dot (Format: 0xAARRGGBB or 0xAABBGGRR)
                );
            }
        }

        _previewImage.InvalidateVisual();
    }

    private unsafe void DrawCursorCircle(byte* destPtr, int rowBytes, int width, int height, int centerX, int centerY, int radius, uint colorBgra)
    {
        int rSquared = radius * radius;
        int outerBorderSquared = (radius + 2) * (radius + 2);

        for (int y = -radius - 2; y <= radius + 2; y++)
        {
            int targetY = centerY + y;
            if (targetY < 0 || targetY >= height) continue;

            for (int x = -radius - 2; x <= radius + 2; x++)
            {
                int targetX = centerX + x;
                if (targetX < 0 || targetX >= width) continue;

                int distSquared = (x * x) + (y * y);

                uint* pixelPtr = (uint*)(destPtr + (targetY * rowBytes) + (targetX * 4));

                if (distSquared <= rSquared)
                {
                    *pixelPtr = colorBgra; 
                }
                else if (distSquared <= outerBorderSquared)
                {
                    *pixelPtr = 0xFF000000; 
                }
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _duplicator.Stop();
        _duplicator.Dispose();
    }
}