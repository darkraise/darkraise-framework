# UI proof: Animation playback (Darkraise and darkraise-asset-viewer)

**Contract:** docs/dforge/ui-ux/proofs/2026-12-10-animation-playback.md
**Fingerprint:** b6e4e8c976f35d13
**Judge:** fix b6e4e8c976f35d13 — docs/dforge/ui-ux/proofs/2026-12-10-animation-playback.judge.md
**Platform:** windows
**Viewports:** 1280x800, 800x600
**Themes:** dark, light
**Evidence:** local

The contract below was written before the build (M4 row 2, R43 and R44). `ModelView` gains clip playback and a
skeleton overlay, `ModelFacts` a bone count, `ModelInspector` the bone and clip counts and a Clips section; the demo
page and the app's preview pane get the controls. The judge round is deferred to M8 (profile decision 2026-12-09).

## Decisions

- 2026-12-10 — Playback lives on `ModelView` as the image inspector's does (`IsPlaying`, `StepFrame`,
  `PlaybackChanged`, Space, `,` and `.`); each host builds its own buttons, as the app does for animated images. No
  transport control is added to Win32UI.
- 2026-12-10 — A model with clips starts playing its first clip, looping, at speed 1, as an animated image starts
  playing. A new model resets clip, time, loop and speed; the skeleton setting stays.
- 2026-12-10 — A step is 1/30 s (`ModelView.StepsPerSecond`), since glTF has no frame rate; stepping pauses and stops
  at either end. Scrubbing (setting `Time`) does not pause; the hosts pause when the user drags the time slider.
- 2026-12-10 — Playing counts as a moving camera for frame quality: a large model plays at the lower resolution and
  is drawn at full resolution and supersampled once paused.
- 2026-12-10 — The pose is computed on the UI thread from the clip and time, and applied (`IPreparedModel.Pose`) on the
  frame's worker just before it renders, so no pose ever runs while a frame of the same model is drawn. The skeleton
  overlay is drawn from the pose and camera of the frame shown, so it never runs ahead of the picture.
- 2026-12-10 — The skeleton is the joints of every skin; a bone joins a joint to its parent when the parent is a joint
  too. It is drawn over the model, never hidden by it, in a fixed amber with a dark halo, exempt from the theme as the
  axis colours are, since it lies on model content.
- 2026-12-10 — Bones are the distinct joint nodes of all skins (`ModelFacts.Bones`).
- 2026-12-10 — In the app the playback row sits under the model bar, with the other bars above the canvas, as the
  preview pane stacks its bars; the frame and play buttons and loop wrap as one group. The app's sample is the Khronos
  RiggedFigure, copied from the framework's conformance set by `scripts/make-samples.ps1` into the uncommitted samples.

## UI/UX contract

**UI/UX depth:** feature — a new playback flow and overlay in the model view, new inspector facts, and their controls
in the demo and the app

### UI

- **UI-1** — Inspector Summary adds "Bones" and "Clips" rows (grouped thousands, 0 shown).
- **UI-2** — Inspector adds a "Clips (N)" section after Materials when the model has clips: one row per clip, its name
  else "Clip <index>", with its duration as the description ("1.25 s", two decimals, grouped thousands); no section
  without clips.
- **UI-3** — Skeleton overlay: with `ShowSkeleton` on, each bone is a line and each joint a dot, drawn over the model
  at the pose of the frame shown; nothing is drawn for a model without skins.
- **UI-4** — Demo page "ModelView": a Playback section with an animated sample (a skinned tentacle with two clips) and
  its controls: clip choice, previous frame, play or pause, next frame, loop, speed (0.25×, 0.5×, 1×, 2×), a time
  slider and "0.42 / 1.50 s", and a Skeleton check box.
- **UI-5** — App: for a model with clips a playback row under the model bar (clip box, previous, play or pause, next,
  loop, speed, time slider, time text) wrapping to the pane's width; no row for a model without clips. The model bar gains a
  Skeleton toggle, off with the tip "No skeleton" when the model has no skins.
- **UI-6** — Tokens only, except the documented overlay colours; dark and light.

### UX

- **UX-1** — Play and pause: Space, or the play button, whose icon and tip ("Play (Space)", "Pause (Space)") follow
  the state. Playing past the end loops when Loop is on, and else stops at the end and pauses; playing again from the
  end starts at 0. A clip of zero length never plays.
- **UX-2** — Step: `,` and `.`, or the frame buttons ("Previous frame (,)", "Next frame (.)"), pause and move by 1/30 s,
  held within the clip.
- **UX-3** — Scrub: dragging the time slider pauses and shows the pose at that time; the time text follows.
- **UX-4** — Speed: the chosen speed scales playback time; Loop toggles looping.
- **UX-5** — Clip choice: choosing a clip shows its pose at 0 and keeps playing or paused as it was.
- **UX-6** — Keys for playback act only while the view has focus and the model has clips; the camera keys are
  unchanged.
- **UX-7** — State matrix:

  | State | Shows |
  |---|---|
  | view: model without clips | no playback; the Space, `,` and `.` keys do nothing |
  | view: playing, paused mid clip, at the end | the pose at that time |
  | view: skeleton on, skinned / not skinned | bones and joints / nothing |
  | inspector: clips, no clips | the Clips section / none; Bones and Clips rows either way |
  | app: animated model, static model | the playback row / none; Skeleton toggle on / off |
  | worst case | 40 clips with long names, one of 0 s and one of 3,600 s, a 64-joint skeleton; the playback row at 800x600 |

### Output promise

| ID | Promise |
|---|---|
| OP-1 | The demo page "ModelView" gains capture states `animated`, `skeleton`, `direct3d-skeleton` and `animated-worst-case`; the ModelInspector page gains `animated`; the app's board gains `model-animated`. |
| OP-2 | Proven at 1280x800 and 800x600, dark and light. |
| OP-3 | Out of scope: morph targets, blending or queuing clips, root motion, picking or selecting bones, editing clips, exporting an animation, a playing thumbnail. |

## Results

Captured 2026-12-10. Framework 942172d84 (`ModelFacts.Bones`), 584f9d826 (`ModelView` playback and skeleton,
`ModelInspector` bones, clips and the Clips section), c09edf781 and fec406851 (demo pages); app c9034eb. Demo pages:
the ModelView states `animated`, `skeleton`, `direct3d-skeleton`, `animated-worst-case` and the ModelInspector state
`animated`, at both sizes and themes under `.dforge/ui-ux/animation-playback/<size>/` (20 pictures). App boards `model`, `model-animated` and
`loaded` recaptured under `.dforge/ui-ux/app-shell/<size>-<theme>/`. Opened: ModelView 1280 dark skeleton, 1280 light direct3d-skeleton,
1280 dark and 800 light and dark animated-worst-case; ModelInspector 1280 dark and light animated; app 1280 dark and
800 light and dark model-animated, 1280 light model. Tests: `tools/test.sh --project win32ui "ModelView|ModelInspector"`
(61, 21 new playback tests, 2 new inspector tests), core `ModelFactsTests` (5), app tests (144, 3 new). Found by the
captures and fixed: the inspector state showed the Clips section below the fold (the state now scrolls the tree); at
800x600 the app's clip box overflowed the pane and the transport buttons split across rows (box narrowed, buttons
grouped). Not driven live (no visible run without asking): playing at the frame clock in a window, Space and the frame
keys with focus in the app, dragging the time slider, the tooltips.

| ID | Verdict | Evidence | Note |
|---|---|---|---|
| UI-1 | pass | .dforge/ui-ux/animation-playback/1280x800/default_comfortable_light_091_ModelInspector__animated.png, .dforge/ui-ux/app-shell/1280x800-light/model.png, TheSummary_CountsBonesAndClips_EvenWhenThereAreNone, Bones_AreTheDistinctJointNodesOfEverySkin | |
| UI-2 | pass | .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_091_ModelInspector__animated.png, .dforge/ui-ux/animation-playback/800x600/default_comfortable_light_091_ModelInspector__animated.png, Clips_FollowTheMaterials_NamedOrNumbered_WithTheirDurations | |
| UI-3 | pass | .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_092_ModelView__skeleton.png, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_light_092_ModelView__direct3d-skeleton.png, .dforge/ui-ux/app-shell/1280x800-dark/model-animated.png, TheSkeleton_IsABonePerJointWithAJointParent, TheSkeleton_IsDrawnOnlyWhenShown_OverTheFrame, TheSkeleton_FollowsThePoseOfTheFrameShown, AModelWithoutSkins_HasNoSkeletonToDraw | |
| UI-4 | pass | .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_092_ModelView__animated.png, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_light_092_ModelView__animated.png | at 800x600 the demo's narrow column cuts the speed control and the clip box (demo page width, not the control) |
| UI-5 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model-animated.png, .dforge/ui-ux/app-shell/800x600-dark/model-animated.png, .dforge/ui-ux/app-shell/800x600-light/model-animated.png, .dforge/ui-ux/app-shell/1280x800-light/model.png, ClipTime_IsTheTimeAndTheLength_InSeconds, ClipLabels_AreTheClipsNames_OrNumbered | at 800x600 the bars take five rows and the canvas keeps its minimum height; the "No skeleton" tip has no picture |
| UI-6 | pass | .dforge/ui-ux/animation-playback/1280x800/default_comfortable_light_092_ModelView__skeleton.png, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_092_ModelView__skeleton.png, .dforge/ui-ux/app-shell/800x600-light/model-animated.png | the overlay colours are `[ThemeExempt]` (Decisions) |
| UX-1 | pass | AModelWithClips_StartsPlayingItsFirstClip_Looping_AtSpeedOne, PastTheEnd_ALoopingClip_StartsAgain, PastTheEnd_AClipThatDoesNotLoop_StopsAtTheEnd_AndPlaysAgainFromTheStart, AClipOfNoLength_NeverPlays_ButShowsItsPose, TheKeys_PlayAndPause_AndStepFrames, .dforge/ui-ux/app-shell/1280x800-dark/model-animated.png | the play icon and its tip follow `PlaybackChanged` (read from the code; the picture shows Play while paused) |
| UX-2 | pass | StepFrame_Pauses_AndMovesByOneThirtiethOfASecond_HeldInTheClip, TheKeys_PlayAndPause_AndStepFrames | |
| UX-3 | pass | SettingTheTime_HoldsItInTheClip_DoesNotPause_AndSaysSo, EachFrame_PosesTheModelAtItsTime_BeforeDrawingIt, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_092_ModelView__animated-worst-case.png | the slider's pause on a drag is read from the code: the drag was not driven |
| UX-4 | pass | Ticks_AdvanceTheTime_ScaledByTheSpeed, PastTheEnd_AClipThatDoesNotLoop_StopsAtTheEnd_AndPlaysAgainFromTheStart, TheSpeed_IsPositive | |
| UX-5 | pass | ChoosingAClip_StartsItAtZero_PlayingOrPausedAsBefore, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_light_092_ModelView__direct3d-skeleton.png | |
| UX-6 | pass | AModelWithoutClips_HasNoClip_AndNeverPlays, TheKeys_PlayAndPause_AndStepFrames | the keys reach the view only with focus (the control's key routing) |
| UX-7 | pass | .dforge/ui-ux/animation-playback/800x600/default_comfortable_dark_092_ModelView__animated-worst-case.png, .dforge/ui-ux/animation-playback/1280x800/default_comfortable_dark_092_ModelView__animated-worst-case.png, .dforge/ui-ux/app-shell/1280x800-light/model.png, .dforge/ui-ux/app-shell/800x600-dark/model-animated.png, AHiddenView_DoesNotAdvance, WhilePlaying_FramesAreDrawnAsWhileMoving_AndAFullFrameOncePaused, APoseIsNeverAppliedWhileAFrameIsDrawn, AFrameWhoseCameraAloneMoved_IsNotPosedAgain, ANewModel_StartsPlaybackAfresh_AndKeepsTheSkeletonSetting | the worst case's 64-joint skeleton and 1,800 / 3,600 s time; a playing view has no picture (captures pause) |
| OP-1 | pass | .dforge/ui-ux/animation-playback/1280x800/manifest.tsv, .dforge/ui-ux/animation-playback/800x600/manifest.tsv, .dforge/ui-ux/app-shell/board-1280x800-dark.png | |
| OP-2 | pass | .dforge/ui-ux/animation-playback/800x600/manifest.tsv, .dforge/ui-ux/app-shell/board-800x600-light.png | |
| OP-3 | pass | .dforge/ui-ux/app-shell/1280x800-dark/model-animated.png | none of the out-of-scope items was built |
