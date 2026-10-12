using Darkraise.Win32UI.Application;

namespace Darkraise.Win32UIDramlDemo;

public static class Program
{
    [STAThread]
    public static void Main() => new App().RunAot();
}
