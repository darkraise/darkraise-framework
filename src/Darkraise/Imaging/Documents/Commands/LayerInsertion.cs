namespace Darkraise.Imaging.Documents.Commands;

public enum InsertRelation
{
    Above,
    Below,
    InsideTop,
    InsideBottom,
}

public readonly record struct LayerInsertion(LayerId Anchor, InsertRelation Relation)
{
    public static LayerInsertion AboveTop => new(LayerId.Root, InsertRelation.InsideTop);
}
