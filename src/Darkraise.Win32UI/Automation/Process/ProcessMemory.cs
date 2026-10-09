using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Process;

/// <summary>
/// Cross-process memory read/write operations using Win32 APIs.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessMemory : IDisposable
{
    readonly nint _processHandle;
    bool _disposed;

    ProcessMemory(nint processHandle)
    {
        _processHandle = processHandle;
    }

    /// <summary>
    /// Opens a process for memory operations.
    /// </summary>
    /// <param name="processId">The process ID to open.</param>
    /// <returns>A <see cref="ProcessMemory"/> instance for reading/writing.</returns>
    /// <exception cref="AutomationException">Thrown if the process cannot be opened.</exception>
    public static ProcessMemory Open(int processId)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_VM_READ | NativeMethods.PROCESS_VM_WRITE | NativeMethods.PROCESS_VM_OPERATION,
            false,
            (uint)processId
        );

        if (handle == 0)
            throw new AutomationException($"Cannot open process {processId}. Error: {Marshal.GetLastWin32Error()}");

        return new ProcessMemory(handle);
    }

    /// <summary>
    /// Reads bytes from the target process's memory.
    /// </summary>
    /// <param name="address">Base address in the target process.</param>
    /// <param name="size">Number of bytes to read.</param>
    /// <returns>The bytes read.</returns>
    public byte[] Read(nint address, int size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var buffer = new byte[size];
        if (!NativeMethods.ReadProcessMemory(_processHandle, address, buffer, (nuint)size, out _))
            throw new AutomationException($"ReadProcessMemory failed at 0x{address:X}. Error: {Marshal.GetLastWin32Error()}");
        return buffer;
    }

    /// <summary>
    /// Reads an unmanaged value type from the target process's memory.
    /// </summary>
    public unsafe T Read<T>(nint address)
        where T : unmanaged
    {
        var bytes = Read(address, sizeof(T));
        fixed (byte* ptr = bytes)
            return *(T*)ptr;
    }

    /// <summary>
    /// Writes bytes to the target process's memory.
    /// </summary>
    /// <param name="address">Base address in the target process.</param>
    /// <param name="data">Bytes to write.</param>
    public void Write(nint address, byte[] data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!NativeMethods.WriteProcessMemory(_processHandle, address, data, (nuint)data.Length, out _))
            throw new AutomationException($"WriteProcessMemory failed at 0x{address:X}. Error: {Marshal.GetLastWin32Error()}");
    }

    /// <summary>
    /// Writes an unmanaged value type to the target process's memory.
    /// </summary>
    public unsafe void Write<T>(nint address, T value)
        where T : unmanaged
    {
        var bytes = new byte[sizeof(T)];
        fixed (byte* ptr = bytes)
            *(T*)ptr = value;
        Write(address, bytes);
    }

    /// <summary>
    /// Allocates memory in the target process.
    /// </summary>
    /// <param name="size">Number of bytes to allocate.</param>
    /// <returns>Address of the allocated memory.</returns>
    public nint Alloc(int size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var addr = NativeMethods.VirtualAllocEx(
            _processHandle,
            0,
            (nuint)size,
            NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE,
            NativeMethods.PAGE_READWRITE
        );

        if (addr == 0)
            throw new AutomationException($"VirtualAllocEx failed. Error: {Marshal.GetLastWin32Error()}");

        return addr;
    }

    /// <summary>
    /// Frees previously allocated memory in the target process.
    /// </summary>
    /// <param name="address">Address returned by <see cref="Alloc"/>.</param>
    public void Free(nint address)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NativeMethods.VirtualFreeEx(_processHandle, address, 0, NativeMethods.MEM_RELEASE);
    }

    ~ProcessMemory() => Dispose(false);

    /// <summary>Closes the process handle.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    void Dispose(bool disposing)
    {
        if (_disposed)
            return;
        _disposed = true;
        NativeMethods.CloseHandle(_processHandle);
    }
}
