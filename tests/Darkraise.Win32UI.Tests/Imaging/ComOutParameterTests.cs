using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Win32UI.Tests.Imaging;

/// <summary>
/// The objects WIC and DirectWrite hand out are released when the caller says so and not when a finalizer runs. The native objects
/// here are method tables made by hand, so the tests run on any system.
/// </summary>
public sealed class ComOutParameterTests
{
    [Fact]
    public void WhatAFactoryHandsOut_IsReleased_ByFinalRelease()
    {
        var native = new NativeObject();
        IWICImagingFactory factory = Wrap<IWICImagingFactory>(native);

        Assert.True(factory.CreateFormatConverter(out IWICFormatConverter converter) >= 0);
        Assert.NotEqual(0, native.Given.References);
        ((ComObject)(object)converter).FinalRelease();

        Assert.Equal(0, native.Given.References);
        ((ComObject)(object)factory).FinalRelease();
    }

    [Fact]
    public void WhatAFactoryHandsOut_IsPassedOnAsTheSameNativeObject()
    {
        var native = new NativeObject();
        IWICImagingFactory factory = Wrap<IWICImagingFactory>(native);
        Assert.True(factory.CreateFormatConverter(out IWICFormatConverter converter) >= 0);

        int references = native.Given.References;
        Assert.True(converter.Initialize(converter, Guid.Empty, 0, 0, 0, 0) >= 0);

        Assert.Equal(native.Given.Pointer, native.Given.LastArgument);
        Assert.Equal(references, native.Given.References);
        ((ComObject)(object)converter).FinalRelease();
        ((ComObject)(object)factory).FinalRelease();
    }

    [Theory]
    [InlineData(typeof(IWICImagingFactory))]
    [InlineData(typeof(IWICBitmapDecoder))]
    [InlineData(typeof(IWICMetadataBlockReader))]
    [InlineData(typeof(IWICComponentFactory))]
    [InlineData(typeof(IWICBitmapEncoder))]
    [InlineData(typeof(IDWriteFactory))]
    [InlineData(typeof(IDWriteFontCollection))]
    [InlineData(typeof(IDWriteFontFamily))]
    public void EveryInterfaceHandedOut_GetsAWrapperOfItsOwn(Type type)
    {
        // The generator repeats the methods of a base interface, without their attributes, and passes the call on to it.
        string[] inherited = [.. type.GetInterfaces().SelectMany(parent => parent.GetMethods()).Select(method => method.Name)];

        string[] shared =
        [
            .. from method in type.GetMethods()
            where !inherited.Contains(method.Name)
            from parameter in method.GetParameters()
            where parameter.IsOut && parameter.ParameterType.GetElementType() is { IsInterface: true }
            where
                parameter.GetCustomAttribute<MarshalUsingAttribute>()?.NativeType is not { IsGenericType: true } marshaller
                || marshaller.GetGenericTypeDefinition() != typeof(UniqueComInterfaceMarshaller<>)
            select $"{method.Name}({parameter.Name})",
        ];

        Assert.Empty(shared);
    }

    private static T Wrap<T>(NativeObject native) =>
        (T)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(native.Pointer, CreateObjectFlags.UniqueInstance);

    // Slot 8 takes an object and slot 10 gives one: IWICFormatConverter.Initialize and
    // IWICImagingFactory.CreateFormatConverter. It is never freed, because a finalizer may still release it.
    private sealed unsafe class NativeObject
    {
        private const int Slots = 11;

        // The runtime asks for interfaces of its own too, and calls what answers to them.
        private static readonly Guid[] Interfaces =
        [
            new("00000000-0000-0000-c000-000000000046"),
            typeof(IWICImagingFactory).GUID,
            typeof(IWICBitmapSource).GUID,
            typeof(IWICFormatConverter).GUID,
        ];

        private readonly nint* _memory;
        private NativeObject? _given;

        public NativeObject()
        {
            _memory = (nint*)NativeMemory.AllocZeroed(Slots + 2, (nuint)sizeof(nint));
            _memory[0] = (nint)(_memory + 2);
            _memory[1] = GCHandle.ToIntPtr(GCHandle.Alloc(this));
            nint* table = _memory + 2;
            table[0] = (nint)(delegate* unmanaged<nint, Guid*, nint*, int>)&QueryInterface;
            table[1] = (nint)(delegate* unmanaged<nint, uint>)&AddRef;
            table[2] = (nint)(delegate* unmanaged<nint, uint>)&Release;
            table[8] = (nint)(delegate* unmanaged<nint, nint, int>)&Take;
            table[10] = (nint)(delegate* unmanaged<nint, nint*, int>)&Give;
        }

        public nint Pointer => (nint)_memory;

        public int References { get; private set; }

        public nint LastArgument { get; private set; }

        public NativeObject Given => _given ??= new NativeObject();

        private static NativeObject Of(nint pointer) => (NativeObject)GCHandle.FromIntPtr(((nint*)pointer)[1]).Target!;

        [UnmanagedCallersOnly]
        private static int QueryInterface(nint self, Guid* iid, nint* result)
        {
            *result = 0;
            if (!Interfaces.Contains(*iid))
                return unchecked((int)0x8000_4002);
            Of(self).References++;
            *result = self;
            return 0;
        }

        [UnmanagedCallersOnly]
        private static uint AddRef(nint self) => (uint)++Of(self).References;

        [UnmanagedCallersOnly]
        private static uint Release(nint self) => (uint)--Of(self).References;

        [UnmanagedCallersOnly]
        private static int Take(nint self, nint argument)
        {
            Of(self).LastArgument = argument;
            return 0;
        }

        [UnmanagedCallersOnly]
        private static int Give(nint self, nint* result)
        {
            NativeObject given = Of(self).Given;
            given.References++;
            *result = given.Pointer;
            return 0;
        }
    }
}
