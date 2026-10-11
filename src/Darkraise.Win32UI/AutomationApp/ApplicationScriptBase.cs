using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.AutomationApp;

public abstract class ApplicationScriptBase<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TApp>
    : ScriptBase
    where TApp : AutomationApplicationBase
{
    /// <summary>True once the application object has been created for this script.</summary>
    protected bool Initialized { get; set; }
    protected TApp App { get; private set; } = null!;
    protected virtual bool ShouldEnsureAppOpen => true;

    protected abstract void Run();

    protected override void InnerRun()
    {
        if (!Initialized)
        {
            InitializeApp();
            Initialized = true;
        }

        if (App is null)
            throw new AutomationException("Application is not initialized");

        Run();
    }

    protected void InitializeApp()
    {
        App = CreateApp(Hwnd);
        if (ShouldEnsureAppOpen)
            App?.EnsureOpen(processStart: true);
        else
            App?.ProcessAppStart();
    }

    protected virtual TApp CreateApp(WindowHandle emulatorWnd) =>
        Activator.CreateInstance(typeof(TApp), emulatorWnd, Token, ResolutionKey) as TApp
        ?? throw new AutomationException($"Cannot create {typeof(TApp).Name} application");
}
