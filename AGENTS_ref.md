# Notes for coding assistants

Start with [docs/TECHNICAL_HANDOFF.md](docs/TECHNICAL_HANDOFF.md). It describes how the app is
built, how to build, test and release it, the conventions this repository follows, and the
pitfalls found so far. [docs/CHANGE_HISTORY.md](docs/CHANGE_HISTORY.md) has every merged pull
request with its full description, newest first, and the commits on `main`.

The rules that matter most:

- Work on a branch and open a pull request. Pull requests are merged with merge commits. Never
  push to `main`, and never run the release workflow unless the owner asks.
- Keep version bumps (`<Version>` in `src/DeskDancer/DeskDancer.csproj`) in a pull request of
  their own.
- `src/DeskDancer.Android` compiles files from `src/DeskDancer` (`Engine/`, `Characters/`,
  `Settings.cs`, the reminder book in `Reminders/` but not `ReminderKeeper.cs`,
  `Sounds/SoundLibrary.cs`, `Sounds/WavSound.cs` and a few more) by path. Code there must
  build for Android too.
- There are no unit tests. The checks are the `--smoke-test` mode, the self-update test and the
  Android emulator test, which run in CI (`.github/workflows`).
- Keep `README.md` in step with any change in behaviour. Write in plain English with British
  spelling and short sentences.
- Ask the owner before changing credits, licences or notices about a character's art, and say
  where art was made with AI.
