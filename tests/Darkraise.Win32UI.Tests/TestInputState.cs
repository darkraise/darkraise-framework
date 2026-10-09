using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Pins the keyboard, for every test in the assembly, to "nothing is held".
/// <para>Controls branch on live modifier state — Shift picks a coarse step on a Slider, reverses the
/// direction of a find, extends a selection; Space turns a NodeGraph drag into a pan. Read from the
/// OS, that state is whoever is at the keyboard, so a suite that takes 75 seconds would intermittently
/// decide a dozen assertions by what someone happened to be typing at the time. The failures looked
/// like flakes and were reproducible only in full runs, where the window of exposure is long enough to
/// overlap a keypress.</para>
/// <para>A module initializer rather than a fixture: it cannot be forgotten by a new test class, and
/// it is in place before the first constructor runs. Tests that need a modifier held pass it
/// explicitly through the control's own seam (<c>Slider.OnKeyDown(int, bool)</c>), or set
/// <see cref="InputState.KeyDownOverrideForTest"/> for the duration — see
/// <c>InputStateTests</c>.</para>
/// </summary>
internal static class TestInputState
{
    [ModuleInitializer]
    internal static void PinKeyboardToNothingHeld() => InputState.KeyDownOverrideForTest = _ => false;
}
