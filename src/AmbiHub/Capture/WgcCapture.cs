using System.Runtime.InteropServices;
using AmbiHub.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace AmbiHub.Capture;

/// <summary>Резервный захват через Windows.Graphics.Capture (Windows 10 2004+).</summary>
public sealed class WgcCapture : IScreenCapture
{
    [ComImport, System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    [ComImport, System.Runtime.InteropServices.Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface([In] ref Guid iid);
    }

    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid Texture2DIid = typeof(ID3D11Texture2D).GUID;

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private readonly IDirect3DDevice _winrtDevice;
    private readonly GraphicsCaptureItem _item;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly GpuDownscaler _scaler;
    private Windows.Graphics.SizeInt32 _size;
    private volatile bool _closed;

    public string Name => "Windows Graphics Capture";

    public WgcCapture(MonitorInfo monitor)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new CaptureLostException("WGC не поддерживается этой версией Windows");

        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 }, out ID3D11Device device, out ID3D11DeviceContext ctx).CheckError();
        _device = device;
        _ctx = ctx;
        _scaler = new GpuDownscaler(_device, _ctx);

        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(Native.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var inspectable));
            _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            Marshal.Release(inspectable);
        }

        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = factory.AsInterface<IGraphicsCaptureItemInterop>();
        var iid = GraphicsCaptureItemIid;
        var itemPtr = interop.CreateForMonitor(monitor.Handle, ref iid);
        _item = GraphicsCaptureItem.FromAbi(itemPtr);
        Marshal.Release(itemPtr);
        _item.Closed += (_, _) => _closed = true;

        _size = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        _session = _pool.CreateCaptureSession(_item);
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            _session.IsCursorCaptureEnabled = false;
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
        {
            try { _session.IsBorderRequired = false; } catch { }
        }
        _session.StartCapture();
    }

    public bool Capture(int timeoutMs, ref Frame? frame)
    {
        if (_closed) throw new CaptureLostException("WGC: источник закрыт");
        var deadline = Environment.TickCount64 + timeoutMs;
        Direct3D11CaptureFrame? f;
        while ((f = _pool.TryGetNextFrame()) == null)
        {
            if (Environment.TickCount64 >= deadline) return false;
            Thread.Sleep(2);
        }
        using (f)
        {
            if (f.ContentSize.Width != _size.Width || f.ContentSize.Height != _size.Height)
            {
                _size = f.ContentSize;
                _pool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
                return false;
            }
            var access = f.Surface.As<IDirect3DDxgiInterfaceAccess>();
            var iid = Texture2DIid;
            var ptr = access.GetInterface(ref iid);
            using var tex = new ID3D11Texture2D(ptr);
            var desc = tex.Description;
            _scaler.Process(tex, (int)desc.Width, (int)desc.Height, ref frame);
            return true;
        }
    }

    public void Dispose()
    {
        try { _session.Dispose(); } catch { }
        try { _pool.Dispose(); } catch { }
        _scaler.Dispose();
        _ctx.Dispose();
        _device.Dispose();
    }
}
