namespace Darkraise.Games.SpaceRanger.Quests.Model;

// Every enum is byte-backed so a value outside the named ones still round-trips.

public enum QuestParameterType : byte
{
    Normal = 0,
    Fail = 1,
    Success = 2,
    Death = 3,
}

public enum QuestCritType : byte
{
    Max = 0,
    Min = 1,
}

public enum QuestLocationType : byte
{
    Ordinary = 0,
    Start = 1,
    Empty = 2,
    Success = 3,
    Fail = 4,
    Death = 5,
}

public enum QuestChangeKind : byte
{
    Value = 0,
    Units = 1,
    Percentage = 2,
    Formula = 3,
}

public enum QuestShowingType : byte
{
    DontTouch = 0,
    Show = 1,
    Hide = 2,
}
