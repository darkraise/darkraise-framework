namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>How a server is held to a JSON Schema.</summary>
public enum StructuredOutputSupport
{
    /// <summary>It takes the schema.</summary>
    JsonSchema,

    /// <summary>It promises JSON alone; the schema goes into the instructions.</summary>
    JsonObject,

    /// <summary>It promises nothing; the schema goes into the instructions.</summary>
    PromptOnly,
}
