namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System.Collections.Generic;

/// <summary>
/// Which <c>Visual.Objects</c> group each object class is filed under. The binary form has no
/// grouping — it stores one flat list — and <see cref="RsonWriter"/> refuses to write an object whose
/// <see cref="ScriptObject.Category"/> is not one of these, before emitting a byte. Public because
/// every consumer that CREATES an object needs it, and a second private copy that drifted would
/// corrupt writes on exactly the types that drifted.
/// </summary>
public static class ScriptCategories
{
    /// <summary>The category each class is filed under. Taken from the JSON corpus, which covers
    /// every class below.</summary>
    public static IReadOnlyDictionary<string, string> ByType { get; } =
        new Dictionary<string, string>(System.StringComparer.Ordinal)
        {
            ["TStar"] = "Stars",
            ["TStarShip"] = "Ships",
            ["TPlanet"] = "Planets",
            ["TGroup"] = "Groups",
            ["TState"] = "States",
            ["TPlace"] = "Places",
            ["TItem"] = "Items",
            ["Tif"] = "Statements",
            ["Top"] = "Operations",
            ["Twhile"] = "Loops",
            ["TEther"] = "Ethers",
            ["TVar"] = "Variables",
            ["TDialog"] = "Dialogs",
            ["TDialogMsg"] = "DialogMessages",
            ["TDialogAnswer"] = "DialogAnswers",
        };

    /// <summary>The category for a class, or null when the class is not one of the fifteen.</summary>
    public static string? CategoryFor(string type) => ByType.TryGetValue(type, out var category) ? category : null;
}
