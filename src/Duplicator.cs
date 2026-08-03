using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Prisentrr
{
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
        public IntPtr DataPointer { get; set; }
        public int RowPitch { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int CursorX { get; set; }
        public int CursorY { get; set; }
        public bool CursorVisible { get; set; }
    }

    public class ScreenDuplicator : IDisposable
    {
        public event EventHandler<CapturedFrame>? FrameCaptured;
        public bool IsAvailable => _pipe != null && IsRunning;

        private IDXGIOutput1? _output;
        private ID3D11Device? _device;
        private ID3D11DeviceContext? _context;
        private IDXGIOutputDuplication? _pipe;
        private ID3D11Texture2D? _stagingTexture;
        private CancellationTokenSource? _stopToken;
        private bool _isInitialized;

        private OutputDescription _outputDesc;

        public ScreenBounds InternalBounds { get; private set; }
        public ScreenBounds ExternalBounds { get; private set; }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool IsRunning => _stopToken != null && !_stopToken.IsCancellationRequested;

        private int _lastCursorX = -1;
        private int _lastCursorY = -1;
        private bool _isCursorVisible = false;

        public bool Initialize()
        {
            if (_isInitialized) return true;

            if (DXGI.CreateDXGIFactory1(out IDXGIFactory1 factory).Failure)
                return false;

            uint i = 0;
            while (factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success)
            {
                uint j = 0;
                while (adapter.EnumOutputs(j, out IDXGIOutput output).Success)
                {
                    OutputDescription desc = output.Description;
                    ScreenBounds bounds = new ScreenBounds
                    {
                        Left = desc.DesktopCoordinates.Left,
                        Top = desc.DesktopCoordinates.Top,
                        Right = desc.DesktopCoordinates.Right,
                        Bottom = desc.DesktopCoordinates.Bottom
                    };

                    if (IsInternalDisplay(desc))
                    {
                        InternalBounds = bounds;
                    }
                    else
                    {
                        ExternalBounds = bounds;
                        Width = bounds.Width;
                        Height = bounds.Height;

                        _outputDesc = desc;
                        _output = output.QueryInterface<IDXGIOutput1>();

                        if (D3D11.D3D11CreateDevice(
                            adapter,
                            DriverType.Unknown,
                            DeviceCreationFlags.None,
                            null,
                            out _device,
                            out _context).Failure)
                        {
                            output.Dispose();
                            adapter.Dispose();
                            factory.Dispose();
                            CleanupResources();
                            return false;
                        }

                        var texDesc = new Texture2DDescription
                        {
                            Width = (uint)Width,
                            Height = (uint)Height,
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
                        return _isInitialized;
                    }

                    output.Dispose();
                    j++;
                }

                adapter.Dispose();
                i++;
            }

            factory.Dispose();
            return false;
        }

        public void Start()
        {
            if (!_isInitialized && !Initialize())
                throw new InvalidOperationException("Could not initialize display duplicator.");

            if (IsRunning) return;

            try { _pipe = _output!.DuplicateOutput(_device!); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to initialize Desktop Duplication.", ex);
            }

            _stopToken = new CancellationTokenSource();
            var token = _stopToken.Token;

            Task.Factory.StartNew(() => CaptureLoop(token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        public void Stop()
        {
            _stopToken?.Cancel();
            _stopToken?.Dispose();
            _stopToken = null;

            CleanupResources();
        }

        private void CaptureLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                if (_pipe == null)
                {
                    ReinitializePipe();
                    Thread.Sleep(500); // Give Windows DWM time to re-establish desktop composition
                    continue;
                }

                SharpGen.Runtime.Result result;
                OutduplFrameInfo frameInfo;
                IDXGIResource desktopResource;

                try
                {
                    result = _pipe.AcquireNextFrame(50, out frameInfo, out desktopResource);
                }
                catch
                {
                    // DirectX driver threw an unhandled access loss exception
                    CleanupResources();
                    continue;
                }

                if (result.Success && desktopResource != null)
                {
                    try
                    {
                        using (var frameTexture = desktopResource.QueryInterface<ID3D11Texture2D>())
                        {
                            _context!.CopyResource(_stagingTexture!, frameTexture);
                        }

                        var mappedBox = _context.Map(_stagingTexture!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);

                        bool positionUpdatedFromDxgi = false;

                        if (frameInfo.LastMouseUpdateTime > 0 && frameInfo.PointerPosition.Visible)
                        {
                            _lastCursorX = frameInfo.PointerPosition.Position.X;
                            _lastCursorY = frameInfo.PointerPosition.Position.Y;
                            _isCursorVisible = true;
                            positionUpdatedFromDxgi = true;
                        }

                        if (!positionUpdatedFromDxgi)
                        {
                            var cursorInfo = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
                            if (GetCursorInfo(out cursorInfo))
                            {
                                _isCursorVisible = (cursorInfo.flags & CURSOR_SHOWING) != 0;

                                if (_isCursorVisible)
                                {
                                    _lastCursorX = cursorInfo.ptScreenPos.X - _outputDesc.DesktopCoordinates.Left;
                                    _lastCursorY = cursorInfo.ptScreenPos.Y - _outputDesc.DesktopCoordinates.Top;
                                }
                            }
                        }

                        FrameCaptured?.Invoke(this, new CapturedFrame
                        {
                            DataPointer = mappedBox.DataPointer,
                            RowPitch = (int)mappedBox.RowPitch,
                            Width = Width,
                            Height = Height,
                            CursorX = _lastCursorX,
                            CursorY = _lastCursorY,
                            CursorVisible = _isCursorVisible
                        });

                        _context.Unmap(_stagingTexture!, 0);
                    }
                    finally
                    {
                        desktopResource.Dispose();
                        _pipe.ReleaseFrame();
                    }
                }
                else if (result.Code != Vortice.DXGI.ResultCode.WaitTimeout)
                {
                    // Catch DXGI_ERROR_ACCESS_LOST or DXGI_ERROR_SESSION_DISCONNECTED.
                    // Any error other than a timeout means the pipe is dead and needs full re-initialization.
                    CleanupResources();
                }

                Thread.Sleep(1);
            }
        }

        private void ReinitializePipe()
        {
            try
            {
                CleanupResources();

                if (Initialize())
                {
                    _pipe = _output!.DuplicateOutput(_device!);
                }
            }
            catch
            {
                CleanupResources();
            }
        }

        private void CleanupResources()
        {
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

        private bool IsInternalDisplay(OutputDescription desc)
        {
            if (desc.DeviceName.Contains("DISPLAY1")) return true;

            var monitorInfo = new MONITORINFOEX();
            monitorInfo.cbSize = Marshal.SizeOf(monitorInfo);

            if (GetMonitorInfo(desc.Monitor, ref monitorInfo))
            {
                if ((monitorInfo.dwFlags & 1) != 0) return true;
            }

            return false;
        }

        public void Dispose()
        {
            Stop();
            GC.SuppressFinalize(this);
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
}