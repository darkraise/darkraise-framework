using System.Windows;
using System.Windows.Controls;
using Caliburn.Micro;
using Darkraise.WpfEx.MaterialDesign.Extensions;
using Darkraise.WpfEx.MaterialDesign.ViewModels;
using Darkraise.WpfEx.ViewModels;
using Darkraise.WpfEx.Views;
using MaterialDesignThemes.Wpf;

namespace Darkraise.WpfEx.Helpers;

/// <summary>
/// Helper methods for showing Material Design dialogs.
/// </summary>
public static class DialogHostHelper
{
    /// <summary>
    /// Shows a dialog with the specified ViewModel.
    /// </summary>
    public static async Task<object?> ShowDialog(object viewModel)
    {
        return await DialogHost.Show(CreateView(viewModel));
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel and closing event handler.
    /// </summary>
    public static async Task<object?> ShowDialog(object viewModel, DialogClosingEventHandler closingEventHandler)
    {
        return await DialogHost.Show(CreateView(viewModel), closingEventHandler);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel and opened event handler.
    /// </summary>
    public static async Task<object?> ShowDialog(object viewModel, DialogOpenedEventHandler openedEventHandler)
    {
        return await DialogHost.Show(CreateView(viewModel), openedEventHandler);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel and identifier.
    /// </summary>
    public static async Task<object?> ShowDialog(object viewModel, object? identifier)
    {
        return identifier is null
            ? await DialogHost.Show(CreateView(viewModel))
            : await DialogHost.Show(CreateView(viewModel), identifier);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel, opened and closing event handlers.
    /// </summary>
    public static async Task<object?> ShowDialog(
        object viewModel,
        DialogOpenedEventHandler openedEventHandler,
        DialogClosingEventHandler closingEventHandler
    )
    {
        return await DialogHost.Show(CreateView(viewModel), openedEventHandler, closingEventHandler);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel, identifier, and closing event handler.
    /// </summary>
    public static async Task<object?> ShowDialog(
        object viewModel,
        object identifier,
        DialogClosingEventHandler closingEventHandler
    )
    {
        return await DialogHost.Show(CreateView(viewModel), identifier, closingEventHandler);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel, identifier, and opened event handler.
    /// </summary>
    public static async Task<object?> ShowDialog(object viewModel, object identifier, DialogOpenedEventHandler openedEventHandler)
    {
        return await DialogHost.Show(CreateView(viewModel), identifier, openedEventHandler);
    }

    /// <summary>
    /// Shows a dialog with the specified ViewModel, identifier, opened and closing event handlers.
    /// </summary>
    public static async Task<object?> ShowDialog(
        object viewModel,
        object identifier,
        DialogOpenedEventHandler openedEventHandler,
        DialogClosingEventHandler closingEventHandler
    )
    {
        return await DialogHost.Show(CreateView(viewModel), identifier, openedEventHandler, closingEventHandler);
    }

    /// <summary>
    /// Shows a message box dialog.
    /// </summary>
    public static Task ShowMessage(
        string message,
        string title,
        object? dialogIdentifier = null,
        MessageBoxImage messageBoxImage = MessageBoxImage.None,
        MessageBoxButton messageBoxButton = MessageBoxButton.OK,
        string? okButtonContent = null,
        string? cancelButtonContent = null
    )
    {
        var vm = new MessageBoxViewModel(message, title, messageBoxImage, messageBoxButton, okButtonContent, cancelButtonContent);
        var view = new MessageBoxView { DataContext = vm };

        return dialogIdentifier == null ? DialogHost.Show(view) : DialogHost.Show(view, dialogIdentifier);
    }

    /// <summary>
    /// Shows an information dialog.
    /// </summary>
    public static Task ShowInformation(string message, string? title = null, object? dialogIdentifier = null)
    {
        var vm = new MessageBoxViewModel(message, title ?? "Information", MessageBoxImage.Information, MessageBoxButton.OK);
        var view = new MessageBoxView { DataContext = vm };

        return dialogIdentifier == null ? DialogHost.Show(view) : DialogHost.Show(view, dialogIdentifier);
    }

    /// <summary>
    /// Shows an error dialog.
    /// </summary>
    public static Task ShowError(string message, string? title = null, object? dialogIdentifier = null)
    {
        var vm = new MessageBoxViewModel(message, title ?? "Error", MessageBoxImage.Error, MessageBoxButton.OK)
        {
            ShowOKButton = true,
            ShowCancelButton = false,
        };
        var view = new MessageBoxView { DataContext = vm };

        return dialogIdentifier == null ? DialogHost.Show(view) : DialogHost.Show(view, dialogIdentifier);
    }

    /// <summary>
    /// Shows a confirmation dialog.
    /// </summary>
    public static async Task<bool> ShowConfirmation(string message, string? title = null, object? dialogIdentifier = null)
    {
        var vm = new MessageBoxViewModel(message, title ?? "Confirmation", MessageBoxImage.Warning, MessageBoxButton.YesNo);
        var view = new MessageBoxView { DataContext = vm };

        var result = dialogIdentifier == null ? await DialogHost.Show(view) : await DialogHost.Show(view, dialogIdentifier);
        return result switch
        {
            DialogResult dr => dr == DialogResult.OK,
            true => true,
            _ => false,
        };
    }

    /// <summary>
    /// Shows a dialog with custom content.
    /// </summary>
    public static async Task<DialogResult> ShowDialogContent(
        object dialogContent,
        DialogOptions options,
        object? dialogIdentifier = null,
        string dialogStyle = "CommonDialogStyle"
    )
    {
        ArgumentNullException.ThrowIfNull(dialogContent);
        var viewModel = new DialogViewModel
        {
            DisplayName = options.Title,
            IconKind = options.IconKind ?? PackIconKind.Abacus,
            ShowIcon = options.ShowIcon,
            ShowOKButton = options.ShowOkButton,
            ShowAdditionalButton = options.ShowAdditionalButton,
            OKButtonContent = options.OkButtonContent,
            CancelButtonContent = options.CancelButtonContent,
            AdditionalButtonContent = options.AdditionalButtonContent,
        };
        var view = new GroupBox
        {
            Content = dialogContent,
            DataContext = viewModel,
            Style = DarkraiseApplication.Current?.Resources[dialogStyle] as Style,
        };

        return dialogIdentifier == null
            ? (DialogResult?)await DialogHost.Show(view) ?? DialogResult.Cancel
            : (DialogResult?)await DialogHost.Show(view, dialogIdentifier) ?? DialogResult.Cancel;
    }

    private static UIElement CreateView(object viewModel)
    {
        var view = ViewLocator.LocateForModel(viewModel, null, null);
        ViewModelBinder.Bind(viewModel, view, null);

        return view;
    }
}
