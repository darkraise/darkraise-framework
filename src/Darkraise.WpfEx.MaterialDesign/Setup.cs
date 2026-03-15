using Caliburn.Micro;
using Darkraise.DependencyInjection;
using Darkraise.WpfEx.MaterialDesign;

namespace Darkraise.WpfEx;

public static class Setup
{
    public static IServiceRegistry UseThemes(this IServiceRegistry services)
    {
        services.AddSingleton<IWindowManager, DarkraiseWindowManager>();
        services.AddSingleton<DialogManager, DialogManager>();

        AssemblySource.AddRange([typeof(DialogManager).Assembly]);

        return services;
    }
}
