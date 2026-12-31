// Copyright (C) 2026 @thetommylong
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Serilog;
using ResultCode = Vortice.DXGI.ResultCode;

namespace Prisentrr;

public struct ScreenBounds
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool Contains(int x, int y)
    {
        return x >= Left && x < Right && y >= Top && y < Bottom;
    }
}

public class CapturedFrame
{
    public IntPtr DataPointer { get; init; }
    public int RowPitch { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int CursorX { get; init; }
    public int CursorY { get; init; }
    public bool CursorVisible { get; init; }
}

public class ScreenDuplicator : IDisposable
{
    private ID3D11DeviceContext? _context;
    private ID3D11Device? _device;
    private bool _isCursorVisible;
    private bool _isInitialized;

    private int _lastCursorX = -1;
    private int _lastCursorY = -1;

    private IDXGIOutput1? _output;

    private OutputDescription _outputDesc;
    private IDXGIOutputDuplication? _pipe;
    private ID3D11Texture2D? _stagingTexture;
    private CancellationTokenSource? _stopToken;
    
    public bool IsAvailable => _pipe != null && IsRunning;

    public double TargetFps
    {
        get;
        set
        {
            field = value;
            Settings.Write("Fps", value.ToString(CultureInfo.InvariantCulture));
        }
    }

    public ScreenBounds InternalBounds { get; private set; }
    public ScreenBounds ExternalBounds { get; private set; }

    private int Width { get; set; }
    private int Height { get; set; }
    private bool IsRunning => _stopToken is { IsCancellationRequested: false };

    public void Dispose()
    {
        Log.Information("Disposing ScreenDuplicator.");
        Stop();
        GC.SuppressFinalize(this);
    }

    public event EventHandler<CapturedFrame>? FrameCaptured;

    public bool Initialize()
    {
        if (double.TryParse(Settings.Read("Fps", "30"), out var fps)){
            TargetFps = fps;
        }
        
        if (_isInitialized) return true;

        Log.Information("Initializing DXGI Factory and enumerating displays...");

        if (DXGI.CreateDXGIFactory1(out IDXGIFactory1? factory).Failure)
        {
            Log.Error("Failed to create DXGIFactory1.");
            return false;
        }

        int i = 0;
        while (factory != null && factory.EnumAdapters1(i, out var adapter).Success)
        {
            int j = 0;
            while (adapter.EnumOutputs(j, out var output).Success)
            {
                var desc = output.Description;
                var bounds = new ScreenBounds
                {
                    Left = desc.DesktopCoordinates.Left,
                    Top = desc.DesktopCoordinates.Top,
                    Right = desc.DesktopCoordinates.Right,
                    Bottom = desc.DesktopCoordinates.Bottom
                };

                if (IsPrimaryDisplay(desc))
                {
                    InternalBounds = bounds;
                    Log.Debug("Skipping primary display: {DeviceName} ({Width}x{Height})", desc.DeviceName, bounds.Width, bounds.Height);
                }
                else
                {
                    ExternalBounds = bounds;
                    Width = bounds.Width;
                    Height = bounds.Height;

                    _outputDesc = desc;
                    _output = output.QueryInterface<IDXGIOutput1>();

                    Log.Information("Selected external display for duplication: {DeviceName} ({Width}x{Height}) at ({Left},{Top})",
                        desc.DeviceName, Width, Height, bounds.Left, bounds.Top);

                    if (D3D11.D3D11CreateDevice(
                            adapter,
                            DriverType.Unknown,
                            DeviceCreationFlags.None,
                            null!,
                            out _device,
                            out _context).Failure)
                    {
                        Log.Error("Failed to create D3D11 device for adapter.");
                        output.Dispose();
                        adapter.Dispose();
                        factory.Dispose();
                        CleanupResources();
                        return false;
                    }

                    var texDesc = new Texture2DDescription
                    {
                        Width = Width,
                        Height = Height,
                        MipLevels = 1,
                        ArraySize = 1,
                        Format = Format.B8G8R8A8_UNorm,
                        SampleDescription = new SampleDescription(1, 0),
                        Usage = ResourceUsage.Staging,
                        CPUAccessFlags = CpuAccessFlags.Read,
                        BindFlags = BindFlags.None
                    };

                    _stagingTexture = _device!.CreateTexture2D(texDesc);

                    factory.Dispose();
                    adapter.Dispose();
                    output.Dispose();

                    _isInitialized = _output != null && _device != null && _stagingTexture != null;
                    if (_isInitialized)
                    {
                        Log.Information("ScreenDuplicator initialized successfully.");
                    }
                    return _isInitialized;
                }

                output.Dispose();
                j++;
            }

            adapter.Dispose();
            i++;
        }

        factory?.Dispose();
        Log.Warning("No non-primary display found for duplication (only the Windows primary monitor is attached, or all outputs were primary).");
        return false;
    }

    public void Start()
    {
        if (!_isInitialized && !Initialize())
            throw new InvalidOperationException("Could not initialize display duplicator.");

        if (IsRunning) return;

        Log.Information("Starting ScreenDuplicator capture loop...");

        try
        {
            _pipe = _output!.DuplicateOutput(_device!);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to initialize Desktop Duplication pipe.");
            throw new InvalidOperationException("Failed to initialize Desktop Duplication.", ex);
        }

        _stopToken = new CancellationTokenSource();
        var token = _stopToken.Token;

        Task.Factory.StartNew(() => CaptureLoop(token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void Stop()
    {
        Log.Information("Stopping ScreenDuplicator capture loop.");
        _stopToken?.Cancel();
        _stopToken?.Dispose();
        _stopToken = null;

        CleanupResources();
    }

    private void CaptureLoop(CancellationToken token)
    {
        Log.Information("Capture loop background task started.");

        while (!token.IsCancellationRequested)
        {
            if (_pipe == null)
            {
                Log.Warning("Duplication pipe is null. Attempting reinitialization...");
                ReinitializePipe();
                Thread.Sleep(500); // Give Windows DWM time to re-establish desktop composition
                continue;
            }

            Result result;
            OutduplFrameInfo frameInfo;
            IDXGIResource desktopResource;

            try
            {
                result = _pipe.AcquireNextFrame(50, out frameInfo, out desktopResource);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "DirectX driver threw an exception while acquiring next frame. Cleaning up resources.");
                CleanupResources();
                continue;
            }

            if (result.Success && desktopResource != null)
                try
                {
                    using (var frameTexture = desktopResource.QueryInterface<ID3D11Texture2D>())
                    {
                        _context!.CopyResource(_stagingTexture!, frameTexture);
                    }

                    var mappedBox = _context.Map(_stagingTexture!, 0);

                    var positionUpdatedFromDxgi = false;

                    if (frameInfo.LastMouseUpdateTime > 0 && frameInfo.PointerPosition.Visible)
                    {
                        _lastCursorX = frameInfo.PointerPosition.Position.X;
                        _lastCursorY = frameInfo.PointerPosition.Position.Y;
                        _isCursorVisible = true;
                        positionUpdatedFromDxgi = true;
                    }

                    if (!positionUpdatedFromDxgi)
                    {
                        if (GetCursorPos(out var rawPoint))
                        {
                            int localX = rawPoint.X - ExternalBounds.Left;
                            int localY = rawPoint.Y - ExternalBounds.Top;

                            if (rawPoint.X >= ExternalBounds.Left && rawPoint.X < ExternalBounds.Right &&
                                rawPoint.Y >= ExternalBounds.Top && rawPoint.Y < ExternalBounds.Bottom)
                            {
                                _lastCursorX = localX;
                                _lastCursorY = localY;

                                if (GetCursorInfo(out var cursorInfo))
                                {
                                    _isCursorVisible = (cursorInfo.flags & CURSOR_SHOWING) != 0;
                                }
                                else
                                {
                                    _isCursorVisible = true;
                                }
                            }
                            else
                            {
                                _isCursorVisible = false;
                            }
                        }
                    }

                    FrameCaptured?.Invoke(this, new CapturedFrame
                    {
                        DataPointer = mappedBox.DataPointer,
                        RowPitch = mappedBox.RowPitch,
                        Width = Width,
                        Height = Height,
                        CursorX = _lastCursorX,
                        CursorY = _lastCursorY,
                        CursorVisible = _isCursorVisible
                    });

                    _context.Unmap(_stagingTexture!, 0);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Error occurred while processing captured frame data.");
                }
                finally
                {
                    desktopResource.Dispose();
                    _pipe.ReleaseFrame();
                }
            else if (result.Code != ResultCode.WaitTimeout)
            {
                Log.Warning("AcquireNextFrame failed with result code: {Code}. Cleaning up resources.", result.Code);
                CleanupResources();
            }

            Thread.Sleep(Math.Max((int)(1000 / TargetFps), 1));
        }

        Log.Information("Capture loop background task ended.");
    }

    private void ReinitializePipe()
    {
        try
        {
            CleanupResources();

            if (Initialize())
            {
                _pipe = _output!.DuplicateOutput(_device!);
                Log.Information("Successfully reinitialized duplication pipe.");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to reinitialize duplication pipe.");
            CleanupResources();
        }
    }

    private void CleanupResources()
    {
        Log.Debug("Cleaning up ScreenDuplicator resources.");
        _isInitialized = false;

        _pipe?.Dispose();
        _pipe = null;

        _stagingTexture?.Dispose();
        _stagingTexture = null;

        _context?.Dispose();
        _context = null;

        _device?.Dispose();
        _device = null;

        _output?.Dispose();
        _output = null;
    }

    // Primary = presenter's main screen. First non-primary wins as "external" (projector).
    // shortcut: multi-external picks DXGI enum order, add tray picker when needed
    private bool IsPrimaryDisplay(OutputDescription desc)
    {
        var monitorInfo = new MONITORINFOEX();
        monitorInfo.cbSize = Marshal.SizeOf(monitorInfo);

        if (!GetMonitorInfo(desc.Monitor, ref monitorInfo))
        {
            Log.Warning("GetMonitorInfo failed for {DeviceName}; treating as non-primary.", desc.DeviceName);
            return false;
        }

        const int MonitorInfoFPrimary = 1;
        return (monitorInfo.dwFlags & MonitorInfoFPrimary) != 0;
    }

    // ReSharper disable InconsistentNaming
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(out CURSORINFO pci);
    
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
    
    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const int CURSOR_SHOWING = 0x00000001;
    // ReSharper restore InconsistentNaming
}