namespace Darkraise.Llm.Http;

/// <summary>Asks for JSON in the instructions, for a server that cannot be held to a schema or follows one better when it reads it.</summary>
internal static class SchemaPrompt
{
    /// <summary>Adds the schema to the instructions.</summary>
    /// <param name="system">The instructions so far, or null.</param>
    /// <param name="format">The JSON that is asked for.</param>
    /// <returns>The instructions to send.</returns>
    internal static string Append(string? system, ChatOutputFormat format)
    {
        var request =
            "Answer with one JSON value that fits this JSON Schema, and with nothing else:\n" + JsonBody.ToText(format.Schema);
        return string.IsNullOrWhiteSpace(system) ? request : $"{system}\n\n{request}";
    }
}
