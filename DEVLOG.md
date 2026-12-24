# MacroMaster - Developer Log & Technical Specification

## Project Overview
MacroMaster is a high-performance, ultra-low latency desktop macro management engine for Windows, built with C# and WPF on .NET 10. It features vector Lucide icons, live On-Screen Display (OSD) HUD overlay, multi-mode gaming execution engines (Destiny 2 Wellskate / Groundskate), hardware-level input simulation, and AutoHotkey (.ahk) script parsing.

---

## Architecture & Subsystems

1. **Input Engine & Low-Level Hooks (`Core/Native/`)**:
   - `LowLevelKeyboardHook.cs`: `WH_KEYBOARD_LL` hook capturing global keyboard events with injected synthetic input filtering (`LLKHF_INJECTED = 0x10`).
   - `LowLevelMouseHook.cs`: `WH_MOUSE_LL` hook supporting Left, Right, Middle, Mouse 4 (XButton1), and Mouse 5 (XButton2) buttons.
   - `InputSimulator.cs`: `SendInput` and `mouse_event` wrapper with high-resolution multimedia timer (`timeBeginPeriod(1)`) and hybrid coarse-sleep + spin-wait for sub-millisecond precision.
   - `KeyHelper.cs`: Virtual key code normalization, key strings, extended key mappings, and layout conversion.
   - `ProcessWatcher.cs`: Foreground window filtering via `GetForegroundWindow` and `GetWindowThreadProcessId`.

2. **Core Macro Engine (`Core/Engine/MacroEngine.cs`)**:
   - Multi-mode macro scheduler: Single-Shot (`Once`), Looping (`Toggle`), and N-Repeat (`RepeatCount`).
   - Mode arming state machine (e.g. `PgUp` arms Wellskate, `PgDn` arms Groundskate).
   - Chord key evaluation (simultaneous multi-key conditions e.g. `ä + ö + l`).
   - Quick action loops: Left Click Hold, Auto Clicker (CPS spammer), and Minecraft Mining loop.
   - Safety Killswitch (`F12` default) halting all loops and releasing all held inputs.

3. **AutoHotkey Converter (`Core/Parsers/AhkScriptParser.cs`)**:
   - Regex-based AST parsing for AHK v1/v2 hotkeys, `#HotIf`, `GetKeyState`, `mouse_event`, `Click`, `Send`, and `Sleep`.

4. **UI & Vector Visual System (`UI/`)**:
   - Deep Obsidian stealth theme with Vivid Emerald, Cyan, and Violet accents (`UI/Themes/DarkTheme.xaml`).
   - Vector Lucide icon renderer (`UI/Controls/LucideIcon.cs`, `UI/Icons/LucideIcons.xaml`).
   - Floating glass HUD notification banner (`UI/Windows/HudOverlayWindow.xaml`).
   - Macro timeline editor and live input recorder (`UI/Views/MacroEditorView.xaml`, a page inside the main window).
   - Active scripts inspector and profile management modal.

---

## To-do

- [ ] **Language support**: every visible text is still English and written straight into the XAML / code. Move the texts into resource files (e.g. `Strings.resx` + `Strings.de.resx`), pick the language from Windows with a manual choice in Settings, and translate. SmartNotes already has a `LocalizationService` that could be reused.
- [x] Mouse buttons are shown as `XBUTTON1` / `XBUTTON2` in the list; "Mouse 4" / "Mouse 5" would read better. (2.7.3)

From the Blur-AutoClicker study (`docs/blur-autoclicker-study.md`, section 4; items 1, 2, 4 and 9 are done in 2.7.6). Write our own versions: Blur-AutoClicker is GPL-3.0, see section 5 of the study for what not to re-create from their code.
- [ ] **Cheaper waits** (study #3): `PreciseSleep` spins the last ~1 ms of every wait, which costs 9 % of a core at 50 CPS, 18 % at 100 and a whole core from 500 CPS (measured). Spin only a measured margin (~0.2–0.3 ms) or skip it for long waits, maybe with a "Highest timing precision" setting; and schedule loop passes on absolute deadlines so they can't drift (today about +15 µs per pass). Verify with the engine benchmark from the study.
- [ ] **Hook self-repair** (study #5): reinstall the hooks when Windows silently dropped them (it does that to a hook that answers too slowly). Missed key-ups are handled since 2.7.8.
- [ ] **Safety stops** (study #6): opt-in screen-corner failsafe (opt-in: the top-right corner is every window's Close button), "stop after N clicks / T seconds" for loops, and the app-leave check before every step instead of only every 250 ms.
- [ ] **Rate-based auto clicker** (study #7): clicks per second / minute / hour + duty cycle % + variation %, the engine works out hold and wait; optional double click within `GetDoubleClickTime`. No more hand-calculated "click 15 ms + wait 50 ms".
- [ ] **Normal-distributed "give or take"** (study #8) instead of uniform: looks more human.
- [ ] **Release** (study #10): ReadyToRun publish (faster start at sign-in, no first-run JIT stall); later a checksum check of update downloads and code signing (needs a certificate).
- [ ] **Release held trigger modifiers when a run starts** (study #11), so a loop on Ctrl+F6 doesn't send Ctrl+clicks while Ctrl is still down. Careful: it sends key-ups for keys the user is physically holding.
- [ ] **Batching above ~500 CPS** (study #12): several clicks in one `SendInput`; clicks become bursty. Only if very high CPS turns out to matter.
- [ ] **Human-like mouse paths and click statistics** (study #13): our own curve model; per-run click count / rate / CPU like Blur-AutoClicker's stats.

---

## Changelog & Evolution

### Version 2.0.0
- **UI Clean-up**:
  - Removed obsolete brand icon cube and engine tags from title bar for a minimal stealth aesthetic.
  - Fixed rounded corner background bleed through OpacityMask geometry clipping on container borders.
  - Increased line strokes and border thicknesses globally by +2px (2.5px - 3.5px) to eliminate rendering artifacts.
  - Enforced ClearType display formatting and crisp text rendering across high-DPI displays.
- **Typography & Alignment**:
  - Centered and enlarged 'Active Profile' selector typography.
  - Scaled up Emergency Killswitch footer badge and status indicators.
  - Centered execution mode display inside macro cards and editor.
- **Layout & Grid Uniformity**:
  - Re-architected macro list cards into a uniform grid layout where every macro container has identical dimensions and vertically locked action buttons.
- **Bug Fixes**:
  - Fixed `PreciseSleep` double-wait bug where stopwatch was initialized after coarse sleep.
  - Fixed trigger key and input recorder to capture mouse buttons (Left, Right, Middle, X1, X2) and extended keys (PgDn, PgUp, Home, End, F-keys).
  - Added full Profile Creation and Profile Switching workflow.
- **New Features**:
  - Interactive Active Scripts button & modal displaying all currently active scripts with live state badges and quick disable toggles.

### Version 2.1.0
- **Macro Card Layout Modernization**:
  - Grouped `Mode` directly next to `Trigger` on the left side (e.g., `Trigger: [ä + ö + l]  Mode: [Play Once]`) and moved `Steps` count to the right.
  - Eliminated floating mode columns for a cohesive, scannable card layout.
- **Embedded Profile Creation in Dropdown**:
  - Moved `➕ Create New Profile...` directly into the `Active Profile` ComboBox dropdown list.
  - Selecting it immediately launches the profile creation dialog and selects the newly created profile seamlessly.
  - Centered, enlarged (`16.5px`, `Bold`), and styled active profile text with balanced margins to eliminate dropdown chevron overlap.
- **Macro Editor Dimensions & "Move" Action**:
  - Expanded `MacroEditorDialog` width to `1160px` so top timeline buttons never overlap or collide with header titles.
  - Renamed "Recoil" button and actions to "Move" for intuitive mouse movement control.
- **Action Step Parameter Inspector & Live Editing**:
  - Added a dedicated parameter inspector below the action timeline allowing instant editing of keys, mouse buttons, hold times, delays, jitter, and move coordinates at any time.
  - Implemented `INotifyPropertyChanged` on `MacroAction` for instant, real-time list updates when changing action values.
- **Single-Action Key & Mouse Hold Timings**:
  - `Key Tap` and `Mouse Click` now support single-action hold durations (e.g. `Key Tap: 'J' (Hold 25ms)`, `Mouse Click: Left (Hold 20ms)`) eliminating the need for 3 separate actions.
- **Selection Anti-Blurriness Fix**:
  - Removed WPF `DropShadowEffect` bitmap caching on `ListBoxItem` selection that previously disabled ClearType antialiasing, switching to crisp 3px vector border lighting.

### Version 2.2.0
- **Hold-and-Release Mouse & Key Recording**:
  - Live recorder now captures mouse clicks as single-action `MouseClick` (Hold & Release) with measured sub-millisecond hold duration instead of separate down/hold actions.
  - Keyboard recording similarly captures `KeyTap` (Hold & Release) with measured hold durations, keeping action timelines clean and human-readable.
- **Direct Key Capture in Settings**:
  - Implemented interactive key capture engine (`LowLevelKeyboardHook` / `LowLevelMouseHook`) in Settings.
  - Added dedicated "Capture" buttons for Emergency Killswitch, Hold Left Click, Auto Clicker, and Minecraft Mining loop hotkeys to effortlessly press and assign keys.
- **Top Bar Alignment Modernization**:
  - Re-anchored `Active Profile` selector and the interactive `Active Scripts` badge button to the left side of the top toolbar.
  - Action buttons (`Import .ahk Script` and `New Macro`) remain aligned on the right, providing an intuitive, balanced workflow.
- **Crisp Rounded Corners & Dark Border System**:
  - Eliminated outer margin drop shadow artifacts that caused black corners in WPF layered windows (`AllowsTransparency="True"`).
  - Replaced bright slate outer outline with a deep obsidian border (`#20293D`, `1.5px`) with matching inner corner radiuses across `MainWindow`, `MacroEditorDialog`, `SettingsDialog`, `ActiveScriptsDialog`, and `NewProfileDialog`.
- **Macro Description Editing in Macro Editor**:
  - Added a dedicated multi-line `Description / Notes` input field in `MacroEditorDialog` under General Configuration.
  - Fully bound to `MacroDefinition.Description` on load, edit, and save, enabling instant editing of explanatory macro notes.
- **New Vector Lucide Executable Icon**:
  - Designed and generated a multi-resolution `.ico` icon (`256x256`, `128x128`, `64x64`, `48x48`, `32x32`, `16x16`) featuring the signature Lucide `zap` lightning bolt with neon emerald glow on a deep obsidian squircle.
  - Configured `<ApplicationIcon>` in [`MacroMaster.csproj`](file:///C:/Users/Levi/Desktop/MacroMaster/MacroMaster.csproj), bound window icons across all dialogs, and integrated it into the system tray manager.

### Version 2.2.2 - Windows Registry Autostart Subsystem & Silent Background Launch (2026-09-20)
- **Windows Autostart Registration Engine (`Core/Native/AutoStartManager.cs`)**:
  - Implemented full Windows Registry integration (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\MacroMaster`).
  - Added dynamic executable path detection via `GetExecutablePath()` with multi-level parent directory searching.
  - Added self-healing `SyncStartupRegistration()` on startup and setting changes to heal path mismatches when directories move.
- **Silent Background Launch Support (`--autostart`)**:
  - Added command-line parameter parsing in `MainWindow.xaml.cs` (`--autostart`, `-silent`, `-minimized`).
  - When Windows starts at boot, MacroMaster launches silently to the system tray without showing the main configuration window, while keeping the HUD overlay and hotkeys ready.
### Version 2.2.3 - Engine Reliability & Trigger Fixes (2026-11-04)
- **Runaway toggle macros fixed (`Core/Engine/MacroEngine.cs`)**: toggling a macro off and quickly on again let the old run's `finally` remove the *new* run from `_runningTasks`. That loop then kept running untracked: the next press started a second copy, and neither the toggle nor the F12 killswitch could stop it. Runs now only unregister themselves.
- **Killswitch now stops Once/Repeat macros**: they ran with `CancellationToken.None` and weren't registered, so a long repeat couldn't be halted. They're registered and cancellable now. Delays, loop delays and the auto-clicker/Minecraft loops wake up immediately on cancel instead of finishing their sleep.
- **"Once" mode ran N times** if a repeat count had been set before switching the mode back to Once. `RepeatCount` is now only used in Repeat mode.
- **Ctrl/Shift/Alt-modified triggers never fired**: low-level hooks report modifiers as left/right codes (0xA0–0xA5) but the engine checked the generic 0x10–0x12. `IsKeyDown` now maps generic to both sides, a modifier used as the primary trigger key matches either side, and `RequireWin` is checked as well.
- **Mouse-button triggers never fired / arrow keys hijacked clicks**: the editor saves mouse triggers as "Mouse 4" / "Left Click", but the engine compared against enum names ("XButton1", "Left"), so captured mouse triggers never matched. A *keyboard* trigger on the Left/Right arrow ("Left") also matched the left/right mouse button and swallowed every click. Matching now goes through virtual-key codes, and mouse triggers honour modifiers/chords like keyboard ones.
- **Mouse hook reacted to its own clicks**: injected events (auto clicker, macro actions) are ignored like the keyboard hook already did, so a mouse-bound macro can't re-trigger itself.
- **Held hotkeys no longer flip toggles on auto-repeat**: key auto-repeat doesn't re-fire handlers. Repeats and key-ups of a swallowed trigger are swallowed too, as is the release of a swallowed mouse button, so apps don't get orphaned key-up/button-up events.
- **Chord state can't be corrupted by our own input**: only physical keys are tracked as "held".
- **Killswitch / stop releases only what macros pressed**: `ReleaseAllInputs` used to send mouse-up and Shift/Ctrl/Alt-up unconditionally, which could cancel a button the user was physically holding while leaving keys pressed via `KeyDown` actions (and X buttons) stuck. The simulator now tracks held keys/buttons and releases exactly those.
- **Lower CPU, more accurate timing (`Core/Native/InputSimulator.cs`)**: `PreciseSleep` busy-spun the whole wait for anything ≤ 15 ms (a full core at high CPS) and could overshoot by a tick above that. It now waits on a high-resolution waitable timer and only spins the last ~1 ms. This also keeps working when Windows 11 ignores `timeBeginPeriod` for background/minimised apps.
- **Faster hook callbacks**: the process-filter lookup ran for every enabled macro on every keystroke *before* checking whether the key even matched. Key matching now comes first, the foreground process name is cached per PID, key-name parsing is cached, and mouse moves skip struct marshaling.
- **HUD no longer steals focus**: the overlay window is `ShowActivated="False"`, and notifications are posted with `BeginInvoke` so the input hook returns immediately.
- `Engine_OnStateRefreshed` uses `BeginInvoke` so macro worker threads don't block on the UI thread.
- Autostart entry is compared exactly, so an old entry without `--autostart` gets upgraded.

### Version 2.3.0 - App picker, visible mode groups, UI consistency (2026-11-10)
- **App picker instead of typing an exe name** (`UI/Editor/RunningApps.cs`, macro editor → More options): "Only while this app is in front" opens a searchable list of apps that currently have a window (icon, window title, exe), plus "Any app" and "Browse for an .exe…" for games that aren't running. Stored value is unchanged (`destiny2.exe`), so old macros keep working.
- **Mode groups are shown as one block in the macro list**: macros that share a hotkey and switch via a key (Wellskate / Groundskate) are grouped under a header with an accent rail, "N modes on one hotkey" and "Switch with [PgUp] Wellskate [PgDn] Groundskate"; the active mode is highlighted. Rows show "Active mode" or "Press PgDn to use" instead of the truncated yellow/grey label.
- **Mode group editor**: the switch key is captured like every other key (click, press) instead of typed; existing groups are offered as "Join …" chips; the editor lists the other modes in the group and warns when they use a different hotkey. Saving keeps exactly one active mode per group, and an empty mode name falls back to the macro name. Missing switch key blocks saving with a footer hint.
- Engine compares mode groups by the trimmed name (`ModeGroupKey`); popup reads "Mode: Wellskate".
- Editor sections are numbered in reading order (1 Hotkey, 2 How often, 3 Steps).
- Macro list "Mode" column is a plain pill ("Once", "Loop", "Repeat ×3"); the play icon there looked like a second Run button.
- Hard-coded engine-card border color moved into the theme (`SuccessBorderBrush`); new shared `PickerButton`, `PopupPanel`, `PickerItem` styles.

### Version 2.3.1 - UI consistency pass (2026-11-10)
- **House rules written into the theme header** (`UI/Themes/DarkTheme.xaml`): type scale 11/12/13/14 (+16/22/24 headings), three radii (`RadiusSm` 5, `RadiusMd` 7, `RadiusLg` 10), control heights 32 standard / 28 compact, 32 page gutter / 24 dialog gutter. All one-off font sizes (10.5, 11.5, 12.5, 13.5), radii and heights in the windows were snapped onto these.
- **Hover transitions**: every button, list row, menu item and dropdown item has a `Hover` layer that fades in (80 ms) and out (160 ms) via the shared `HoverIn` / `HoverOut` storyboards; row action buttons fade the same way.
- **Keyboard focus ring** (`FocusRing`) on buttons, switches, segments, option cards and pickers; disabled state (45 % opacity) on every button, switch and input.
- **Dialogs share one header**: 48 px high, 24 px gutter, `H2` title, icon-button close (editor, settings, new profile).
- **Popups share one look**: combo dropdowns and context menus now use `PopupPanel` like the app picker.
- New shared styles replace inline duplicates: `H3`, `RowTitle`, `Hint`, `Callout`, `Divider`, `IconTile` / `IconTileLg`, `SegmentGroup`, `GhostButtonSm`, `InputSm`, `KeycapSm`. New brushes replace hard-coded colors: `OnAccentBrush`, `OnDangerBrush`, `ScrimBrush`, `CaptionCloseBrush`.
- **Macro list**: long names ellipsize instead of pushing the "Active mode" / "Running" tags out of view, descriptions ellipsize instead of being cut off, mode-group titles are no longer black-on-dark (`PlainList` sets a foreground), the mode pill stays visible on hovered rows.

### Version 2.3.2 - In-window editor, bracket-linked mode groups, clean corners (2026-11-10)
- **Macro editor is a page in the main window** instead of a second window: `MacroEditorDialog` (Window) became `UI/Views/MacroEditorView` (UserControl), hosted in `MainWindow.EditorHost` by `OpenEditor`. It replaces the sidebar + macro list while open (they are hidden, so Tab can't reach them), has a "← Macros / New macro" breadcrumb in the caption strip, and reports back through the `Finished(bool saved)` event. The status bar and the window's caption buttons stay visible. Dropping .ahk files is ignored while the editor is open.
- **Mode groups**: the tinted block with the accent rail and the big icon tile is gone. A group is now a quiet one-line label in the name column (small icon, name, "N modes on one hotkey", switch chips) and a bracket on the left that links the group's switches. A group with one macro says "only mode so far".
- **Corner seams fixed** (`UI/Controls/SmoothBorder.cs`): WPF's `Border` draws outline and fill as two anti-aliased shapes, which left a dark notch at every rounded corner on bright fills (primary button, switches). `SmoothBorder` draws both as one rounded rectangle. Every evenly outlined rounded border in the theme and windows uses it; use it for new ones too.
- New `arrow-left` icon.

### Version 2.4.0 - Hold-to-run, more step types, test run, macro menu, profile files (2026-11-10)
- **"While held" mode works** (`Core/Engine/MacroEngine.cs`): `ExecutionMode.HoldWhileDown` existed in the model but the engine never ran it and the editor silently saved it as "Once". The hotkey now starts a loop (`StartLoop`) and letting go of that key or mouse button stops it (`_holdRuns`, `StopHeldMacros` from `HandleKeyUp` / mouse-up). From the Run button, where there is no key to release, it behaves like a loop. The editor has it as a fourth "How often" option and requires a hotkey for it.
- **Text and media steps**: the engine now executes `ActionType.Text` (`InputSimulator.TypeText`, Unicode input so it is layout-independent, Enter for line breaks, 6 ms between characters). The editor's step toolbar has a "More" menu with Move the mouse, Type text and Media key; each has an inline row editor (`TextStepTemplate`, `MediaStepTemplate`, `StepChoices.MediaCommands`).
- **Drag steps to reorder**: the step number is the handle. The list captures the mouse (not the row, which is re-created on every move); the dragged row is highlighted via `MacroAction.IsDragging`.
- **Macro row right-click menu** (`MainWindow`): Edit, Duplicate (the copy starts switched off because it has the same hotkey), Move up / Move down (within its mode group, or among ungrouped macros), Move to another profile (keeps one active mode per group on both sides), Delete.
- **Profile files**: right-click a profile → "Export to a file…" writes it as JSON in the same format as `profiles.json`. The "Import" button and drag-and-drop accept those files next to .ahk scripts; imported profiles get fresh ids, a unique name, and start switched off (`MacroJsonSerializer.ExportProfiles` / `ImportProfiles` / `CloneMacro`).

### Version 2.4.1 - Menus, discard check, quick open, group label (2026-11-10)
- **"Try it" removed** from the editor (button, countdown and `TestRequested` event).
- **Right-click menus restyled** (`UI/Themes/DarkTheme.xaml`): menu items have an icon column (`MenuItem.Icon`, an `AppIcon`), and menu separators finally use the theme. WPF looks separators inside a menu up under `MenuItem.SeparatorStyleKey`, not the implicit `Separator` style, so they had the system look (indented, running past the right edge). Macro, profile and the editor's "More" menu all carry icons; new `arrow-right` icon.
- **Unsaved changes**: leaving the editor (breadcrumb or Cancel) asks "Discard your changes?" when anything differs from what was loaded (`MacroEditorView.HasUnsavedChanges`, a flattened snapshot of every editable value). Really quitting the app with a half-edited macro asks too.
- **Quick open key** (Settings → Global keys, `AppSettings.QuickOpenKey`, off by default): a single key that brings the window in front of everything (`WindowHelper.ForceToFront`, via `AttachThreadInput` + `SetForegroundWindow`), e.g. to make a macro mid-game; pressed again while MacroMaster is in front it hides/minimizes again. Handled in the engine hook right after the kill switch, so it also works while the engine is paused. It can't be the same key as the kill switch.
- **Mode group label**: the small icon and grey text are gone; the group name is set like a macro name (same column, primary colour, semibold) followed by a count pill ("2 modes"). Bracket and "Switch with" chips unchanged.

### Version 2.4.2 - Framed mode groups, every key recognised, settings page (2026-11-10)
- **Mode groups are framed**: each group sits in its own rounded, outlined block with a darker fill (`SidebarBrush` + `BorderStrongBrush`), inset 6 px from the card. Rows inside are indented 10 px so the bracket keeps 8 px clear of the outline, and pulled back out on the right so Trigger / Mode / Steps stay in their columns. `SmoothBorder.ClipContent` clips row hover fills and dividers to the rounded inside.
- **Every key is recognised** (`Core/Native/KeyHelper.cs`): single characters that aren't letters or digits (+ # - , . < ^ …) are resolved through the keyboard layout (`VkKeyScan`), and `VkToString` now names numpad keys, Win, Apps, Pause, CapsLock, PrintScreen, NumLock, ScrollLock and F13–F24, shows punctuation keys as their character, and falls back to `VK_0xNN` (which parses back) so no key can come out unusable. Older saved names such as `OemPlus` still work.
- **Settings is a page in the main window** (`UI/Views/SettingsView`, was `SettingsDialog`), opened through `MainWindow.ShowPage` like the macro editor, with the same breadcrumb and a centred 720 px column.

### Version 2.5.0 - Engine on/off key, engine fixes, tests (2026-11-11)
- **Kill switch merged into the engine switch**: the separate kill switch key is gone. `AppSettings.EngineToggleKey` (default `F12`, the old kill switch key is carried over) flips the engine switch: off stops every macro, releases held inputs and ignores all hotkeys until it is pressed again. The tray menu's "Stop everything" item went with it.
- **Mode switch keys** work in the profile's app and while MacroMaster itself is in front (to try them), nowhere else; the active mode is saved.
- **Exact modifiers**: a hotkey on `L` no longer fires on `Ctrl+L` / `Shift+L`. A modifier that is the hotkey itself or one of its extra keys is allowed.
- **Loops**: a toggle macro made only of presses ("hold left click") presses once and waits instead of re-sending the press in a tight loop; any other loop with no delay in it yields ~1 ms per pass.
- **Leaving the app stops its macros**: a watchdog (4×/s, `MacroEngine.WatchdogTick`) stops loops and long runs whose profile app / process filter is no longer in front and releases what they held.
- **Administrator windows**: Windows doesn't deliver key presses made in an elevated window to a non-elevated hook. The watchdog detects that (`ProcessWatcher.IsForegroundBlockingHooks`), shows a popup and a status-bar warning with "Restart as administrator" (also in Settings → System).
- **Run now button removed** from the macro rows; group header label centred.
- **Undo for deletes**: deleting a macro no longer asks first; a "Deleted … · Undo" bar appears for 10 s (also Ctrl+Z). Profiles still ask, and can be undone too. Deleting a group's active mode hands over to the next mode; undo restores it. Logic in `Core/Engine/ProfileEdits.cs`.
- **Drag to reorder macros**: drag a row in the list (6 px slack so clicks and double clicks are unaffected). Rows move within their block: a mode group, or the macros outside any group.
- **Mode indicator** (`UI/Windows/ModeIndicatorWindow`, `AppSettings.ShowModeIndicator` / `ModeIndicatorPosition`): a small click-through label that stays on screen while a mode group's app is in front and names the active mode. `MacroEngine.ModeIndicatorText` is recomputed by the watchdog and on every mode / engine switch. Settings → On-screen overlay has the switch, the position and a "Show preview" button (6 s, works without the game).
- **New step types**: move the mouse to an exact spot (`MouseMoveAbsolute`), wait for a pixel colour (`WaitForPixel`: position in `MoveX/MoveY`, colour `#RRGGBB` in `TextContent`, give up after `DelayMs`, ±12 per channel; giving up skips the rest of the macro) and repeat blocks (`RepeatStart` with `RepeatCount` … `RepeatEnd`, nestable, rows indented in the editor). Both position steps have a "Pick" button that takes the next click on screen. Pixel reading uses GDI and may not work in exclusive-fullscreen games.
- **Single macros as files**: row menu → "Export…" writes one macro as `.json`; Import (button or drop) tells macro files from profile files and adds macros to the profile on screen, switched off.
- `MACROMASTER_DATA_DIR` environment variable points the app at another data folder (used for trying things out without touching the real profiles).
- **Tests** (`Tests/`, run `dotnet test Tests`): drive the real engine with a fake keyboard / foreground app and a recording simulator (`InputSimulator.Send*` are the only methods that touch real input). No hooks are installed and nothing is sent to the PC.

### Version 2.5.1 - Interface scales with the screen (2026-11-12)
- **Auto UI scale** (`UI/UiScale.cs`): the layout was designed on 1080p, so on 1440p / 4K screens with Windows scaling at 100 % everything looked small. Auto scales the whole window (a `LayoutTransform` on the root) by how much bigger the monitor is than 1920 × 1080 in Windows' own scaled pixels, never below 100 %: 133 % on 1440p, 200 % on 4K at 100 % Windows scaling. Ultrawides go by their height. The window keeps its share of the screen when dragged to another monitor (rescaled on `WM_EXITSIZEMOVE`, on resolution changes, and on moves without a drag), and opens centred on the monitor with the mouse. Settings → Display → Interface size: Auto or a fixed 80–200 %.
- Text uses `Display` formatting at exactly 100 % (sharpest) and `Ideal` when scaled (the dynamic resource `UiTextFormattingMode`). Dialogs follow the main window's scale; the notification and mode indicator use the scale of the monitor they appear on. Drop-downs, menus and tooltips scale with the window automatically.

### Version 2.6.0 - Any position, admin autostart, silent updates (2026-11-12) — app version 1.1.0
- **App version**: `MacroMaster.csproj` now has `<Version>1.1.0</Version>` (the first GitHub release was v1.0.0). The headings in this log are the log's own numbering; the csproj version is what releases and the updater use.
- **Every position for popups** (`UI/OverlayPlacement.cs`, shared by the notification and the mode indicator): top left / center / right, bottom left / center / right, and **Custom**. Custom opens `UI/Windows/PositionPickerWindow`, a stand-in you drag anywhere (Enter, double-click or clicking elsewhere keeps it, Esc cancels). The spot is saved as fractions of the monitor's work area (`ScreenSpot`, `AppSettings.OverlayCustomSpot` / `ModeIndicatorCustomSpot`), so it lands in the same place at any resolution, on the monitor of the app in front, and is always kept fully on screen. `HudPosition` got `BottomLeft` and `Custom` at the end (saved as numbers). The settings lists now map items to positions by tag, not index. Notifications got a "Show preview" button like the indicator.
- **Per-macro "Show on the mode indicator"** (`MacroDefinition.ShowOnIndicator`, editor → How often, shown only for loops / while held / mode groups): a mode group's active mode is named on the indicator as before; a loop or while-held macro is named there while it runs ("Fish farm running"). On for new macros. Data version 5 switches it off for existing loops so nothing new appears unasked; mode groups keep showing. The engine refreshes the indicator when a loop starts or stops.
- **Start with Windows as administrator** (`Core/Native/AutoStartManager.cs`, `AppSettings.StartAsAdmin`, on by default): a scheduled task "MacroMaster" with `HighestAvailable` rights and a logon trigger replaces the `Run` registry value, the only way Windows starts something elevated at sign-in without asking every time. Windows asks for permission once, when "Start with Windows" / "As administrator" is changed and saved (or not at all if MacroMaster already runs as administrator). The task has no 3-day time limit, runs on battery and at normal priority. If permission is refused it falls back to the normal `Run` start and says so. Only one of the two is ever registered; `HKCU\Software\MacroMaster\AdminAutostartTask` remembers the task because a normal process may not be able to read an elevated task. A copy started with `--autostart` quits at once if another copy is already running (`App.OnStartup`). Downside of running elevated: Explorer can't drag files onto the window.
- **Silent updates from GitHub** (`UI/AppUpdater.cs`, `AppSettings.AutoUpdate`, on by default): 20 s after start and every 6 h it reads `releases/latest` of OlfJD/MacroMaster; a newer tag (`vX.Y.Z`) with a `.zip` asset is downloaded and extracted to `%TEMP%\MacroMaster-update` in the background. It is installed at a quiet moment (no macro running, editor closed, window not active): a hidden batch file waits for MacroMaster to exit cleanly, copies the files over the app folder and starts it again in the same state (tray or window, same rights). No popups. Data in `%AppData%` is untouched. Skipped in Debug builds and when the app folder isn't writable.
- **Hover explanations**: every settings row and the editor's main options (how often, hotkey, app, category, mode group, wait variation) explain themselves in a tooltip.
- **Status bar key**: the `F12` keycap next to "Stop everything" is smaller and flat (10 px, secondary colour, 1 px border) so it no longer outweighs the text.
- **Logo**: the brand row is 52 px and the logo sits 18 px from the top, the same as from the left edge.
- Tests: indicator for running loops / the switch off, release tag parsing, the scheduled task definition.

### Version 2.6.1 - README, screenshots, first self-updating release (2026-11-12) — app version 1.1.0
- **README rewritten** around what the app does, with screenshots in `docs/screenshots/` (main list, mode group, editor, overlay, settings). They were taken from demo profiles (everyday utilities, Minecraft, photo editing) on a 1440p screen at the automatic 133 % scale, with `PrintWindow` so the window edges are clean.
- **Release asset name is now version-free**: `MacroMaster-win-x64.zip`, so `releases/latest/download/MacroMaster-win-x64.zip` in the README always points at the newest build. The updater accepts any `.zip`. Release steps are in the README's developer section.
- **Test copies leave Windows alone**: a copy started with `MACROMASTER_DATA_DIR` (own data folder, for trying things out) no longer syncs the "Start with Windows" entry or updates itself. Both are shared with the real installation, and a test copy with "Start with Windows" off removed the real `Run` entry.


### Version 2.6.2 - No blank window at sign-in (2026-11-15) — app version 1.1.1
- **Autostart never shows the window any more.** It used to be shown by `StartupUri`, then hidden in `Loaded`, then set to `Minimized`. Setting the state after hiding put it back on screen as a minimized window that Windows listed but WPF treated as hidden and never drew, so restoring it from the taskbar gave a blank black window. `App.OnStartup` now creates the window itself: with `--autostart` (or `-silent` / `-minimized`) it only creates the handle (`StartHidden`), and hooks, tray, autostart sync and updater start without showing anything. Opening it later from the tray shows it normally; the start-up work runs only once (`_started`).
- If the profiles file was unreadable on a hidden start, the window is shown first so the message has an owner.

### Version 2.6.3 - Really no black window at sign-in (2026-11-16) — app version 1.1.2
- 1.1.1 still created the main window's Win32 window at sign-in (`EnsureHandle`), only hidden. Windows can show a hidden window on its own at sign-in; WPF then doesn't know it is visible, never draws it, and it sits in the taskbar as a black window until opened from the tray. Reproduced by showing the hidden window from outside (`ShowWindow`): black.
- `StartHidden` no longer creates the window at all; it is created the first time it is opened from the tray. Nothing needs it before: hooks run on their own thread, the tray icon has its own window.
- `MainWindow.BlockOutsideShow`: while WPF has the window hidden, any show request from outside is dropped (`SWP_SHOWWINDOW` removed in `WM_WINDOWPOSCHANGING`), so closing to the tray can't end in a black window either.

### Version 2.6.4 - Dev builds leave the Windows start entry alone (2026-11-17)
- **Why the black window kept coming back after 1.1.1 / 1.1.2:** the sign-in entry pointed at `bin\Debug\...\MacroMaster.exe`, a dev build from 2026-11-12 (app version 1.1.0, still with the old bug). Every copy writes its own path into the start entry when it launches, dev builds included, and dev builds never update themselves, so the fixes never reached sign-in.
- Debug builds (`AppUpdater.IsDevBuild`) now skip `SyncAutostart` completely, just as they already skipped updating. The installed copy owns the start entry; in a dev build the "Start with Windows" setting is saved but changes nothing in Windows.
- The PC's copy is now installed in `%LocalAppData%\Programs\MacroMaster` (Release build of 1.1.2), which updates itself from GitHub and is what the start entry points at.

### Version 2.7.0 - Mono redesign: card rows, SoundSwitcher look (2026-11-19) — app version 1.2.0
- Picked **D (card rows), accent 1 (mono), Segoe UI** from `design/redesign-board.html` (the other directions stay there in case they are revisited). The violet accent was on every switch, button, category label and selection at once, plus a green engine card and amber mode tags, and the list was a table with headers and hairlines.
- **Palette** (`UI/Themes/DarkTheme.xaml`): SoundSwitcher's "Dark" neutrals; one light accent (switches, primary button, active mode, focus), text on it is near-black. Pure white read too stark, so the accent is cream `#ECE4D3` (hover `#F3ECDD`, pressed `#DCD2BE`); the greys and text stay neutral. Colour is left for meaning only: green running, amber warnings, red danger. Radii 8 / 12. Notification and HUD accent is light grey instead of violet.
- **Macro list**: no table card, column headers or row lines. Every macro is a rounded card: switch, name and details, hotkey keycaps, "Once · 11 steps", edit / delete on hover. Category text is grey instead of accent.
- **Mode groups**: a panel holding its cards, with the group name and a segmented switch ("PgUp Wellskate | PgDn Groundskate"); the active mode is filled cream. The group panel has a 1.5 px outline (`GroupBorderBrush`) so it reads as one block, and the live mode's card shows a small cream dot before its name (no ring on the card). Clicking a part of the switch makes that mode active (`ModeSegment_Click`, saved, mode indicator refreshed), same as its switch key. The bracket, "N modes" pill and "Active mode / Press PgDn to use" tags are gone.
- **Accent colour picker** (Settings → Display → Accent colour, `AppSettings.AccentColor`, default cream): nine swatches plus a `#RRGGBB` box. `UI/AccentTheme.cs` replaces the accent brushes (and rebuilds the logo) in `Application.Resources`; every XAML reference to `AccentBrush`, `AccentHoverBrush`, `AccentPressedBrush`, `AccentTextBrush`, `OnAccentBrush` and `LogoMark` is a `DynamicResource`, so the whole app recolours live. Hover / pressed shades and the text colour on the accent (dark or light, by luminance) are derived from the chosen colour. Changes preview at once; Cancel or leaving the page restores the saved colour. Popups use the accent too.
- **Background**: softer "pastel black" candidates were drawn up on `design/background-board.html`; the near-black neutral background was kept.
- **Sidebar**: the engine card is a neutral tile (green dot only); the shown profile is a raised tile without the accent bar. The in-app logo is a white tile with a dark M; the exe / tray icon (`generate_icon.ps1`) is still violet.

### Version 2.7.1 - Once macros let go of what they pressed (2026-11-20) — app version 1.2.1
- **Bug:** a "Once" (or "A number of times") macro whose steps press a key or button down without releasing it left it held after the run ended, e.g. "Walk" = Key down S + Mouse down Right kept walking and aiming for good. Its hotkey only ran it again, so nothing could stop it except F12.
- When such a run ends (finished, stopped or cancelled), the engine now releases exactly the keys and buttons these steps left down (`MacroEngine.StillDownAfter` / `ReleaseLeftDown`). Keys held by other macros, e.g. a running "hold left click" loop, are left alone. Holding something until the hotkey is pressed again is what "In a loop" (Toggle) is for.
- Tests: `ReleaseAfterRunTests`.

### Version 2.7.2 - Overlays keep the top spot, one installed copy (2026-11-20) — app version 1.2.1
- **Notifications and the mode indicator re-claim "always on top" twice a second while visible** (`OverlayPlacement.KeepOnTop`). Being topmost once wasn't enough when a game later put its own window on top. A game in exclusive fullscreen (Minecraft with F11) still hides every other window; that is Windows' rule and only an in-game overlay (injection) gets around it. Windowed / borderless fullscreen shows them.
- **One copy on this PC:** the installed copy in `%LocalAppData%\Programs\MacroMaster` (starts with Windows, updates itself). Removed the old 1.0.0 builds in the project root and `release\`, the build output folders, and old test copies. `Launch MacroMaster.bat` now starts the installed copy; `Run Dev.bat` still runs from source.

### Version 2.7.3 - Cream icon, README in the SmartNotes style (2026-11-21) — app version 1.2.2
- **App icon matches the mono redesign**: a cream tile (the default accent `#ECE4D3`) with the near-black "M", like the in-app logo. `generate_icon.ps1` regenerated `Assets/app.ico` / `app.png`. The notification's fallback accent is cream instead of the old periwinkle.
- **"1 step"** instead of "1 steps" in the macro list (`StepCountConverter`).
- **Side mouse buttons read "MOUSE 4" / "MOUSE 5"** in the list, also for imported macros that store `XButton1` / `XButton2` (`MacroTrigger.DisplayString`). Test: `TriggerDisplayTests`.
- **README rewritten** short and to the point, like SmartNotes': download line, one main screenshot, feature list, editor screenshot, mode groups and settings folded away, shortcuts, build. Screenshots retaken with the new UI from demo profiles; `overlay.png` dropped.

### Version 2.7.4 - Start entry can't be wiped by unreadable settings; autostart log (2026-11-21) — app version 1.2.3
- **Report:** MacroMaster didn't start at sign-in on 2026-11-21 (first sign-in after the 1.2.1 / 1.2.2 updates). Windows' Shell-Core log shows it ran every other start entry but not MacroMaster's, which it had run at every sign-in before. The entry was there again later; only MacroMaster writes it, and there is no Windows log of who removed it, so the exact cause is unproven.
- **Weak spot fixed:** an unreadable `settings.json` (missing, half-written, locked) silently fell back to the defaults, and "Start with Windows" defaults to off, so the startup sync deleted the start entry. `MacroJsonSerializer.LoadSettings(path, out fromFile)` now retries a locked file, falls back to `settings.json.bak`, and reports when it had to use defaults; the startup sync is skipped then. Tests: `SettingsLoadTests`.
- **`%AppData%\MacroMaster\autostart.log`:** one line per sync (version, settings, elevated, outcome, whether the entry is set) and one per change (entry added / changed / removed, task created / deleted). Capped at 64 KB. If the entry disappears again, this shows when and by which version.

### Version 2.7.5 - Bug hunt: macros that wouldn't stop, one copy only, safer saves, AHK import, polish (2026-11-24) — app version 1.3.0
- **Macros that wouldn't stop** (`MacroEngine`): a running loop went on when its switch was turned off (its hotkey is then ignored), when it was deleted, or when an edit was saved over it (the old copy ran on; changed to "Once", its hotkey couldn't stop it). Only F12 ended it. The window now calls `MacroEngine.StopMacro` in all three cases, and the watchdog (`StopRunsThatShouldEnd`) also ends runs whose macro is switched off, gone or replaced; runs remember their macro object for that.
- **No key left held after a stop**: a stop arriving while a step pressed a key could release first and press afterwards. `InputSimulator` notes a press only after sending it, `ReleaseIfHeld` sends each "up" once (whoever takes the key off the list), and every run lets go of what its own steps still hold when it ends (`ReleaseWhatItHolds`, replaces `StillDownAfter`). A cancelled once-run no longer sends "up" for keys it never pressed. Runs get a thread of their own (`StartRun`, LongRunning) instead of waiting for the thread pool while other loops run.
- **One copy per data folder** (`Core/Native/SingleInstance.cs`): two copies on the same profiles (e.g. `Launch MacroMaster.bat` while one runs in the tray) each saved their own list over the other's; a macro made in one window was wiped from `profiles.json` as soon as the other saved (reproduced). A named event per data folder and sign-in session: a second launch shows the running copy's window and quits, an `--autostart` duplicate quits and logs it. Replaces the process-name check, which could make both copies quit when two start entries fired at once and counted other users' sessions. The event lets a normal launch reach a copy running as administrator. "Restart as administrator" passes `--replaces <pid>` and the new copy waits. `autostart.log` moved into the data folder, so `MACROMASTER_DATA_DIR` copies don't write into the real one.
- **Start entry and the settings backup**: `settings.json.bak` is one save behind (right after switching "Start with Windows" on it still says off). It still restores the settings, but `LoadSettings(…, out fromBackup)` makes the start-up sync skip it and log why. Each sync line also says whether the scheduled task is there.
- **Saves**: a file another program had open (virus scanner, OneDrive) made `SaveState` throw a modal error box, also over a game. The atomic write retries; if the file stays locked the change stays in memory, a notification says "Couldn't save your changes" and `errors.log` (new, `Core/AppLog.cs`, data folder, 64 KB cap) has the details. A macro step that throws is logged and reported ("Stopped on an error") instead of vanishing. The crash box no longer stacks for a repeating error.
- **Editor validation**: a red (non-numeric) step field, a negative wait / hold time or an invalid "Repeat … times" kept Save enabled and stored the old value silently; Save now waits with a hint. Engine: a huge "give or take" overflowed, a media step without a command threw.
- **AutoHotkey import** (`AhkScriptParser`): blocks were cut at the first "}", usually inside a Send string ("{q down}"), so those hotkeys had no steps (skate-mode blocks too); v1 scripts (`$F8::`, `Send, {Esc}`, `Sleep, 50`, `return`) fell back to one F6 macro. Hotkeys are now found line by line (one-liners, v2 blocks with braces counted outside strings, v1 bodies up to `return`; `$ ~ * < >` prefixes, `#` = Win, `a & b::` = chord). Send understands `{key}`, `{key down/up}`, `{Tab 3}`, `^ ! + #`, `{Click}`, media keys and several keys per line; longer plain text and SendText become a "Type text" step.
- **Mode groups**: editing a group's active mode out of the group (other group name, or no longer a mode) left the group without an active mode; `ProfileEdits.ReplaceMacro` hands over to the next mode like deleting does.
- **Polish**: hotkey keycaps and "Once · N steps" line up inside and outside mode groups (grouped cards let their content run to their edge; the hover buttons keep their gap). Rows, switches, caption buttons and the editor / Settings controls have accessible names. Macros without a hotkey don't count as "live" ("1 macro ready", not "1 macros ready"). A dev build's Settings says that Start with Windows and updates do nothing there.
- Tests: 69 → 97 (`StopTests`, `SingleInstanceTests`, `SaveAndErrorTests`, `AhkImportTests`, more in `SettingsLoadTests`, `UndoAndReorderTests`, `EngineSwitchTests`). `TestSetup` keeps tests from writing log files into the real data folder.
- **Blank first start**: no sample profiles any more (`DefaultPresets` deleted). The "Utilities & Hotkeys" sample was live in every app on first start (PgDn held the left mouse button, PgUp play/pause, F6 an auto clicker that really clicked ~5.5×/s, not the 15 its name said). A new user sees an empty list; the first profile, "My macros", is made when the first macro is saved or imported (cancelling the editor leaves nothing behind). Sidebar says "1 macro", not "1 macros". Existing data is untouched.
- Decided to keep: `.ahk` imports go live at once (macro / profile files still start switched off).

### Version 2.7.6 - Input the way games read it, timer only while running (2026-11-24) — app version 1.3.1
From the Blur-AutoClicker study (`docs/blur-autoclicker-study.md`, recommendations 1, 2, 4, 9; the rest is under To-do).
- **Extended keys** (`InputSimulator.KeyEvent`): key steps carried the virtual key and a scan code but never `KEYEVENTF_EXTENDEDKEY`, so games reading scan codes could take the arrow keys, Home / End, PgUp / PgDn, Insert / Delete, right Ctrl / Alt, Num Lock, Print Screen and numpad "/" for numpad or other keys. `MapVirtualKey(…, MAPVK_VK_TO_VSC_EX)` alone doesn't report the navigation keys as extended (it returns 0x004B for Left, the numpad 4 code, because Num Lock-off numpad keys send the same virtual keys), so the flag comes from Windows' list of extended keys. The virtual key is still sent, so programs that read it and numpad keys behave as before. Tests: `InputInjectionTests`. Not yet tried in a real game.
- **Mouse through `SendInput`**: clicks, scrolls and moves used the legacy `mouse_event`, and "move to" used `SetCursorPos` (invisible to raw-input games). Now everything goes through `SendInput`; "move to" is an absolute move across all monitors (`InputSimulator.ToAbsolute` rounds so it lands on exactly that pixel; checked once with real input on a two-monitor desktop).
- **Refused input stops the run**: every press, click, move, scroll and typed character checks `SendInput`'s result. When Windows refuses it (lock screen, UAC prompt, a program blocking input, often an administrator window), `InputBlockedException` ends the run with "Stopped: Windows blocked its input" and a line in `errors.log`. A refused press isn't counted as held; releases never stop a run. Tests: `RefusedInputTests`.
- **1 ms timer only while running**: `timeBeginPeriod(1)` was held from start-up to exit, also idle in the tray. Each run now asks for it and gives it back (`BeginPreciseTiming` / `EndPreciseTiming` in `MacroEngine.StartRun`). Benchmark: loop timing at 10 / 50 / 100 CPS is the same with and without it.
- **Foreground app** (`ProcessWatcher`, `ForegroundNameCache`): the name was cached per process id forever; a process id Windows gave to another program could keep the old name. Now per window and process id, for one second at most, read with `QueryFullProcessImageName`. Tests: `ProcessWatcherTests`.
- Tests: 97 → 116.

### Version 2.7.7 - README in the SoundSwitcher style (2026-11-24) — app version 1.3.1
- **README header like SoundSwitcher's**: centred app icon, name, tagline, download link and the main screenshot; then "How it works" (new macro, profiles, F12, tray), the feature list, more screenshots folded away, requirements and building. The shortcuts table went into "How it works".
- **Framed screenshots**: `docs/frame_screenshots.ps1` gives each PNG in `docs/screenshots` rounded corners, a thin light edge (so the dark window stands out on GitHub's dark theme) and a soft shadow on a transparent background, like a window on the Windows 11 desktop. Pixels inside are untouched. It skips images that are already framed, so run it again after retaking a screenshot with `PrintWindow`.

### Version 2.7.8 - Second full review: 14 bugs fixed (2026-12-21) — app version 1.3.2
- **Stopping one macro let go of another one's keys** (`MacroEngine.LetGoOf`): every stop called `ReleaseAllInputs`, so a "hold right click" loop went on, still shown as running, without its button. Each run now notes what its own "hold down" steps pressed and lets go of only that, and not of a key another running macro holds as well. Only the engine switch and quitting still release everything. Replaces `ReleaseWhatItHolds`.
- **Hotkeys dead after Win+L** (`LowLevelKeyboardHook.ForgetMissedReleases`): the hook isn't called on the lock screen, in a UAC prompt or in an administrator window, so a key let go of there counted as held (Win: every hotkey without Win did nothing until Win was tapped). Before each physical event the "held" list is compared with `GetAsyncKeyState`; left alone are keys we swallowed (Windows never saw them) and keys a macro let go of while the user holds them. Locking / unlocking also starts over (`SessionSwitch` → `ForgetHeldKeys`) and ends "while held" macros.
- **Updates** (`AppUpdater`): (a) a running once / repeat macro didn't count as running and was cut off by the restart (now `MacroEngine.IsAnyMacroRunning`); (b) a release whose tag is higher than the version inside made every copy download, install and restart forever. The downloaded exe must be newer, and a version is tried three times at most, a day apart (`update.json` in the data folder, written before installing; `errors.log` says when an update didn't take). The install script retries a locked file and uses Windows' own `find` / `timeout` even if Unix tools come first in PATH.
- **`profiles.json` open in another program at start-up** (`MacroJsonSerializer.LoadProfiles`) counted as broken: it was moved away, the older backup loaded, and the next save made that permanent. Now it is waited for (5 s). If it stays locked it is left alone, the backup is loaded with a message, saves nobody asked for are skipped, and the first real one keeps the newer file as `profiles.not-loaded-….json`. A missing file is restored from its `.bak` instead of starting empty.
- **Timer handles**: every run has its own thread since 2.7.5 and left its waitable timer open (one Windows handle per macro run). `InputSimulator.CloseThreadTimer` at the end of each run.
- **Stuck key after a refused release**: a macro stopped while Windows refuses input (lock screen, UAC prompt) couldn't let go of its key. Refused releases are kept and sent again by the watchdog (`RetryRefusedReleases`), unless the user or a macro holds the key by then.
- **Loops stop with Shift / Ctrl / Alt held** (`StopLoopDespiteModifiers`): starting still needs an exact match, and a macro on exactly that combination goes first.
- **Tray "Exit"** asks before throwing away a half-edited macro. Every way of quitting now ends in `MainWindow.Quit`, which also tries a failed save once more.
- **Recording** (`Core/Engine/InputRecorder.cs`): inputs were written down when they were let go of, so holding W while tapping Space became "Space, then W". Overlapping inputs are now "Hold down W … Let go of W" around the rest; inputs that don't overlap stay single steps.
- **Keys MacroMaster uses itself** (`MacroEngine.ReservedFor`): the editor warns when a hotkey, extra key or mode switch key is the engine or quick-open key (a macro on F12 never ran, without a word), and saving Settings says so if a new key takes a macro's hotkey away.
- **AutoHotkey import**: more key names (`LControl`, `NumpadEnter`, `AppsKey`, `Browser_…`, `vk41sc01E` …). Extra keys come from the hotkey's own `#HotIf` line and steps, not from the whole script. "while its own key is held" loops become "While held" (they came in as "once" with their own key as an extra key and never ran). A hotkey on the left or right mouse button comes in switched off with a note, because it would take over every click; other `.ahk` imports still go live at once. An unreadable script no longer ends the import of the others.
- **Mouse buttons as extra keys** ("Mouse 4 + F6") work: held buttons are tracked (`LowLevelMouseHook.IsButtonDown`).
- **Files with `null` lists** (`"ChordKeys": null`) threw on every key press: gaps are filled when loading and importing (`FillGaps`). Errors in a hook handler are logged instead of ending the app.
- **"As administrator" on, but not set up in Windows** was only visible in `autostart.log`. Said once after the start, Settings shows it at the switch, and Save asks Windows for permission again.
- Tests: 116 → 165 (`HeldKeysTests`, `InputRecorderTests`, more in `SaveAndErrorTests`, `AhkImportTests`, `IndicatorAndUpdateTests`). Checked in the running app with sandbox copies: locked and missing profiles, tray Exit with unsaved changes, lock / unlock; the install script with a locked file. Not checked with real key presses: recording, and hotkeys after Win+L.

### Version 2.7.9 - UI review: 12 findings fixed (2026-12-22) — app version 1.3.2
- **"More options"** opened below the visible part of the column, as if nothing had happened: the editor scrolls to it.
- **Editor in small windows**: step rows are `WrapPanel`s now, so a long step takes a second line instead of pushing its duplicate / move / remove buttons out of view (the list no longer scrolls sideways, which also removes the white corner between the scroll bars). Field sizes are chosen so that a key press, a scroll and a wait fit one line at the smallest window. The line under "Steps" has its own row, the recording hint wraps, "Stop recording" is just "Stop".
- **Time estimate** (`UI/Editor/StepSummary.cs`): counts repeat blocks (nested too) and typed text the way the engine plays them, and says "plus waiting for a pixel" instead of leaving it out.
- **Problems show in the macro list** (`Core/Engine/HotkeyCheck.cs`, `MacroDefinition.Problem`): no hotkey, unknown key, a key MacroMaster uses itself, the hotkey of another macro, or an app its profile never runs in. Shown in amber in place of the details, for macros that are switched on. The editor's own warning uses the same check, which knows that two games can share a hotkey and that modes of one group do so on purpose.
- **A profile's app** is shown under the title and in the sidebar and is picked from the running apps, like in the macro editor (both use `UI/Controls/AppPicker.xaml`). "Rename…" is now "Edit…", also as a pencil beside the title. A profile with several apps (from a file) keeps them unless another app is picked; saving the dialog used to cut the list down to the first one.
- **Status bar**: "no macros live" while the engine is off; macros that can't run aren't counted.
- **Small grey text** is lighter (`TextMutedColor` #85858F → #9C9CA6): at least 4.5 : 1 on every surface, the selected option included.
- **Keyboard**: Esc goes back and Ctrl+S saves in the editor (`HostWindow_KeyDown`); not while a key is being captured or recorded, and an Esc that cancelled a capture doesn't close the page through its key repeat. The hotkey box and "More options" show the focus; row buttons appear when Tab reaches them.
- **Plain words**: "Scroll down 3 notches" and "Move mouse 40 right, 15 up" instead of -360 and -15. The saved numbers are the same (`MacroAction.ScrollNotches`, `DistanceX` … are editor-only).
- The category "General" (the default) isn't shown any more, and isn't found by the search.
- **Settings** asks before dropping changes, like the editor; so do tray "Exit" and "Restart as administrator". A wrong accent colour is now caught before anything is stored: the keys typed above it used to stay changed after "Cancel".
- **Screen readers**: every field and button has a name; the hotkey button says its hotkey.
- Tests: 165 → 202 (`HotkeyCheckTests`, `EditorTextTests`, the last one also checks every page for unnamed controls and the contrast of the theme). Checked in pictures and with simulated keys on a separate, hidden Windows desktop (so test windows can't take the user's keyboard): editor at 940 / 1000 / 1180 px, Settings, profile dialog, macro list. Not looked at: the installed app itself, other interface sizes than 100 %. The README screenshots still show the old look.

### Version 2.8.0 - Quick open with several keys (2026-12-22) — app version 1.3.3
- **The quick-open key can be a combination**, e.g. Ö + Ä + Ü + L (`Core/Native/KeyCombo.cs`; `AppSettings.QuickOpenKey` is still one text, single keys are read as before). It fires when the last of its keys goes down, in any order; only that key is swallowed, the earlier ones reach the app in front, like the extra keys of a macro. With Ctrl / Shift / Alt / Win in it the other modifiers have to be up (Ctrl+Shift+M isn't Ctrl+M); without any they don't count, so it works while sprinting.
- **Typing it**: "öäül", "ö ä ü l", "Ö+Ä+Ü+L" and "Ctrl + M" are understood, and the box shows how it was read. Without separators up to four letters or digits, no letter twice, so most typos are still refused.
- **Capture** collects all keys until every one of them is let go; clicking the button again puts the old key back. The engine on / off key stays a single key on purpose: it is the emergency stop.
- **Checks**: a macro is only reported as blocked if its hotkey presses the whole combination (`HotkeyCheck.Reserved`), so macros on L alone keep working. Settings refuses a combination with the engine key in it, and mouse buttons (accepted before, but never did anything).
- `KeyHelper`: "12" and "l, m" were read as some other key (`Enum.TryParse` takes numbers and lists).
- Tests: 202 → 245 (`KeyComboTests`). Settings checked in pictures and with simulated keys on a hidden desktop. Not checked with real key presses.

### Version 2.8.1 - F13 to F24 from macro pads (2026-12-24) — app version 1.3.4
- **Keys of a macro pad did nothing in MacroMaster**: the driver of the Huion Keydial KD100 sends its keys with `SendInput`, so Windows marks them as injected, and the keyboard hook ignores injected keys (or macros could trigger hotkeys). The "öäül" that led to 2.8.0 was one KD100 key: typed into the Settings box it was text, as a hotkey it never arrived.
- **F13 to F24 now count as pressed when another program sends them** (`LowLevelKeyboardHook.IsProgramInput`), for hotkeys, Capture and recording alike. No normal keyboard has these keys and nothing else reacts to them, so one key is enough: no Shift or Ctrl that the game sees too. Every other injected key is ignored as before.
- An F13 to F24 that a macro sends carries a mark (`InputSimulator.OwnKeyMark` in `dwExtraInfo`) and doesn't trigger anything. All other keys are sent unchanged.
- The Huion program knows the names F13 to F24, but its key field only takes a pressed key. Its settings are in `HUION_T200.cfg` in the program folder, one block of 0x234 bytes per key: byte 0 = 4 (keyboard), 12 to 15 = modifiers (12 Ctrl, 15 Win), 16 = number of keys, from 17 on the virtual keys, 3 bytes apart. Page 1 starts at 0x5B8; the order is row by row (15 keys), then the tall, the wide and the single bottom key. Writing it with the driver closed works, the driver keeps the values.
- Tests: 245 → 253. Also tried with the real hook and really sent keys: F13 from another program arrives, MacroMaster's own doesn't. Not checked with the KD100 itself.

### Version 2.8.2 - A new macro asks for its name first (2026-12-24) — app version 1.3.4
- **"New macro" opens a small dialog for the name** (`UI/Windows/NewMacroDialog`), then the editor with that name filled in. "Continue" needs a name; Enter confirms, Esc cancels without opening the editor. The name can still be changed in the editor.
- Tests: 253 → 254 (the check for unnamed controls covers the new dialog). Clicked through in the running app on a hidden desktop with a copy of the data: empty name, only spaces, Enter, Esc, Continue.
