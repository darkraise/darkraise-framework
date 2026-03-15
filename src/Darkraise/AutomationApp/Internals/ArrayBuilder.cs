using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.AutomationApp.Internals;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct ArrayBuilder_<T> : IDisposable
    where T : unmanaged
{
    private unsafe T* _p;
    private int _len;
    private int _cap;
    private static int s_minCap;

    public unsafe T* Ptr => _p;
    public int Count => _len;
    public unsafe int ByteCount => _len * sizeof(T);

    public unsafe int Capacity
    {
        get => _cap;
        set
        {
            if (value != _cap)
            {
                if (value < _len)
                    throw new ArgumentOutOfRangeException();

                var byteCount = (nuint)(value * sizeof(T));
                _p = (T*)NativeMemory.Realloc(_p, byteCount);
                _cap = value;
            }
        }
    }

    public unsafe ref T this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)i >= (uint)_len)
                _ThrowBadIndex();
            return ref _p[i];
        }
    }

    static unsafe ArrayBuilder_()
    {
        int num = 16384 / sizeof(T);
        if (num > 500)
            num = 500;
        else if (num < 8)
            num = 8;
        s_minCap = num;
    }

    public void Dispose() => Free();

    public unsafe T* Alloc(int count, bool zeroInit = true, bool noExtra = false)
    {
        if (_cap != 0)
            Free();

        int num = count;
        if (num < s_minCap && !noExtra)
            num = s_minCap;

        var byteCount = (nuint)(num * sizeof(T));
        _p = zeroInit
            ? (T*)NativeMemory.AllocZeroed(byteCount)
            : (T*)NativeMemory.Alloc(byteCount);
        _cap = num;
        _len = count;
        return _p;
    }

    public unsafe T* ReAlloc(int count, bool zeroInit = true, bool noExtra = false)
    {
        int num = count;
        if (num < s_minCap && !noExtra)
            num = s_minCap;

        var byteCount = (nuint)(num * sizeof(T));
        _p = (T*)NativeMemory.Realloc(_p, byteCount);
        _cap = num;
        _len = count;
        return _p;
    }

    public unsafe void Free()
    {
        if (_cap != 0)
        {
            _len = (_cap = 0);
            T* p = _p;
            _p = null;
            NativeMemory.Free(p);
        }
    }

    public unsafe void AddR(in T value)
    {
        if (_len == _cap)
            _EnsureCapacity();
        _p[_len++] = value;
    }

    public unsafe void Add(T value)
    {
        if (_len == _cap)
            _EnsureCapacity();
        _p[_len++] = value;
    }

    public unsafe ref T Add()
    {
        if (_len == _cap)
            _EnsureCapacity();

        T* num = _p + _len;
        *num = default;
        _len++;
        return ref *num;
    }

    private void _EnsureCapacity()
    {
        Capacity = Math.Max(_cap * 2, s_minCap);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void _ThrowBadIndex() => throw new IndexOutOfRangeException();

    public unsafe T[] ToArray()
    {
        if (_len == 0)
            return [];

        T[] array = new T[_len];
        for (int i = 0; i < array.Length; i++)
            array[i] = _p[i];

        return array;
    }
}
