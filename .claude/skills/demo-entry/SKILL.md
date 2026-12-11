---
name: demo-entry
description: Use when a control, variant, size or state is added to Darkraise.Win32UI, or when the owner asks to add something to the demo page or showcase.
argument-hint: "<control or page name>"
---

# Demo entry for a Win32UI control

A control change is not done until the demo shows every variant, size and state, with the code popover, in both themes.

## Where

- Page: `samples/Darkraise.Win32UIDemo/Demos/<Category>Demos.cs`, the `Entries()` iterator yields `new Entry(name, IconKind, builder)`. The sidebar sorts pages alphabetically with Theme pinned first; category comes from the class or the `InCategory` wrapper in `ComponentDemos.All`.
- Section: `ComponentDemos.Section(heading, code, params Control[] items)`. The `code` string is the snippet that builds the items and becomes the syntax-highlighted popover; keep it the real builder code, not a paraphrase.
- Data-heavy or interactive showcases that need a `Control` subclass live next to the page (see the icon browser in `MediaDemos.cs`).

## Required sections for a control page

1. Default usage.
2. Every `SemanticVariant` or control-specific variant.
3. Every size.
4. States: disabled, selected or checked, loading or busy, error or validation, empty. Hover, focus and pressed are exercised live, not captured.
5. Theme-sensitive options (border, radius, elevation) when the control exposes them.
6. Binding or MVVM usage when the control has a `Bind` helper.

## Verify

```
tools/capture.sh --mode dark,light "<Page label>"
```
On the Linux host, push the branch to `feat/**` and run `tools/ci-capture.sh "<Page label>"`: it captures dark and light on `windows-latest` and prints the downloaded PNGs' paths.
Open the PNGs and check both themes before reporting. A page that spills horizontally is a bug: `Stack`/`Inline.Wrap` does not wrap, use `WrapPanel`.

## Also

- A new control needs a `View.<Name>()` builder entry and, if it has a draml element, a schema entry; the demo page is where those are exercised.
- Commit the demo entry with the control (`feat(<control>)`), not as a separate `docs` commit.
