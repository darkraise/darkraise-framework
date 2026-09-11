namespace Darkraise.Win32UI.Core;

public sealed record TextInputEvent(string Text, bool IsComposing, int CaretOffset, long? OriginatingKeyId);
