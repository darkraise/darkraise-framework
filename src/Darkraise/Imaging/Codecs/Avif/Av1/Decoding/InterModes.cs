namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// NEARESTMV to NEW_NEWMV, in the order of PREDICTION_MODE.
internal enum InterMode : byte
{
    Nearest,
    Near,
    Global,
    New,
    NearestNearest,
    NearNear,
    NearestNew,
    NewNearest,
    NearNew,
    NewNear,
    GlobalGlobal,
    NewNew,
}

// MOTION_MODE.
internal enum MotionMode : byte
{
    Simple,
    Overlapped,
    Warped,
}

// COMPOUND_TYPE.
internal enum CompoundType : byte
{
    Average,
    Distance,
    Wedge,
    Difference,
}

// INTERINTRA_MODE.
internal enum InterIntraMode : byte
{
    Dc,
    Vertical,
    Horizontal,
    Smooth,
}
