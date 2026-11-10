namespace Darkraise.Games.DontStarve.Anim.Scml;

/// <summary>A refusal of a Spriter project; <see cref="Exception.Message"/> is the sentence shown to the user.</summary>
public sealed class ScmlFormatException(string message) : Exception(message);
