namespace Darkraise.Models.Polygons;

// Of the pages of a mesh file: whole jobs, each with its example.
internal static partial class PolygonPages
{
    internal const string Heavy = $$"""
        Usual order for a finished model that is too heavy: keep, weld with bare, mend, turnOut, reduce, mend, turnOut, unwrap,
        bake, place; of a row of things split comes first. bare drops the look, which the kept mesh still has and bake brings
        back; reducing opens small holes again, so mend and turnOut come twice. In the answer look at "openEdges" and "inward".

        Example, chair.json beside chair.glb; dlender mesh chair.json --fbx new.fbx --colour new-colour.png --normals new-normals.png
        --picture new.png, which writes new-front.png and new-side.png:
        {{PolygonFormat.ModelExample}}
        """;

    internal const string Change = $$"""
        Example of a model with bones, guard.json beside guard.glb; dlender mesh guard.json --glb new.glb --picture new.png:
        {{PolygonFormat.GuardExample}}
        """;

    internal const string Typing = $$"""
        How to type a clip. The figure has bones, stands upright on the ground and looks along -y; else turn and place it first:
        1. Think of the few poses that make the movement: the stand, the wind-up, the farthest point, a moment of rest there, the
           way back to the stand. A strike lands between 0.3 and 0.6 of its clip, 0.1 to 0.15 of it after the end of the wind-up.
        2. Type them as keys; a foot that stays where it is stands in none, or in the first alone. First hips and feet, then turn
           of Hips, spine and Head, then the arms by aim. Begin with hips at [0, 0, -0.08]: a leg that is all but straight snaps.
           The trunk goes first in a strike: turn Hips and spine one way in the wind-up and the other way in the blow, and Head
           against them, so that the eyes stay on the goal. Each foot goes by its own keys.
        3. A foot that goes elsewhere is lifted straight up, goes over and comes straight down, or it slides: a key at which it
           still stands, one 0.05 to 0.07 leg lengths above that place, one as high above the new place, one down on it. Leave it off the
           ground for 0.15 seconds or more, else it counts as standing. While one foot is up the other stands, but in a jump.
        4. Behind it ground, with hold and for a walk or a run with speed, then check, then two views, "turn" 0 and 90, or 270
           when the right arm or leg does it, with "parallel": true and ten or more moments. A walk is typed by one half: "loop"
           and "mirror" true, keys before 0.5.
        5. Look at the pictures, then at "checks" of the answer. "strays" over 0.01, or with a speed "slide" over 0.2: a foot
           that moves while it is down; give it the keys of 3, or for a walk places that go back as fast as the speed. "depth"
           over 0.01: a foot too low, or a leg asked to go too far, which "notes" tells. A foot that does not stand when it
           should: see "from". "torn": look at its moment and bone close up, by a view with "on" and "moments"; a knee that is
           folded less tears less, an upper arm far behind the body with the forearm in front tears a shoulder, a thigh drawn far
           up a skirt. "seam" over 0.9 in a loop: its first and last poses move unalike.
        Numbers to begin with, as [left, back, up]: an arm that hangs [0.2, 0, -1], a fist before the chest aim LeftArm [0.45,
        -0.3, -0.85] and LeftForeArm [-0.1, -0.9, 0.4], an arm straight ahead [0, -1, 0]; of the right the first number has the
        other sign. A step forwards is a foot at [0, -0.4, 0]; a run lifts its heel to about 0.45. A kick with the right foot:
        hips over the left one [0.28, -0.05, -0.08], the foot under the raised thigh [0.25, -0.1, 0.6] with pitch 25, stretched at
        the height of the hips [0.4, -1.4, 1.05] with pitch -50, folded again on its way back; when the hips go forwards the
        stretched foot goes as much farther, or the knee stays bent. Hips, spine and Head turn [8, 0, -20], [16, 0, -14] and [-16,
        0, 30] in the wind-up, [-6, 0, -2], [6, 0, -4] and [0, 0, 8] folded, [-20, 4, 18], [-14, 0, -30] and [26, -4, 14]
        stretched. Wound up at 0.17, off the ground at 0.23, folded at 0.35, stretched from 0.44 to 0.5, folded at 0.62, down at
        0.8; while it is stretched the right arm goes back [-0.65, 0.4, -0.6] and the left fist before the chest. The wider a
        figure stands, the farther the folded foot goes in, to about 0.36 in the first number: from the front it lies under the knee.
        Farther in it goes through the standing leg, which no check tells: look at that moment from the front.
        Places count from where the foot itself is at rest: one that is to come before the middle of the body, or before hips that
        went aside, needs that way too, in the first number.

        Example of a typed clip, dodge.json beside guard.glb; dlender mesh dodge.json --glb new.glb --sheet new.png --since last.json
        writes the figure with the clip, all pictures numbered on one sheet, and from the second call on tells only what changed;
        --clips new.fbx writes the clip alone, new@dodge.fbx. "ok" says only that all was written, "checks" how good the clip is:
        {{PolygonFormat.TypedExample}}
        """;

    internal const string Moving = $$"""
        How to move a clip from another figure. Name its file in a step clip with "way": "moved"; when the file holds several and
        none is named, the answer tells which. "loop" closes one that is to run round. Then ground and check, whose numbers the
        pages typing and check explain: the speed at which "slide" is least is the one the clip was made for, so try some with one
        check each. When a bone is not found, the answer says which, and "bones" of the step tells it.

        Example of a moved clip, and of one that is typed already, moves.json beside guard.glb and library.glb; dlender mesh
        moves.json --glb new.glb --picture new.png:
        {{PolygonFormat.MovedExample}}
        """;

    internal const string Rig = $$"""
        How to give a figure bones. It stands upright, looks along -y, and its arms are off its body:
        1. Name the model and a view of its front alone, no steps, and look at the picture: dlender mesh figure.json --picture
           figure.png writes figure-front.png. Is a joint hidden or the picture small, make it larger or add a view.
        2. Write the dots of the marks down. A joint is in the middle of its limb, not on its rim, and under the clothes.
        3. Add skeleton and weights, a view with "bones": true from the front and one from the side, and one or two with a pose
           that bends elbows and knees by 60 or more. Look at them: a bone beside its limb, or a limb that bends beside its
           joint, is a mark to be moved. The one from the side shows the depth: hair, fur or a cape right behind a joint counts
           as body and pulls it back. Then mark on a view from the front with "up" 20 to 30 or -20 to -30, and "room" 1.35 so that
           all is in it, where the line through the joint misses the hair.
        4. Fingers last: a view of the hand, a step skeleton with their marks before weights, and views on the hand with
           "bones": true from two sides, for from one side a bone in the wrong depth looks right; and one with the fingers bent.
        A file has up to 16 views, those that the steps name among them; the ones that only check may stand in a second file with
        the same steps.

        For a box: its shares go from the figure's right, front and floor. On a front picture as in the example with "fit": "front"
        and the usual room, a figure higher than wide has its floor at 976 of 1000 dots and its top at 24. Where the view is turned,
        the shares from the front count too: read off a picture from the side how far back the hand hangs, or it leaves the box.

        For a pose that checks: LeftForeArm ["z", -70] when the arms are out and ["x", -70] when they hang, LeftHandIndex1 to 3
        ["y", 45], LeftUpLeg ["x", -50], LeftLeg ["x", 70], Neck ["x", 20]. On the right z and y have the other sign, x the same.

        Example, figure.json beside figure.glb; dlender mesh figure.json --fbx new.fbx --picture new.png:
        {{PolygonFormat.RigExample}}
        """;
}
