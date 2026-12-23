![RetroBar screenshot](https://raw.githubusercontent.com/dremin/retrobar/master/retrobar-preview.png)

# RetroBar
[![Current release](https://img.shields.io/github/v/release/dremin/RetroBar)](https://github.com/dremin/RetroBar/releases/latest) ![Build status](https://github.com/dremin/RetroBar/workflows/RetroBar/badge.svg)  [![Discord](https://img.shields.io/badge/discord-white?logo=discord)](https://discord.gg/8bGuPmerxC)

Pining for simpler times? RetroBar teleports you back in time by replacing your modern Windows taskbar with the classic Windows 95, 98, Me, 2000, XP, or Vista style.

RetroBar is based on the [ManagedShell](https://github.com/cairoshell/ManagedShell) library for great compatibility and performance.

## Requirements
- Windows 7 SP1, Windows 8.1, Windows 10, or Windows 11
  - Fresh installs of Windows 7 may require additional Windows updates. See [#1319](https://github.com/dremin/RetroBar/issues/1319) for details.
- Microsoft .NET Desktop Runtime - When using the RetroBar installer, this is automatically downloaded and installed if necessary. If you're using the portable version, you will be prompted to download on first launch.

## Features
- Replaces default Windows taskbar with classic layout
- Native notification area with balloon notification support
- Native task list with UWP app support and drag reordering
- Quick launch toolbar
- Start button opens modern start menu
- Ability to show or hide the clock
- Ability to auto-hide the taskbar
- Locked and unlocked taskbar appearances
- Display taskbar on any side of the screen (even on Windows 11)
- Resizable taskbar with support for multiple rows
- Option to display the taskbar, notification area, and clock on multiple monitors
- Ability to show Vista-style window thumbnails
- Customizable XP-style collapsible notification area with drag reordering
- Input language and keyboard layout switcher
- Custom theme support

## Included themes
- System (Classic, XP, and Vista)
- Watercolor
- Windows 95-98
- Windows Me
- Windows 2000
- Windows XP:
  - Classic
  - Blue
  - Olive Green
  - Silver
  - Royale
  - Royale Noir
  - Embedded Style
  - Zune Style
- Windows Longhorn Aero
- Windows Vista:
  - Aero
  - Basic
  - Classic

Looking for more themes? [Check out the great community-made RetroBar themes on DeviantArt](https://www.deviantart.com/tag/retrobar), and the theme-repository channel on [our Discord](https://discord.gg/8bGuPmerxC)!

## Supported languages
- Arabic (العربية)
- Basque (euskara)
- Belarusian (беларуская)
- Bulgarian (български)
- Catalan (català)
- Chinese (Simplified) (中文(简体))
- Chinese (Traditional) (中文(繁體))
- Croatian (hrvatski)
- Czech (čeština)
- Danish (dansk)
- Dutch (Nederlands)
- English
- English (United Kingdom)
- Finnish (Suomi)
- French (français)
- German (Deutsch)
- Greek (ελληνικά)
- Hebrew (עברית)
- Hungarian (magyar)
- Icelandic (íslenska)
- Indonesian (Indonesia)
- Italian (italiano)
- Japanese (日本語)
- Korean (한국어)
- Latvian (latviešu)
- Lithuanian (lietuvių)
- Luxembourgish (Lëtzebuergesch)
- Macedonian (Македонски)
- Malay (Melayu)
- Maltese (Malti)
- Norsk (bokmål)
- Persian (فارسی)
- Polish (polski)
- Portuguese (português)
- Romanian (română)
- Russian (русский)
- Serbian (Cyrillic) (српски)
- Serbian (Latin) (srpski)
- Slovak (slovenčina)
- Spanish (español)
- Swedish (svenska)
- Thai (ไทย)
- Turkish (Türkçe)
- Ukrainian (українська)
- Vietnamese (Tiếng Việt)
- Welsh (Cymraeg)

## Custom languages and themes
RetroBar supports custom languages and themes. You may install community-made theme files that you have downloaded in RetroBar Properties > Advanced.

You may manually install custom languages or themes by creating a `Languages` or a `Themes` directory in `%localappdata%\RetroBar`, and placing valid `.xaml` language or theme files there.

Themes use the XAML `ResourceDictionary` format. When creating a new theme, [view the included example themes](https://github.com/dremin/RetroBar/tree/master/RetroBar/Themes) to get started.

## Open-Shell Menu users

You may need to adjust some Open-Shell Menu settings for the best compatibility with RetroBar. We recommend the following settings:

- Controls > Windows Key opens > Open-Shell Menu
- Menu Look > Align start menu to working area

## Customizations in this fork

This fork adds a few personal-use options on top of upstream RetroBar. All of them
live in **Properties** (right-click the taskbar → Properties).

> **Build 2** (current) adds the pinned-but-closed app buttons, the compact layout
> options, the Windows XP style notification area with Windows tray syncing, and the
> 50%–200% taskbar scale range. Build 1 added the pin order, custom Start text and the
> dark menus/dialogs described further down.

### Preserve original taskbar pin order
*Properties → Taskbar → “Preserve original taskbar pin order”* (off by default).

When enabled, taskbar buttons are ordered the way your Windows taskbar pins are
ordered: pinned apps come first, in their exact pinned order, followed by the other
running windows.

The order is read from the same place Explorer keeps it:
`HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband` — the binary
`FavoritesResolve` value holds the ordered pins. It is **not** a list of length-prefixed
records: every pin is a complete shell link file image, each starting with the 20 byte
header `4C 00 00 00 01 14 02 00 00 00 00 00 C0 00 00 00 00 00 00 46`. Splitting the
value on that header gives the pins in exactly the order they appear on the taskbar,
left to right.

Each entry normally targets the pin's `.lnk` in
`%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar` (or in
`ImplicitAppShortcuts\<hash>\`), which is where the target and icon are read from. Pins
that have no shortcut at all (packaged apps, some Chrome/Steam app pins) are read from
the entry image itself: its target and `shell:AppsFolder\<AUMID>` argument. Entries whose
shortcut no longer exists are dropped, because Windows does not show them either and
keeping them would shift every pin after them.

Windows are matched to pins by **executable** — full path first, then file name, then
the name without extension — and only then by `AppUserModelID` for packaged apps that
have no executable of their own. Window titles are never used. The list is refreshed
automatically when shortcuts change and re-read every few seconds, so pinning or
reordering in Windows is picked up without restarting RetroBar.

If the buttons appear mirrored (right to left) compared to your Windows taskbar on a
particular machine, switch on *Properties → Taskbar → “Reverse the pinned button
order”*.

> The undocumented `IPinnedList3` COM interface (`0dd7984b-777b-4cc1-9013-0543bf60b75e`)
> exposes the same list, but its vtable changes between Windows builds; calling it from
> a third-party process is a good way to crash Explorer. The registry representation is
> the exact order Explorer writes and is what this implementation reads.

### Pinned apps that are not running
*Properties → Taskbar → “Show pinned apps that are not running”* (off by default).

Adds a taskbar button for every pinned app that has no open window, in the same place
its window would appear. It is only enabled while **Preserve original taskbar pin
order** is on, because the button positions come from the same pin list.

The button list is the pinned list itself, in the taskbar order Explorer stores:

- the order comes from `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband`,
  value `FavoritesResolve`, which is a run of complete shell link images, one per pin,
  **left to right on the taskbar** (see above for the header that splits them);
- a classic app's entry targets its `.lnk` in
  `%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar` (or
  `ImplicitAppShortcuts\<hash>\`), which is where the target and icon come from;
- a packaged app's entry has no file at all — those pins are resolved through the shell
  (`shell:AppsFolder\<AUMID>`) for their name and icon, and launched with
  `IApplicationActivationManager`.

A running window is matched to a pin by executable first (full path, file name, name
without extension) and only then by AppUserModelID for packaged apps — never by window
title — so a running app fills its own slot instead of appearing twice. Windows
of apps that are **not pinned always go to the right of all pinned buttons**, exactly
like the Windows taskbar. Turning on *Properties → Advanced → Debug logging* writes
the resolved pin list (`PinnedTaskbarOrder: pin 0: …`) to the RetroBar log.

How those buttons look is selectable right below the option:

- **Icon and name** (default): reads like a normal task button,
- **Icon only**: just the application icon,
- **Name only**: just the shortcut name,

plus **“Dim pinned apps that are not running”**, which renders them slightly
transparent so they are easy to tell apart from running apps. In **Icon only** mode the
closed pinned buttons shrink to an icon-sized box as well, instead of keeping the full
task button width with a clipped icon. Clicking a button launches the app; the context
menu has *Open*, *Open file location*, *Unpin from taskbar* and *Move pinned button
left/right*. The buttons
keep their place while the app starts, so the taskbar does not reflow, and
`Win`+`1…9` numbering follows the buttons you see.

### Pinning, unpinning and arranging from the taskbar
Right-click a running app's taskbar button: **Pin to taskbar** appears when it is not
pinned, **Unpin from taskbar** when it is. Pinning writes a shortcut into the standard
Windows pinned folder (`%AppData%\Microsoft\Internet Explorer\Quick Launch\User
Pinned\TaskBar`), so the app is pinned for Explorer too; unpinning removes that
shortcut, and pins that have no shortcut of their own (packaged apps) are simply hidden
in RetroBar instead of touching Windows' state.

With **Preserve original taskbar pin order** and **Show pinned apps that are not
running** enabled, pinned buttons can be dragged to a new position, or moved one place
with *Move pinned button left/right*. A dropped button lands in the slot you dropped it
on: the drop position is translated into "how many different pinned apps start before
this point", so a pinned app that is currently running (whose button is a normal window
button) counts as a pin too. Before, only the closed-app placeholders were counted, which
made a drag to the right jump somewhere random or all the way to the left.

The arrangement is saved in RetroBar's settings (`PinnedAppOrder`) and applied on top of
the order Windows reports, so newly pinned apps still appear in their Windows position
after the arranged ones, and a rearranged list is never silently reverted.

**Lock the button order** (on by default) stops task buttons and tray icons from being
dragged at all, so the order cannot change by accident. Deliberate rearranging still
works: turn the lock off to drag, or use *Move pinned button left/right* in a button's
context menu, which works whether the lock is on or off.

RetroBar deliberately does not write the `Taskband` registry value: Explorer treats it
as a cache of its own in-memory pin list and rewrites it, so an outside write would be
overwritten — and a malformed write can leave the user with missing or broken pins.

### Compact layout
*Properties → Taskbar → “Compact layout”* — three independent toggles (all off by
default, so themes look exactly as before):

| Option | Effect |
| --- | --- |
| **Narrower task buttons** | task buttons are ~15% narrower, with a smaller minimum width and 2px less spacing |
| **Show only icons on task buttons** | hides task button labels and centres the icon, so many more windows fit; the button keeps enough width for the icon and the theme's button padding, so icons are never clipped |
| **Tighter notification area spacing** | reduces the margin between tray icons and around the clock |

The overrides are applied on top of the current theme and removed again when a toggle
is turned off (see `RetroBar/Utilities/CompactMode.cs`).

### Windows XP style notification area (including Royale Noir)
*Properties → Notification area*.

- **Collapse notification area icons** shows the chevron and hides unpinned icons.
- **Open hidden icons in a popup (Windows XP style)** — with this on (the default),
  pressing the chevron opens a small popup with the hidden icons instead of expanding
  the notification area inline, exactly like Windows XP. The tray stays collapsed
  while the popup is open; clicking an icon or anywhere else closes it.
- **Show the icons Windows keeps on the taskbar** — mirrors the icons that your real
  Windows taskbar shows, instead of only the ones pinned in RetroBar. It reads
  `HKCU\Control Panel\NotifyIconSettings` (`IsPromoted`, Windows 10 1709+/11) with a
  fallback to the legacy `TrayNotify\PromotedIcon1/2` values for older builds, and
  re-checks every few seconds so changing the setting in Windows is picked up live.
  Everything else (and everything Windows hides) goes behind the chevron.

The popup uses a small palette (`TrayPopupBackground`, `TrayPopupBorderOuter`,
`TrayPopupBorderInner`) that themes can override; **Windows XP Royale Noir** ships a
dark navy version that matches its tray.

Three things made the tray feel "haunted" in the XP themes and are fixed:

- icon order is only ever derived from a total sort order — icons that were never
  arranged used to sit at index `-1`, which made the sort comparer inconsistent and let
  the tray shuffle itself on every refresh;
- the chevron stays visible whenever icons can be hidden, instead of vanishing (and
  closing the open popup) whenever the hidden-icon count was momentarily zero, which
  happened constantly while the tray synced with Windows;
- the popup opens after the click has been fully processed, so the same click can no
  longer close it again, and a click that lands on the chevron only because it just slid
  under the cursor (the tray re-laid itself out) is ignored.

### Apps stay on the taskbar across desktops and Task View
Windows decides whether a window belongs on the taskbar by *cloaking* it: every window
of another virtual desktop is cloaked, everything is cloaked while Task View (Win+Tab) is
open, and dormant UWP windows stay cloaked. ManagedShell reacts to the cloak/uncloak
notifications, but a desktop switch or Task View can drop some of them — such a window
stays marked as hidden and its button disappears until RetroBar is restarted.

`Utilities/TaskWindowVisibility.cs` re-reads the real state (`SetShowInTaskbar()`, which
queries `DWMWA_CLOAKED`) for every window **immediately after a desktop switch**
(`EVENT_SYSTEM_DESKTOPSWITCH`) and on a 750 ms poll as the safety net for events that
never arrive. Missing apps therefore come back on their own within a fraction of a
second instead of needing a restart or a properties-window visit.

### Auto hide that keeps working
The base appbar window only animates when one of its state flags *changes* ("mouse
inside", "a menu is open", "a drag is in progress"). Those flags are set from mouse and
drag events, and a lost event leaves the flag stuck: a pin drag that ends over another
window, a popup that swallows the mouse leave, or a desktop switch could leave the
taskbar permanently shown — the classic "auto hide stopped until I opened the properties
window".

The result should be invisible in normal use: a single, normal-length animation per state
change, and a bar that keeps working when an event goes missing.

- `ShouldAllowAutoHide()` no longer trusts the stale flags when the pointer really is
  away and nothing holds the bar open (no mouse capture, no pressed button);
- a watchdog (ten times a second, one cursor read) only corrects the bar when its actual state does not match
  what the pointer says it should be: it asks for a hide when the bar is still on screen
  with the pointer away, and for a show when the bar is hidden and the pointer is already
  at the screen edge (a missed mouse-enter otherwise left no way to open it). It never
  re-requests an animation that is already running - it knows the animation timing of the
  base window, so a correction is a single, normal-length animation instead of a restarted
  one (restarting it made the slide lag and stutter);
- the reveal area is the classic XP one: a few pixels (DPI-scaled) at the screen edge bring
  the bar up, the pointer on the bar keeps it open, and nothing pops up just because the
  pointer passes nearby. While the bar is hidden a low level mouse hook watches the mouse
  moves themselves (installed only while hidden, released when the bar is up), so touching
  the edge brings it up on that very mouse move; a 100 ms poll is kept as a fallback for
  when the pointer is already resting at the edge without moving;
- **the two speeds are settings** (*Properties → Taskbar*, right below "Enable auto hide"):
  **Taskbar appears** and **Taskbar hides**, each *Immediately* / *Fast* / *Normal*, plus a
  **Default** button. The shipped default is *Immediately* for appearing (no sliding
  animation - the bar is simply there) and *Normal* for hiding. *Normal* is the original
  behaviour (150 ms slide in, 400 ms grace + 300 ms slide out); *Fast* shortens both;
- the watchdog also restores the *mode* itself: if auto hide is enabled in the settings but
  the window ended up in normal-bar mode (which happens when the appbar is re-created
  after a display or desktop change), it switches back to auto hide instead of doing
  nothing until the properties window is opened;
- menus that never reported being closed are pruned (they are tracked by object instead of
  by a counter, so a menu whose `Closed` event is missed can no longer disable auto hide
  for good).

### Taskbar scale down to 50%
The scale slider in *Properties → Taskbar* now goes from **50%** to 200% (it used to
start at 100%).

### Custom Start button text
*Properties → Taskbar → Start button → “Start button text”*.

Overrides the label drawn on the Start button (for example `MENU`, `Begin`, `Go`).
Leave the box empty (or press **Reset**) to fall back to the text defined by the
current theme. The setting applies instantly to the taskbar and to the preview.

### Dark menus and dialogs
*Properties → Advanced → “Theme:”* (menus and dialogs).

`Dark` (the default in this fork) gives RetroBar its own self-contained dark styling
for:

- every WPF `ContextMenu`/`MenuItem`/`Separator` (taskbar menu, task button menu,
  input language and IME menus),
- the **Properties** window and the **Customize Notifications** window: window
  background, text, check boxes, combo boxes, text boxes, buttons, sliders, tabs,
  group boxes and the notification list.

It also calls `DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE)` (attribute 20, or
19 on Windows 10 builds before 20H1) so the native title bar turns dark as well, and
on Windows 11 sets matching caption/text/border colours.

Because the palette is explicit and does not use `SystemColors`, the dialogs stay
legible when a system dark mode or a Windhawk dark theme mod is active. The taskbar
itself is untouched — it keeps using the selected RetroBar theme. `Follow the RetroBar
theme (light)` restores the original behaviour.

The dark styling lives in `RetroBar/Styles/` (`DialogCommon.xaml`, `DialogsDark.xaml`,
`MenusDark.xaml`) and is applied from `Utilities/DialogThemeManager.cs`.

### Building a ready-to-install build
`.github/workflows/build-installer.yml` builds the app for x64/x86/ARM64 (and the
Windows 7/8 compatible `net6.0-windows` build) on Windows and compiles
`RetroBarInstaller.exe` with Inno Setup. Run it from **Actions → Build installer →
Run workflow** and download the `RetroBar Installer` (or `RetroBar Portable`)
artifact from the run summary.
