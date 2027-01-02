namespace Darkraise.Llm;

/// <summary>Lists the models a provider or a server offers.</summary>
public interface IModelCatalog
{
    /// <summary>Gets all models.</summary>
    Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(CancellationToken cancellationToken = default);
}
