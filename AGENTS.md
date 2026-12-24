# DeskDancer: notes for AI agents

Start with docs/TECHNICAL_HANDOFF.md. It is the deep, authoritative account of how
the app is built, tested and released, and of the pitfalls found so far. The rules
that matter most are also in AGENTS_ref.md. This file is the short way in.

## Guides in this repo

- docs/BUILDING.md: prerequisites, build, run, test and publish commands,
  command-line flags, deployment packs, and troubleshooting.
- docs/CHARACTERS.md: the character pack format and the full sheet/video-to-
  animation conversion pipeline, including the rules for generating new
  animations.
- docs/prompts/image-generation-consistency.md: lessons learned from sprite
  sheet batches, mandatory reference-frame chaining, and the before-vs-after
  acceptance gate before opening a PR.
- docs/ARCHITECTURE.md: a map of the code, with pointers into the technical
  handoff instead of repeating it.
- docs/API.md: the .NET XML documentation generated from the XML comments in
  the code (docs/api/DeskDancer.xml), and how to regenerate it.
- characters/README.md: the user-facing pack format. Read it before touching
  any pack.
- docs/CHANGE_HISTORY.md: every merged pull request, newest first. It is
  generated from GitHub; do not hand-edit it.

## Repo layout

    DeskDancer.slnx          Desktop solution (the Android project is separate)
    src/DeskDancer           The app: Engine, Characters, Ui, Platform, Tools,
                             Updates, Reminders, Sounds, Settings.cs, Presets.cs
    src/DeskDancer.Android   Android app; compiles shared desktop files by path
    characters/<id>          Shipped packs (folder name = character id)
    characters/<id>/_source  Scripts and provenance for a pack; ignored by the app
    presets/                 Shipped one-click preset JSON files, embedded in the app
    sounds/                  Reminder and effect sounds, embedded in the program
    tools/                   Python pack tooling (build_move_clip.py, validate_packs.py)
    docs/                    Handoff, guides, prompt libraries, change history, showcase pictures
    packaging/               Icons, platform packaging, DeploymentPack.targets
    deployment-pack.json     Controls which character packs are included in builds
    .github/workflows        build, android and release workflows
    publish.ps1 / publish.sh Self-contained single-file build into dist/<rid>

## Rules that matter most

- Work on a branch and open a pull request. Pull requests are merged with merge
  commits. Never push to main, and never run the release workflow unless the
  owner asks.
- Keep version bumps (the Version element in
  src/DeskDancer/DeskDancer.csproj) in a pull request of their own, with the
  commit message "Version X.Y.Z".
- Keep character and preset logic strictly data-driven: never hardcode
  character slugs in C#. Shipped presets live in presets/*.json (embedded as
  resources) and clip interactions live in characters/<id>/character.json.
- The Android project compiles files from src/DeskDancer by path (Engine/,
  Characters/, Settings.cs, Presets.cs, most of Reminders/, Sounds/SoundLibrary.cs
  and Sounds/WavSound.cs, plus Ui/MateView.cs and Ui/MateRenderer.cs) and embeds
  presets/*.json. Code there must build for Android too: no desktop-only APIs,
  and no references to the desktop App type. Pass what shared code needs in as
  plain values instead.
- There are no unit tests. The checks are the smoke test (--smoke-test), the
  render test for packs (--render-test), tools/validate_packs.py, and the CI
  workflows. See docs/BUILDING.md.
- Keep README.md in step with any change in behaviour, in the same plain
  English with British spelling and short sentences.
- Settings field names are the JSON keys in users' existing settings.json.
  Renaming one silently loses users' settings. Add new fields with safe
  defaults.
- VelopackApp Run must stay the first thing in Main.
- Ask the owner before changing credits, licences or notices about a character's
  art, and say where art was made with AI.
- Never commit characters/_backup/, dist/, bin/ or obj/ (see .gitignore).

## Character packs in one paragraph

A pack is a folder of images; only an idle clip is required. Clips named dance*
become dances, action_* become one-shot actions, anything else unknown also
becomes a dance, and missing clips fall back to idle plus built-in motion. For
the full format, conversion pipeline (`tools/build_move_clip.py`), sizing and
anchor rules, and verification steps (`tools/validate_packs.py`), see
docs/CHARACTERS.md and docs/prompts/image-generation-consistency.md.
characters/<id>/_source/README.md records where every shipped clip came from;
keep it updated whenever a clip is rebuilt.
