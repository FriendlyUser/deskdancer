# Building, running, testing and publishing

## Requirements

- .NET 10 SDK. There is no global.json; check with dotnet --list-sdks. CI uses
  actions/setup-dotnet with 10.0.x. A machine with only the .NET 9 SDK cannot
  build this repo.
- NuGet packages are listed in src/DeskDancer/DeskDancer.csproj (Avalonia
  12.2.0, Velopack 1.2.161) and restore on first build.
- Android additionally needs the Android workload, JDK 17 and the Android SDK
  (see docs/TECHNICAL_HANDOFF.md section 4.2). This file covers the desktop app.
- Set AVALONIA_TELEMETRY_OPTOUT=1 when building without the scripts: Avalonia's
  build step otherwise sends anonymous usage data to its vendor. The publish
  scripts and workflows set it for you.

## Run from source

    dotnet run --project src/DeskDancer

Add flags after -- , for example:

    dotnet run --project src/DeskDancer -- --character vulpix --debug

A framework-dependent build in bin/Debug needs a .NET 10 runtime installed
system-wide. On a machine where the 10 SDK lives in a user folder rather than
Program Files, double-clicking that exe prompts to install .NET. Use the
self-contained publish below for a double-clickable build.

## Publish (self-contained, no .NET needed)

    .\publish.ps1               Windows, win-x64 -> dist/win-x64
    .\publish.ps1 linux-x64    Linux build
    ./publish.sh win-x64        Cross-build for Windows from Linux or macOS

The scripts run dotnet publish for the chosen runtime with self-contained
single-file settings into dist/<rid>. The published folder also gets a copy of
the characters folder next to the exe. dist/ is git-ignored; never commit it.

A GitHub release is a different thing: the release workflow (run manually from
the Actions tab on main, with a version input) packs Velopack installers for
every desktop platform plus the Android APK, and publishes them on a tagged
GitHub release. Installed copies then update themselves. See
docs/TECHNICAL_HANDOFF.md section 4.5. Never run it unless the owner asks.

## Command line

    --character <id>     Start with this character (builtin or a folder name)
    --characters <dir>   Also look for character folders here
    --fresh              Ignore saved settings for this run
    --verbose            Print state changes to the console
    --debug              Label each mate with the animation it is showing,
                         for this run only (Settings window switch is permanent)
    --version, --help    Print and exit
    --smoke-test [--seconds n] [--out dir]
                         Exercise every feature, exit 0 on success
    --render-test <dir>  Render PNG contact sheets of every move and state
    --export-sample <dir> Write the built-in character out as an example pack
    --play-sound <name> [--volume n]
                         Play a reminder sound and report the result
    --update-feed <where> Look for updates at a folder or web address instead
                         of GitHub, and look straight away

## Tests

There are no unit tests and no dotnet test step. Testing is end-to-end:

- --smoke-test drives the real app through about 39 scheduled steps (windows,
  menus, dancing, parties, drag and throw, collisions, gatherings, the Settings
  window switches by reflection, the reminder checks in
  Tools/ReminderChecks.cs, and decoding every clip of every pack) and exits 0
  only if every step passes. It needs a display. On Windows and macOS it also
  samples screen pixels for transparency and click-through; that probe is flaky
  in a busy desktop session (it samples whatever window is behind the mate) and
  fails intermittently with no code change involved. If it fails there, re-run
  it; judge pack work by --render-test and per-clip decode checks (see
  docs/CHARACTERS.md). Slow CI runners can also trip its landing timeout.
- --render-test <dir> --character <id> writes moves-*.png, states.png and
  hero.png. It must exit 0 for a new or rebuilt pack, and the sheets must show
  correct facing, floor anchoring and no banding.
- CI (.github/workflows): build.yml (desktop matrix plus smoke tests on every
  pull request), android.yml (APK build and emulator test), release.yml
  (manual, version input). Nothing reaches main without a pull request whose
  checks pass.

## XML documentation

The C# sources carry XML doc comments throughout. To generate the .NET XML
documentation file without changing any project settings:

    dotnet build src/DeskDancer -p:GenerateDocumentationFile=true

then copy the emitted DeskDancer.xml to docs/api/DeskDancer.xml. The copy in
this repo was generated that way; regenerate it in a docs pull request after
public API changes. See docs/API.md for coverage notes.

## Where things live at runtime

- Settings: %APPDATA%/DeskDancer/settings.json on Windows,
  ~/.config/DeskDancer/ on Linux, ~/Library/Application Support/DeskDancer/
  on macOS. The Settings window shows the exact path and can open the folder.
- Personal characters (%APPDATA%/DeskDancer/characters on Windows, and the
  equivalents elsewhere) are looked in before the shipped folder next to the
  program, so a pack there survives updates. A folder chosen in Settings is
  looked in first of all.
- Self-updating copies replace the folder next to the program on update; keep
  your own characters in the personal or chosen folder.
