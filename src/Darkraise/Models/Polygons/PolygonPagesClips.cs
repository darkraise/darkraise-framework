namespace Darkraise.Models.Polygons;

// Of the pages of a mesh file: the steps for clips.
internal static partial class PolygonPages
{
    internal const string Clip = """
        Step clip: gives the mesh a clip of another file, which may be a skeleton alone. Clips come after pose, skeleton and
        weights, which change what a clip stands on; turn, place and bones take the clips along.
          do             "clip"
          from           the path of a GLB, glTF or FBX file, from the folder of this file, as that of model
          clip           which of its clips: its name, or what stands in it behind the last "|". May be missing when there is one
          as             the name it gets here, which no other clip of the mesh has
          way            "as it is": onto the same skeleton. Every bone stands in each frame just where the clip has it.
                         "moved": onto that of another two-legged figure, which may look another way, stand otherwise at rest
                         and have more bones or fewer. Its limbs point where those of the clip do, and its hips go as far in
                         leg lengths. Bones are known by their names in the usual skeletons; those that have none here, such as
                         a tail, go along with what they hang on. Its soles may miss the ground by a little
          span           [0.2, 1.1], the first and the last second that are taken, each at the nearest frame; all when missing
          loop           true or false: whether it is to run round. One that ends otherwise than it begins gets its first frame
                         behind its last, and what would jump is shared out over its last quarter; false when missing
          grip           0 to 1, only with "moved": how far the hands are closed whose fingers the clip does not move; 0 when
                         missing, and they stay as at rest, mostly flat, which looks stiff. 0.4 is a loose hand, 0.8 a fist
          bones          { "a bone of the mesh": "the same in the clip", … }, for those that have another name there. With
                         "moved" also what a bone is, on either side: Hips, Neck, Head, and with Left or Right before each
                         Shoulder, Arm, ForeArm, Hand, UpLeg, Leg, Foot, ToeBase, HandIndex1 to HandIndex3 and so on
        """;

    internal const string Animate = """
        Step animate: makes a clip from poses that are typed. All is told in angles and shares of the figure, which has to look
        along -Y, so the same keys fit every two-legged figure. A leg length is the way from hip over knee to ankle at rest.
          do             "animate"
          as             the name of the clip, which no other clip of the mesh has
          use            in place of keys, loop and mirror: one of the clips that are typed already, by its name; seconds may be
                         missing then
          seconds        how long it is; it has 30 frames a second, and the end is laid on the nearest of them: 0.95 becomes 0.933
          loop           true or false: whether it runs round, the last key going over into the first; false when missing
          mirror         true or false: whether the keys, all before "at" 0.5, come once more half a cycle later with left and right
                         exchanged, as in a walk; only with "loop"; false when missing
          keys           2 to 256 poses in the order of their moments, each a key of a pose
          bones          which bone is what where the names do not tell it, { "LeftFoot": "bone_17" }, as in step ground

        A key of a pose: what one does not name goes on from the key before to the next one that names it. Between two keys nothing
        ever goes past either: a value turns round at its key, coming to rest there, and runs through a key that lies on its way.
          at             its moment, from 0, the beginning of the clip, to 1, its end: a share, where views and check have seconds
          hips           [left, back, up], how far the hips are from where they are at rest, in leg lengths: [0, 0, -0.1] is lower
          turn           { "spine": [4, 0, -12], "Head": [0, 0, 10], … }: how many degrees something is turned on top of what it hangs
                         on. The first leans it forwards, the second to its left, the third turns it to its left. "spine" is all of
                         the spine together; else Hips, Neck, Head and with Left or Right before each Shoulder, Arm, ForeArm, Hand,
                         UpLeg, Leg, Foot, ToeBase, HandIndex1 and so on. A foot is turned against the ground
          aim            { "LeftArm": [0.4, 0, -0.8], … }: which way a limb points, whatever the trunk does: [left, back, up] again,
                         so [0, -1, 0] is forwards. For Arm, ForeArm, Hand, UpLeg and Leg. A turn of the same bone comes on top of it
          feet           { "Left": { … }, "Right": { … } }: where the feet are; hips and knees are bent for it. A foot that no key
                         names stays on the ground where it is at rest, unless a key turns or aims that leg: in one clip a leg
                         goes by its foot or by its angles, and both are refused. The knee points between where the hips and
                         where the toes look, a pitch that points them down aside, so turn Hips or the foot to steer it
          grip           { "Left": 0.8 }: how far the fingers are closed, 0 to 1

        A foot in a pose:
          at             [left, back, up], how far it is from where it is at rest, laid flat, in leg lengths; [0, 0, 0] when missing
          pitch          by how many degrees its toes point down, or up when negative; 0 when missing. For it the foot rolls
                         over the ball of its toes, or over its heel, and its lowest point stays as high as at says, however
                         long the foot is; the toes themselves stay flat up to 35 degrees. So with the toes up the ankle
                         ends up behind and above at: a leg is stretched only by a place well beyond its length, about 1.4.
                         Farther is no mistake: the foot goes as far as the leg does, and "notes" tells what is lacking.
                         To pivot a foot that stands, turn it by the third number of its turn beside this
          under          how far it has come sideways from its place at rest to right under its hip joint, where that is at rest
                         and not where hips has moved it, 0 to 1; 0 when missing, and at counts from there. Figures stand more or
                         less astride: in a run take 1, or the shins of one that stands wide swing outwards as they are lifted
        """;

    internal const string Ground = """
        Step ground: puts clips on the ground, at height 0. Each is lifted or lowered as a whole until its lowest sole touches the
        ground, so a jump stays one. The figure has to look along -Y.
          do             "ground"
          clips          the names of the clips, or ["*"] for all there are by then
          hold           the feet that are held, of "Left" and "Right"; none when missing. As long as one stands, it stays where it
                         came down, its sole on the ground: hip and knee bend for it, forwards, and it is let go within a fifth of a
                         second. Where the leg is too short for that the foot follows as far as it goes. On the spot a foot
                         also stands while it hovers no higher than a twentieth of the figure's height, slowly and for a while.
                         One that goes to another place, faster than one and a half heights a second or farther than a tenth of
                         the height, does not stand, however low it goes: it is lifted clear of the ground on its way. Where both
                         are on their way at once and the lower sole hardly rises, one waits until the other is down, so that
                         one stands at every moment; where both rise, it is a jump and stays one. A foot that stands
                         all through a loop and turns meanwhile, on its toes and back on its heel, takes a short step, for else
                         it would end beside where it began. The answer tells that, a foot that stands at no moment, and by how
                         much a leg is too short
          speed          how fast the figure walks or runs by the clips, in metres a second: a held foot goes back by as much. 0, on the
                         spot, when missing. A clip that carries the figure along by itself has its own
          lies           true or false: whether the figure is lifted in each moment as far as anything of its skin would lie in the
                         ground, not its soles alone: for one that falls; false when missing
          stands         when a foot stands, where what is measured is not what is meant: { "Left": [[0, 0.3], [0.8, 0.1]] }, from and to
                         in seconds; a span that ends before it begins goes over the end of a loop
          bones          which bone is what where the names do not tell it, { "LeftFoot": "bone_17" }: UpLeg, Leg, Foot and ToeBase of
                         Left and Right
        """;

    internal const string Check = """
        Step check: looks at a clip as the mesh has it by then and puts what it finds into the answer, under "checks"; the mesh
        stays as it is. The figure has to look along -Y and to stand on the ground, at height 0.
          do             "check"
          clip           which clip
          speed          how fast the figure walks or runs by it, in metres a second; 0, on the spot, when missing
        What it says; "ok" of the answer counts nothing of it: "loop" is whether the clip ends as it begins, and the bone that
        jumps most from its end to its beginning; its "seam" is that jump against its steps beside it: 1 is a motion that stops
        dead there, 0 one that nobody sees. "feet" are the shares of the time each stands, from when to when, and how far it
        slides while it does: with a speed as a share of that, 0 being none, else as a share of the height; "worstSlide" is
        the same for its worst two frames, at "worstAt"; "inTheAir" is the longest time without a standing foot, in
        seconds. A clip that carries the hips along, as a fall does, is measured by the speed of that; "strays" is always how far
        a foot gets from where it came down, as a share of the height. "ground" is how deep the lowest sole goes, "depth", and how
        high a standing one hangs, "lift", as shares of the height, and the "lowest" and "highest" the lowest point of the skin
        gets, in metres. "torn" are the edges of the skin that are drawn out to more than three times their length, at the worst
        moment, and where, and "stretch" is how many times its length the worst has; how many are too many depends on the skin, so
        hold it against another clip of the same figure, such as "use": "slash". Moments are told in seconds, those of keys alone
        as shares of the clip. Good are "strays" and "depth" up to 0.01, with a speed "slide" up to 0.2, and in a loop "seam" up
        to 0.9. Nothing tells that a hand goes through a knee, or that a leg stays bent which was to be straight: only the
        pictures do.
        """;
}
