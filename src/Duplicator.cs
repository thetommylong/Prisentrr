using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Duplicator
{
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

        private IDXGIOutput1? _output;
        private ID3D11Device? _device;
        private ID3D11DeviceContext? _context;
        private IDXGIOutputDuplication? _pipe;
        private ID3D11Texture2D? _stagingTexture;
        private CancellationTokenSource? _stopToken;
        private bool _isInitialized;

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

                    if (!IsInternalDisplay(desc))
                    {
                        Width = desc.DesktopCoordinates.Right - desc.DesktopCoordinates.Left;
                        Height = desc.DesktopCoordinates.Bottom - desc.DesktopCoordinates.Top;

                        _output = output.QueryInterface<IDXGIOutput1>();

                        D3D11.D3D11CreateDevice(
                            adapter,
                            DriverType.Unknown,
                            DeviceCreationFlags.None,
                            null,
                            out _device,
                            out _context
                        );

                        // Create CPU-accessible staging texture for reading frames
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

            _pipe?.Dispose();
            _pipe = null;
        }

        private void CaptureLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                var result = _pipe!.AcquireNextFrame(50, out OutduplFrameInfo frameInfo, out IDXGIResource desktopResource);

                if (result.Success && desktopResource != null)
                {
                    using (var frameTexture = desktopResource.QueryInterface<ID3D11Texture2D>())
                    {
                        // Copy GPU frame texture to CPU-readable staging texture
                        _context!.CopyResource(_stagingTexture!, frameTexture);
                    }

                    // Map staging texture memory to read raw bytes
                    var mappedBox = _context.Map(_stagingTexture!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);

                    if (frameInfo.LastMouseUpdateTime > 0)
                    {
                        _isCursorVisible = frameInfo.PointerPosition.Visible;
                        if (_isCursorVisible)
                        {
                            _lastCursorX = frameInfo.PointerPosition.Position.X;
                            _lastCursorY = frameInfo.PointerPosition.Position.Y;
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

                    desktopResource.Dispose();
                    _pipe.ReleaseFrame();
                }

                Thread.Sleep(1);
            }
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
            _stagingTexture?.Dispose();
            _context?.Dispose();
            _output?.Dispose();
            _device?.Dispose();
            GC.SuppressFinalize(this);
        }

        #region Win32 P/Invoke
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
        #endregion
    }
}