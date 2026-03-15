using Darkraise.AutomationHelper.Services;
using Darkraise.DependencyInjection;
using Darkraise.WpfEx;

namespace Darkraise.AutomationHelper;

public partial class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.UseThemes();
        services.AddSingleton<ICodeGenerator, CodeGenerator>();
    }
}
