using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Select ▸ Modify: Feather, Expand, Contract, Border and Smooth over the active selection, each one
/// <see cref="ModifySelectionCommand"/> and so one undo step. Greyed with nothing selected and in Quick Mask, where
/// the selection is being painted rather than held.
/// </summary>
/// <param name="ask">Asks for the value; null opens <see cref="ModifySelectionDialog"/> over <paramref name="dialogHost"/>.</param>
public sealed class SelectionModifyCommands(
    CommandDispatcher dispatcher,
    Func<IDocumentSurface?> getDocument,
    Func<ContainerControl> dialogHost,
    Action<string> report,
    Func<ModifyField, CancellationToken, Task<double?>>? ask = null
)
{
    public static readonly CommandId[] Registered =
    [
        CommandId.FeatherSelection,
        CommandId.ExpandSelection,
        CommandId.ContractSelection,
        CommandId.BorderSelection,
        CommandId.SmoothSelection,
    ];

    private readonly List<CommandId> _bound = [];

    public void Attach()
    {
        foreach (var id in Registered)
        {
            if (dispatcher.IsRegistered(id))
                continue;
            dispatcher.Register(id, () => RunAsync(id), HasSelection);
            _bound.Add(id);
        }
    }

    /// <summary>Releases only the ids <see cref="Attach"/> registered.</summary>
    public void Detach()
    {
        foreach (var id in _bound)
            dispatcher.Unregister(id);
        _bound.Clear();
    }

    private bool HasSelection() => getDocument() is { Selection: { HasSelection: true, IsQuickMask: false } };

    private async Task RunAsync(CommandId id)
    {
        if (getDocument() is not { } document)
            return;
        var field = ModifySelectionDialog.FieldFor(id);
        double? value = ask is not null
            ? await ask(field, CancellationToken.None).ConfigureAwait(true)
            : await ModifySelectionDialog.AskAsync(dialogHost(), field, CancellationToken.None).ConfigureAwait(true);
        if (value is not { } chosen)
            return;
        var result = await document
            .Edit.ExecuteAsync(new ModifySelectionCommand(ModifySelectionDialog.ModificationFor(id, chosen)))
            .ConfigureAwait(true);
        if (result.Failure is { } failure)
            report(failure.Message);
    }
}
