# Settings window: one structure, two native looks (2026-10-14)

The question: how should the Windows Settings window look native on Windows 11 and still share as much of the Mac's style and layout as makes sense? This page records what each side does, the Windows 11 references and the decision. ROADMAP 6.34.

## The Mac (macos/Sources, at c4729a7)

`SettingsWindow.swift` (`SettingsPage`, `SettingsView`), `SnippetsSettings.swift` (redone in f28624c), `ExtensionsSettings.swift`, and the screenshots in `docs/manual/images/settings/`:

- **Sidebar** (228 pt, behind-window material): "Search settings…" at the top, then three groups. The app group is General, Commands & Hotkeys, Keywords, Import & Export, Privacy & Permissions and About. "Features" is AI, Clipboard History, Snippets, Quicklinks, Calendar and Raycast Extensions. "Extensions" has one entry per installed extension. Each entry is a 22 pt rounded tile with a two-colour gradient and a white SF Symbol, plus a 13 pt title. The tile colours, symbol, title, one-line summary and search words are a table in `SettingsPage`.
- **Toolbar**: back and forward in a capsule.
- **Page header**: centred. A 44 pt tile, a 20 pt bold title and a 12.5 pt secondary summary of one sentence ("Hotkeys, startup, where the palette opens and what root search includes.").
- **Rows**: a grouped `Form`. Each section header sits above an inset rounded group, and rows inside it are split by hairlines. Labels are short ("Size", "Start fresh after", "Double-tap to open") with the control on the right. Explanations go in a `Hint` at the bottom of the group, as a footnote of one to three lines, never under each row. A choice of three is a segmented control (Size).
- **Master-detail** for collections. Snippets has a searchable list (280 pt) with the keyword as a chip. The editor shows the name as a 20 pt title, a "12 words · asks for 1 argument" line, pin, duplicate and delete buttons, and a "Details" card with Keyword and Tags rows that each carry a one-line hint. Below it come the text with "Insert Placeholder" and a dashed preview. A bottom bar holds "Expand keywords as I type" and Expansion Options. Quicklinks and each extension's page use the same pattern.

## Windows before this (c4729a7, `--snapshot-settings`)

- **Pages**: 12 flat pages in a list, with no groups, page subtitle or page icon.
- **Cards**: every setting is its own 68 px card, with a description of up to four lines (General's first card has 52 words), so a page holds about six settings.
- **Lists**: Snippets and Quicklinks are a flat list inside a card, edited in a modal dialog.
- **Title bar**: it shows the .ico's 16 px frame, which is a blur.

## Windows 11 references

- **Windows 11 Settings**: the back button and app title sit in the 48 px title bar. The navigation pane has coloured icons and 36 px items, the selected item has a 3×16 accent pill, and "Find a setting" is at the top. The page title is a 28 px breadcrumb, and cards are 4 px apart within a group.
- **PowerToys Settings**: one page per module. Its header gives the module icon, title and description. Then come `SettingsCard` / `SettingsExpander` rows from the Windows Community Toolkit, which have an icon, a header, an optional description and the control on the right. An expanded expander lists its sub-rows split by 1 px lines, in one surface.
- **Metrics (WinUI)**:
  - Corners: 4 px (`ControlCornerRadius`) and 8 px for layers.
  - Strokes: 1 px.
  - Type: Body is 14 px Segoe UI Variable, Caption 12, BodyStrong 14 semibold, Title 28 semibold.
  - Spacing: 28 px between groups.
- **Tokens**: WPF's Fluent theme (`ThemeMode`, .NET 9+) has them under the same names, as `…Brush`.

| Token | Light | Dark |
|---|---|---|
| `SolidBackgroundFillColorBase` (under Mica, or without it) | #F3F3F3 | #202020 |
| `LayerFillColorDefault` (the content pane) | #80FFFFFF | #4C3A3A3A |
| `CardBackgroundFillColorDefault` | #B3FFFFFF | #0DFFFFFF |
| `CardStrokeColorDefault` | #0F000000 | #19000000 |
| `ControlFillColorDefault` | #B3FFFFFF | #0FFFFFFF |
| `TextFillColorPrimary` / `Secondary` | #E4000000 / #9E000000 | #FFFFFF / #C5FFFFFF |
| `AccentFillColorDefault` | accent, dark 1 | accent, light 2 |
| `SubtleFillColorSecondary` (hover, selection) | #09000000 | #0FFFFFFF |

## What's shared, and how

**Decision: share the page structure as data, and the rows as a written contract.**

1. **Pages are data: `shared/settings-pages.json`.** For each page it holds:
   - the id, title and one-line subtitle,
   - the sidebar group and order,
   - the search words,
   - the icon: an SF Symbol name for the Mac and a Segoe Fluent Icons code point for Windows,
   - the tile's two colours,
   - which platforms have the page.

   It was seeded word for word from the Mac's `SettingsPage`. Windows reads it at run time: an embedded resource, parsed once when Settings first opens, about 3 KB and 14 pages. It's the one place for the titles, subtitles, colours and order, and both windows open on the same map.

   The Mac doesn't read it yet, because the Mac mustn't change in this round. To adopt it, the Mac would add the file to the app bundle and replace `SettingsPage`'s `title` / `symbol` / `colors` / `summary` / `keywords` switches with a lookup by `rawValue`, keeping the enum for navigation. Until then, a wording change goes in both places (PARITY says so).
2. **Rows follow a contract, not a file.** A row is a control bound to a settings key, built in code by a dozen files on Windows (other tracks add cards all the time) and by SwiftUI views on the Mac. A rows-in-JSON layer would need an id on every row on both sides and a lookup for every label. It would double the places to edit, and it still couldn't describe the controls. The rules both shells follow:
   - Groups have the Mac's names and order where a feature exists on both ("Hotkeys", "Palette", "Startup", "Search"…).
   - A row's label is short: a noun or a verb phrase, sentence case, ≤ 45 characters. It uses the same words as the other shell for the same setting.
   - The secondary line is optional and at most one sentence (≤ 110 characters). Anything longer goes into the group's footnote.
   - Footnotes are secondary text under the group, the Mac's `Hint`.

   On Windows the footnote rule is enforced in code. `SettingsGroups` moves a card's description under its group when it's longer than one sentence, so cards added by other code follow the rule with no edits. The Mac follows it by hand, as it does today.

## How Windows draws it (native, with the Mac's structure)

- **Navigation**:
  - It has the Mac's three groups with "Features" and "Extensions" captions.
  - Each entry is a 20 px tile with the page's two colours and a white Fluent glyph, and a 14 px title.
  - Items are 36 px tall, with Windows' accent pill and a subtle fill when selected.
  - The tile is the Mac's. Windows 11 Settings colours the glyph itself; a tile reads the same in light and dark, so the tile won.
- **Title bar**: a back button (Alt+←, Alt+→ and the mouse's back and forward buttons also work), then the app icon from its largest frame, then "BetterPalette Settings". The caption buttons are the system's.
- **Page header**:
  - It's left-aligned, as in Windows 11 Settings and PowerToys: a 48 px tile, a 28 px semibold title and the subtitle under it in secondary text.
  - An extension's page uses a breadcrumb title, "Raycast Extensions › SVGL".
  - The Mac centres its header. That's a macOS habit; Windows reads from the top-left.
- **Groups**:
  - Each group is one card surface. Its rows are split by the 1 px card stroke, and only the group's outer corners are rounded (4 px). This is the look of an open `SettingsExpander`, and of the Mac's grouped form.
  - There are 28 px between groups, with a 14 px semibold header.
  - Rows are at least 48 px tall, with 16 px padding and a 16 px Fluent icon. PowerToys keeps icons; the Mac has none.
  - Windows 11's own pages use separate cards 4 px apart. Joined rows are denser and match the Mac, which is what this window needed most.
- **Footnotes**: 12 px secondary text, 14 px in from the group's edge. Each moved description starts with its row's label in semibold, so it can still be traced to its row.
- **Master-detail** for Snippets:
  - The page holds a list of 280 px with a search box and +, and an editor. The editor has the name as a 20 px title, the word count, pin, duplicate and delete, a "Details" group with Keyword and Tags, the text with "Insert placeholder", the preview and formatting.
  - Every edit is saved as you go, as on the Mac. There's no dialog.
  - It sits in a card on the page, because Windows Settings pages scroll as a whole. The expansion settings follow as ordinary groups, where the Mac has a bottom bar and a popover. "Find a setting" can reach a row on the page, but not one inside a popover.
- **Mica** behind the window. The content pane is `LayerFillColorDefault` with an 8 px top-left corner. Light and dark both come from the Fluent theme's brushes, and the caption buttons follow Windows' app mode.
- **Segmented control** (added 2026-10-15, where the Mac has `.pickerStyle(.segmented)`: Size). WPF's Fluent theme has none and the toolkit's `Segmented` is a package, so it's a small `SegmentedControl` (a ListBox) in `SettingsControls.cs`, drawn in `SettingsTheme.xaml` as WinUI's Segmented: a 32 px track in `ControlAltFillColorSecondary` with a 1 px stroke, the selected option raised (`ControlFillColorDefault`, `ControlElevationBorder`) with a 16×3 accent pill under its label, equal widths. One tab stop; ←/→, Home and End move the selection; Windows' two-ring focus visual; a list of selectable items to UI Automation, named after the row. `Segmented(name, …)` in `SettingsWindow.Extras.cs` makes one in code.
- **A page per installed extension** (added 2026-10-15, the Mac's `ExtensionPage`). Under "Extensions" in the sidebar, each with its own icon (decoded off the UI thread after the first frame, kept by the window only). Its header is the icon, "Raycast Extensions › Title" (the crumb goes back to the overview) and the description. Then PowerToys' "Enable …" row (the Mac's toolbar switch), Preferences, Commands (alias, hotkey, on/off; a command's own preferences under a chevron), What it can do (with a footnote on the sandbox) and About (author, installed, source link, updates, folder, sign out, uninstall). A page is built the first time it's shown; the overview is filled the first time it's shown or searched; the sidebar is virtualized in its groups. "Find a setting" lands on the extension's overview row, which opens its page. The overview's rows are WinUI's clickable SettingsCard (`IsClickEnabled`: chevron, hover, Enter / Space, a button to UI Automation).
- **Not adopted**: forward in the title bar, which Windows 11 Settings doesn't have either; it's on Alt+→.

**Quicklinks** use the same master-detail as Snippets: the list, then the name as a title, then Link (with File… and Folder…), Keyword, Open with, Tags and Icon.

## Cost (measured with `--perf`)

Before this change, opening Settings took about 540 ms warm, and the window left 83 MB resident once closed. Both were over the budgets.

Most of the open time went on laying out every row of General: some 70 rows, each a Fluent control template. Most of what stayed resident was pages the window had touched; the window itself is released.

The fixes:
- A page now lays out one screenful first and the rest after the first frame (`PagePanel`).
- The AI sections are built when they're first needed.
- After closing, a second trim releases the working set (`PaletteWindow.TrimAfterSettings`).

Now it opens in 234 ms warm, and 25 MB is resident after the palette's next use (`windows/README.md` → Settings window).
