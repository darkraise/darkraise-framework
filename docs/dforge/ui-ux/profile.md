# UI profile

**Platform:** Windows desktop, Win32UI with Direct2D and DirectWrite
**Harness:** `dotnet run --project samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` for live interaction. Use `bash tools/capture.sh --out artifacts/win32ui-review/captures --mode dark,light --preset default,flat --size 1200x800 TextBox DataGrid Card` for gallery stills. Use `bash tools/scenes.sh cards-50,grid-sort-100k` for a combined comparison on a dedicated interactive desktop. For the prerequisite, run cards-50 alone with default counts. It uses a foreground window and moves the pointer.
**UI test runner:** `bash tools/test.sh --project win32ui`
**UI paths:** `src/Darkraise.Win32UI/*.cs` `samples/Darkraise.Win32UIDemo/*.cs`
**Design system:** [Win32UI design system](../../win32ui/design-system.md), tokens and surface recipes in `src/Darkraise.Win32UI/Theming/`
**Viewports:** 960x640, 1200x800, 1600x1000 logical pixels. The fixed scenes require 960x640. Check 100%, 125%, 150% and 200% scaling for field and label geometry.
**Themes:** Default and Flat, each in Light and Dark. Verify saved System separately. Check all twelve built-in surface palettes for field contrast.
**Users:** Developers integrating Win32UI and desktop users working with dense forms, tables and cards by keyboard and pointer.
**Voice:** Keep existing control labels and terminology.
**Screenshots:** Local, outside source control.

## Decisions

- The December review supplies the working matrix. It is a verification target. It makes no claim about products using custom palettes or about Windows contrast-theme support.
- Retain the existing visual identity and startup defaults. Treat any new appearance as a separate decision.
