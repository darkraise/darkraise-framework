namespace Darkraise.Tests.Win32UI;

using Darkraise.DependencyInjection;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Registration;

public class Win32UIRegistrationTests
{
    [Fact]
    public void AddWin32UI_RegistersUIDispatcherAndApplicationContext()
    {
        var container = new ServiceContainer();
        container.AddWin32UI();

        var dispatcher = container.GetRequiredService<IUIDispatcher>();
        var context = container.GetRequiredService<IApplicationContext>();

        Assert.Same(dispatcher, container.GetRequiredService<IUIDispatcher>());
        Assert.Same(dispatcher, context.Dispatcher);
    }

    [Fact]
    public void AddWin32UI_RegistersDialogService()
    {
        var container = new ServiceContainer();
        container.AddWin32UI();

        Assert.NotNull(container.GetRequiredService<IDialogService>());
    }

    [Fact]
    public void AddWin32UI_DoesNotOverwriteConsumerDialogService()
    {
        var container = new ServiceContainer();
        var custom = new FakeDialogService();
        container.AddSingleton<IDialogService>(custom);

        container.AddWin32UI();

        Assert.Same(custom, container.GetRequiredService<IDialogService>());
    }

    [Fact]
    public void AddWin32UI_CalledTwice_IsIdempotent()
    {
        var container = new ServiceContainer();
        container.AddWin32UI().AddWin32UI();

        Assert.NotNull(container.GetRequiredService<IUIDispatcher>());
        Assert.NotNull(container.GetRequiredService<IApplicationContext>());
    }

    [Fact]
    public void ApplicationContext_ResolvesServicesFromItsContainer()
    {
        var container = new ServiceContainer();
        container.AddWin32UI();

        var context = container.GetRequiredService<IApplicationContext>();

        Assert.Same(container.GetRequiredService<IUIDispatcher>(), context.Resolve<IUIDispatcher>());
    }

    private sealed class FakeDialogService : IDialogService
    {
        public Task ShowMessageAsync(string message, string? title = null, MessageIcon icon = MessageIcon.None) =>
            throw new NotImplementedException();

        public Task ShowInformationAsync(string message, string? title = null) => throw new NotImplementedException();

        public Task ShowWarningAsync(string message, string? title = null) => throw new NotImplementedException();

        public Task ShowErrorAsync(string message, string? title = null) => throw new NotImplementedException();

        public Task<bool> ShowConfirmationAsync(string message, string? title = null) => throw new NotImplementedException();

        public Task<DialogResult> ShowDialogAsync(
            string message,
            string title,
            DialogButtons buttons,
            MessageIcon icon = MessageIcon.None
        ) => throw new NotImplementedException();

        public Task<bool?> ShowCustomAsync(object viewModel, DialogSettings? settings = null) =>
            throw new NotImplementedException();
    }
}
