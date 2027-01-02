namespace Darkraise.Models.Polygons;

// Of the pages of a mesh file: the steps for a mesh with bones, or one that gets them.
internal static partial class PolygonPages
{
    internal const string Bones = """
        Step bones: changes the bones, in the order of the keys here, so that each knows the names the one before it left. A
        bone that stays keeps its place and its turn. "carried" of the answer then tells for each bone the largest share it
        has of the weight of a piece; a piece is what hangs together over points.
          do             "bones"
          drop           names of bones that go, with all that hang on them and the pieces they carry; none when missing
          share          0 to 1: a piece goes with them when more than this share of its weight is theirs; 0.05 when missing.
                         Of a piece that stays, points go that are theirs by a half or more, with their faces, and what is
                         left of their weight goes to the nearest bone above that stays
          merge          names of bones that go, with all that hang on them, and leave their whole weight to the nearest bone
                         above that stays; none when missing
          rename         { "old name": "new name", … }; none when missing
          parent         { "bone": "the bone it hangs on from now on", … }; none when missing
          add            [{ "name": …, "at": …, … }, …], bones that are new and that no point goes with; none when missing

        Keys of an added bone; name and at have to be there:
          name           its name
          parent         the name of the bone it hangs on; none when missing
          at             [x, y, z], where its joint is
          turn           [x, y, z, w], as the turn of a bone on the page file; not turned when missing
        """;

    internal const string Cut = """
        Step cut: takes out every piece whose UVs lie whole in one of some rectangles of the first UV layer, such as a badge
        that has a corner of the picture to itself. A piece that reaches outside stays whole.
          do             "cut"
          rects          [[left, top, right, bottom], …], 1 to 64, in shares of the picture's width and height from its upper
                         left corner. It has to be there
        """;

    internal const string Pose = """
        Step pose: bends the mesh by its bones and makes that its rest. First come the aims, then the turns, each in
        the order of the file, so name the upper arm before the forearm. All that hangs on a bone goes with it.
          do             "pose"
          aim            { "bone": { "with": …, "to": … }, … }; none when missing
          turn           { "bone": ["z", 40], … }: turned about the x, y or z of the mesh through its joint, by -360 to 360
                         degrees against the clock seen from where the axis points to; [[x, y, z], 40] turns about that
                         direction. None when missing
          rest           true, or false for bones that stay where they were while the mesh bends: it hangs on them so from then
                         on. True when missing

        Keys of an aim, which turns the bone by the shortest way; both have to be there:
          with           names of one bone or more that hang on it: the line from its joint to the middle of theirs is aimed
          to             [x, y, z], the direction the line has afterwards
        """;

    internal const string Mark = """
        Step mark: marks faces for a later step. All that is given has to hold for a face, and one thing at least has to be
        given. A mark stays with its faces.
          do             "mark"
          as             the mark's name, no two the same. It has to be there
          bones          names of bones the face goes with
          below          true or false: whether bones that hang on these count with them; false when missing
          by             "share", when the weight its corners have on them is over a half on the mean, or "main", when for every
                         corner the bone it goes with most is one of them; share when missing
          materials      names of materials, one of which it has
          rects          as in cut, [[left, top, right, bottom], …] in shares of the picture from its upper left corner: all
                         its corners lie in one of them
          without        names of materials that it does not have
        """;

    internal const string Smooth = """
        Step smooth: gives the mesh new normals, smooth but for an edge where two faces meet at more than an angle. Edges of
        one face, of three, and between faces turned against each other are edges always.
          do             "smooth"
          angle          0 to 180, as in crease of soften: an edge stays where two faces meet at more degrees than this. It
                         has to be there
          over           { "a mark": "both", … }: marks over whose edges all is smooth, whatever the angle: "both" for edges
                         between two marked faces, "either" for those with a marked face on one side at least; none when missing
        """;

    internal const string Backs = """
        Step backs: gives faces that can be seen from behind a twin that looks the other way, with all that belongs to the
        face. Looked at are the pieces that have an open edge: rays leave the back of each of their faces, and one that gets
        away shows that it can be seen. A face that has a lining already, no farther behind it than offset, gets no twin.
          do             "backs"
          offset         0.000001 to 1, how far behind its face a twin lies, in metres. It has to be there
          rays           1 to 1024, how many leave each face at its middle and, when none of them gets away, halfway to each
                         of its corners; 24 when missing
          reach          how far a ray looks, in metres; 2 when missing
          poses          [{ "bone": ["z", 40], … }, …]: poses in which is looked too, each a set of turns as in the step pose,
                         from the rest; {} is the rest itself. [{}] when missing; a file has up to 64 poses
        """;

    internal const string Skeleton = """
        Step skeleton: gives a figure on two legs its bones, from marks on a picture of its front. First let the file draw that
        picture: { "name": "front", "size": 1000, "light": "flat", "parallel": true, "fit": "front" }, with "turn" so that the
        figure looks at you, and one from the side. Then mark on the front one where the joints are inside the figure, not where its
        clothes end. Right in the picture is the figure's left. How deep a joint lies is found: the middle of the figure there.
        Hips, spine and collar bones are placed between. With marks of the body the bones the mesh had go, and no point goes
        with the new ones before the step weights; marks of fingers alone add those to the bones there are.
          do             "skeleton"
          view           the name of the view that was marked, as it draws the mesh when this step begins. It has to be there. It
                         has no pose and no on; for the body, up is -30 to 30
          marks          { "neck": [500, 262], … }, dots from the picture's upper left corner. It has to be there

        Marks of the body, all of them in one step; when nothing of a side is marked it is mirrored at the neck:
          neck           where the neck begins: at the height of the collar bones' inner ends, also where a chin or a collar
                         hides it
          head           where the skull sits on the neck, at the height of the jaw's corners
          LeftShoulder   the middle of the shoulder's joint. So LeftElbow, and LeftWrist where the arm is narrowest before the
                         hand, and Right… for the others
          LeftHip        where the thigh turns, inside the pelvis: close under the belt, and 6 to 10 of 100 of the figure's
                         height above the place where the trousers part, which looks like it and is too low. So Right…
          LeftKnee       behind the middle of the kneecap
          LeftAnkle      where the shin bends against the foot: over the heel, at the upper rim of a low shoe, not in it
          LeftToe        the ball of the foot, where the toes bend. On the front picture only its place from side to side
                         and its height count; how far forward it lies is found from the foot's length. A plate the figure
                         stands on counts as foot: take it away first

        Marks of fingers, in the same step or in as many behind it as there are pictures. A picture shows them side by side, with
        a gap between: for arms that are out one from above, for arms that hang one from before and beside, turned by 45 to 70
        until the gaps are there, the right hand by as much below 0. Each has a box round the hand, "size" 1000 or more and
        "room" 1. A thumb that lies under the index finger gets a picture of its own: for arms that are out from before with up
        36, for arms that hang with a smaller turn. A joint lies in the middle of the first thing that the picture shows at
        the mark, so a hand may hang before a leg; an index knuckle marked where the web of the thumb begins lies too low. A hand
        of which nothing is marked is mirrored from the other when it has no fingers yet; so one hand is enough, and to mark both
        give each its steps. That holds for one step: what a later step marks on the first hand is not mirrored any more, so mark
        those fingers on the other hand too:
          LeftIndexKnuckle, LeftIndexTip    the knuckle that stands out on the back of the hand, about half the way from the
                         wrist to the middle finger's end and well behind the skin between the fingers; and the finger's end;
                         both or none. So Middle, Ring, Pinky, and Right…
          LeftThumbKnuckle, LeftThumbTip    where the whole thumb turns, in its ball close to the wrist; and its end
        A finger gets three bones, which begin at the knuckle, at 45 and at 75 of 100 of the line to the tip, each in the middle of
        the finger there. So the whole line has to lie on the finger. A hand that is one lump, as a fist or a mitten, is best
        left without: it is one bone then.

        To see where all joints came to lie, draw them: a view with "bones": true, from the front, from the side, and of a hand.

        The bones: Hips, Spine, Spine1, Spine2, Neck, Head, and with Left or Right before each Shoulder, Arm, ForeArm, Hand,
        UpLeg, Leg, Foot, ToeBase, HandIndex1 to HandIndex3 and so on. Each looks along its Y to the next one.
        """;

    internal const string Weights = """
        Step weights: finds how much each point goes with which bone, from where the bones lie in the figure. A place goes with
        the bone that has the shortest way to it inside the figure, so the top of a skirt goes with the hips and its hem with
        the thigh that is near, and at a joint one bone passes smoothly into the next. Weights that were there go. A
        place that hangs together with no bone goes with the nearest one: a button does well so, while something large that
        floats, such as a hammer beside its figure, goes with several bones and tears. Leave such things out with leave or cut.
        Do it while the figure stands with its arms off its body, before pose, soften and reduce.
          do             "weights"
          bones          1 to 4, how many bones a point goes with at most; 4 when missing
        """;
}
