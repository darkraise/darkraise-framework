namespace Darkraise.Tests.Win32UI;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Core;

/// <summary>
/// The COM half of the drop target, exercised through a real CCW without a window and without
/// <c>RegisterDragDrop</c>. The vtable slots are called by index straight out of <c>oleidl.h</c>
/// (QueryInterface 0, AddRef 1, Release 2, DragEnter 3, DragOver 4, DragLeave 5, Drop 6) rather than
/// through the managed <c>IDropTarget</c> wrapper, so a mis-declared slot order cannot cancel itself out
/// on the way back.
/// </summary>
public class OleDropTargetTests
{
    private const string IidIDropTarget = "00000122-0000-0000-C000-000000000046";
    private const string IidIUnknown = "00000000-0000-0000-C000-000000000046";
    private const string IidIDataObject = "0000010e-0000-0000-C000-000000000046";

    private const int SOk = 0;
    private const int ENoInterface = unchecked((int)0x80004002);
    private const uint DropeffectNone = 0;
    private const uint DropeffectCopy = 1;
    private const uint DropeffectMove = 2;
    private const uint MkShift = 0x0004;

    private static readonly string[] OneFile = [@"C:\shot.png"];

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DragEnterFn(IntPtr self, IntPtr dataObject, uint keyState, POINT pt, ref uint effect);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DragOverFn(IntPtr self, uint keyState, POINT pt, ref uint effect);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DragLeaveFn(IntPtr self);

    [Fact]
    public void QueryInterface_AnswersTheIDropTargetIid_AndRefusesAnUnrelatedOne()
    {
        var wrappers = new StrategyBasedComWrappers();
        var target = new OleDropTarget(new DropTargetStateMachine(), _ => OneFile);
        var unknown = wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        try
        {
            var dropTargetIid = new Guid(IidIDropTarget);
            Assert.Equal(SOk, Marshal.QueryInterface(unknown, in dropTargetIid, out var dropTarget));
            Assert.NotEqual(IntPtr.Zero, dropTarget);
            Marshal.Release(dropTarget);

            var unknownIid = new Guid(IidIUnknown);
            Assert.Equal(SOk, Marshal.QueryInterface(unknown, in unknownIid, out var asUnknown));
            Marshal.Release(asUnknown);

            // IDataObject is a drag-drop interface this object is deliberately not — a QI that answers it
            // would mean the CCW is handing out the wrong vtable for a plausible IID.
            var dataObjectIid = new Guid(IidIDataObject);
            Assert.Equal(ENoInterface, Marshal.QueryInterface(unknown, in dataObjectIid, out _));
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    [Fact]
    public void AddRefAndRelease_Balance_AndTheLastReleaseReachesZero()
    {
        var wrappers = new StrategyBasedComWrappers();
        var target = new OleDropTarget(new DropTargetStateMachine(), _ => OneFile);
        var unknown = wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        var iid = new Guid(IidIDropTarget);
        Marshal.QueryInterface(unknown, in iid, out var dropTarget);

        var afterAddRef = Marshal.AddRef(dropTarget);
        var afterRelease = Marshal.Release(dropTarget);

        Assert.Equal(afterAddRef - 1, afterRelease);
        Assert.Equal(afterRelease - 1, Marshal.Release(dropTarget));
        Assert.Equal(0, Marshal.Release(unknown));
    }

    [Fact]
    public void VtableSlots_3To6_ReachTheMatchingDropTargetCallbacks()
    {
        var machine = new DropTargetStateMachine();
        var log = new List<string>();
        machine.DragEntered += (_, e) => log.Add($"enter {e.X},{e.Y}");
        machine.DragMoved += (_, e) => log.Add($"over {e.X},{e.Y}");
        machine.DragLeft += (_, _) => log.Add("leave");
        machine.FilesDropped += (_, e) => log.Add($"drop {string.Join(';', e.Files)}");

        var wrappers = new StrategyBasedComWrappers();
        var target = new OleDropTarget(machine, _ => OneFile);
        var unknown = wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        var iid = new Guid(IidIDropTarget);
        Marshal.QueryInterface(unknown, in iid, out var dropTarget);
        try
        {
            var dragEnter = Slot<DragEnterFn>(dropTarget, 3);
            var dragOver = Slot<DragOverFn>(dropTarget, 4);
            var dragLeave = Slot<DragLeaveFn>(dropTarget, 5);
            var drop = Slot<DragEnterFn>(dropTarget, 6);

            var effect = DropeffectCopy;
            Assert.Equal(SOk, dragEnter(dropTarget, IntPtr.Zero, 0, new POINT { X = 11, Y = 12 }, ref effect));
            Assert.Equal(DropeffectCopy, effect);

            effect = DropeffectCopy;
            Assert.Equal(SOk, dragOver(dropTarget, 0, new POINT { X = 13, Y = 14 }, ref effect));

            Assert.Equal(SOk, dragLeave(dropTarget));

            effect = DropeffectCopy;
            Assert.Equal(SOk, dragEnter(dropTarget, IntPtr.Zero, 0, new POINT { X = 15, Y = 16 }, ref effect));
            effect = DropeffectCopy;
            Assert.Equal(SOk, drop(dropTarget, IntPtr.Zero, 0, new POINT { X = 17, Y = 18 }, ref effect));

            Assert.Equal(["enter 11,12", "over 13,14", "leave", "enter 15,16", @"drop C:\shot.png"], log);
        }
        finally
        {
            Marshal.Release(dropTarget);
            Marshal.Release(unknown);
        }
    }

    [Fact]
    public void PdwEffect_IsNarrowedAcrossTheComBoundary()
    {
        var wrappers = new StrategyBasedComWrappers();
        var target = new OleDropTarget(new DropTargetStateMachine(), _ => OneFile);
        var unknown = wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        var iid = new Guid(IidIDropTarget);
        Marshal.QueryInterface(unknown, in iid, out var dropTarget);
        try
        {
            var dragEnter = Slot<DragEnterFn>(dropTarget, 3);
            var pt = new POINT { X = 1, Y = 2 };

            // Shift asks for a move, but the source only permits a copy.
            var effect = DropeffectCopy;
            dragEnter(dropTarget, IntPtr.Zero, MkShift, pt, ref effect);
            Assert.Equal(DropeffectCopy, effect);

            effect = DropeffectCopy | DropeffectMove;
            dragEnter(dropTarget, IntPtr.Zero, MkShift, pt, ref effect);
            Assert.Equal(DropeffectMove, effect);

            effect = DropeffectNone;
            dragEnter(dropTarget, IntPtr.Zero, 0, pt, ref effect);
            Assert.Equal(DropeffectNone, effect);
        }
        finally
        {
            Marshal.Release(dropTarget);
            Marshal.Release(unknown);
        }
    }

    [Fact]
    public void AThrowingHandler_DoesNotEscapeTheComBoundary_AndEndsTheSession()
    {
        var machine = new DropTargetStateMachine();
        machine.DragEntered += (_, _) => throw new InvalidOperationException("handler blew up");
        var wrappers = new StrategyBasedComWrappers();
        var target = new OleDropTarget(machine, _ => OneFile);
        var unknown = wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        var iid = new Guid(IidIDropTarget);
        Marshal.QueryInterface(unknown, in iid, out var dropTarget);
        try
        {
            var dragEnter = Slot<DragEnterFn>(dropTarget, 3);
            var effect = DropeffectCopy;

            var hr = dragEnter(dropTarget, IntPtr.Zero, 0, new POINT { X = 1, Y = 2 }, ref effect);

            Assert.True(hr < 0);
            Assert.Equal(DropeffectNone, effect);
            Assert.False(machine.IsDragging);
        }
        finally
        {
            Marshal.Release(dropTarget);
            Marshal.Release(unknown);
        }
    }

    [Fact]
    public void HDropReader_ReadsBackASinglePath() => AssertRoundTrip([@"C:\one.png"]);

    [Fact]
    public void HDropReader_ReadsBackEveryPathOfAMultiFileDrop() =>
        AssertRoundTrip([@"C:\one.png", @"C:\two with space.jpg", @"D:\dir\three.tif"]);

    private static void AssertRoundTrip(string[] paths)
    {
        var hDrop = AllocateHDrop(paths);
        try
        {
            Assert.Equal(paths, HDropReader.ReadHDrop(hDrop));
        }
        finally
        {
            GlobalFree(hDrop);
        }
    }

    [Fact]
    public void HDropReader_ReturnsEmpty_ForANullHandle() => Assert.Empty(HDropReader.ReadHDrop(IntPtr.Zero));

    private static T Slot<T>(IntPtr comObject, int index)
        where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(comObject);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, index * IntPtr.Size));
    }

    /// <summary>
    /// Builds a genuine HDROP so <c>DragQueryFileW</c> is exercised against the layout Explorer sends:
    /// a 20-byte DROPFILES header (pFiles, pt.x, pt.y, fNC, fWide) followed by a double-null-terminated
    /// UTF-16 path list.
    /// </summary>
    private static IntPtr AllocateHDrop(string[] paths)
    {
        const int headerSize = 20;
        const uint ghnd = 0x0042; // GMEM_MOVEABLE | GMEM_ZEROINIT
        var list = string.Concat(paths.Select(p => p + '\0')) + '\0';
        var chars = list.ToCharArray();

        var hGlobal = GlobalAlloc(ghnd, (nuint)(headerSize + (chars.Length * 2)));
        Assert.NotEqual(IntPtr.Zero, hGlobal);
        var ptr = GlobalLock(hGlobal);
        Assert.NotEqual(IntPtr.Zero, ptr);
        try
        {
            Marshal.WriteInt32(ptr, 0, headerSize); // pFiles — offset to the path list
            Marshal.WriteInt32(ptr, 4, 0); // pt.x
            Marshal.WriteInt32(ptr, 8, 0); // pt.y
            Marshal.WriteInt32(ptr, 12, 0); // fNC
            Marshal.WriteInt32(ptr, 16, 1); // fWide
            Marshal.Copy(chars, 0, ptr + headerSize, chars.Length);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }
        return hGlobal;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);
}
