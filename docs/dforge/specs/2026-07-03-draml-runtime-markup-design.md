# draml — runtime XML markup for Win32UI views

Date: 2026-07-03 · Status: implemented and verified; spec reconciled with the implementation after self-review
Owner: Darkraise.Win32UI (namespace `Darkraise.Win32UI.Draml`)

## Purpose

Let consumers declare Win32UI view trees in an XML markup language (draml, extension `.draml`) and build them
at runtime — the XAML-style complement to the compile-time `.drui` source generator. Primary consumers: apps
that want views as data (loadable, editable without rebuild) and simpler view authoring than nested C# builders.

## Decision summary

- **Runtime loader** in `Darkraise.Win32UI`. The `.drui` generator is untouched; aligning it to the draml
  language (compiled bindings) is an explicit follow-up, not part of this work.
- **Parser**: BCL `XDocument` with `LoadOptions.SetLineInfo`, `DtdProcessing.Prohibit` (no XXE; test-pinned).
  No hand-rolled XML tokenizer — "the parser" deliverable is the draml analyzer/builder on top.
- **AOT stance**: control construction and property application are **table-driven** (hand-written registry of
  factories and typed setter lambdas — zero reflection over framework types, trim-safe by construction).
  Reflection is used only against the consumer's DataContext for `{Bind ...}` and `Command=...`; those paths
  sit under `[RequiresUnreferencedCode]` on `DramlView.Parse`, and the documented AOT answer is the same as
  for ViewModel scanning: `TrimmerRootAssembly` on the app assembly.
  **Empirically verified 2026-07-03** with a NativeAOT-published probe: with rooting, parse + bind push +
  INPC updates + command gating all work in the native binary; without rooting, the first `{Bind}` fails
  loudly at parse time with a `DramlParseException` naming the missing property — never a silent blank view.
- **Errors are loud**: any structural or value problem throws `DramlParseException` with line/column and
  element context. No silent placeholders (matches DRUI001-004 and the missing-View philosophy).

## Language

```xml
<View xmlns="https://darkraise.dev/draml">
  <Stack Gap="Md" Padding="16">
    <Label Text="Sign in" FontSize="Lg" Bold="true" />
    <TextBox Name="user" Text="{Bind UserName}" Placeholder="Email" Width="260" />
    <CheckBox Text="Remember me" IsChecked="{Bind RememberMe}" />
    <Inline Gap="Sm">
      <Button Text="Sign in" Variant="Primary" Command="SignInCommand" />
      <Button Text="Cancel" Command="CancelCommand" />
    </Inline>
  </Stack>
</View>
```

- Root element `View` with exactly one child (the returned root control). Any xmlns is tolerated and ignored
  (test-pinned).
- Element name = registered control name. Attribute = property, converted by declared type: `int`, `double`
  (invariant culture), `bool`, `string`, enums (member name), `Color` (`#RGB`/`#RRGGBB`/`#AARRGGBB`), and
  spacing shorthand for `Margin`/`Padding` (`"8"`, `"8,4"`, `"1,2,3,4"`).
- Common attributes on every element: `Name`, `Command`, `Width`, `Height`, `Margin`, `Padding`, `Visible`,
  `Enabled`, `BorderColor`, `CornerRadius` (the universal border surface on `Control`).
- Stacking follows the control model: `Stack` is vertical, `Inline` is its horizontal twin; both take
  `Gap`/`Align`/`Justify` enums. There is no `Orientation` attribute.
- Children nest into `ContainerControl`s; a non-container (or a leaf entry) with child elements is an error.
- **Bindable state and selection** (added 2026-07-03): the common attributes `Visible`, `Enabled`, `Width`,
  and `Height` have typed value sites, so `Visible="{Bind IsLoading}"` works; `SelectedIndex` is two-way on
  ComboBox and SegmentedControl, as is `ActiveTabIndex` on TabControl (their int change events drive
  write-back). The loader builds **children before attributes**, so index-like attributes always see their
  items and XML attribute order never matters.
- **Live reload** (added 2026-07-03): `DramlView.WatchFile(path, dataContext, onRebuilt, onError?)` parses
  synchronously now (throwing on bad markup), then re-parses on every save — debounced, read-retried against
  editor mid-writes, and delivered on the UI thread while the pump runs. Rebuild-time parse errors go to
  `onError` (the last good view stays), or to the dispatch-exception boundary without a handler. Disposing
  the returned watcher stops it; swapping the old `Root` out of its container disposes it as usual.
- **ItemsSource + item templates** (added 2026-07-03): any container element can repeat a template per item
  of a bound collection —
  `<Stack ItemsSource="{Bind Files}"><ItemTemplate><Label Text="{Bind Name}" /></ItemTemplate></Stack>`.
  Rules: `ItemsSource` must be a `{Bind ...}` (never a literal) and requires an `<ItemTemplate>` with exactly
  one root element; a repeating container cannot also have static control children. Each item instantiates
  the template with the **item as its DataContext** and an **isolated name scope** (template `Name`s never
  enter `DramlView.Names`, and instances cannot collide). `{Bind .}` binds the DataContext itself (one-way)
  for primitive item collections. Changes propagate: `INotifyCollectionChanged` collections rebuild the
  children (full rebuild, no incremental diffing in v1 — old children are disposed through the normal
  tree-disposal path), and reassigning the ItemsSource property itself (INPC) re-subscribes to the new
  collection. Marshaled to the UI thread like scalar bindings. Non-template `ItemsSource` also works on
  value-capable setters — `<ComboBox ItemsSource="{Bind Names}" />` repopulates its string items on change.
  Commands inside templates resolve against the **item** context; page-level commands belong on item
  view-models (the framework's idiom) — there is deliberately no ancestor-binding lookup.
- **CommandParameter** (added 2026-07-03): `Command="DeleteCommand" CommandParameter="{Bind .}"` (or
  `{Bind Prop}`, or a literal string). Bound parameters are read live at click/CanExecute time.
  `CommandParameter` without `Command` is an error; both are wired together after all attributes are read,
  so their relative order never matters.
- **DataGrid columns** (added 2026-07-03):
  `<DataGrid ItemsSource="{Bind Rows}"><Column Header="Size" Bind="Size" Width="90" Align="Right" Format="N0" /></DataGrid>`.
  `<Column>` is an item child taking `Header` + `Bind` (both required), `Width`/`Flex`, `Align`/`HeaderAlign`,
  `Sortable`, and an optional `Format` applied via `IFormattable` (invariant culture). Row values resolve by
  reflection over the row objects with a per-type `PropertyInfo` cache; because the getter runs during paint,
  a row type missing the property renders a `‹no Prop›` marker instead of throwing a frame down. The grid's
  `ItemsSource` site resets the grid on property reassignment but only invalidates on content changes, so
  selection and scroll survive collection edits. Typed editors and custom-painted cells stay code-only.
- **Grid layout + attached attributes** (added 2026-07-03): `<GridPanel Rows="Auto,*,2*,200" Columns="120,*">`
  parses definition lists (`Auto`, `*`, `N*` star weights, pixel numbers) into `GridDefinition`s, and children
  place themselves with attached attributes — `<Label GridPanel.Row="1" GridPanel.Column="0" GridPanel.ColumnSpan="2" />`.
  The dotted owner prefix must equal the parent element's name; all of a child's attached values apply in one
  composite call (so `SetCell(row, col, rowSpan, colSpan)` gets them together). Orphaned attached attributes
  (on the root, under a parent without attached support, or with a mismatched owner) are positioned errors.
  The same convention is how `DockPanel.Dock`-style placement will be added later.
- **Item children** (added 2026-07-03): an element may declare named non-control child elements handled by its
  registry entry — `<SegmentedControl SelectedIndex="1"><Segment Text="Dark" Icon="Moon" /></SegmentedControl>`
  and `<TabControl><Tab Header="General"><Stack>…</Stack></Tab></TabControl>`. Item attributes are declared and
  validated (unknown attribute, missing required attribute, and a stray control where an item is expected all
  throw with the valid child names listed); `<Tab>` hosts at most one nested control subtree, in which bindings
  work normally.
- `{Bind Prop}` on a bindable attribute: one-way DataContext→control via INPC; two-way for `TextBox.Text`,
  `CheckBox.IsChecked`, `ToggleSwitch.IsOn`, and `Slider.Value` (via the controls' change events).
- `Command="PropName"` on **any element** resolves an `ICommand` property from the DataContext, wires
  `Control.Click`→`Execute()`, and applies `CanExecute()`→`Enabled` at wire-up and on `CanExecuteChanged`.
- **Markup extensions** (added 2026-07-03): `{Name argument}` syntax dispatches to registered extensions.
  Built-ins: `Bind` (special-cased in the loader so its reflection stays under the annotated path) and
  `Token` — `BorderColor="{Token Primary.Base}"` resolves a theme token from a hand-written map
  (all five ColorSets × Base/Hover/Pressed/Foreground plus the surface/foreground/border scalars),
  applies it now, and re-applies on every `ThemeManager.TokensChanged` with the subscription disposed
  alongside the control tree. Consumers register their own via
  `DramlRegistry.RegisterMarkupExtension(name, handler)`. A leading `{}` escapes to literal brace text
  (XAML convention). Unknown extensions and unknown token paths throw, listing the valid names.
- List-ish controls (`ComboBox`) take `Items="A;B;C"` (semicolon-separated) in v1.

Out of scope (explicit): styles/resources, data templates, triggers, event handlers (commands cover
activation), hot reload, Grid row/column definitions, markup extensions beyond `{Bind}`, and DataGrid
columns (need a row-object binding design, not just column declarations).

## Components

- `DramlView` (public): `Parse(string xml, object? dataContext = null)` and `LoadFile(string path, object?)`
  (both `[RequiresUnreferencedCode]`); exposes `Control Root`, `T Find<T>(string name)`,
  `IReadOnlyDictionary<string, Control> Names`.
- `DramlRegistry` (public, static): element table. Entry = factory + attribute map (`name → DramlSetter`) +
  allows-children flag + optional item-child handlers (`name → DramlChildHandler`). Consumers extend via
  `RegisterElement(name, factory, setters, allowsChildren, children)` and remove via `UnregisterElement(name)`.
  35 built-in elements — containers: Stack, Inline, Panel, Center, WrapPanel, UniformGrid, ScrollViewer, Card,
  GridPanel (rows/columns + attached placement), DockPanel (`DockPanel.Dock` attached), Field (label/hint/
  error/required wrapper); leaves: Label, Button, TextBox, CheckBox, RadioButton, ToggleSwitch, Slider,
  ProgressBar, Icon, Divider, Badge, ComboBox, PasswordInput, NumberInput (Value commits on submit), Textarea,
  DatePicker (ISO date literals, two-way SelectedDate), Alert, Avatar, Spinner, Skeleton, ImageView (Source
  loads loudly); item hosts: SegmentedControl (`<Segment>`), TabControl (`<Tab>`), DataGrid (`<Column>`).
- `DramlChildHandler` / `DramlChildContext` (public): declares an item child's allowed attributes and whether
  it hosts nested control content; the context gives typed attribute access (`Require`, `IntAttribute`,
  `EnumAttribute<T>`, …) and `BuildContent()` for the single nested subtree. Validation failures throw
  `FormatException`, converted by the loader to positioned `DramlParseException`s.
- `DramlAttachedHandler` / `DramlAttachedContext` (public): a container's attached-attribute surface —
  declared suffixes, applied per child as one composite call with typed access to the collected values.
- `DramlMarkupExtension` / `DramlExtensionContext` (public): `{Name argument}` handlers. The context exposes
  the target control, attribute name, argument, DataContext, `ApplyValue(object?)` (the attribute's typed
  value site — registry setters with value support, plus the common `BorderColor`), and `Track(IDisposable)`
  for subscriptions that must die with the tree. Attributes without a typed value site reject extensions.
- `DramlSetter` (public): typed setter factories `Int`, `Double`, `Bool`, `String`, `Enum<TEnum>`, `Color`;
  built-in entries additionally carry binding support (boxed-value applier + optional change subscription).
- `DramlBuilder` (internal): walks the XDocument, applies the registry, resolves `{Bind}`/`Command`, builds
  the name scope.
- `DramlBinding` (internal): string-path INPC binding (PropertyInfo-based), marshals via
  `MessageLoop.IsRunning`+`BeginInvoke` like `Binding<TSource,TProp>`, reentrancy-guarded write-back.
  Bindings and command subscriptions register through `BindingExtensions.Track`, so window tree disposal
  cleans them up.
- `DramlParseException` (public): message + `Line`/`Column`.

## Data flow

xml string → `XDocument` (line info, DTD off) → validate root → recursive build:
element → registry lookup (miss = error) → factory() → per attribute: common-attr handler, else registry
setter (miss = error), `{Bind}` → DramlBinding, `Command` → command wire-up → children recurse →
`container.Add(child)` → name scope entries → `DramlView`.

## Error handling

Every failure throws `DramlParseException` with the `IXmlLineInfo` position: malformed XML (wrapped
`XmlException`), wrong root, zero/multiple root children, unknown element, unknown attribute, unconvertible
value, children under a leaf, `{Bind}` on a non-bindable attribute, `{Bind}`/`Command` without a DataContext,
missing DataContext member, non-ICommand command property, duplicate `Name`, unknown markup extension (lists
the registered names), unknown theme-token path, extension on an attribute without a typed value site,
attached-attribute misuse (orphaned on the root or item content, owner not matching the parent, parent
without attached support, unknown attached property, malformed dotted name, bad value), and for item
children: unknown item attribute, missing required item attribute, a control element where an item is
expected (the message lists the valid child names), and multiple control children where one is allowed.

## Testing

71 headless unit tests (`DramlTests`, no HWND): DataGrid columns (values, formats, missing-property marker,
required attributes), repeaters (per-item DataContext, isolated names, collection
change + reassignment, `{Bind .}`, error matrix), CommandParameter (literal/bound/without-Command), bindable
state/selection, the breadth elements, WatchFile end-to-end against a real file (initial parse, rebuild on
save, error callback, stop-on-dispose), grid definitions and attached cell placement (asserted via arranged
child geometry, including spans), composition and nesting, every converter (int, double, bool,
enum, color in all three hex forms, margin/padding shorthand), name scope, one-way and two-way binding,
command wiring incl. CanExecute, item children (segments, tabs with bound content, consumer child handlers),
markup extensions (`{Token}` initial apply + live theme refresh + unsubscription after tree disposal, brace
escape, consumer extensions), consumer `RegisterElement` extensibility, xmlns tolerance, and every error path
above (line numbers asserted on representative cases), plus DTD/XXE rejection. AOT behavior verified
separately by a NativeAOT publish-and-run probe (see Decision summary).

## Compiled views (added 2026-07-04)

The `.drui` source generator (`Darkraise.Win32UI.Generators`) now speaks the draml language: the same markup
compiles at build time instead of parsing at runtime.

- **Wiring**: reference the generator project with `OutputItemType="Analyzer" ReferenceOutputAssembly="false"`
  and declare markup as `<AdditionalFiles Include="**/*.draml" />` (both `.drui` and `.draml` extensions are
  accepted).
- **Output**: each file emits `public partial class <FileName> : ViewBase<TVm>` (global namespace, class name =
  file name) whose `BuildView` is straight-line construction — `new` + typed property assignments driven by a
  compiled schema, no registry lookup, no reflection. The root element must carry `ViewModel="Full.Type.Name"`,
  and that type must derive from `Darkraise.Mvvm.DarkraiseScreen` — the `ViewBase<TVm>` generic constraint,
  surfaced as a draml-level error (DRUI012) instead of a cryptic generated-code failure.
- **Compiled `{Bind}`**: one-way INPC re-push through a generated `PropertyChanged` handler (marshaled via
  `DramlRuntime.Marshal`, unhooked via `DramlRuntime.Track` on tree disposal); two-way exactly where the runtime
  language is two-way, with re-entrancy guards on write-back.
- **Compiled `Command`/`CommandParameter`**: `Click` → `Execute`, `CanExecute` → `Enabled` at wire-up and on
  `CanExecuteChanged`; `{Bind X}` parameters are read live at click/CanExecute time.
- **AOT**: the generated code reflects over nothing, so compiled views need **no `TrimmerRootAssembly`** —
  empirically verified 2026-07-04 with a NativeAOT-published probe (plain Win32UI reference, zero rooting): the
  native binary built the view, a bound Label followed INPC changes, and `Enabled` followed
  `RaiseCanExecuteChanged`, exiting 0. This retires the rooting requirement for build-time views; runtime
  `DramlView.Parse` still needs it.
- **Boundary (DRUI008)**: runtime-only features are compile errors pointing to `DramlView.Parse`/`LoadFile`:
  `ItemsSource`/`<ItemTemplate>` repeaters, `DataGrid`, `ImageView`, and non-`Bind` markup extensions
  (`{Token ...}`, consumer extensions). `Name` is accepted but has no compiled meaning (no `Find<T>` scope).

Diagnostics (all errors, category `Drui`):

| ID | Title |
|---|---|
| DRUI001 | Invalid .drui XML |
| DRUI002 | Unknown .drui element |
| DRUI003 | Missing required .drui attribute |
| DRUI004 | Empty .drui view |
| DRUI005 | Unknown .drui attribute |
| DRUI006 | ViewModel type not found |
| DRUI007 | ViewModel property not found |
| DRUI008 | Feature not supported in compiled draml views |
| DRUI009 | Invalid .drui attribute value |
| DRUI010 | Attribute does not support {Bind} |
| DRUI011 | CommandParameter without Command |
| DRUI012 | ViewModel does not derive from DarkraiseScreen |
| DRUI013 | Invalid .drui element content |
| DRUI014 | Command property is not an ICommand |

## Follow-ups (not in this work)

- ~~Align the `.drui` generator to the draml language definition~~ — done 2026-07-04 (compiled bindings +
  commands; the AOT rooting requirement for build-time views is gone — see "Compiled views" above).
- Styles/resources (likely obviated by `{Token}` + composite `RegisterElement` elements — revisit only if
  real markup gets verbose).
- ~~DataGrid columns~~ — done 2026-07-03 (`<Column>` item children + reflective row values).
- ~~DockPanel.Dock placement~~ — done 2026-07-03 (via the attached-attribute convention).
- ~~Grid with row/column definitions + attached attributes~~ — done 2026-07-03 (`GridPanel`, `DramlAttachedHandler`).
- ~~Items-as-child-elements~~ — done 2026-07-03 (`DramlChildHandler`; SegmentedControl + TabControl).
- ~~Markup-extension plug-ins~~ — done 2026-07-03 (`RegisterMarkupExtension`; `{Token}` built-in).
- ~~Demo page + getting-started section~~ — done 2026-07-03 (demo "Draml" playground page; getting-started §10).
