using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Rendering;

// ────────────────────────────────────────────────────────────────
// Direct3D 11 through raw vtable calls on IntPtr interfaces, as D2D1Interfaces calls ID2D1Bitmap: the renderer holds
// every device object as a pointer and releases it itself.
//
// ID3D11Device slots after IUnknown (0-2), in SDK declaration order:
//   3 CreateBuffer, 5 CreateTexture2D, 7 CreateShaderResourceView, 9 CreateRenderTargetView,
//   10 CreateDepthStencilView, 12 CreateVertexShader, 13 CreateGeometryShader, 15 CreatePixelShader,
//   20 CreateBlendState, 21 CreateDepthStencilState, 22 CreateRasterizerState, 39 GetDeviceRemovedReason
// ID3D11DeviceContext slots after IUnknown (0-2) and ID3D11DeviceChild (3-6):
//   7 VSSetConstantBuffers, 8 PSSetShaderResources, 9 PSSetShader, 11 VSSetShader,
//   12 DrawIndexed, 13 Draw, 14 Map, 15 Unmap, 16 PSSetConstantBuffers, 19 IASetIndexBuffer, 23 GSSetShader,
//   24 IASetPrimitiveTopology, 25 VSSetShaderResources, 33 OMSetRenderTargets, 35 OMSetBlendState,
//   36 OMSetDepthStencilState, 43 RSSetState, 44 RSSetViewports, 46 CopySubresourceRegion, 47 CopyResource,
//   48 UpdateSubresource, 50 ClearRenderTargetView, 53 ClearDepthStencilView, 110 ClearState, 111 Flush
// ID3D11Multithread: 5 SetMultithreadProtected
// ID3DBlob: 3 GetBufferPointer, 4 GetBufferSize
// ────────────────────────────────────────────────────────────────

internal static unsafe class D3D11
{
    public const uint FormatUnknown = 0;
    public const uint FormatR32G32B32A32Float = 2;
    public const uint FormatR8G8B8A8Unorm = 28;
    public const uint FormatR8G8B8A8UnormSrgb = 29;
    public const uint FormatD32Float = 40;
    public const uint FormatR32Float = 41;
    public const uint FormatR32Uint = 42;
    public const uint FormatB8G8R8A8Unorm = 87;

    public const uint UsageDefault = 0;
    public const uint UsageImmutable = 1;
    public const uint UsageStaging = 3;

    public const uint BindIndexBuffer = 0x2;
    public const uint BindConstantBuffer = 0x4;
    public const uint BindShaderResource = 0x8;
    public const uint BindRenderTarget = 0x20;
    public const uint BindDepthStencil = 0x40;

    public const uint CpuAccessRead = 0x20000;
    public const uint MiscBufferStructured = 0x40;
    public const uint SrvDimensionBuffer = 1;
    public const uint MapRead = 1;
    public const uint ClearDepth = 1;
    public const uint TopologyTriangleList = 4;

    private static readonly Guid IidMultithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");

    public static void Check(int result)
    {
        if (result < 0)
            Marshal.ThrowExceptionForHR(result);
    }

    public static void Release(ref IntPtr unknown)
    {
        if (unknown != IntPtr.Zero)
            Marshal.Release(unknown);
        unknown = IntPtr.Zero;
    }

    private static IntPtr Slot(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

    // ── ID3D11Device ──

    public static IntPtr CreateBuffer(IntPtr device, in D3D11_BUFFER_DESC desc, void* initialData)
    {
        var data = new D3D11_SUBRESOURCE_DATA { SysMem = initialData };
        IntPtr buffer;
        fixed (D3D11_BUFFER_DESC* d = &desc)
            Check(
                (
                    (delegate* unmanaged[Stdcall]<IntPtr, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, IntPtr*, int>)Slot(
                        device,
                        3
                    )
                )(device, d, initialData == null ? null : &data, &buffer)
            );
        return buffer;
    }

    public static IntPtr CreateTexture2D(IntPtr device, in D3D11_TEXTURE2D_DESC desc, D3D11_SUBRESOURCE_DATA* initialData)
    {
        IntPtr texture;
        fixed (D3D11_TEXTURE2D_DESC* d = &desc)
            Check(
                (
                    (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, IntPtr*, int>)Slot(
                        device,
                        5
                    )
                )(device, d, initialData, &texture)
            );
        return texture;
    }

    public static IntPtr CreateShaderResourceView(IntPtr device, IntPtr resource, D3D11_SHADER_RESOURCE_VIEW_DESC* desc)
    {
        IntPtr view;
        Check(
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D11_SHADER_RESOURCE_VIEW_DESC*, IntPtr*, int>)Slot(device, 7))(
                device,
                resource,
                desc,
                &view
            )
        );
        return view;
    }

    public static IntPtr CreateRenderTargetView(IntPtr device, IntPtr resource)
    {
        IntPtr view;
        Check(
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, IntPtr*, int>)Slot(device, 9))(device, resource, null, &view)
        );
        return view;
    }

    public static IntPtr CreateDepthStencilView(IntPtr device, IntPtr resource)
    {
        IntPtr view;
        Check(
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, IntPtr*, int>)Slot(device, 10))(device, resource, null, &view)
        );
        return view;
    }

    public static IntPtr CreateShader(IntPtr device, int slot, byte[] bytecode)
    {
        IntPtr shader;
        fixed (byte* code = bytecode)
            Check(
                ((delegate* unmanaged[Stdcall]<IntPtr, byte*, nuint, IntPtr, IntPtr*, int>)Slot(device, slot))(
                    device,
                    code,
                    (nuint)bytecode.Length,
                    IntPtr.Zero,
                    &shader
                )
            );
        return shader;
    }

    public const int VertexShaderSlot = 12;
    public const int GeometryShaderSlot = 13;
    public const int PixelShaderSlot = 15;

    public static IntPtr CreateBlendState(IntPtr device, in D3D11_BLEND_DESC desc) => CreateState(device, 20, desc);

    public static IntPtr CreateDepthStencilState(IntPtr device, in D3D11_DEPTH_STENCIL_DESC desc) =>
        CreateState(device, 21, desc);

    public static IntPtr CreateRasterizerState(IntPtr device, in D3D11_RASTERIZER_DESC desc) => CreateState(device, 22, desc);

    private static IntPtr CreateState<T>(IntPtr device, int slot, in T desc)
        where T : unmanaged
    {
        IntPtr state;
        fixed (T* d = &desc)
            Check(((delegate* unmanaged[Stdcall]<IntPtr, T*, IntPtr*, int>)Slot(device, slot))(device, d, &state));
        return state;
    }

    /// <summary>Whether the driver took the device away: nothing made with it works any more.</summary>
    public static bool IsRemoved(IntPtr device) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(device, 39))(device) < 0;

    // ── ID3D11DeviceContext ──

    /// <summary>Lets several threads call an immediate context, one after the other.</summary>
    public static void ProtectFromThreads(IntPtr context)
    {
        Check(Marshal.QueryInterface(context, in IidMultithread, out IntPtr multithread));
        ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(multithread, 5))(multithread, 1);
        Marshal.Release(multithread);
    }

    public static void VSSetConstantBuffers(IntPtr context, uint start, ReadOnlySpan<IntPtr> buffers) =>
        SetArray(context, 7, start, buffers);

    public static void PSSetShaderResources(IntPtr context, uint start, ReadOnlySpan<IntPtr> views) =>
        SetArray(context, 8, start, views);

    public static void PSSetShader(IntPtr context, IntPtr shader) => SetShader(context, 9, shader);

    public static void VSSetShader(IntPtr context, IntPtr shader) => SetShader(context, 11, shader);

    public static void DrawIndexed(IntPtr context, uint indexCount, uint startIndex) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, int, void>)Slot(context, 12))(context, indexCount, startIndex, 0);

    public static void Draw(IntPtr context, uint vertexCount) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void>)Slot(context, 13))(context, vertexCount, 0);

    public static D3D11_MAPPED_SUBRESOURCE Map(IntPtr context, IntPtr resource, uint mapType)
    {
        D3D11_MAPPED_SUBRESOURCE mapped;
        Check(
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)Slot(context, 14))(
                context,
                resource,
                0,
                mapType,
                0,
                &mapped
            )
        );
        return mapped;
    }

    public static void Unmap(IntPtr context, IntPtr resource) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Slot(context, 15))(context, resource, 0);

    public static void PSSetConstantBuffers(IntPtr context, uint start, ReadOnlySpan<IntPtr> buffers) =>
        SetArray(context, 16, start, buffers);

    public static void IASetIndexBuffer(IntPtr context, IntPtr buffer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, void>)Slot(context, 19))(context, buffer, FormatR32Uint, 0);

    public static void GSSetShader(IntPtr context, IntPtr shader) => SetShader(context, 23, shader);

    public static void IASetPrimitiveTopology(IntPtr context, uint topology) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, void>)Slot(context, 24))(context, topology);

    public static void VSSetShaderResources(IntPtr context, uint start, ReadOnlySpan<IntPtr> views) =>
        SetArray(context, 25, start, views);

    public static void OMSetRenderTargets(IntPtr context, IntPtr renderTarget, IntPtr depthStencil) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, IntPtr, void>)Slot(context, 33))(
            context,
            1,
            &renderTarget,
            depthStencil
        );

    public static void OMSetBlendState(IntPtr context, IntPtr state) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, uint, void>)Slot(context, 35))(context, state, null, 0xFFFFFFFF);

    public static void OMSetDepthStencilState(IntPtr context, IntPtr state) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Slot(context, 36))(context, state, 0);

    public static void RSSetState(IntPtr context, IntPtr state) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)Slot(context, 43))(context, state);

    public static void RSSetViewport(IntPtr context, float width, float height)
    {
        var viewport = new D3D11_VIEWPORT
        {
            Width = width,
            Height = height,
            MaxDepth = 1,
        };
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D11_VIEWPORT*, void>)Slot(context, 44))(context, 1, &viewport);
    }

    public const uint QueryTimestamp = 2;
    public const uint QueryTimestampDisjoint = 3;

    /// <summary>A query of the given kind (<see cref="QueryTimestamp"/>, <see cref="QueryTimestampDisjoint"/>).</summary>
    public static IntPtr CreateQuery(IntPtr device, uint kind)
    {
        // D3D11_QUERY_DESC: the kind, then no flags.
        uint* desc = stackalloc uint[2] { kind, 0 };
        IntPtr query;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int>)Slot(device, 24))(device, desc, &query));
        return query;
    }

    public static void Begin(IntPtr context, IntPtr query) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)Slot(context, 27))(context, query);

    public static void End(IntPtr context, IntPtr query) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)Slot(context, 28))(context, query);

    /// <summary>A query's result; false while the GPU has not got to it.</summary>
    public static bool GetData(IntPtr context, IntPtr query, void* data, uint size) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void*, uint, uint, int>)Slot(context, 29))(context, query, data, size, 0)
        == 0;

    /// <summary>Copies <paramref name="box"/> of a texture to the top left corner of another.</summary>
    public static void CopySubresourceRegion(IntPtr context, IntPtr destination, IntPtr source, D3D11_BOX box) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, D3D11_BOX*, void>)Slot(context, 46))(
            context,
            destination,
            0,
            0,
            0,
            0,
            source,
            0,
            &box
        );

    public static void CopyResource(IntPtr context, IntPtr destination, IntPtr source) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Slot(context, 47))(context, destination, source);

    public static void UpdateSubresource(IntPtr context, IntPtr resource, void* data) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Slot(context, 48))(
            context,
            resource,
            0,
            null,
            data,
            0,
            0
        );

    public static void ClearRenderTargetView(IntPtr context, IntPtr view, System.Numerics.Vector4 color) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, System.Numerics.Vector4*, void>)Slot(context, 50))(context, view, &color);

    public static void ClearDepthStencilView(IntPtr context, IntPtr view) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, float, byte, void>)Slot(context, 53))(
            context,
            view,
            ClearDepth,
            1,
            0
        );

    public static void ClearState(IntPtr context) => ((delegate* unmanaged[Stdcall]<IntPtr, void>)Slot(context, 110))(context);

    public static void Flush(IntPtr context) => ((delegate* unmanaged[Stdcall]<IntPtr, void>)Slot(context, 111))(context);

    private static void SetArray(IntPtr context, int slot, uint start, ReadOnlySpan<IntPtr> items)
    {
        fixed (IntPtr* p = items)
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)Slot(context, slot))(
                context,
                start,
                (uint)items.Length,
                p
            );
    }

    private static void SetShader(IntPtr context, int slot, IntPtr shader) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, uint, void>)Slot(context, slot))(context, shader, null, 0);

    // ── ID3DBlob ──

    public static byte[] BlobBytes(IntPtr blob)
    {
        var pointer = ((delegate* unmanaged[Stdcall]<IntPtr, byte*>)Slot(blob, 3))(blob);
        var size = ((delegate* unmanaged[Stdcall]<IntPtr, nuint>)Slot(blob, 4))(blob);
        return new ReadOnlySpan<byte>(pointer, checked((int)size)).ToArray();
    }
}

#pragma warning disable CA1707 // the SDK's names
[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BUFFER_DESC
{
    public uint ByteWidth;
    public uint Usage;
    public uint BindFlags;
    public uint CPUAccessFlags;
    public uint MiscFlags;
    public uint StructureByteStride;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_SUBRESOURCE_DATA
{
    public void* SysMem;
    public uint SysMemPitch;
    public uint SysMemSlicePitch;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_TEXTURE2D_DESC
{
    public uint Width;
    public uint Height;
    public uint MipLevels;
    public uint ArraySize;
    public uint Format;
    public uint SampleCount;
    public uint SampleQuality;
    public uint Usage;
    public uint BindFlags;
    public uint CPUAccessFlags;
    public uint MiscFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_SHADER_RESOURCE_VIEW_DESC
{
    public uint Format;
    public uint ViewDimension;
    public uint FirstElement;
    public uint NumElements;
    private readonly uint _union2;
    private readonly uint _union3;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RASTERIZER_DESC
{
    public uint FillMode;
    public uint CullMode;
    public int FrontCounterClockwise;
    public int DepthBias;
    public float DepthBiasClamp;
    public float SlopeScaledDepthBias;
    public int DepthClipEnable;
    public int ScissorEnable;
    public int MultisampleEnable;
    public int AntialiasedLineEnable;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_DEPTH_STENCILOP_DESC
{
    public uint StencilFailOp;
    public uint StencilDepthFailOp;
    public uint StencilPassOp;
    public uint StencilFunc;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_DEPTH_STENCIL_DESC
{
    public int DepthEnable;
    public uint DepthWriteMask;
    public uint DepthFunc;
    public int StencilEnable;
    public byte StencilReadMask;
    public byte StencilWriteMask;
    public D3D11_DEPTH_STENCILOP_DESC FrontFace;
    public D3D11_DEPTH_STENCILOP_DESC BackFace;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RENDER_TARGET_BLEND_DESC
{
    public int BlendEnable;
    public uint SrcBlend;
    public uint DestBlend;
    public uint BlendOp;
    public uint SrcBlendAlpha;
    public uint DestBlendAlpha;
    public uint BlendOpAlpha;
    public byte RenderTargetWriteMask;
}

// Only the first of the eight render-target descriptions is filled: IndependentBlendEnable is off.
[StructLayout(LayoutKind.Sequential, Size = 8 + (8 * 32))]
internal struct D3D11_BLEND_DESC
{
    public int AlphaToCoverageEnable;
    public int IndependentBlendEnable;
    public D3D11_RENDER_TARGET_BLEND_DESC RenderTarget0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_VIEWPORT
{
    public float TopLeftX;
    public float TopLeftY;
    public float Width;
    public float Height;
    public float MinDepth;
    public float MaxDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BOX
{
    public uint Left;
    public uint Top;
    public uint Front;
    public uint Right;
    public uint Bottom;
    public uint Back;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_MAPPED_SUBRESOURCE
{
    public void* Data;
    public uint RowPitch;
    public uint DepthPitch;
}
#pragma warning restore CA1707
