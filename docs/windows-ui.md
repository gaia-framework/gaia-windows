# Windows UI layout

The desktop app uses WinUI controls, theme resources and the existing view models.
Keep layout decisions in XAML or presentation code; backend and provider contracts
belong in the shared services and SDK.

## Pages and navigation

Use `PageTitleStyle` and `PageDescriptionStyle` from `Styles/Layout.xaml` for page
headings. Use a `CommandBar` with dynamic overflow for page commands, or a
`WrapPanel` for small groups of labeled actions. Avoid fixed minimum widths that
force the entire page beyond a narrow window.

The shell switches between minimal, compact and expanded navigation. Minimal
navigation reserves space above the page for the menu button. Route changes keep
the selected navigation item in sync, including Settings subpages. Footer actions
use `ItemInvoked` so keyboard activation follows the same path as pointer input.

Voice Chat chooses its layout from the available page width, after accounting for
navigation. Its visual states belong to the page's root Grid. When stacking cards,
assign each card a separate row and span the available columns.

## Watchers

Open **Watchers** in the navigation pane to create, search, pause and resume standing observations. Select an item to read its latest decisions, delivery status and observation gaps. The editor supports tool and device-event sources. Select **Device rules** to manage a delegated native rule in Connected Devices. A watcher notification opens the corresponding history.

## Card grids and page actions

Let `StaggeredPanel` own column widths and row/column spacing. Its item containers
and card templates should stretch without fixed widths or duplicate outer margins;
otherwise the arranged column can clip a card's rounded edge. Reserve room for the
scrollbar and check both a single-column window and a full-width grid.

Place standalone page command bars at the left edge of the content. Preserve native
overflow for narrow windows. Avoid stacking a toolbar bottom margin with the page's
row spacing. A toolbar beside a heading may remain right-aligned in the wide layout.

## Dialogs

In chat or the image library, choose **Use for edit** on a saved image, then **Select area** in the composer. The server must advertise a mask-capable editor and the conversation must support the image-editing tool. Brush over the parts you want to change. Erase and Undo refine the selection, and zoom or pan to reach small details. Keyboard users can focus the image, move the brush with the arrow keys, and press Space to paint.

Choose **Use selection**, select an editor, describe your change and send. Review the normal tool approval before generation. Clear the selection to request a whole-image edit. The thumbnail shows the selected area, and downloading the original returns the unchanged image.

Use `DefaultContentDialogStyle` and native primary/close buttons. Destructive
confirmation dialogs should default to Cancel. Give long forms a scrolling region
and keep their closing actions reachable outside it.

`DialogViewportBehavior.ContentWidth` and `ContentHeight` specify preferred content
bounds. The behavior constrains these bounds to `XamlRoot.Size`, updates them when
the window is resized, and releases its root subscription when the dialog closes
or unloads. Apply it to the dialog; its root content should stretch horizontally.
The content must still wrap or stack internally rather than imposing a wider fixed
width. The helper reserves space for dialog chrome, but long titles and increased
text scaling still need a visual check.

## Connected Devices

The Devices tab keeps identity, capabilities and a four-field status summary
visible. Expand **Available actions and events** for availability and delivery
policies, or **Device details** for identifiers, components, recent events,
health, runtime identity and access settings. Offline devices must not present
their last reported components or actions as currently available.

Search and sort affect the device list, not fleet totals. Event and command
history filters run on the server; **Load more** keeps the applied query and time
range. Time bounds are optional and use local date/time controls, converted to
UTC for the API. The end must be later than the start. History links open the
selected device or its related history, with a Back action to restore the prior
filters.

Live camera cards also show unavailable publishers and explain why Start is
disabled. Refreshing status never repeats a camera operation.

## Review checklist

- Inspect the page at expanded, compact and minimal navigation widths, and at a
  short window height. Resize open dialogs in both directions.
- Check light, dark and high-contrast themes and increased Windows text scaling.
  Use `ThemeResource` brushes instead of fixed foreground/background pairs.
- Use Tab, Shift+Tab, Enter and Escape. Give icon-only controls an automation name
  and tooltip, and update names when an action changes, such as Send to Stop.
- Check loading, empty, populated and error states. Long names, instructions and
  backend messages must wrap or trim intentionally.
- Run the Release solution build, tests and Debug WinUI builds used by CI. Record
  any manual checks that remain outstanding in the PR.
