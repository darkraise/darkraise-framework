namespace Darkraise.Games.SpaceRanger.Res.Formats.Aft;

public sealed record AftLayer(int X, int Y, int Width, int Height, int Offset, int Size, byte[] Data);
