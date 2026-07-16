namespace Darkraise.Win32UIGuiVerify.ViewModels;

using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;

/// <summary>
/// The root ViewModel exists only to satisfy the standard <c>DarkraiseApplication</c> bootstrap —
/// it is what gives the harness a real, framework-built host window. Checks mount their own
/// content into that window and never touch this.
/// </summary>
[RootViewModel]
public class HarnessViewModel : DarkraiseScreen { }
