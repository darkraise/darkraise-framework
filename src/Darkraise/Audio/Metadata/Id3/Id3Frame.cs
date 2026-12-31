namespace Darkraise.Audio.Metadata.Id3;

/// <summary>A frame as ID3 2.4 has it, without what packed it.</summary>
internal readonly record struct Id3Frame(string Id, byte[] Data);
