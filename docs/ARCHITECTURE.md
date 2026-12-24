# Architecture map

A one-page map of the code, with pointers into docs/TECHNICAL_HANDOFF.md for
the detail. That document is authoritative; this file is the index an agent
should read first.

## Source tree

    src/DeskDancer/
      Program.cs        Entry point, CLI parsing, Velopack hook (must stay first)
      App.cs            Owns Settings, Library, BeatClock, Conductor, Crowd,
                        MateBus, mates, preset application, VFX overlay
      Settings.cs       Persisted settings.json model (also compiled into Android)
      Presets.cs        MatePreset model and PresetLibrary: loads shipped presets
                        from embedded presets/*.json and merges custom Settings.Presets
                        (also compiled into Android)
      Engine/           Behaviour and choreography. No UI code in here.
        MateBrain.cs      Per-mate state machine: idle, walk, sit, sleep, dance,
                          act, drag, fall, plus interaction reactions. Says which
                          clip shows and for how long.
        MateEventBus.cs   In-process mate-to-mate interaction bus (force_clip,
                          wind_gust, electric_shock, surf_wave, slam_bounce)
        DanceMoves.cs     Built-in moves as functions from beats elapsed to a pose
        Poses.cs          Limb pose targets the moves and brain aim at
        Conductor.cs      Beat clock session behind dance parties
        Crowd.cs          Mates finding, bumping and visiting each other
        Particles.cs      Notes, sparkles and similar short-lived effects
      Characters/       Character implementations and pack loading
        ICharacter.cs     The drawable character contract (frame in, pixels out)
        SpriteCharacter.cs  Sprite packs: discovery, character.json, decode,
                          trim/shrink/anchor/scale maths (BuildClip)
        ClipInteraction.cs  Data-driven interaction specs declared per clip in
                          character.json (wind_gust, electric_shock, surf_wave,
                          slam_bounce, force_clip)
        AssetPackInstaller.cs  Installs multi-character .zip and folder asset packs
        CharacterLibrary.cs  Folder scanning, personal/chosen/shipped precedence,
                          on-demand clip decoding and cache release
        RemixCharacter.cs  The built-in robot drawn in code (fallback character)
      Ui/                 MateView (drawing surface), MateRenderer (floor, character,
                          particles), MateWindow (overlay window, menu, gestures),
                          BreezeOverlayWindow (click-through desktop VFX for wind,
                          lightning, surf waves, slam shockwaves), SettingsWindow
                          (including Presets card), CharacterBrowserWindow,
                          RemindersWindow, ReminderNote, ColourPalette
      Platform/           Per-OS windowing, click-through, screen scaling
      Reminders/          ReminderBook (timers, dates, calendars), IcsReader,
                          ReminderWords, ReminderColours; ReminderKeeper is desktop
      Sounds/             SoundLibrary (built-in reminder/effect and user sounds),
                          WavSound, SoundPlayer (desktop)
      Updates/            Updater: Velopack checks against GitHub releases
                          (desktop only; Android has no self-update, see below)
      Tools/              DevTools (--render-test, --export-sample, --play-sound)
                          and SmokeTest (the end-to-end checks), ReminderChecks
    presets/              Shipped one-click preset JSON files embedded in both apps
    tools/                Python sprite tooling (build_move_clip.py, validate_packs.py)
    src/DeskDancer.Android/
      MainActivity, MateService, MateOverlay, StageCanvas:
                          Avalonia renders off-screen; a foreground service shows
                          each frame in a display-over-other-apps overlay
      PhoneReminders, PhoneNote, ReminderReceivers, RemindersActivity:
                          the Android reminders implementation (shared book,
                          phone UI and scheduling; calendars are desktop-only)
      CharacterAssets, CharacterFolder: shipped packs and the user's own folder

## How a frame gets drawn

1. MateBrain.Update advances the mate's state and produces a CharacterFrame:
   the requested clip name, clip time, limb pose, beat and energy.
2. MateView packs that into the frame the character draws with, and asks the
   character to draw itself around the feet point (MateRenderer handles the
   floor ellipse and particles around it).
3. A sprite pack resolves the requested clip (fallbacks: sleep to sit, drag
   and fall to each other, anything missing to idle), decodes it on demand,
   mirrors it if the mate faces the other way, and draws the current frame
   scaled so its anchor sits on the feet point. The scale is the screen
   height divided by the idle clip's content height, times the clip's own
   scale setting (see docs/CHARACTERS.md, Sizing and anchors).

Built-in Remix draws procedural poses instead of frames; the same CharacterFrame
drives it.

## Settings, presets and persistence

Settings.Load/Save round-trip one JSON file (path in docs/BUILDING.md).
Field names are compatibility surface: existing user files must keep working,
so add fields with defaults and never rename. App.ApplySettings pushes tempo,
always-on-top and debug labels into live windows after any change; the rest of
the settings (including AllowInteractions and DisabledMoves) are read as needed.

Presets combine a list of mates (characters and scales) with a move policy
("all", "enabled", "disabled" or "keep"). Shipped presets live in presets/*.json
and are embedded into the binary so no character ids are hardcoded in C#. Users
can save their live setup as custom presets in Settings.Presets and apply any
preset in one click from Settings or a mate's right-click menu (App.ApplyPreset).
Reminders keep their own reminders.json via ReminderBook, shared in model
between desktop and Android.

## Updates

Desktop copies installed by Velopack check GitHub releases (half a minute in,
then every six hours), download in the background and swap in at a quiet
moment. The Android APK is a standalone release asset installed by hand; there
is no Velopack or other auto-update on Android. Release mechanics are in
docs/TECHNICAL_HANDOFF.md section 4.5 and .github/workflows/release.yml.

## Android sharing rule

The Android project compiles desktop sources by path: all of Engine/ and
Characters/, Settings.cs, Presets.cs, Ui/MateView.cs and Ui/MateRenderer.cs,
the reminder book files, and the two sound files, and embeds presets/*.json.
Anything added there is Android code too: no desktop-only APIs, no references
to the desktop App type (pass plain values in, as MateView.DebugLabels does),
and keep UI types out of Engine/.

## Pointers

- Character format and loader detail: docs/TECHNICAL_HANDOFF.md section 3 and
  characters/README.md.
- Build, test and release: docs/BUILDING.md and handoff section 4.
- Conventions (style, commits, pull requests, art rights): handoff section 5.
- Known issues and limits: handoff section 6.2. Read before fixing "bugs" that
  are documented behaviour.
