# Win32UI design specs

Per-control design specifications, one file per category. Every spec complies with the
[design system](../design-system.md) — the shared baseline for tokens, surfaces, interaction states, motion, and the
§2 current-item marker. If a spec and the design system disagree, the design system wins.

For a single-page inventory of every control (purpose, functionality, variants) plus the set-rationalization notes
(consolidation candidates and the direction of the set), see the [controls catalog](controls-catalog.md).

| Spec                                | Controls                                                                                                       | Description                                                                                       |
|-------------------------------------|----------------------------------------------------------------------------------------------------------------|---------------------------------------------------------------------------------------------------|
| [Actions](actions.md)               | Button, ButtonGroup, SplitButton, Toggle, ToggleSwitch, Swap                                                   | The controls that make things happen — flat on their host surface, never shadowed.                |
| [Text input](text-input.md)         | TextBox, Textarea, InputGroup, NumberInput, PasswordInput, TagsInput, InputOTP, HotkeyInput, Field             | The wells of the raise ladder: sunken fields with announced edit mode and labels in `Field`.      |
| [Date & time](date-time.md)         | DateInput, TimePicker, DatePicker, Calendar                                                                    | Typing-first pickers for points in time; the popover grid is only an accelerator.                 |
| [Selection](selection.md)           | CheckBox, RadioButton, RadioGroup, ComboBox, MultiSelect, ListBox, SegmentedControl, CascadeSelect, FilterChip | Picking one or more values from a known set, from a yes/no bit to a hierarchical path.            |
| [Range & pickers](range-pickers.md) | Slider, RangeSlider, AngleSlider, RatingGroup, ColorPicker                                                     | Choosing a value from a continuum: recessed track, accent fill, one solid-accent handle.          |
| [Status & indicators](status.md)    | Badge, Avatar, Kbd, Stat, Spinner, Skeleton, ProgressBar, CircularProgressBar, Steps, NotificationBell         | Read-only signals of state and progress — they inform, they never interrupt.                      |
| [Feedback](feedback.md)             | Alert, Banner, NotificationBanner, Toast, Highlight, Marquee, EmptyState                                       | Surfaces that tell the user what just happened, from inline alerts to transient toasts.           |
| [Overlays](overlays.md)             | Tooltip, HoverCard, Popover, DropdownMenu, ContextMenu, CommandPalette                                         | Light floating surfaces anchored to a trigger — hover, click, and right-click layers.             |
| [Modals & dialogs](modals.md)       | ModalDialog, AlertDialog, Drawer, Sheet, WindowDialog, file dialogs                                            | Interruptions that claim full attention: scrim, focus trap, strict dismissal hierarchy.           |
| [Window & shell](window-shell.md)   | Window chrome, WindowTitleBar, TrayIcon, StatusBar                                                             | The outermost frame of the application: custom chrome, title-bar slots, tray presence.            |
| [Containers](containers.md)         | Card, Collapsible, Accordion, Resizable, Carousel, Divider, Panel, ScrollViewer                                | Grouping and structuring content on the page: raised cards, disclosure, scroll hosts.             |
| [Navigation](navigation.md)         | Sidebar, MenuBar, TabControl, ToolBar, AppBar, Breadcrumb, Pagination                                          | Answering "where am I / where can I go" — the §2 current-item marker shows the current place.     |
| [Data](data.md)                     | DataGrid, TreeView, Chart                                                                                      | Turning large structured sets — rows, hierarchies, series — into scannable, virtualized surfaces. |
| [Code](code.md)                     | CodeDisplay                                                                                                    | Source code as first-class content: sunken mono wells with the shared syntax palette.             |
| [Media & motion](media-motion.md)   | Icon, QrCode, SignaturePad, CountdownTimer, Animate, Transition                                                | Imagery, generated graphics, and animation under the motion-is-causality rule.                    |
| [Layout](layout.md)                 | Box, Border, Label, Stack, Inline, Center, Grid, GridPanel, DockPanel, WrapPanel, UniformGrid, Spacer          | The invisible skeleton that owns all spacing and structure; only Box and Border paint.            |
