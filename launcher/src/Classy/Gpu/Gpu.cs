using System.IO;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3D11.Shader;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Classy.Gpu;

/// <summary>A pixel rectangle, top-left origin.</summary>
public readonly record struct RawRect(int Left, int Top, int Right, int Bottom);

/// <summary>The one Direct3D 11 device every glass draws with (the kit's one WebGL2 context).</summary>
public sealed class GpuDevice : IDisposable
{
    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public GlassProgram Glass { get; }
    GlassProgram? control;
    /// <summary>The kit's control-glass program (controls/glass/runtime.ts FRAGMENT): switch knob, slider thumb.</summary>
    public GlassProgram Control => control ??= new GlassProgram(this, Path.Combine(AppContext.BaseDirectory, "shaders"), "control.ps.cso", "control.vs.cso", "Lens");

    static GpuDevice? shared;
    public static GpuDevice Shared => shared ??= new GpuDevice();

    GpuDevice()
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 };
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out ID3D11Device dev, out ID3D11DeviceContext ctx).CheckError();
        Device = dev!;
        Context = ctx!;
        Glass = new GlassProgram(this, Path.Combine(AppContext.BaseDirectory, "shaders"));
    }

    public void Dispose()
    {
        Glass.Dispose();
        control?.Dispose();
        Context.Dispose();
        Device.Dispose();
    }
}

/// <summary>
/// The kit's glass program: its FRAGMENT shader cross-compiled to ps_5_0 (tools\convert-shader.ps1) and a
/// full-screen triangle. Uniforms are set by name, as the kit's <c>set('uX', ...)</c> does; their places in
/// the $Globals constant buffer come from the shader's own reflection.
/// </summary>
public sealed class GlassProgram : IDisposable
{
    readonly GpuDevice gpu;
    readonly ID3D11VertexShader vs;
    readonly ID3D11PixelShader ps;
    readonly ID3D11Buffer globals;
    readonly ID3D11SamplerState mipSampler, flatSampler;
    readonly ID3D11RasterizerState scissored, plain;
    readonly byte[] data;
    readonly Dictionary<string, (int offset, int size)> vars = new();
    readonly Dictionary<string, int> slots = new();
    bool dirty = true;

    public GlassProgram(GpuDevice gpu, string dir, string psFile = "glass.ps.cso", string vsFile = "fullscreen.vs.cso", string block = "$Globals")
    {
        this.gpu = gpu;
        var d = gpu.Device;
        var vsCode = File.ReadAllBytes(Path.Combine(dir, vsFile));
        var psCode = File.ReadAllBytes(Path.Combine(dir, psFile));
        vs = d.CreateVertexShader(vsCode);
        ps = d.CreatePixelShader(psCode);
        using var refl = Compiler.Reflect<ID3D11ShaderReflection>(psCode);
        int size = 16;
        foreach (var cb in refl.ConstantBuffers)
        {
            if (cb.Description.Name != block) continue;
            size = (int)cb.Description.Size;
            // A GLSL uniform block's members come out of SPIRV-Cross as "_27_uSize": set by their GLSL names.
            foreach (var v in cb.Variables)
                vars[System.Text.RegularExpressions.Regex.Replace(v.Description.Name, @"^_\d+_", "")] = ((int)v.Description.StartOffset, (int)v.Description.Size);
        }
        foreach (var b in refl.BoundResources)
            if (b.Type == ShaderInputType.Texture) slots[b.Name] = (int)b.BindPoint;
        data = new byte[(size + 15) / 16 * 16];
        globals = d.CreateBuffer(new BufferDescription((uint)data.Length, BindFlags.ConstantBuffer, ResourceUsage.Default));
        mipSampler = d.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        flatSampler = d.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp) { MaxLOD = 0 });
        scissored = d.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { ScissorEnable = true, DepthClipEnable = false });
        plain = d.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = false });
    }

    public IReadOnlyCollection<string> Names => vars.Keys;
    public int Slot(string texture) => slots.TryGetValue(texture, out var s) ? s : -1;

    /// <summary>Sets a uniform by its GLSL name; "uDrops[2]" sets one element of an array.</summary>
    public void Set(string name, params float[] v)
    {
        int index = 0;
        int br = name.IndexOf('[');
        if (br > 0) { index = int.Parse(name.AsSpan(br + 1, name.Length - br - 2)); name = name[..br]; }
        if (!vars.TryGetValue(name, out var at)) return; // optimised away by the compiler: nothing reads it
        int off = at.offset + index * 16;
        for (int i = 0; i < v.Length && off + i * 4 + 4 <= data.Length; i++)
            BitConverter.TryWriteBytes(data.AsSpan(off + i * 4, 4), v[i]);
        dirty = true;
    }

    public void Clear()
    {
        Array.Clear(data);
        dirty = true;
    }

    /// <summary>Draws the glass into <paramref name="target"/> (cleared first), as the kit's drawArrays does.</summary>
    public void Draw(ID3D11RenderTargetView target, int w, int h, Picture? back, Picture? front, Picture? around, Picture? frost, RawRect? scissor)
    {
        var c = gpu.Context;
        if (dirty)
        {
            c.UpdateSubresource(data, globals);
            dirty = false;
        }
        c.OMSetRenderTargets(target);
        c.ClearRenderTargetView(target, new Color4(0, 0, 0, 0));
        c.RSSetViewport(new Viewport(0, 0, w, h));
        c.RSSetState(scissor is null ? plain : scissored);
        if (scissor is RawRect s) c.RSSetScissorRect(s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.IASetInputLayout(null);
        c.VSSetShader(vs);
        c.PSSetShader(ps);
        c.PSSetConstantBuffer(0, globals);
        Bind("uBack", back ?? Picture.Blank(gpu, true), mipSampler);
        Bind("uFront", front ?? Picture.Blank(gpu, false), flatSampler);
        Bind("uAround", around ?? Picture.Blank(gpu, true), mipSampler);
        Bind("uFrostPic", frost ?? Picture.Blank(gpu, false), flatSampler);
        c.Draw(3, 0);
        for (uint i = 0; i < 4; i++) c.PSSetShaderResource(i, null!);
    }

    void Bind(string name, Picture p, ID3D11SamplerState s)
    {
        int slot = Slot(name);
        if (slot < 0) return;
        gpu.Context.PSSetShaderResource((uint)slot, p.View);
        gpu.Context.PSSetSampler((uint)slot, s);
    }

    public void Dispose()
    {
        vs.Dispose(); ps.Dispose(); globals.Dispose(); mipSampler.Dispose(); flatSampler.Dispose(); scissored.Dispose(); plain.Dispose();
    }
}

/// <summary>
/// A picture on the GPU (the kit's <c>Picture</c>): premultiplied BGRA, stored bottom row first as the kit
/// uploads with UNPACK_FLIP_Y, with every mip level where the shader reads it blurred.
/// </summary>
public sealed class Picture : IDisposable
{
    readonly GpuDevice gpu;
    public ID3D11Texture2D Texture { get; private set; } = null!;
    public ID3D11ShaderResourceView View { get; private set; } = null!;
    ID3D11RenderTargetView? mipTarget;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Mipmapped { get; }

    static Picture? blankMip, blankFlat;
    public static Picture Blank(GpuDevice gpu, bool mip)
    {
        ref var b = ref mip ? ref blankMip : ref blankFlat;
        if (b is null) { b = new Picture(gpu, mip); b.Upload(new byte[4], 1, 1, 4); }
        return b;
    }

    public Picture(GpuDevice gpu, bool mipmapped)
    {
        this.gpu = gpu;
        Mipmapped = mipmapped;
    }

    void Make(int w, int h)
    {
        View?.Dispose(); mipTarget?.Dispose(); Texture?.Dispose();
        var levels = Mipmapped ? (int)Math.Floor(Math.Log2(Math.Max(w, h))) + 1 : 1;
        Texture = gpu.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w, Height = (uint)h, MipLevels = (uint)levels, ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | (Mipmapped ? BindFlags.RenderTarget : 0),
            MiscFlags = Mipmapped ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None,
        });
        View = gpu.Device.CreateShaderResourceView(Texture);
        Width = w; Height = h;
    }

    /// <summary>Uploads top-down premultiplied BGRA pixels; they are stored flipped, as the kit's are.</summary>
    public unsafe void Upload(byte[] topDown, int w, int h, int stride, bool flip = true)
    {
        if (Texture is null || w != Width || h != Height) Make(w, h);
        var flipped = new byte[w * 4 * h];
        for (int y = 0; y < h; y++) Buffer.BlockCopy(topDown, y * stride, flipped, (flip ? h - 1 - y : y) * w * 4, w * 4);
        fixed (byte* p = flipped) gpu.Context.UpdateSubresource(Texture, 0, null, (nint)p, (uint)(w * 4), 0);
        if (Mipmapped) gpu.Context.GenerateMips(View);
    }

    /// <summary>Copies a part of a (flipped) source texture in place, then rebuilds the mips: no CPU round trip.</summary>
    public void CopyFrom(ID3D11Texture2D source, int srcHeight, int x, int yTop, int w, int h)
    {
        if (Texture is null || w != Width || h != Height) Make(w, h);
        // the source is stored bottom row first too: its top-down row yTop..yTop+h is srcHeight-yTop-h.. in memory
        var box = new Box(x, srcHeight - yTop - h, 0, x + w, srcHeight - yTop, 1);
        gpu.Context.CopySubresourceRegion(Texture, 0, 0, 0, 0, source, 0, box);
        if (Mipmapped) gpu.Context.GenerateMips(View);
    }

    public void Dispose()
    {
        View?.Dispose(); mipTarget?.Dispose(); Texture?.Dispose();
    }
}

/// <summary>A render target the glass is drawn into, readable back to the CPU (tests, screenshots).</summary>
public sealed class GlassTarget : IDisposable
{
    readonly GpuDevice gpu;
    public ID3D11Texture2D Texture { get; private set; } = null!;
    public ID3D11RenderTargetView Target { get; private set; } = null!;
    ID3D11Texture2D? staging;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Shared { get; }

    public GlassTarget(GpuDevice gpu, bool shared) { this.gpu = gpu; Shared = shared; }

    /// <summary>True when the texture was made anew (a shared one must be opened again by its viewer).</summary>
    public bool Ensure(int w, int h)
    {
        if (Texture is not null && w == Width && h == Height) return false;
        Target?.Dispose(); Texture?.Dispose(); staging?.Dispose(); staging = null;
        Texture = gpu.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            MiscFlags = Shared ? ResourceOptionFlags.Shared : ResourceOptionFlags.None,
        });
        Target = gpu.Device.CreateRenderTargetView(Texture);
        Width = w; Height = h;
        return true;
    }

    public nint SharedHandle
    {
        get
        {
            using var r = Texture.QueryInterface<IDXGIResource>();
            return r.SharedHandle;
        }
    }

    /// <summary>Copies the target to its CPU-readable twin (batched: the wait comes at <see cref="ReadInto"/>).</summary>
    public void QueueRead()
    {
        staging ??= gpu.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)Width, Height = (uint)Height, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        });
        gpu.Context.CopyResource(staging, Texture);
    }

    /// <summary>Writes what <see cref="QueueRead"/> copied into a bitmap of the same size (premultiplied BGRA).</summary>
    public unsafe void ReadInto(nint buffer, int stride)
    {
        var m = gpu.Context.Map(staging!, 0, MapMode.Read);
        for (int y = 0; y < Height; y++)
            Buffer.MemoryCopy((void*)(m.DataPointer + (nint)(y * m.RowPitch)), (void*)(buffer + y * stride), stride, Width * 4);
        gpu.Context.Unmap(staging!, 0);
    }

    /// <summary>Reads the target back: premultiplied BGRA, top row first.</summary>
    public unsafe byte[] Read()
    {
        staging ??= gpu.Device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)Width, Height = (uint)Height, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read,
        });
        gpu.Context.CopyResource(staging, Texture);
        var m = gpu.Context.Map(staging, 0, MapMode.Read);
        var px = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++) Marshal.Copy(m.DataPointer + (nint)(y * m.RowPitch), px, y * Width * 4, Width * 4);
        gpu.Context.Unmap(staging, 0);
        return px;
    }

    public void Dispose() { Target?.Dispose(); Texture?.Dispose(); staging?.Dispose(); }
}
