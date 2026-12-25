# DeskDancer: technical handoff

For a coding assistant picking this project up with no memory of earlier work.

- Repository: `FriendlyUser/deskdancer` on GitHub, default branch `main`.
- State described: `main` at `55cde74` (merge of PR #102, 24 December 2026), version `1.6.6` (latest live release `v1.6.6`).
- Everything below was checked against the files and the Git history unless it is marked
  **(unverified)**. Paths are relative to the repository root.

---

## 1. What the app is

DeskDancer is a "desktop mate": a small animated character that lives in a transparent,
borderless, always-on-top window. It stands on the taskbar or Dock, wanders, sits, naps, is
dragged and thrown with the mouse, and dances to a shared beat. Several mates can be on
screen at once; they bump into each other and meet up to dance.

It is written in C# on .NET 10 with Avalonia 12 (Skia underneath). Characters are either
drawn in code (Remix, the built-in robot) or are "image packs": a folder of images plus an
optional `character.json`.

Platforms and release downloads (see `release.yml` and the README "Run it" table):

| Platform | Release file | Notes |
| --- | --- | --- |
| Windows 10/11 x64 | `DeskDancer-win-x64-Setup.exe`, `DeskDancer-win-x64-Portable.zip` | Per-user install, no admin. Not code-signed. |
| Linux x64 | `DeskDancer-linux-x64.AppImage` | Needs X11 or XWayland and a compositor for transparency. |
| macOS 12+, Apple silicon | `DeskDancer-osx-arm64-Portable.zip` | Ad-hoc signed only (no Apple developer ID). |
| macOS 12+, Intel | `DeskDancer-osx-x64-Portable.zip` | As above. |
| Android 8+ (API 26) | `DeskDancer-<version>-android.apk` | Described as a prototype. Sideloaded. One mate only. |

All desktop builds update themselves through Velopack from GitHub releases. Android does
not self-update.

## 2. Architecture

### 2.1 Source tree map

```
DeskDancer.slnx                 Solution; lists ONLY src/DeskDancer (not the Android project)
src/DeskDancer/                 Desktop app (net10.0, WinExe)
  Program.cs                    Entry point, CLI parsing (CliOptions), Velopack hook
  App.cs                        Avalonia Application: owns Settings, CharacterLibrary,
                                BeatClock, Conductor, Crowd, MateBus, mate windows,
                                preset application, VFX overlay, update loop
  Settings.cs                   Settings model + JSON load/save (including custom Presets);
                                also the Log class
  Presets.cs                    MatePreset model + PresetLibrary (loads embedded
                                presets/*.json and merges custom Settings.Presets; shared
                                with Android)
  Engine/                       Pure behaviour, no UI
    MateBrain.cs                State machine per mate (Idle/Walk/Sit/Sleep/Dance/Act/Drag/Fall
                                + interaction reactions)
    MateEventBus.cs             In-process mate-to-mate interaction bus (force_clip, wind_gust,
                                electric_shock, surf_wave, slam_bounce)
    DanceMoves.cs               15 built-in moves (functions of beats -> pose) and 4 routines
    Conductor.cs                BeatClock, DanceSession, Conductor (dance party)
    Crowd.cs                    Multi-mate awareness: collisions, gatherings
    Poses.cs, Ease.cs, Particles.cs
  Characters/
    ICharacter.cs               ICharacter interface, CharacterFrame, OwnClip, ClipTravel
    ClipInteraction.cs          Data-driven clip interaction specs read from character.json
    AssetPackInstaller.cs       Installs multi-character .zip and folder asset packs
    CharacterLibrary.cs         Finds packs in folders, loads on demand, frees idle clips
    SpriteCharacter.cs          Image-pack character + SpritePackLoader (manifest, discovery,
                                decoding, sprite sheets, background removal, streaming)
    FrameStream.cs              Reads long action clips frame by frame from the file
    DecodeThread.cs             Single decoding thread (memory reasons, see comments)
    RemixCharacter.cs           The built-in robot, drawn in code
  Platform/
    ClickThrough.cs             Click-through: Win32 window region, X11 input shape (libXext),
                                macOS ignoresMouseEvents toggled per frame via objc_msgSend
    ScreenProbe.cs              Reads screen pixels (Windows GDI; macOS screenshots) for tests
    ScreenUnits.cs              Pixels vs points per OS
    FrameMemory.cs, FreedMemory.cs  Frame memory; on Linux mmap'd, and malloc_trim after decoding
  Ui/
    MateWindow.cs               One transparent window per mate; menu (with Presets); input;
                                per-frame loop
    MateView.cs, MateRenderer.cs  Drawing (shared with Android and offline tools)
    BreezeOverlayWindow.cs      Single click-through full-screen VFX overlay (wind, frost wall
                                bursts, lightning arcs, surf waves, body slam shockwaves)
    SettingsWindow.cs           The Settings window (including Presets card; desktop only)
    CharacterBrowserWindow.cs   Searchable character browser with asset-pack filter
    ReminderNote.cs             The note a mate holds up for a reminder (desktop only)
    RemindersWindow.cs          The reminders window: month, coming up, reminders, calendars
    ColourPalette.cs            The round colour buttons of its form, and the colour picker window
  Reminders/                    Reminders and calendars, no UI (the book is shared with Android; see 2.10)
    IcsReader.cs                Reads calendar files (.ics): events, repeats, time zones
    ReminderBook.cs             Timers, dates and calendars; what is due; reminders.json
    ReminderKeeper.cs           Clock watching, the note, fetching web calendars
    ReminderWords.cs            Times, days and problems in words
    ReminderColours.cs          The colours a reminder's note can have: eight, or any "#rrggbb"
  Sounds/                       Reminder and clip effect sounds (SoundLibrary and WavSound shared with Android; see 2.10)
    WavSound.cs                 Reads a .wav file; writes it quieter and no longer than 30 s
    SoundLibrary.cs             The sounds that come with the app, and the user's own
    SoundPlayer.cs              Hands a sound to the system's player
  Updates/Updater.cs            Velopack wrapper: check, download, restart
  Tools/SmokeTest.cs            --smoke-test: drives the real app, used by CI (~3100 lines)
  Tools/ReminderChecks.cs       The reminders' own checks, run as one step of the smoke test
  Tools/DevTools.cs             --render-test, --export-sample and --play-sound
presets/*.json                  Shipped one-click presets (munchlax.json, all-pokemon.json),
                                embedded in desktop and Android builds
sounds/<id>.wav                 Reminder and clip effect sounds, built into the program and APK
tools/                          Python sprite tooling (build_move_clip.py, validate_packs.py)
src/DeskDancer.Android/         Android app (net10.0-android), see 2.9
characters/<id>/                Shipped character packs (21 packs; see section 3)
deployment-pack.json            Build-time include/exclude filter for shipped character packs
docs/<id>.png                   README showcase pictures, one per character
docs/prompts/                   Sprite-sheet prompt libraries + image-generation-consistency.md
packaging/                      icon.ico, icon.png, DeploymentPack.targets, macos/Info.plist
publish.sh, publish.ps1         Local self-contained single-file publish
.github/workflows/              build.yml, android.yml, release.yml
.github/pack.sh                 Velopack packing for one runtime
.github/update-test.sh          Real self-update test (installs 0.0.1, offers 0.0.2)
.github/android/smoke.sh, check.py  Android emulator test and screenshot checker
```

### 2.2 Entry point (`src/DeskDancer/Program.cs`)

1. `VelopackApp.Build().SetAutoApplyOnStartup(...).Run()` runs first, before anything else.
   This is required by Velopack: install/update hooks run the program with their own
   arguments. Auto-apply is skipped for `--version`, `--help`, `--smoke-test`,
   `--render-test` and `--export-sample`. Do not put code before this call.
2. `CliOptions.Parse(args)`. Unknown options are an error (exit code 2).
3. Tool modes (`--render-test`, `--export-sample`) call `SetupWithoutStarting()` and run
   `DevTools.Run`. Otherwise `StartWithClassicDesktopLifetime` with
   `ShutdownMode.OnExplicitShutdown`.

CLI switches: `--character <id>`, `--characters <folder>`, `--fresh`, `--verbose`,
`--help`, `--version`, `--export-sample <dir>`, `--render-test <dir>`,
`--update-feed <folder|url>`, `--smoke-test`, `--seconds <n>`, `--out <dir>`,
`--screenshots` (macOS). `--help`, `--verbose`, `--seconds`, `--out` and `--screenshots`
are in the code's help text (`CliOptions.HelpText`) but not in the README's list.

### 2.3 App (`src/DeskDancer/App.cs`)

- Holds the shared state: `Settings`, `CharacterLibrary Library`, `BeatClock Clock`,
  `Conductor`, `Crowd`, `List<MateWindow> Mates`, the open `SettingsWindow`, a lazy
  `Updater`, and (since the reminders, see 2.10) `ReminderKeeper Reminders` and the open
  `RemindersWindow`.
- `Initialize()`: smoke tests and `--fresh` use throwaway settings (`Persist = false`);
  `--character` also stops saving. Scans characters, starts preloading each mate's pack
  (first clip `fall`, because a mate arrives by dropping in), adds the Fluent theme,
  dark variant.
- `OnFrameworkInitializationCompleted()`: a 10-second timer calls
  `Library.ReleaseUnusedClips()`; spawns one `MateWindow` per saved mate; then either starts
  the smoke test or installs a UI-thread exception handler (errors are logged and marked
  handled) and starts the update loop.
- Update loop (`KeepUpToDate`): first check after 30 s (2 s with `--update-feed`), then every
  6 h. Every 2 s, if an update is downloaded and `AtRest()` is true (no menu or Settings
  window open, no unsaved settings, every mate Idle/Walk/Sit/Sleep), it restarts into it.

### 2.4 Window and overlay handling per OS

`Ui/MateWindow.cs`: each mate is its own borderless transparent window
(`TransparencyLevelHint = Transparent`, `ShowInTaskbar = false`, `ShowActivated = false`,
`Topmost` from settings). The window is a "stage" about 1.7 x 1.95 character heights.
Walking moves the window; jumps and spins are drawn inside it. A frame loop runs through
`RequestAnimationFrame`.

Click-through (`Platform/ClickThrough.cs`) differs by OS:

- Windows: a window region (`user32`/`gdi32`). This also clips drawing, so the region is only
  shrunk while nothing is drawn outside it; during a dance the whole window takes clicks.
- Linux: an X11 input shape (`libX11.so.6`, `libXext.so.6`). Wayland-only sessions are not
  supported; XWayland works per the README.
- macOS: a window cannot have an input shape, so the window is switched between taking and
  ignoring the mouse as the pointer moves on and off the character, every frame
  (`FollowPointer`).
- macOS only: `MateWindow` also follows display changes (lid, sleep/wake, monitors) via
  `FollowDisplays` / `KeepUpWithDisplays` (added in PR #31).

Screen units (`Platform/ScreenUnits.cs`): Windows and Linux work in real pixels scaled by
render scaling; macOS works in points.

### 2.5 Animation engine (`src/DeskDancer/Engine/`)

- `MateBrain` knows nothing about windows. It takes the usable screen area and produces a
  foot position, a pose and particles each `Update(dt)`. Key constants at the top of the
  class (walk speed, gravity, edge margin, knock speed, notice distance) are in character
  heights, so behaviour scales with size.
- `DanceMoves.cs`: each `DanceMove` is a pure function from beats elapsed to a
  `MoveFrame` (body pose + limb pose). Move ids: `bounce`, `sway`, `disco`, `sidestep`,
  `shuffle`, `wiggle`, `headbang`, `poplock`, `starjump`, `twirl`, `tornado`, `backflip`,
  `cartwheel`, `moonwalk`, `strut`. Routines: Disco Fever, Street, Acrobat, Chill.
- `Conductor.cs`: `BeatClock` (wall clock, shared so mates stay in time), `DanceSession`
  (queue of moves, shareable), `Conductor` (the non-stop dance party; its `Pool` is the set
  of enabled built-in moves).
- `Crowd.cs`: all mates on a desktop; collisions (`Collide` setting) and `Gathering`s
  (`Mingle` setting).
- "The floor" (`Settings.Floor`, `Settings.FloorHeight`, `Settings.FloorRise`): nothing takes
  a mate below it. It is only configurable by editing `settings.json`.
- Image characters are moved as a whole (bounce, lean, spin, flip). Remix is rigged and
  also uses `LimbPose`.
- `MateBrain.IsCalm` is shared by `MateWindow` and Android `MateOverlay` so frames are never
  skipped mid-blend, mid-hop, mid-turn, or while non-`Zzz` particles fly. `Facing` flips ease
  with a brief `Body.Turn` card-turn (except full-scene `Act` clips), non-rigged posture
  shifts cushion with a micro-squash settle, upcoming state clips (`walk`, `sit`, `sleep`,
  `drag`, `danceBase`) are preloaded ahead of their first frame, and wind-wall hits rebound
  ballistically without snapping back toward the wall.

### 2.6 Character loading (`src/DeskDancer/Characters/`)

- `CharacterLibrary.Scan()` looks in these roots, in this order, and the first folder with a
  given name wins: `--characters` folder, the user's chosen folder
  (`Settings.CharactersFolder`), the per-user folder (`<ConfigDir>/characters`), then the
  shipped folder (`characters/` next to the executable, or
  `DeskDancer.app/Contents/Resources/characters` on macOS, or the unpacked APK copy on
  Android). Folders starting with `.` or `_` are skipped. A folder counts as a pack if it has
  an image directly in it or one level down.
- `"builtin"` is always present (Remix) and is the fallback for anything missing or broken.
  The default character is `mochi` (`CharacterIds.Default` in `Settings.cs`).
- With `ClipsOnDemand` (on while mates are shown), only the idle clip is decoded at load.
  Other clips decode on first use on the single `DecodeThread` and are released after 60 s
  unused. Unpacked clips are capped at 400 frames; frames are shrunk to 640 px on the long
  side (`SpritePackLoader.MaxFrameSide`, lowered on Android).
- Long one-shot clips are streamed (`FrameStream.cs`) instead of unpacked when: the clip does
  not loop (actions by default), it is a single animated file (not a sheet or folder), it
  has an `anchor` in `character.json`, `normalize` is off, and it would take at least 16 MiB
  unpacked. Streamed clips may have up to 6000 frames. Domo's Apple Tree relies on this.

### 2.7 Settings and logs (`src/DeskDancer/Settings.cs`)

- Stored as indented JSON at `Settings.FilePath` = `<ConfigDir>/settings.json`, where
  `ConfigDir` is `Environment.SpecialFolder.ApplicationData` + `DeskDancer`:
  `%APPDATA%\DeskDancer` (Windows), `~/.config/DeskDancer` (Linux),
  `~/Library/Application Support/DeskDancer` (macOS).
- The log is `<ConfigDir>/deskdancer.log`, deleted and restarted once it passes 512 KB.
  `Log.Info` only prints with `--verbose`; `Log.Error` always writes.
- Fields: `Mates` (character id + scale per mate), `Bpm`, `Wander`, `AutoDance`,
  `AutoActions`, `Collide`, `Mingle`, `AllowInteractions`, `Gravity`, `Floor`,
  `FloorHeight`, `Effects`, `AlwaysOnTop`, `ClickThrough`, `Debug`, `AutoUpdate`,
  `Reminders`, `Sounds`, `SoundVolume`, `ReminderSound`, `SoundsFolder`,
  `CharactersFolder`, `AutoSave`, `DisabledMoves`, `Presets`. Comments and trailing commas
  are accepted when reading.
- `DisabledMoves` keys: a built-in move id (`backflip`) or `<character>/<clip>`
  (`domo/action_fart`). If every built-in move is disabled, the loader re-enables them all.
- With `AutoSave` off, `Save()` only sets `Unsaved`; `Save(now: true)` writes.
- On Android the same `Settings` class is used (the file lives in app storage), plus Android
  `SharedPreferences` named `deskdancer` for `solid` and `characters-folder`
  (`src/DeskDancer.Android/MobileApp.cs`), and `reminders-shown` for the reminders already
  notified (`PhoneReminders.cs`). The reminders themselves are in `reminders.json` in app
  storage, as on the desktop.

### 2.8 Updates (`src/DeskDancer/Updates/Updater.cs`)

- Velopack `UpdateManager` with a `GithubSource` for
  `https://github.com/FriendlyUser/deskdancer` (no token; prereleases off), or a local
  folder/URL given by `--update-feed`.
- `CanUpdate` is only true for a copy installed by Velopack (Setup.exe, the AppImage or the
  Mac zip). `dotnet run` builds and `publish.sh` builds report `Unavailable`.
- States: `Unavailable`, `Idle`, `Checking`, `Downloading`, `Ready`, `Failed`. Changes
  happen on the UI thread.
- Packages are made per runtime with `--channel <rid>` (see `.github/pack.sh`), so each
  release has `releases.<rid>.json` plus `.nupkg` files.

### 2.9 Android (`src/DeskDancer.Android/`)

- Not in `DeskDancer.slnx`. It does not reference the desktop project; it compiles shared
  files in by `<Compile Include=...>`: all of `Engine/*.cs` and `Characters/*.cs`,
  `Platform/FrameMemory.cs`, `Platform/FreedMemory.cs`, `Ui/MateRenderer.cs`,
  `Ui/MateView.cs`, `Settings.cs`, `Presets.cs`, the reminder book (`Reminders/ReminderBook.cs`,
  `IcsReader.cs`, `ReminderColours.cs`, `ReminderWords.cs`) and `Sounds/SoundLibrary.cs`
  with `Sounds/WavSound.cs`, and embeds `presets/*.json` as resources. Anything added to
  those folders, or those files, must also compile for Android (no desktop-only Avalonia
  APIs, no Win32/X11 calls there). The wav files in `sounds/` ship as raw resources, for
  the reminders' notification channels.
- `MainApplication.cs`: `AvaloniaAndroidApplication<MobileApp>`. `MobileApp` shows no
  windows; the static `Stage` class holds Settings, Library, Clock and Conductor.
- `MateService.cs`: foreground service (type `specialUse`) with a notification that has Dance
  and Put away buttons. Intent actions are `io.github.friendlyuser.deskdancer.*`.
- `MateOverlay.cs`: two `SYSTEM_ALERT_WINDOW` overlay windows that move together: the
  stage (never takes touches) and a hit box over the character's body. Driven by
  `Choreographer` frame callbacks.
- `StageCanvas.cs`: Avalonia renders off-screen into a `RenderTargetBitmap`, shown in a
  plain Android view. This was done because Avalonia's SurfaceView was composed opaque in an
  overlay (black box).
- `CharacterAssets.cs`: every pack except `_source` folders ships as APK assets and is
  copied to app storage on first start and after each app update.
- `CharacterFolder.cs`: user packs come from a folder chosen with Android's picker (SAF tree
  URI) and are copied into `CharacterLibrary.UserFolder`; only changed files are copied;
  64 MB per-file limit.
- `PhoneReminders.cs`: the reminders on the phone. It reads the same `reminders.json` as
  the desktop (`ReminderBook.Load()`, in app storage), puts up one notification per due
  reminder (with **Done** and **In N min**), sets an `AlarmManager` alarm for the next thing
  due (exact when Android allows it, otherwise inexact), and takes notifications down when
  their reminder is answered, switched off or removed. `Answer(context, key, how, from)` is
  the one way a reminder is answered, from the note, a notification or the screen. There
  is one notification channel per sound (`reminder-<sound>`), since on Android 8+ the
  channel, not the notification, owns the sound. The reminders and the mate's own
  notification each have a group (`reminders`, `mate`), so Android does not bundle them
  under a summary of its own (`ranker_group`), which it left up, on the reminder's channel,
  after the reminder was answered. Keys already notified are kept in the
  `reminders-shown` preferences, so a restart does not ring again.
- `ReminderReceivers.cs`: `ReminderAlarmReceiver` (not exported) takes the alarm and the
  notification buttons; `ReminderStartReceiver` sets the alarm again after a restart, an
  app update, a change of clock or time zone, or a change of the exact-alarm permission.
- `PhoneNote.cs` and `MateOverlay.ShowNote`: while a reminder is due and the mate is on the
  screen, the mate holds up a note in an overlay window of its own above it, the desktop's
  note in the same colours, and catches the eye (`MateBrain.Alert`) when it comes up and
  every three minutes after. `MateService` looks at the book every 30 seconds or sooner
  when something is due, so the note does not wait for the alarm.
- `RemindersActivity.cs`: the reminders screen (opened from the main screen or from a
  notification): the switch, the two permissions (notifications, exact alarms), what is due,
  a form for a timer or a date with a colour and a sound, the list with **On** and
  **Remove**, and the snooze, sound and alert options. Calendars (`.ics`) are not offered
  on the phone; ones added on the desktop are not in the phone's own book.
- `MainActivity.cs`: settings UI, permission flow, and test hooks through an intent extra
  `command` (`start`, `dance`, `rest`, `act`, `stop`, `reload`, `choose-folder`,
  `open-folder`, `show-moves`, `remind`, `reminders`, plus a `calm` flag). `remind` takes
  `title`, `seconds` (an int extra), `colour` and `sound`, and adds a date that far ahead. The activity is exported, so any app can
  send these (low risk, but worth knowing).
- Version: `ApplicationDisplayVersion` is `0.1.0` in the csproj; the release workflow
  overrides it with the release version and sets `ApplicationVersion` to
  `major*10000 + minor*100 + patch`.

### 2.10 Reminders (`src/DeskDancer/Reminders/`, added after the state described above)

A mate hops and holds up a note when a timer, a date or a calendar event is due. The README
section "Reminders and a calendar" says what the user sees; this is how it is built.

- `ReminderKeeper` (one, owned by `App`, made once the mates are spawned) ticks once a second
  on the UI thread. It asks the book what is due only when the book changed or something is
  due (`Book.Version`, `NextDue`), opens a `ReminderNote` above the mate that holds the
  notes (`Teller()`, below), and takes the note's answers
  (`Answer("open" | "done" | "snooze" | "off")`). It puts a note away when its reminder or
  calendar was removed or switched off, and moves it to another mate when its own is
  removed, becomes another character, or is no longer the one chosen. Calendar files are parsed with `Task.Run`; web calendars are
  fetched with one static `HttpClient` (30 s, 20 MB at most) every 6 h, and 30 min after a
  failure. The address is never logged.
- `ReminderBook` is the model. It is saved as `<ConfigDir>/reminders.json`, with a copy of
  each calendar in `<ConfigDir>/calendars/<id>.ics`, each written to a temporary file and
  moved into place. A book that cannot be read is copied to `reminders.json.unreadable` and
  the app starts with none. The JSON keys (`options`, `reminders`, `calendars`, `handled`,
  `snoozed`) are users' data, like the settings': do not rename them. Smoke tests and
  `--fresh` use a book that is never read or written (`Persist = false`).
- Time: the book works in "wall-clock seconds" (seconds since 1970 as the user's clock shows
  them), so "09:30 every weekday" needs no zone. Timers and "remind me again" are kept in UTC
  seconds, since they are lengths of time. `ReminderBook.Zone` (the computer's zone; a test
  can give another) converts between the two, and "now" is passed in to every method that
  needs it, so the checks run at fixed times. The keeper re-reads the computer's zone every
  five minutes (`TimeZoneInfo.ClearCachedData`), because .NET reads it once.
- `IcsReader` reads RFC 5545 files: folded lines, parameters, escaped text, `VEVENT`,
  `VTIMEZONE`, `RRULE` (daily to yearly with `INTERVAL`, `COUNT`, `UNTIL`, `BYDAY`,
  `BYMONTHDAY`, `BYMONTH`, `BYSETPOS`, `WKST`), `EXDATE`, `RDATE`, `RECURRENCE-ID`,
  `STATUS:CANCELLED`. A repeat it does not know is kept on its first date and counted. A zone
  the file gives no rules for is looked up with `TimeZoneInfo.TryFindSystemTimeZoneById`;
  one that is not found is taken as the computer's own time and counted. `VALARM` is ignored.
  It was compared with python-dateutil and Python's `zoneinfo` on 5,000 repeating events and
  27,672 local times, with no difference. It is a port of `app/ics_reader.gd` in
  `FriendlyUser/deskpet_godot`, which has the same feature; a fix to one probably belongs in
  the other too.
- A link (from a calendar file, or typed by the user) is opened only when the user presses
  **Open the link**, and only if it is `http://` or `https://`. Keep it that way: a calendar
  file comes from someone else.
- Which mate, and what it does to catch the eye, are two options of the book: `Teller` (a
  character id, or `""` for the first mate out) and `Alert` (`"hop"`, `"dance"`, `"action"`,
  or the key of one dance or action, as `Moves.KeyOf` names it for the settings'
  `DisabledMoves`). `ReminderKeeper.Teller()` is the first mate out that is that character,
  or the first mate when it is not out. `MateBrain.Alert(how)` does it when the note opens,
  and answers with what it did; whatever it cannot do is a hop. While the note is unanswered
  a dance or an action is done again as soon as the mate is through with it
  (`ReminderKeeper.Repeats`, `MateBrain.CatchingTheEye`); a hop, or a mate that can only
  hop, every `NudgeSeconds`. `TellerChoices()` and `AlertChoices()` are what the reminders window's **Who tells
  you** card lists, and `ShowAlert()` is its **Show me**. Both options default to what the
  app did before they existed, and a book saved before then reads as that.
- Colour and sound. A reminder and a calendar each have a `Colour` (an id from
  `ReminderColours`, `""` for the gold every note had before, or a colour of the user's own
  as `"#rrggbb"` in small letters, which stays that even where it equals one of the eight)
  and a `Sound` (`""` for the
  usual one, `"none"`, the id of a sound that comes with the app, or `"file:<name>"` for one
  of the user's own). They are looked up when a note is shown (`Book.ColourOf`,
  `Book.SoundOf`), not kept on the `Occurrence` or in `snoozed`, so a change shows on a note
  that is already up. A value that is not known reads as `""`.
- Any colour. `ColourPalette` (the form's row of round buttons) and each row's **Colour**
  menu end in **Custom colour...**, which calls `RemindersWindow.AskColour`: by default
  `ColourDialog.Ask`, a small window around Avalonia's `ColorView` (the
  `Avalonia.Controls.ColorPicker` package; its look is added to the app's styles in
  `App.cs`, without which the control draws nothing) with alpha switched off. The smoke
  test puts its own answer in `AskColour`, and opens a `ColourDialog` to look at it. The
  note's edge and the dots are in the colour as picked; words in it go through
  `ReminderColours.TextHexOf`, which mixes a dark colour with white until its luma
  (0.299 r + 0.587 g + 0.114 b) is 140. Buddy Studio Desktop uses the same rule and number.
- The sounds (`src/DeskDancer/Sounds/`). The ones that come with the app are the `.wav`
  files of `sounds/`, built in as resources named `DeskDancer.Sounds.<id>.wav`
  (`sounds/README.md` says where they come from and how to add one). The user's own are the
  `.wav` files of `<ConfigDir>/sounds` (`SoundLibrary.UsualFolder`), or of a folder they
  chose on the Sounds card (`Settings.SoundsFolder`, `SoundLibrary.Chosen`; `App.SetSoundsFolder`).
  `SoundLibrary.Folder` is the one in use: the chosen folder while it exists, the usual one
  otherwise (`ChosenGone`). In a chosen folder nothing is deleted (`Remove` refuses, and the
  rows have no **Remove**) and nothing is written over (`Add` answers `"already_there"` for
  a different file of the same name). Only the top level is listed, 50 files at most;
  `Scan()` also says how many there are. `SoundLibrary.Resolve` turns a choice into a sound,
  falling back to the usual one (`Settings.ReminderSound`) and then to the chime when a file
  is gone. `App.PlaySound` reads its bytes, `WavSound` makes them quieter (the samples times
  the square of `SoundVolume / 100`) and cuts them at 30 s, and `SoundPlayer` writes the
  result to a file in the temporary folder and hands it to the system: `PlaySound` of
  `winmm.dll` on Windows, `afplay` on macOS, and on Linux the first of `paplay`, `pw-play`
  and `aplay` that is there and works. A file `WavSound` cannot read is handed over as it
  is. Nothing here throws into the UI; a failure is logged once. Only the Linux way has been
  heard working (`paplay`, in the tests' own machine): the Windows and macOS ways are
  untested. `SoundPlayer.Hand` lets a test take the file instead of a player, so the smoke
  test makes no noise.
- When it plays: `ReminderKeeper` plays when a note opens and again every `NudgeSeconds`
  while it is unanswered, `MostSounds` times at most for a note (a turn counts whether or
  not anything was heard), and stops the sound when the note is answered or put away. A note
  that only moves to another mate neither plays again nor starts the count again.
  `Settings.Sounds` off, a volume of 0 and `"none"` are all silence; the **Play** buttons of
  the reminders window play whatever `Sounds` says, since pressing one is asking to hear it.
- The Android app compiles the book (`ReminderBook.cs`, `IcsReader.cs`,
  `ReminderColours.cs`, `ReminderWords.cs`) and `SoundLibrary.cs` with `WavSound.cs`, but
  not `ReminderKeeper.cs`, `ReminderNote.cs`, `RemindersWindow.cs` or `SoundPlayer.cs`: the phone
  has its own (see 2.9). Keep those shared files free of Avalonia and of desktop-only calls.
  `Engine/` and `Settings.cs` still know nothing of `Reminders/` and `Sounds/` (the three
  words `Alert` goes by are constants of `MateBrain`, which the book repeats, and the
  settings name the chime by its id). `ReminderWords.NoteLine` is the note's "when" line on
  both.

### 2.11 Mate interactions, VFX overlay and presets (added in v1.6.x / PR #102)

- **Data-driven mate interactions (`Characters/ClipInteraction.cs`, `Engine/MateEventBus.cs`, `Ui/BreezeOverlayWindow.cs`):**
  Clips in `character.json` can declare an `"interaction"` block of type `force_clip`,
  `wind_gust`, `electric_shock`, `surf_wave`, or `slam_bounce` (plus an optional `"sound"`
  `.wav` played via `App.PlayEffectSound`). `InProcessMateBus` resolves targets on the same
  monitor (`nearest_mate`, `all_other_mates_same_monitor`, or `all_within_range_same_monitor`),
  enforces global autonomous (`12 s`), shared screen-wide push (`45 s`), and per-clip cooldowns
  (bypassed on manual menu triggers), and dispatches `MateEffectMessage` synchronously.
  `BreezeOverlayWindow` is a single lazily created, click-through full-screen overlay that
  renders wind/frost bursts, jagged lightning arcs, traveling ocean waves, and body-slam
  shockwaves (disabled cleanly when `Settings.Effects` is off or click-through is unavailable).
  `Settings.AllowInteractions` toggles all mate-to-mate interactions on/off.
- **One-click presets (`Presets.cs`, `presets/*.json`, `App.ApplyPreset`):**
  Shipped presets live as JSON files under `presets/` (`munchlax.json`, `all-pokemon.json`)
  and are embedded into both desktop and Android assemblies as `DeskDancer.Presets.<name>.json`
  so zero character ids are hardcoded in C#. `PresetLibrary.All(settings)` merges built-in
  presets with user-saved custom presets in `Settings.Presets`. Applying a preset resolves
  installed characters via `CharacterLibrary.ResolveId` (gracefully skipping characters excluded
  by a custom `deployment-pack.json`), preloads them, replaces active `MateWindow`s evenly
  across the screen, and applies the preset's `movesMode` (`"all"`, `"enabled"`, `"disabled"`,
  or `"keep"`). Users can load, save, update, and delete custom presets from **Settings →
  Presets** or load them in one click from a mate's right-click **Presets** submenu.

## 3. The character format

Authoritative user documentation: `characters/README.md`. The loader is
`SpritePackLoader` in `src/DeskDancer/Characters/SpriteCharacter.cs`.

### 3.1 Layout

```
characters/<id>/            <id> = folder name = character id (used in settings and --character)
  character.json            optional manifest
  idle.webp                 the only clip really needed
  walk.webp sit.webp sleep.webp drag.webp fall.webp
  dance.webp dance_<name>.webp     dances (danced to the beat, loop)
  action_<name>.webp               actions (played once, off the beat)
  _source/                  ignored by the app: scripts and source art to rebuild the clips
```

- Image types: `.png .gif .webp .jpg .jpeg .bmp`.
- A clip can be an animated GIF/WebP, a sprite sheet named `<clip>_<cols>x<rows>.png`, or a
  folder of frames in natural name order.
- Known clips: `idle`, `walk`, `sit`, `sleep`, `drag`, `fall`. Aliases exist
  (`stand`, `run`, `nap`, `held`, and others). Fallbacks: `sleep` to `sit`, `drag` and `fall`
  to each other, anything missing to idle plus built-in motion. With no idle, the first
  frame of another clip is used.
- Names starting `dance` are dances; names starting `action` are actions; any other
  unknown name also becomes a dance.
- Without transparency, a uniform corner colour is removed (`removeBackground: "auto"`).

### 3.2 `character.json`

Top level: `name`, `height` (px at 100%, default 150), `facing` (`right`/`left`),
`pixelArt`, `fps` (default 10), `removeBackground` (`"auto"`, `false`, or a colour),
`tolerance` (0 to 200, default 28), `normalize`, `danceBase` (clip used behind built-in
dance moves, default `"dance"`, exposed as `ICharacter.BuiltInDanceClip`), and `clips`.

Per clip under `clips`: `file` or `folder`, `columns`, `rows`, `count`, `fps`, `loop`,
`name` (menu name), `scale`, `anchor` (`[x, y]`, the point between the feet, in frame
pixels), and `travel` (actions only: `[[seconds, heights], ...]`, positive to the right
of the art, linear between keys, at most 20 heights from the start).

Shipped packs set `removeBackground: false` and give an `anchor` for every clip. The
generator scripts write `character.json` themselves.

### 3.3 Shipped characters

21 image packs ship under `characters/`: `aspen`, `biscuit`, `bulbasaur`, `charmander`,
`deerling`, `domo`, `domo-plush`, `eevee`, `ember`, `frankie`, `kori`, `lyra`, `mochi`,
`munchlax`, `pikachu`, `piplup`, `remix-example` (made by `--export-sample`), `snorlax`,
`sprig`, `squirtle`, `vulpix`, plus the code-drawn Remix (`builtin`).

How each was made is in `characters/<id>/_source/README.md`. Broadly:

- Animated from one picture (cut-out puppet): `mochi` (photo), `lyra` (drawing credited to
  @thaissingarts; the README asks that the credit stays), `sprig` (commissioned drawing),
  `frankie`, `biscuit`.
- Drawn by Python scripts: `domo`, `domo-plush` (same shapes, different painter), `kori`,
  `ember`, `aspen`, `piplup`, and `munchlax` (ray-traced 3D model).
- Matte 2×2 sprite-sheet pipeline (`tools/build_move_clip.py` + `tools/validate_packs.py`):
  `bulbasaur`, `charmander`, `deerling`, `eevee`, `pikachu`, `snorlax`, `squirtle`,
  `vulpix`. Follow `docs/prompts/image-generation-consistency.md` (attached `idle.webp`
  reference frame, sequential sheet chaining, `--no-fill-holes --match-idle-palette`, and
  mandatory high-res before-vs-after + live playback gate) before committing rebuilt clips.
- Scripts use Python 3 with `numpy`, `pillow`, and `scipy`; some legacy `_source` scripts
  also use `opencv-python-headless`, `onnx`, `onnxruntime` or `ncnn`, and Real-ESRGAN
  weights (`lyra`, `sprig`, `mochi`).
- `.gitignore` excludes `characters/*/_source/sheet.png`, `parts.png`, `turn.png`, and
  `characters/_backup/`.

### 3.4 Adding a character (as a repository change)

1. Make `characters/<id>/` with at least an idle clip; add `character.json` with `name`,
   `height`, `facing`, and an `anchor` per clip.
2. Keep generator scripts and source art in `characters/<id>/_source/` with a `README.md`
   saying how it was made and how to rebuild it (every existing pack does this).
3. Add a showcase picture `docs/<id>.png` and a section in `README.md` (each character has
   one, with a `--character <id>` hint and a link to its `_source` README). Mention any
   actions in the README "Actions" section and in `characters/README.md` if relevant.
4. Nothing in C# needs to change: the desktop csproj copies `characters/**` next to the
   program, and the Android csproj ships `characters/*/**` except `_source`.
5. The smoke test decodes every frame of every pack (`EveryClipLimit` = 180 s in
   `Tools/SmokeTest.cs`), so big packs slow CI and can push that limit. Run
   `python3 tools/validate_packs.py` before opening a PR.
6. Check the art's provenance with the owner first (see 5.5).

## 4. Build, run, test and release

### 4.1 Requirements

- .NET 10 SDK (CI uses `actions/setup-dotnet@v5` with `10.0.x`). There is no `global.json`.
- Packages: `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`,
  `Avalonia.Fonts.Inter`, `Avalonia.Controls.ColorPicker` 12.2.0, `Velopack` 1.2.161 (desktop); `Avalonia.Android` 12.2.0
  (Android). SkiaSharp comes in through Avalonia.
- Android: `dotnet workload install android`, JDK 17 (Temurin in CI), Android SDK.
- Set `AVALONIA_TELEMETRY_OPTOUT=1` when building (the scripts and workflows do).
- The .NET SDK was not installed in the environment this document was written in, so no
  build was run while writing it.

### 4.2 Commands

```bash
dotnet run --project src/DeskDancer                 # run from source (cannot self-update)
./publish.sh                                        # self-contained single file -> dist/<rid>
./publish.sh win-x64                                # cross-build for Windows from Linux
./publish.sh osx-arm64                              # on a Mac: dist/osx-arm64/DeskDancer.app
.\publish.ps1 [linux-x64]                           # Windows PowerShell, default win-x64
dist/linux-x64/DeskDancer --smoke-test --seconds 15 --out smoke
dist/linux-x64/DeskDancer --render-test out/        # contact sheets of every move
dist/linux-x64/DeskDancer --export-sample out/      # Remix as an example image pack
.github/pack.sh linux-x64 1.2.3 Releases            # Velopack pack after publishing
.github/update-test.sh linux-x64                    # real self-update test (needs a display)
```

`publish.sh` runs `dotnet publish src/DeskDancer -c Release -r <rid> --self-contained true
-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none`.
For `osx-*` it builds the `.app` bundle, fills `@VERSION@` in `packaging/macos/Info.plist`
from the csproj `<Version>`, and ad-hoc signs with `codesign` when that exists.

Android:

```bash
dotnet workload install android
dotnet build src/DeskDancer.Android -t:InstallAndroidDependencies \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" -p:AcceptAndroidSDKLicenses=True
dotnet publish src/DeskDancer.Android -c Release -o dist/android \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME"
# APK: dist/android/*-Signed.apk
```

### 4.3 Tests

There are **no unit test projects** and no `dotnet test` step. Testing is end-to-end:

- `--smoke-test` (`src/DeskDancer/Tools/SmokeTest.cs`, about 3,100 lines) drives the real app
  through scheduled steps and writes `smoke-result.txt` and snapshots to `--out`. It exits
  0 only if every step ran, windows kept drawing and nothing threw. It covers dancing,
  parties, menus, drag and throw, disabled moves, actions (including Apple Tree with and
  without room), collisions, gatherings, mate interactions (wind gust, electric shock, surf
  wave, body slam, and click-through VFX overlay), asset pack installation, the searchable
  character browser, one-click presets (`munchlax`, `all-pokemon`, `enabled`-moves filtering,
  and custom preset save/apply/delete), clip loading and releasing, and decoding every clip
  of every pack. On Windows and macOS it also reads screen pixels to check transparency and
  click-through. For the reminders it runs `Tools/ReminderChecks.cs`, lets a timer run
  out and presses each answer on the note, and adds a date and a calendar file through the
  reminders window. `SettingsWindow.Switches` is flipped by reflection in the Settings step,
  which also counts that window's drop-down lists (currently 4: character, size, tempo, and
  custom presets): a new switch there needs no test change, a new drop-down does.
- `.github/update-test.sh`: installs a 0.0.1 build, offers the same build as 0.0.2 from a
  local feed, and requires it to update and restart within 180 s.
- `.github/android/smoke.sh` + `check.py`: on an Android 14 emulator, installs the APK,
  grants the overlay permission, shows Mochi, dances, drags, runs Domo's Fart and Apple Tree,
  picks a user folder through the system picker, opens it in Files, and unticks Backflip.
  `check.py` (Pillow, numpy) judges the screenshots. Before the app starts it waits for the
  phone's load to fall (`am wait-for-broadcast-idle`, then a one-minute load under 6, four
  minutes at most). An app with an "Application Not Responding" window in
  `dumpsys window windows` at that point (the launcher, when it happens) is force-stopped and
  started again, and its main thread's stack is printed from `/data/anr`. After that,
  `patience` taps **Wait** on such a window; the drag is repeated only when such a window
  took the swipe. Last come the reminders: the `remind` command adds a reminder due in 8
  seconds; the test waits for the note, checks that it was drawn, that a notification on the
  `reminder-alarm` channel is up and that the mate tried to catch the eye, taps the note's
  **Done** (where the log says it is), and checks that the note and the notification went
  away. A second reminder is answered with **Done** in the notification shade.

### 4.4 CI workflows

`.github/workflows/build.yml` ("build"): on every push (all branches and tags), every pull
request, manual dispatch (input `mac_smoke_runs`), and `workflow_call` (input `version`).
One job `build`, matrix:

| Runner | RID |
| --- | --- |
| `windows-latest` | `win-x64` |
| `ubuntu-latest` | `linux-x64` |
| `macos-latest` | `osx-arm64` |
| `macos-15-intel` | `osx-x64` |

Steps: publish (via `publish.sh` on macOS); smoke test (Linux under `xvfb-run` with
`openbox`; Windows via PowerShell with desktop screenshots; macOS with `--screenshots`, a
180 s watchdog, and crash-report printing); upload `smoke-<rid>`; install packing tools;
self-update test; pack with Velopack (for a release, first downloads the previous release
to make delta packages); upload `Velopack-<rid>` (release only); upload
`DeskDancer-<rid>` (macOS as a `ditto` zip).

`.github/workflows/android.yml` ("android"): on push and pull request only when `src/**`,
`characters/**`, the workflow or `.github/android/**` change; manual dispatch;
`workflow_call`. One job `apk` on `ubuntu-latest`: JDK 17, .NET 10, Android workload, SDK
parts, build (signed with the repository key if the secrets exist), upload
`DeskDancer-android`, enable KVM, run `reactivecircus/android-emulator-runner@v2` (API 34,
x86_64, `pixel_6`), upload `smoke-android`.

`.github/workflows/release.yml` ("release"): manual dispatch only, input `version`.
Permissions `contents: write`. Jobs:

1. `check`: version must match `^[0-9]+\.[0-9]+\.[0-9]+$`; fails if `v<version>` is already
   published; deletes a leftover draft; fails unless the csproj `<Version>` equals the input.
2. `desktop`: calls `build.yml` with the version.
3. `android`: calls `android.yml` with the version, `secrets: inherit`.
4. `publish`: downloads artifacts, installs `vpk` at the Velopack version from the csproj,
   creates a draft release `v<version>` with the APK and generated notes, uploads each
   runtime's Velopack packages with `vpk upload github --merge`, then un-drafts it.

### 4.5 How a release is made (observed pattern)

1. A PR whose only change is `<Version>` in `src/DeskDancer/DeskDancer.csproj`, with the
   commit message `Version X.Y.Z` (body: a one-paragraph summary of what is new, except
   1.4.1 which has none). Branch names seen: `claude/version-1.3.0`, `version-1.4.1`.
2. Merge it to `main`.
3. Run **Actions > release > Run workflow** on `main` with the same number.

The version number must go up each time: installed copies update to whatever is newest,
and a bad release is fixed by releasing a higher number. History of `<Version>`: 1.0.0 (first
commit), 1.1.0 (first self-updating version), 1.1.1, 1.2.0, 1.2.1, 1.3.0, 1.4.0, 1.4.1. All
eight exist as published GitHub releases. Patch bumps have been used for fixes and small
art changes; minor bumps for new characters or features.

On 1 December 2026 the release workflow failed three times in `check` before succeeding;
at least one was because `1.4.2` was entered while the csproj said `1.4.1`. The guard works.
Creating the tag also triggers `build` and `android` on the tag through their `push`
trigger; that tag `build` run was cancelled on one Mac job.

### 4.6 Secrets

- Release uses only `GITHUB_TOKEN` for the desktop side.
- Optional Android signing secrets: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`,
  `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`. The log of the v1.4.1 release says **"No
  signing key in the repository's secrets"**, so released APKs are signed with a throwaway
  key per build. A new APK will not install over an older one without uninstalling first.
  Setting up a key is the owner's decision; it cannot be done from a PR.
- Windows and macOS builds are not signed with paid certificates; there are no signing
  secrets for them.

## 5. Conventions

### 5.1 Code style

- C# with file-scoped namespaces, `Nullable` and `ImplicitUsings` on, `LangVersion latest`,
  collection expressions (`[]`), primary constructors, `GeneratedRegex`, `sealed` classes.
- Four-space indentation. No `.editorconfig` and no formatter or analyser config in the repo.
  `TreatWarningsAsErrors` is false.
- Many `<summary>` XML doc comments and inline comments, written in plain, full-sentence
  English that explains *why* (for example the memory reasoning in `DecodeThread.cs`).
  New code should match that tone.
- Native interop uses `[DllImport]` guarded by `OperatingSystem.IsWindows()/IsLinux()/IsMacOS()`
  checks, with a `_failed` style flag so a missing library disables the feature quietly.
- Engine code has no UI dependencies. Keep it that way: Android compiles it in.
- User-facing errors are returned as strings ("what went wrong, or null"), and failures are
  logged with `Log.Error` rather than thrown at the user.

### 5.2 Commit messages

- Imperative or descriptive sentence, sentence case, no trailing full stop, no type prefixes
  (no `feat:`). Examples: "Add Ember, a fireball with a flame on its head", "Keep the
  mates on screen on a Mac when its displays change".
- Optional area prefix: `Android:`, `Android test:`, `Smoke test:`, `Self-update test:`.
- Release commits: `Version X.Y.Z`.
- Bodies are wrapped at about 72 columns, in plain prose, sometimes with short headed lists
  (see `97ca7f5`). They say what changed for the user and why.
- Commits from the assistant end with `Co-Authored-By:` and `Claude-Session:` trailers.
- About 93 of 134 commits are by the assistant; the owner (GitHub user FriendlyUser) merges
  PRs and has made a few direct README edits.
- Branches are merged into feature branches with messages like "Merge main: <summary of
  what came in>".

### 5.3 Pull requests

- Every change reaches `main` through a GitHub PR merged with a **merge commit** (48 merge
  commits; no squash). Titles in the log are "Merge pull request #N from
  FriendlyUser/<branch>".
- Branch names: `claude/<adjective>-<name>-<suffix>`, `ccr-<id>`, or descriptive
  (`claude/add-biscuit-corgi`, `version-1.4.1`).
- One theme per PR is usual (a new character, a fix, a version bump). Version bumps are
  separate PRs.
- No PR template or CODEOWNERS file exists. No open issues or PRs at the time of writing.

### 5.4 Documentation style

- British spelling ("colour", "behaviour"), plain words, short concrete sentences, no
  marketing. Technical terms are often explained in everyday words.
- `README.md` is wrapped at about 90 columns and is the main user and developer guide.
  Each character has a README section, and each pack has `_source/README.md`.
- Behaviour changes usually update the README in the same commit or PR (for example the
  floor, updates, settings, actions).

### 5.5 Art, rights and AI disclosure

- `characters/README.md`: "Only use artwork you made or have permission to use."
- Lyra: drawing by @thaissingarts; keep the credit.
- Sprig: commissioned drawing; `_source/README.md` says the owner holds the rights.
- Biscuit: the README and `_source/README.md` say its look comes from a picture the author
  made with an AI image generator (`characters/biscuit/_source/reference.webp`). This is
  the only explicit AI-art disclosure found. Keep it if Biscuit's art is changed, and ask the
  owner whether any new AI-made art should carry a similar note **(owner preference
  unverified)**.
- Domo and Plush Domo: the READMEs say Domo is NHK's mascot and this is a fan drawing.
- Piplup, Sprig and Munchlax: the owner removed third-party ownership notes for Piplup and
  Sprig in commits `e18a2cc`, `220d683` and `4e2e6f2` (29 November 2026). Do not re-add or
  change such notices without asking.
- There is **no LICENSE file** in the repository.

## 6. Current state

- Version: `1.6.6` in `src/DeskDancer/DeskDancer.csproj` and latest published GitHub release
  (`v1.6.6`, 18 assets across Windows, Linux, Intel/Apple Silicon macOS, and Android APK).
- Android app display version in the csproj is still `0.1.0`; releases override it.

### 6.1 Recent merged PRs (newest first)

- #102: One-click presets (`presets/munchlax.json`, `presets/all-pokemon.json` with
  `domo-plush`, custom preset save/delete in Settings and mate context menu).
- #101: Version 1.6.6 (bump only).
- #100: Verified polish of 7 Pokémon clips (`snorlax/dance_spin`, 4 Pikachu F9–F16
  right-tail patches, Vulpix native-res `dance_zoomies` & `action_nod_off`) plus
  `docs/prompts/image-generation-consistency.md`.
- #99: Version 1.6.5 (bump only).
- #98: Added/upgraded 18 `12f` `drag`/`fall`/`walk`/`sleep` clips across all 8 Pokémon packs.
- #95: Rebuilt 47 `12f`/`16f` Pokémon signature moves with matte palette lock.
- #92: Signature matte moves for Pikachu, Squirtle, and Charmander.
- Earlier PRs (#38–#91): mate interactions (`wind_gust`, `electric_shock`, `surf_wave`,
  `slam_bounce`), click-through VFX overlay, clip SFX, asset pack installer, character
  browser, deployment packs, and classic Pokémon packs (see `docs/CHANGE_HISTORY.md`).

### 6.2 Known issues and limits (from README and code)

- Linux: needs X11 or XWayland and a compositing window manager; without one the mate sits
  on a black rectangle. The AppImage may need `libfuse2` or `--appimage-extract-and-run`.
- Windows click-through only shrinks the clickable area while not dancing; during a dance
  the whole window (about 1.7 x 2 character heights) takes clicks.
- macOS: the app must be moved out of Downloads before first run, or self-update may fail
  on a read-only translocated copy. Gatekeeper warns on first open.
- An update replaces the `characters` folder next to the program; user packs must live in
  the per-user or chosen folder.
- Unpacked clips are capped at 400 frames and 640 px; streamed clips need an `anchor`.
- Android is a prototype: one mate; the floor is always on; on Android 12+ the mate is drawn
  slightly see-through unless "Solid mate" is on; APKs are not signed with a stable key
  (see 4.6); no self-update.
- The floor height can only be set by editing `settings.json`.
- Reminders: calendars are desktop only; the phone has timers and dates of its own. A reminder
  is changed by removing it and adding it again. Alarms
  inside a calendar file are not used. A calendar's web address is stored in plain text in
  `reminders.json`. The build sets `InvariantGlobalization`, so on Windows a zone named in a
  calendar file without its rules (which the standard asks a file to bring) may not be found;
  it is then counted and shown as unknown. The note does not wait for a full-screen program.
- No `TODO`, `FIXME` or `HACK` markers were found in the C#, Python, shell or workflow files.

## 7. Working on this repo as an AI assistant

### 7.1 Before you change anything

- Read `README.md` and `characters/README.md` first; they are accurate and detailed.
- Work on a branch and open a PR. Do not push to `main`. Keep version bumps in their own PR,
  and never run the release workflow unless the owner asks.
- Keep `README.md` in step with any behaviour change, in the same British, plain style.

### 7.2 What Linux can and cannot check

- You can build all desktop targets from Linux (`./publish.sh win-x64` cross-compiles). You
  cannot pack or sign a Mac build on Linux (`pack.sh` refuses), and the `.app` is not
  sealed when built off a Mac.
- The Linux smoke test needs a display: `xvfb-run -a -s "-screen 0 1280x720x24"` plus a
  window manager (`openbox`), as in `build.yml`. Pixel checks of transparency and
  click-through only run on Windows and macOS, so Linux CI does not prove them.
- Win32, macOS (`objc_msgSend`, CoreGraphics) and display-following code cannot be run on
  Linux. Read it carefully, keep the `OperatingSystem.Is*()` guards, and rely on the CI
  matrix (four runners) to exercise it. Ask the owner to test on real hardware for anything
  visual.
- The Android build needs the workload, JDK 17 and the SDK; the emulator test needs KVM.
  Expect to rely on the `android` workflow rather than local runs.

### 7.3 Pitfalls

- The Android project compiles desktop files in by path. Adding a file to
  `Engine/` or `Characters/` adds it to Android too. Using a desktop-only API there will
  break the `android` workflow, which only runs when `src/**`, `characters/**` or its own
  files change.
- `DeskDancer.slnx` holds only the desktop project, so `dotnet build DeskDancer.slnx` does
  not build Android.
- `VelopackApp...Run()` must stay the first thing in `Main`.
- The `vpk` tool version is read from the `Velopack` package version in
  `DeskDancer.csproj` by `pack.sh` and `release.yml`. Change it in one place only, there.
  Keep the Avalonia version the same in both csproj files **(not enforced; my inference)**.
- `.sh` files must keep LF line endings (`.gitattributes`); Windows CI runs them in bash.
- Velopack channels are the runtime ids (`win-x64` etc.). Renaming a channel or the pack
  id `DeskDancer` would strand installed copies.
- Settings field names are the JSON keys in users' existing `settings.json`. Renaming one
  silently loses users' settings. Add new fields with safe defaults.
- `DisabledMoves` keys include character folder names and clip names. Renaming a pack
  folder or a clip changes those keys and the character id saved for each mate.
- Smoke-test timings are tight on slow runners; there are named limits (`Patience`,
  `StartUpLimit`, `EveryClipLimit`) in `SmokeTest.cs`. Each new pack adds decoding time.
- On GitHub Actions, `macos-latest` (`osx-arm64`) occasionally cancels after 15 minutes
  queued with 0 steps run (transient runner capacity); verify `steps: 0` / `conclusion:
  cancelled` and re-run with `gh run rerun <id> --failed`.
- Building Avalonia sends telemetry unless `AVALONIA_TELEMETRY_OPTOUT=1` is set.

### 7.4 Large binary assets

- `characters/` is about 83 MB and `docs/` about 4.7 MB in the working tree; `.git` is about
  150 MB. The largest file is `characters/domo-plush/action_apple_tree.webp` (about 9 MB).
- There is no Git LFS. Every regenerated `.webp` adds a full new copy to history, so avoid
  committing repeated re-renders; regenerate once, check, then commit.
- Do not commit `sheet.png`, `parts.png` or `turn.png` debug outputs (already ignored).
- All shipped packs go into every desktop build and the APK, so pack size is download size.

### 7.5 Things that need the owner

- Running the release workflow and choosing version numbers.
- Android signing key secrets.
- Any decision on licences, third-party character notices or credits.
- Testing on real Windows, macOS and Android devices, especially click-through,
  transparency, multi-monitor and sleep/wake behaviour.

## 8. Uncertain or unverified points

- Velopack channel selection at run time: packs use `--channel <rid>`, and the code does not
  set an explicit channel in `UpdateManager`. The self-update test passes in CI, so it works,
  but I did not confirm the mechanism.
- Whether the owner wants AI-art disclosure on future characters (only Biscuit has one).
- No local build or test was run while writing this; facts about CI results come from the
  GitHub Actions API for the 1 December 2026 runs.
