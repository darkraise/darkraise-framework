namespace Darkraise.Win32UI.Graphics.Direct2D;

using System;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Bounded LRU cache of native stroke-style handles keyed by dash parameters — <see cref="NativeLru{TKey, THandle}"/>
/// with the dash key folded in, so a caller passes the dash it has rather than a number it had to
/// compute. Generic over the handle type: <see cref="Direct2DDrawingContext"/> instantiates this
/// over the real <c>ID2D1StrokeStyle</c> COM wrapper and releases it via <c>ComHelper.Release</c> —
/// tests exercise the bare eviction mechanics with a <c>nint</c> stand-in instead.
/// </summary>
internal sealed class StrokeStyleLru<THandle>(int capacity, Action<THandle>? release = null)
    : NativeLru<long, THandle>(capacity, release)
{
    public THandle GetOrCreate(in DashStyle dash, int lineCap, int lineJoin, Func<THandle> factory, out bool wasNew) =>
        GetOrCreate(dash.Key(lineCap, lineJoin), factory, out wasNew);
}
