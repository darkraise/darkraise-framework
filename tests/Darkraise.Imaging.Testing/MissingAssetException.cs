namespace Darkraise.Imaging.Testing;

// A missing asset, tolerance row, golden, or verdict throws this — suites never skip silently
// (doc 14 §Error handling: a silently-skipped gate is how requirements get dropped).
public sealed class MissingAssetException(string message) : Exception(message);
