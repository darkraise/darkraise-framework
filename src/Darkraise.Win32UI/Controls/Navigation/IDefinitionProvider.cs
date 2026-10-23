namespace Darkraise.Win32UI.Controls.Navigation;

/// <summary>
/// Answers Go to Definition for a position. Return null to let the next provider answer, or
/// <see cref="DefinitionResult.Missing"/> to stop with a reason the user should see.
/// </summary>
public interface IDefinitionProvider
{
    DefinitionResult? GetDefinition(DefinitionContext context);
}
