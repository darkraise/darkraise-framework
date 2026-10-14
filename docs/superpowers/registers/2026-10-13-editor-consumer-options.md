# Embedded image editor — consumer options and polish

**Source:** owner's request, 2026-10-13, framework session: "Review the embeded image editor, polish the UI, UX and configurations/options for consumer use, because some consumers do not need all the features in the editor, so the features should be opt-in and only some basic editor features are always on by default."
**Covers:** docs/superpowers/specs/2026-10-13-editor-features-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Review the embeded image editor | docs/superpowers/specs/2026-10-13-editor-features-design.md | spec section 1 records the findings | done | review findings written into spec section 1, 2026-10-13 |
| 2 | polish the UI, UX [...] for consumer use | docs/superpowers/plans/2026-10-13-editor-features.md | spec section 12 items 5 and 7 (adaptive chrome, demo captures looked at, README) | doing | this spec covers the chrome that adapts to features; the visual pass is row 6 |
| 3 | polish the [...] configurations/options for consumer use | docs/superpowers/plans/2026-10-13-editor-features.md | spec section 9 test 10 and section 12 item 7 (hosting helpers, README) | doing | - |
| 4 | the features should be opt-in and only some basic editor features are always on by default | docs/superpowers/plans/2026-10-13-editor-features.md | spec section 9 tests 1 to 9 and section 12 items 2 and 5 | doing | - |
| 5 | not only the features group [...] in modder app, we actually do not need most of the features, and in some groups, we just need some features, not all group | docs/superpowers/plans/2026-10-13-editor-features.md | spec section 9 tests 1 to 4 (one flag per tool, panel and capability) | doing | - |
| 6 | Visual polish pass over the editor's panels, dialogs and option strips, written as a second spec from the demo page's captures (owner ruling R3, 2026-10-13) | - | - | open | follow-up to row 2; out of scope of the editor-features spec (section 10) |
| 7 | Modder: replace ShowDevelop = false in src/DarkraiseModder/Services/ImageEdit/ImagingHost.cs with the modder's EditorFeatures list, merged together with the framework branch feat/editor-features | modder-repo session | the modder builds against the framework branch and its image editor shows only the chosen features | open | The modder's `ImageEditorMenus` reads the editor's menus by position (`Items[5]` is View, `Items[6]` is Panels, `Skip(1).Take(4)`). The Filter menu is gone and a menu with no row is not returned, so it must find each menu by its text. `EditorMenuSource` takes the features as its third argument, and a host's `CommandId.Preferences` binds only with `EditorFeatures.Preferences`. |
