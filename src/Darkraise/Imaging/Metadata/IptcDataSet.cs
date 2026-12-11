namespace Darkraise.Imaging.Metadata;

/// <summary>One IPTC-IIM dataset: its record, its dataset number and its value bytes as stored.</summary>
/// <param name="Record">The record number, such as 1 (envelope) or 2 (application).</param>
/// <param name="Number">The dataset number within the record, such as 120 for the caption in record 2.</param>
/// <param name="Value">The value's bytes as stored.</param>
public sealed record IptcDataSet(byte Record, byte Number, ReadOnlyMemory<byte> Value);
