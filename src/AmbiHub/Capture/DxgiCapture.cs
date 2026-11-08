using System.Runtime.InteropServices;
using AmbiHub.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace AmbiHub.Capture;

public interface IScreenCapture : IDisposable
{
    string Name { get; }
    /// <summary>true — в frame новый кадр; false — картинка не менялась. Исключение — захват потерян.</summary>
    bool Capture(int timeoutMs, ref Frame? frame);
}

public sealed class CaptureLostException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Общая часть для DXGI и WGC: копирует кадр в текстуру с мип-уровнями,
/// уменьшает её на видеокарте и читает маленькую копию в память.
/// </summary>
public sealed class GpuDownscaler : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private ID3D11Texture2D? _mipTex;
    private ID3D11ShaderResourceView? _srv;
    private ID3D11Texture2D? _staging;
    private int _srcW, _srcH, _level, _outW, _outH;

    public GpuDownscaler(ID3D11Device device, ID3D11DeviceContext ctx)
    {
        _device = device;
        _ctx = ctx;
    }

    private void Ensure(int w, int h)
    {
        if (_mipTex != null && w == _srcW && h == _srcH) return;
        DisposeTextures();
        _srcW = w; _srcH = h;
        _level = 0;
        while ((w >> (_level + 1)) >= 240 && (h >> (_level + 1)) >= 64) _level++;
        _outW = Math.Max(1, w >> _level);
        _outH = Math.Max(1, h >> _level);

        _mipTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = (uint)(_level + 1),
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            MiscFlags = ResourceOptionFlags.GenerateMips,
        });
        _srv = _device.CreateShaderResourceView(_mipTex);
        _staging = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_outW,
            Height = (uint)_outH,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
    }

    public void Process(ID3D11Texture2D source, int w, int h, ref Frame? frame)
    {
        Ensure(w, h);
        _ctx.CopySubresourceRegion(_mipTex!, 0, 0, 0, 0, source, 0);
        if (_level > 0) _ctx.GenerateMips(_srv!);
        _ctx.CopySubresourceRegion(_staging!, 0, 0, 0, 0, _mipTex!, (uint)_level);

        if (frame == null || frame.Width != _outW || frame.Height != _outH) frame = new Frame(_outW, _outH);
        var map = _ctx.Map(_staging!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int rowBytes = _outW * 4;
            for (int y = 0; y < _outH; y++)
                Marshal.Copy(map.DataPointer + (nint)(y * map.RowPitch), frame.Pixels, y * rowBytes, rowBytes);
        }
        finally
        {
            _ctx.Unmap(_staging!, 0);
        }
    }

    private void DisposeTextures()
    {
        _srv?.Dispose(); _srv = null;
        _mipTex?.Dispose(); _mipTex = null;
        _staging?.Dispose(); _staging = null;
    }

    public void Dispose() => DisposeTextures();
}

/// <summary>Захват через DXGI Desktop Duplication — основной и самый быстрый способ.</summary>
public sealed class DxgiCapture : IScreenCapture
{
    private readonly IDXGIFactory1 _factory;
    private readonly IDXGIAdapter1 _adapter;
    private readonly IDXGIOutput1 _output;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _ctx;
    private readonly GpuDownscaler _scaler;
    private IDXGIOutputDuplication? _dup;
    private int _width, _height;

    public string Name => "DXGI Desktop Duplication";

    public DxgiCapture(MonitorInfo monitor)
    {
        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? foundAdapter = null;
        IDXGIOutput? foundOutput = null;
        for (uint a = 0; foundOutput == null && _factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
            {
                if (string.Equals(output.Description.DeviceName, monitor.DeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    foundAdapter = adapter;
                    foundOutput = output;
                    break;
                }
                output.Dispose();
            }
            if (foundOutput == null) adapter.Dispose();
        }
        if (foundAdapter == null || foundOutput == null)
            throw new CaptureLostException($"DXGI: монитор {monitor.DeviceName} не найден");

        _adapter = foundAdapter;
        _output = foundOutput.QueryInterface<IDXGIOutput1>();
        foundOutput.Dispose();

        D3D11.D3D11CreateDevice(_adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 },
            out ID3D11Device device, out ID3D11DeviceContext ctx).CheckError();
        _device = device;
        _ctx = ctx;
        _scaler = new GpuDownscaler(_device, _ctx);
        CreateDuplication();
    }

    private void CreateDuplication()
    {
        _dup?.Dispose();
        _dup = null;
        try
        {
            _dup = _output.DuplicateOutput(_device);
            var d = _dup.Description.ModeDescription;
            _width = (int)d.Width;
            _height = (int)d.Height;
        }
        catch (Exception ex)
        {
            throw new CaptureLostException("DXGI: не удалось начать дублирование экрана", ex);
        }
    }

    public bool Capture(int timeoutMs, ref Frame? frame)
    {
        if (_dup == null) CreateDuplication();
        var hr = _dup!.AcquireNextFrame((uint)timeoutMs, out var info, out var resource);
        if (hr == Vortice.DXGI.ResultCode.WaitTimeout) return false;
        if (hr.Failure)
        {
            resource?.Dispose();
            _dup.Dispose();
            _dup = null;
            throw new CaptureLostException($"DXGI: захват потерян (0x{hr.Code:X8})");
        }
        try
        {
            // Кадр без изменения картинки (двигалась только мышь).
            if (info.LastPresentTime == 0 && frame != null) return false;
            using var tex = resource!.QueryInterface<ID3D11Texture2D>();
            var desc = tex.Description;
            _scaler.Process(tex, (int)desc.Width, (int)desc.Height, ref frame);
            return true;
        }
        finally
        {
            resource?.Dispose();
            try { _dup?.ReleaseFrame(); } catch { }
        }
    }

    public void Dispose()
    {
        _dup?.Dispose();
        _scaler.Dispose();
        _ctx.Dispose();
        _device.Dispose();
        _output.Dispose();
        _adapter.Dispose();
        _factory.Dispose();
    }
}
