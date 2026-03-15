using Darkraise.DependencyInjection;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo;

public partial class App : DarkraiseApplication
{
    protected override void ConfigureServices(IServiceRegistry services)
    {
        services.UseThemes();
    }
}
