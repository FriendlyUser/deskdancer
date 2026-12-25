using System.Diagnostics;
using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskDancer.Characters;
using DeskDancer.Engine;
using DeskDancer.Platform;
using DeskDancer.Reminders;
using DeskDancer.Sounds;
using DeskDancer.Ui;
using DeskDancer.Updates;

namespace DeskDancer.Tools;

/// <summary>
/// Drives the real app through its features for a few seconds and exits with 0 only if
/// every step ran, the windows kept drawing frames and nothing threw. This is what CI
/// runs on Windows, Linux and macOS.
/// </summary>
public static class SmokeTest
{
    /// <summary>
    /// One thing the test does, once the run is <paramref name="At"/> of the way through. A
    /// step that needs the app to have got somewhere first says what it is still waiting for,
    /// or null when that is nothing. It is held until then, and fails the run with those
    /// words if it is kept waiting too long.
    /// </summary>
    sealed record Step(double At, string Name, Action Run, Func<string?>? WaitingFor = null, double WaitUpTo = Patience);

    /// <summary>Seconds a step may be kept waiting unless it says otherwise, and seconds the first frame may take to appear.</summary>
    const double Patience = 10, StartUpLimit = 30;

    /// <summary>
    /// Seconds the check of every clip may take. It decodes every frame of every character
    /// there is, so it grows with each character that is added, and on the slowest of the
    /// machines the builds run on it no longer fits in <see cref="Patience"/>.
    /// </summary>
    const double EveryClipLimit = 180;

    /// <summary>The most one hold-up counts for on the run's clock, in seconds.</summary>
    const double LongestTick = 0.5;

    /// <summary>A real 4x4 opaque PNG, for the made-up character packs of the asset pack steps.</summary>
    const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAAEklEQVR42mO4Y7PgPzJmIF0AAL8HK3F8QqhvAAAAAElFTkSuQmCC";

    public static void Start(App app, CliOptions options)
    {
        string outDir = options.Out ?? Path.Combine(Path.GetTempPath(), "deskdancer-smoke");
        Directory.CreateDirectory(outDir);
        var report = new List<string>();
        var watch = Stopwatch.StartNew();
        double total = Math.Max(6, options.Seconds);
        bool finished = false;
        Window? backdrop = null;

        // The report is written as the test goes, so that if the app crashes, what it had
        // done up to then is still there to read.
        string resultFile = Path.Combine(outDir, "smoke-result.txt");
        File.WriteAllText(resultFile, "");
        void Note(string line)
        {
            report.Add($"[{watch.Elapsed.TotalSeconds,5:0.00}s] {line}");
            Console.WriteLine(report[^1]);
            File.AppendAllText(resultFile, report[^1] + Environment.NewLine);
        }

        void Finish(bool pass, string reason)
        {
            if (finished) return;
            finished = true;
            Note((pass ? "PASS: " : "FAIL: ") + reason);
            backdrop?.Close();
            app.Quit(pass ? 0 : 1);
        }

        void Snap(MateWindow mate, string name)
        {
            mate.Snapshot(Path.Combine(outDir, name + ".png"));
            var b = mate.Brain;
            Note($"snapshot {name}: state={b.State} move={b.CurrentMoveName ?? "-"} foot=({b.FootX:0},{b.FootY:0}) window={mate.Position} frames={mate.FrameCount}");
        }

        // Keep the mate where it lands so the checks below are repeatable.
        app.Settings.Wander = false;
        app.Settings.AutoDance = false;
        // Nor do the mates here take any notice of one another: what they do when they
        // do is tested by itself, in "mates together".
        app.Settings.Collide = false;
        app.Settings.Mingle = false;

        // Where the screen can be read back (Windows, and macOS once screenshots have been
        // allowed), put a plain backdrop in a colour the characters never use behind
        // everything. If that colour shows through the empty part of a mate's window, the
        // window really is transparent on this machine.
        ScreenProbe.UseScreenshots = options.Screenshots;
        var backdropColour = Color.FromRgb(128, 96, 16);
        // What that colour comes out as on screen. A Mac's screenshot is in the display's own
        // colours, which are near the ones asked for but not the same.
        var backdropSeen = backdropColour;
        if (ScreenProbe.Supported)
        {
            backdrop = new Window
            {
                Title = "DeskDancer smoke test backdrop",
                Background = new SolidColorBrush(backdropColour),
                WindowDecorations = WindowDecorations.None,
                WindowState = OperatingSystem.IsMacOS() ? WindowState.Normal : WindowState.Maximized,
                ShowInTaskbar = false,
                ShowActivated = false,
            };
            // On a Mac it is laid over the work area by hand.
            if (OperatingSystem.IsMacOS() && MainScreen() is { } screen)
            {
                backdrop.WindowStartupLocation = WindowStartupLocation.Manual;
                backdrop.Position = screen.WorkingArea.Position;
                backdrop.Width = screen.WorkingArea.Width / screen.Scaling;
                backdrop.Height = screen.WorkingArea.Height / screen.Scaling;
            }
            backdrop.Show();
        }

        // Has a fresh look at the screen before pixels are read off it. On a Mac that is a
        // screenshot, which is kept with the results as a picture of the desktop, and what the
        // backdrop looks like in it is read from a spot that shows nothing else.
        void LookAtScreen(string picture)
        {
            var screen = MainScreen() ?? throw new InvalidOperationException("there is no screen");
            if (ScreenProbe.Look(screen, Path.Combine(outDir, picture + ".png")) is { } problem)
                throw new InvalidOperationException("could not look at the screen: " + problem);
            if (!OperatingSystem.IsMacOS()) return;
            var plainSpot = new PixelPoint(screen.WorkingArea.X + 24, screen.WorkingArea.Y + 24);
            if (ScreenProbe.PixelAt(plainSpot) is not { } plain) throw new InvalidOperationException("could not read the screenshot");
            if (!ScreenProbe.Near(plain, backdropColour, 72))
                throw new InvalidOperationException($"the screenshot shows {plain} where the backdrop ({backdropColour}) should be, so it is not showing this program's windows. Is screen recording allowed for whatever started it?");
            backdropSeen = plain;
        }

        // Ticks of the run's timer spent waiting for the Settings window to draw what it was last told.
        int looksAtSettings = 0;
        // The reminders' steps: the links a reminder asked to have opened, and a few looks for
        // the note and the window to lay themselves out.
        int looksAtNote = 0, looksAtReminders = 0;
        var linksOpened = new List<string>();
        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        void RemindersFail(string why) => throw new InvalidOperationException("Reminders: " + why);
        // Presses a button as a click on it would.
        void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        // The reminders' sounds. Nothing is ever heard in a test run, and no player is started:
        // each file that would have been played is kept here instead. The user's own sounds
        // are kept with the results of the run, not beside the user's settings.
        var soundsPlayed = new List<byte[]>();
        app.SoundLibrary.UsualFolder = Path.Combine(outDir, "sounds");
        app.SoundPlayer.Folder = Path.Combine(outDir, "sounds-played");
        if (Directory.Exists(app.SoundLibrary.UsualFolder)) Directory.Delete(app.SoundLibrary.UsualFolder, true);
        app.SoundPlayer.Hand = path =>
        {
            soundsPlayed.Add(File.ReadAllBytes(path));
            return true;
        };
        // True if the last sound played was this one (one that comes with the program), at this volume.
        bool PlayedLast(string sound, int volume = 70) =>
            soundsPlayed.Count > 0 && soundsPlayed[^1].AsSpan().SequenceEqual(WavSound.Read(app.SoundLibrary.Bytes(sound)!)!.Write(volume));
        // The colour a note's edge is drawn in, and whether the line that says who reminds you is in it too.
        string EdgeOf(ReminderNote note) =>
            note.Edge is ISolidColorBrush edge && ReferenceEquals(note.NameLine.Foreground, note.Edge) ? $"#{edge.Color.R:x2}{edge.Color.G:x2}{edge.Color.B:x2}" : "not one colour";
        // Chooses an entry of a menu, as a click on it would.
        void Choose(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        // What the steps on sounds and colours pass from one to the next, and a few looks for their note to lay itself out.
        long soundAt = 0;
        int looksAtColour = 0;
        // The colour picker, opened in one step and looked at in the next, once it has laid itself out.
        ColourDialog? colourPicker = null;
        // How light a colour is, as the eye has it: what decides whether words in it can be read on a note.
        static double Luma(Color colour) => 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B;
        // True if the day (a day number) has a dot on it in the Reminders window's month.
        bool HasDot(RemindersWindow window, long day) =>
            window.DayButtons.FirstOrDefault(button => button.Tag is long shown && shown == day) is { Content: StackPanel { Children: [_, { Opacity: > 0.5 }] } };
        // Where the first mate's floor and its window were before the floor was raised.
        double lowFloor = 0;
        int lowWindow = 0;
        // Frames already drawn by the initial mate before the presets step replaces it.
        int priorMateFrames = 0;

        MateWindow First() => app.Mates[0];
        Screen? MainScreen() => First().Screens.Primary ?? First().Screens.All.FirstOrDefault();

        // The image packs that are installed, and a check that a mate really became the
        // character it was asked to be, not the built-in one standing in for a broken pack.
        var packs = app.Library.Available.Where(c => c.Folder != null).Select(c => c.Id).ToList();
        // The characters made up for the asset pack steps, kept for the browser step.
        var testCharacters = new List<CharacterInfo>();

        // Load them all now. That reads each pack's idle clip, which can take a tenth of a
        // second or more, and the steps below are on a clock: loaded on the spot, a new
        // mate would still be dropping in when it is checked.
        foreach (string id in packs)
        {
            var loading = Stopwatch.StartNew();
            var character = app.Library.Load(id);
            static string List(IReadOnlyList<OwnClip> clips) => clips.Count == 0 ? "none" : string.Join(", ", clips.Select(c => c.Name));
            Note($"loaded '{id}' in {loading.ElapsedMilliseconds} ms; its own dances: {List(character.DanceClips)}; its actions: {List(character.ActionClips)}");
        }
        bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
        void MustBe(MateWindow mate, string id)
        {
            if (app.Library.ErrorFor(id) is { } error)
                throw new InvalidOperationException($"character '{id}' failed to load: {error}");
            if (!Same(mate.Character.Id, id))
                throw new InvalidOperationException($"asked for character '{id}' but got '{mate.Character.Id}'");
        }

        // Landing can end in a bounce, which touches the floor on its way back up.
        string? NotOnTheFloor(MateWindow mate)
        {
            var b = mate.Brain;
            return b.State != MateState.Fall && Math.Abs(b.FootY - b.Floor) <= 2 ? null : $"footY={b.FootY:0.#} floor={b.Floor:0.#} state={b.State}";
        }

        // What each loaded pack is holding in memory: the clips its mates have been showing.
        string Held() => string.Join("; ", app.Library.LoadedPacks.Select(p =>
            p.BytesInMemory == 0 ? $"{p.Id} nothing" : $"{p.Id} {string.Join("+", p.ClipsInMemory)} ({p.BytesInMemory / 1e6:0} MB)"));

        // An image pack reads a clip in when it is first shown, so it is not there at once.
        string? ClipNotInMemory() => app.Mates
            .Select(m => m.Character is SpriteCharacter pack && !pack.InMemory(m.Brain.Clip)
                ? $"'{pack.Id}' has not read its '{m.Brain.Clip}' clip into memory" : null)
            .FirstOrDefault(missing => missing != null);

        string? AreaNotApplied() => ClickThrough.Supported && First().SolidArea == null ? "the click-through area was not applied" : null;

        // Two spots on the screen inside the first mate's window: the middle of the rectangle
        // that holds the character, and a corner of the window that holds nothing.
        PixelPoint OnCharacter()
        {
            var solid = First().SolidArea!.Value;
            return new PixelPoint(First().Position.X + solid.X + solid.Width / 2, First().Position.Y + solid.Y + solid.Height / 2);
        }
        PixelPoint OnEmptyCorner() => new(First().Position.X + 3, First().Position.Y + 3);

        // How long the program has been running. Not every system will say.
        double? SinceLaunch()
        {
            try
            {
                return (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }

        // Each step fires once, when the run's clock (further down) has got to a fraction of
        // its length. Nothing here relies on how long the app takes to do something: a step
        // that follows on from something the app does waits for it.
        var steps = new List<Step>
        {
            new(0.06, "started", () =>
            {
                if (app.Mates.Count != 1) throw new InvalidOperationException($"expected 1 mate, found {app.Mates.Count}");
                Note($"settings folder: {Settings.ConfigDir}");
                Note($"characters: {string.Join(", ", app.Library.Available.Select(c => c.Id))} (shipped ones from {Characters.CharacterLibrary.AppFolder})");
                foreach (string id in packs)
                    if (app.Library.ErrorFor(id) is { } error)
                        throw new InvalidOperationException($"character '{id}' failed to load: {error}");
                string wanted = First().Settings.Character;
                Note($"first mate is '{First().Character.Id}' ({First().Character.DisplayName})");
                if (Same(wanted, CharacterIds.BuiltIn) || packs.Any(p => Same(p, wanted))) MustBe(First(), wanted);
                else Note($"character '{wanted}' is not installed; the built-in one is standing in");
                Note($"screens: {First().Screens.All.Count}, work area: {MainScreen()?.WorkingArea}, scaling {First().RenderScaling}, " +
                     $"{ScreenUnits.PerDip(First())} screen unit(s) to a device-independent pixel");
            }),
            new(0.16, "landed", () =>
            {
                Snap(First(), "1-landed");

                // So far a mate has dropped in and stood still, and nothing else. A pack
                // holding more than the clips for that is loading what nobody asked for.
                Note($"in memory: {Held()}");
                foreach (var pack in app.Library.LoadedPacks)
                    if (pack.ClipsInMemory.Except(["idle", "fall", "drag"]).ToList() is { Count: > 0 } early)
                        throw new InvalidOperationException($"'{pack.Id}' loaded clips before they were wanted: {string.Join(", ", early)}");
            }, WaitingFor: () => NotOnTheFloor(First()) is { } where ? "mate did not land: " + where : null),
            new(0.17, "click-through", () =>
            {
                var mate = First();
                if (!ClickThrough.Supported)
                {
                    Note("click-through is not supported here; skipped");
                    return;
                }
                var solid = mate.SolidArea!.Value;
                Note($"clickable area {solid} inside a {mate.Bounds.Width:0}x{mate.Bounds.Height:0} window");

                // Where the system can tell us, prove it: the character is hit, the empty corner
                // is not. (On macOS that depends on where the pointer is; see further down.)
                if (!OperatingSystem.IsMacOS() && ClickThrough.IsWindowAt(mate, OnCharacter()) is { } hit && ClickThrough.IsWindowAt(mate, OnEmptyCorner()) is { } miss)
                {
                    Note($"hit test: on character={hit}, on empty corner={miss}");
                    if (!hit) throw new InvalidOperationException("the character itself is not clickable");
                    if (miss) throw new InvalidOperationException("clicks on the empty corner are not passing through");
                }

                if (backdrop == null) return;
                // Read the real screen. Just inside the clickable rectangle's top corner there is
                // window but no character, so the backdrop must show through it.
                LookAtScreen("desktop-1-landed");
                var emptySpot = new PixelPoint(mate.Position.X + solid.X + 6, mate.Position.Y + solid.Y + 6);
                var b = mate.Brain;
                int painted = 0, samples = 0;
                for (double up = 0.1; up < 0.95; up += 0.1, samples++)
                {
                    var onBody = new PixelPoint((int)b.FootX, (int)(b.FootY - up * b.H));
                    if (ScreenProbe.PixelAt(onBody) is { } c && !ScreenProbe.Near(c, backdropSeen)) painted++;
                }
                var seen = ScreenProbe.PixelAt(emptySpot);
                Note($"on screen: empty part of the window shows {seen} (backdrop is {backdropSeen}); character painted at {painted} of {samples} sample points");
                if (seen is not { } colour) throw new InvalidOperationException("could not read the screen");
                if (!ScreenProbe.Near(colour, backdropSeen)) throw new InvalidOperationException("the window is not transparent: something is painted where it should be see-through");
                if (painted < 3) throw new InvalidOperationException("the character is not visible on screen");
            }, WaitingFor: AreaNotApplied),
            new(0.18, "backflip", () => First().Brain.StartDance([Moves.Backflip, Moves.Twirl])),
            new(0.27, "mid-dance", () =>
            {
                if (!First().Brain.IsDancing) throw new InvalidOperationException("mate is not dancing");
                Snap(First(), "2-dancing");

                if (backdrop == null) return;
                // While dancing the whole window is in play, so its far corners must be see-through too.
                LookAtScreen("desktop-2-dancing");
                var mate = First();
                var size = PixelSize.FromSize(mate.Bounds.Size, ScreenUnits.PerDip(mate));
                var left = ScreenProbe.PixelAt(new PixelPoint(mate.Position.X + 4, mate.Position.Y + 4));
                var right = ScreenProbe.PixelAt(new PixelPoint(mate.Position.X + size.Width - 5, mate.Position.Y + 4));
                Note($"on screen while dancing: window corners show {left} and {right}");
                bool clear = left is { } l && ScreenProbe.Near(l, backdropSeen) || right is { } r && ScreenProbe.Near(r, backdropSeen);
                if (!clear) throw new InvalidOperationException("the window is not transparent while dancing");
            }, WaitingFor: ClipNotInMemory),
            new(0.33, "second mate + party", () =>
            {
                // Between them the two mates cover both kinds of character: the one drawn in
                // code and an image pack.
                string id = First().Character.IsRigged ? packs.FirstOrDefault() ?? CharacterIds.BuiltIn : CharacterIds.BuiltIn;
                var second = app.AddMate(id);
                Note($"second mate uses '{second.Character.Id}' ({second.Character.DisplayName})");
                MustBe(second, id);
                // Each mate can find the other, which is what bumping and meeting go by.
                if (app.Crowd.Mates.Count != app.Mates.Count || app.Mates.Any(m => !ReferenceEquals(m.Brain.Crowd, app.Crowd)))
                    throw new InvalidOperationException("the mates were not all put in the crowd");
                app.SetParty(true);
            }),
            new(0.42, "drop clips", () =>
            {
                // An image pack keeps only the clips it is showing. Take every one of them
                // away, mid-dance; what the mates are showing has to come back by itself.
                Note($"in memory: {Held()}");
                long freed = app.Library.ReleaseUnusedClips(TimeSpan.Zero);
                Note($"let go of all of it ({freed / 1e6:0} MB)");
                if (app.Library.LoadedPacks.Any(p => p.BytesInMemory != 0)) throw new InvalidOperationException($"not everything was let go of: {Held()}");
            }),
            new(0.46, "clips back", () => Note($"every mate has the clip it is showing in memory: {Held()}"),
                WaitingFor: ClipNotInMemory),
            new(0.50, "party", () =>
            {
                Snap(app.Mates[0], "3-party-a");
                Snap(app.Mates[1], "3-party-b");
                // On a Mac this leaves a picture of the party among the results.
                if (backdrop != null) LookAtScreen("desktop-3-party");
            }, WaitingFor: () => app.Mates.All(m => m.Brain.IsDancing) ? null
                : "not every mate joined the party: they are " + string.Join(", ", app.Mates.Select(m => m.Brain.State))),
            // Every move but Sway is switched off, the mate's own dances too. Then Sway is all
            // there is to dance: in a random dance, at the party (which is on) and in routines.
            new(0.52, "switch moves off", () =>
            {
                var b = First().Brain;
                var settings = app.Settings;
                static string Names(IEnumerable<DanceMove> moves) => string.Join(", ", moves.Select(m => m.Name));
                settings.DisabledMoves = [.. b.AllMoves().Where(m => m != Moves.Sway).Select(b.KeyOf)];
                if (b.AvailableMoves() is not [var only] || only != Moves.Sway)
                    throw new InvalidOperationException($"with all but Sway switched off, the mate still dances {Names(b.AvailableMoves())}");
                if (app.Conductor.Pool() is not [var party] || party != Moves.Sway)
                    throw new InvalidOperationException($"with all but Sway switched off, the party still dances {Names(app.Conductor.Pool())}");
                var chill = Routine.All.First(r => r.Name == "Chill").Resolve(settings.BuiltInMoves());
                if (chill.Count == 0 || chill.Any(m => m != Moves.Sway))
                    throw new InvalidOperationException($"the Chill routine should be Sway alone, but is {Names(chill)}");
                if (Routine.All.First(r => r.Name == "Acrobat").Resolve(settings.BuiltInMoves()).Count != 0)
                    throw new InvalidOperationException("the Acrobat routine has no Sway in it, so nothing of it should be left");
                // Switching off every built-in move still leaves something to dance.
                var kept = settings.DisabledMoves;
                settings.DisabledMoves = [.. Moves.All.Select(m => m.Id)];
                if (settings.BuiltInMoves().Count != Moves.All.Count)
                    throw new InvalidOperationException("with every built-in move switched off, there was nothing left to dance");
                settings.DisabledMoves = kept;
                Note($"with all but Sway switched off, the mate dances {Names(b.AvailableMoves())} and so does the party");
            }),
            // An action is played once, off the beat: no notes, no dance floor, and a party
            // waits for it to finish. It runs for seconds, so a brain of its own goes through
            // one on a clock of its own, much faster than the windows run.
            new(0.53, "an action", () =>
            {
                string? id = packs.FirstOrDefault(p => app.Library.Load(p).ActionClips.Count > 0);
                if (id == null)
                {
                    Note("no installed character has an action; skipped");
                    return;
                }
                var character = app.Library.Load(id);
                // One that stays where it is and one that goes somewhere, where there is one of each.
                var action = character.ActionClips.Where(a => a.Travel == null).DefaultIfEmpty(character.ActionClips[0]).First();
                var goes = character.ActionClips.FirstOrDefault(a => a.Travel != null);

                double now = 0;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var settings = new Settings { Persist = false, Wander = false, AutoDance = false, AutoActions = false };
                MateBrain At(double x)
                {
                    var brain = new MateBrain(clock, conductor, settings, character, new Random(3)) { H = 150, Left = 0, Right = 1600, Top = 0, Floor = 900 };
                    brain.Place(x, 900);
                    return brain;
                }
                var b = At(800);
                int notes = 0;
                double energy = 0, leftmost = 0, rightmost = 0;
                void Run(double seconds)
                {
                    for (double t = 0; t < seconds; t += 1.0 / 60)
                    {
                        now += 1.0 / 60;
                        b.Update(1.0 / 60);
                        notes += b.Particles.Items.Count(p => p.Kind == ParticleKind.Note);
                        energy = Math.Max(energy, b.Energy);
                        leftmost = Math.Min(leftmost, b.FootX);
                        rightmost = Math.Max(rightmost, b.FootX);
                    }
                }
                // An action starts when its pictures have been read. This clock runs far
                // ahead of the real one, so they are waited for here, on the real one.
                void Start(OwnClip which)
                {
                    var waiting = Stopwatch.StartNew();
                    while (character.Readiness(which.Id) == ClipReadiness.Coming && waiting.ElapsedMilliseconds < 8000) Thread.Sleep(5);
                    if (!b.DoAction(which.Id)) throw new InvalidOperationException($"{character.DisplayName}'s {which.Name} did not start");
                }
                void Fail(string why) => throw new InvalidOperationException($"{character.DisplayName}'s {action.Name}: {why}");

                if (b.AllMoves().Any(m => m.Clip?.StartsWith("action", StringComparison.Ordinal) == true))
                    Fail("an action is offered as a dance");
                if (b.DoAction("action_no_such_thing")) Fail("an action the character does not have was started");
                Run(0.5);
                Start(action);
                Run(0.5);
                if (b.State != MateState.Act || b.Clip != action.Id) Fail($"expected to be acting it out, was {b.State} showing {b.Clip}");
                // A party starts while it is going on, and waits for it.
                conductor.SetParty(true);
                Run(action.Seconds - 1.2);
                if (b.State != MateState.Act) Fail($"cut short at {action.Seconds - 0.7:0.0} of {action.Seconds:0.0} seconds: {b.State}");
                if (notes > 0 || energy > 0.01) Fail($"it brought out the dance's notes ({notes}) or floor (energy {energy:0.00})");
                Run(1.2);
                if (b.State != MateState.Dance) Fail($"after it the mate should have joined the party, but is {b.State}");
                conductor.SetParty(false);

                // Switched off, it is not done unasked.
                settings.SetMoveEnabled(b.KeyOf(action), false);
                if (b.AvailableActions().Any(a => a.Id == action.Id)) Fail("still on offer once switched off");
                Note($"{character.DisplayName}'s {action.Name} ran {action.Seconds:0.0} seconds with no notes and no dance floor, then the mate joined the party");

                // An action that goes somewhere takes the mate there: as it is drawn where
                // there is room for that, and the other way round where there is not.
                if (goes.Travel is { } travel)
                {
                    void Went(double from, int side, string where)
                    {
                        b = At(from);
                        leftmost = rightmost = from;
                        Run(0.3);
                        Start(goes);
                        Run(goes.Seconds + 0.6);
                        double low = Math.Min(side * travel.Min, side * travel.Max), high = Math.Max(side * travel.Min, side * travel.Max);
                        string went = $"ran {goes.Seconds:0.0} seconds, went from {(leftmost - from) / b.H:0.00} to {(rightmost - from) / b.H:0.00} heights and ended {(b.FootX - from) / b.H:0.00} along";
                        if (b.State == MateState.Act) throw new InvalidOperationException($"{goes.Name} was still going after {goes.Seconds + 0.6:0.0} seconds");
                        if (Math.Abs((b.FootX - from) / b.H - side * travel.End) > 0.03 || Math.Abs((leftmost - from) / b.H - low) > 0.03
                            || Math.Abs((rightmost - from) / b.H - high) > 0.03)
                            throw new InvalidOperationException($"{goes.Name}, {where}, {went}; it should go from {low:0.00} to {high:0.00} and end {side * travel.End:0.00} along");
                        if (b.Facing * character.NaturalFacing != side)
                            throw new InvalidOperationException($"{goes.Name}, {where}, should be shown {(side > 0 ? "as it is drawn" : "the other way round")}");
                        Note($"{character.DisplayName}'s {goes.Name}, {where}, {went}");
                    }
                    Went(800, 1, "with room all round");
                    // Then near the side it goes furthest towards: too near for that, with
                    // room to go that far the other way. So it is shown the other way round.
                    double far = Math.Max(-travel.Min, travel.Max), near = Math.Min(-travel.Min, travel.Max);
                    double inFrom = (0.42 + (far + near) / 2) * 150;      // the brain keeps 0.42 of a height off the edge
                    if (far - near > 0.5) Went(-travel.Min >= travel.Max ? inFrom : 1600 - inFrom, -1, "close to the edge of the screen");
                }

                // And for real, on the screen: the second mate becomes that character and does it.
                var showing = goes.Id != null ? goes : action;
                app.Mates[1].SetCharacter(id);
                if (!app.Mates[1].Brain.DoAction(showing.Id)) throw new InvalidOperationException($"{showing.Name} did not start on the screen");
            }),
            // More than one mate: they bump into each other, and they meet and dance. Run
            // on brains of their own and a clock of their own, like the action above.
            new(0.538, "mates together", () =>
            {
                var character = First().Character;
                double now = 0;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var crowd = new Crowd(clock, conductor);
                var settings = new Settings { Persist = false, Wander = false, AutoDance = false, AutoActions = false, Mingle = false };
                const double floor = 900, h = 150;
                var all = new List<MateBrain>();
                int seed = 11;
                MateBrain At(double x, double y = floor)
                {
                    var brain = new MateBrain(clock, conductor, settings, character, new Random(seed++)) { H = h, Left = 0, Right = 2400, Top = 0, Floor = floor };
                    brain.Place(x, y);
                    crowd.Add(brain);
                    all.Add(brain);
                    return brain;
                }
                void Clear()
                {
                    foreach (var brain in all) crowd.Remove(brain);
                    all.Clear();
                }
                void Run(double seconds, Action? each = null)
                {
                    for (double t = 0; t < seconds; t += 1.0 / 60)
                    {
                        now += 1.0 / 60;
                        each?.Invoke();
                        foreach (var brain in all.ToList()) brain.Update(1.0 / 60);
                    }
                }
                static void Fail(string why) => throw new InvalidOperationException("mates together: " + why);

                // Two on the same spot step apart, until they stand side by side.
                var a = At(800);
                var b = At(800);
                Run(2.5);
                double apart = Math.Abs(a.FootX - b.FootX), room = a.HalfWidth + b.HalfWidth;
                if (apart < room - 2) Fail($"two mates on one spot are {apart:0} apart after stepping apart, and take up {room:0}");
                Clear();

                // One thrown at another bounces off it, and knocks it flying.
                var thrown = At(400, floor - 220);
                var target = At(820);
                Run(0.2);
                thrown.Drop(9 * h, 0);
                bool bounced = false, knocked = false;
                Run(1.2, () =>
                {
                    bounced |= thrown.VelocityX < -1;
                    knocked |= target.State == MateState.Fall;
                });
                if (!bounced) Fail("a mate thrown at another did not bounce off it");
                if (!knocked) Fail("a mate hit by a thrown one was not knocked flying");
                Run(4);
                if (thrown.State == MateState.Fall || target.State == MateState.Fall || Math.Abs(target.FootY - floor) > 2)
                    Fail($"after the knock they should be back on the floor: {thrown.State}, {target.State} at {target.FootY:0}");
                if (target.FootX < 860) Fail($"the mate that was hit ended at {target.FootX:0}, no further along than it started");
                Note($"a thrown mate bounced off another and knocked it from 820 to {target.FootX:0}");
                Clear();

                // One that is carried pushes another along the floor, and one swung at another bats it away.
                var held = At(500);
                var pushed = At(760);
                Run(0.2);
                held.BeginDrag();
                double carry = 500;
                Run(2.0, () => held.DragTo(carry += 200.0 / 120, floor));
                if (pushed.State == MateState.Fall) Fail("a mate pushed gently was knocked flying");
                if (pushed.FootX < held.FootX + held.HalfWidth + pushed.HalfWidth - 3)
                    Fail($"a carried mate at {held.FootX:0} did not push the one in its way, which is at {pushed.FootX:0}");
                held.EndDrag();
                Clear();
                var bat = At(300);
                var ball = At(700);
                Run(0.2);
                bat.BeginDrag();
                double swing = 300;
                bool batted = false;
                Run(0.5, () =>
                {
                    bat.DragTo(swing = Math.Min(swing + 3000.0 / 60, 760), floor);
                    batted |= ball.State == MateState.Fall;
                });
                if (!batted) Fail("a mate swung hard at another did not bat it away");
                bat.EndDrag();
                Clear();

                // With nothing bumping, they pass through one another.
                settings.Collide = false;
                var ghost = At(800);
                var ghost2 = At(800);
                Run(1.5);
                if (Math.Abs(ghost.FootX - ghost2.FootX) > 1) Fail("mates stepped apart with bumping switched off");
                Clear();
                settings.Collide = true;

                // Two that are side by side say hello and dance the same thing; a third, far off, is left out.
                settings.Mingle = true;
                var one = At(900);
                var two = At(900 + 2 * one.HalfWidth + 0.25 * h);
                var far = At(2100);
                string? together = null;
                Run(4, () =>
                {
                    if (one.IsDancing && two.IsDancing && one.CurrentMoveName == two.CurrentMoveName) together ??= one.CurrentMoveName;
                });
                if (together == null) Fail($"two mates side by side did not start dancing together: {one.State} and {two.State}");
                if (far.IsDancing) Fail("a mate far away joined a get-together");
                if (!ReferenceEquals(one.Gathering, two.Gathering) || one.Gathering == null) Fail("the two are not at the same get-together");
                bool inStep = true;
                Run(3, () => inStep &= !(one.IsDancing && two.IsDancing) || one.CurrentMoveName == two.CurrentMoveName);
                if (!inStep) Fail("the two fell out of step");
                // It ends, and they have had enough of each other for a while.
                Run(20);
                if (one.IsDancing || two.IsDancing || one.Gathering != null) Fail($"the get-together did not end: {one.State} and {two.State}");
                Run(8);
                if (one.Gathering != null || two.Gathering != null) Fail("they got together again at once");
                Note($"two mates side by side said hello and danced together, starting with {together}");
                Clear();

                // Two that can see each other walk over, and then do the same.
                settings.Wander = true;
                var left = At(700);
                var right = At(700 + 3 * h);
                bool met = false;
                Run(9, () => met |= left.IsDancing && right.IsDancing && ReferenceEquals(left.Gathering, right.Gathering));
                if (!met) Fail($"two mates three heights apart did not walk over and dance: {left.State} at {left.FootX:0}, {right.State} at {right.FootX:0}");
                // With that switched off, they leave each other be.
                Clear();
                settings.Mingle = false;
                var loner = At(900);
                var loner2 = At(900 + 2 * loner.HalfWidth + 0.25 * h);
                settings.Wander = false;
                Run(4);
                if (loner.Gathering != null || loner.IsDancing) Fail("mates got together with that switched off");
                Note("two mates three heights apart walked over to each other and danced; switched off, they do not");
                Clear();
            }),
            // The floor, on mates run on a clock of their own: nothing takes one below it.
            new(0.541, "the floor", () =>
            {
                double now = 0;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var settings = new Settings { Persist = false, Wander = false, AutoDance = false, AutoActions = false };
                const double floor = 900, h = 150;
                static void Fail(string why) => throw new InvalidOperationException("the floor: " + why);

                var brain = new MateBrain(clock, conductor, settings, First().Character, new Random(5)) { H = h, Left = 0, Right = 2400, Top = 0, Floor = floor };
                brain.Place(1000, floor);
                // How far under the floor the feet have been, and how far under it a move has put the body, at the worst.
                double under = 0, sunk = 0;
                void Run(double seconds, Action? each = null)
                {
                    for (double t = 0; t < seconds; t += 1.0 / 60)
                    {
                        now += 1.0 / 60;
                        each?.Invoke();
                        brain.Update(1.0 / 60);
                        under = Math.Max(under, brain.FootY - brain.Floor);
                        sunk = Math.Max(sunk, -brain.Body.Y);
                    }
                }
                bool Standing() => brain.State != MateState.Fall && Math.Abs(brain.FootY - brain.Floor) < 0.01;
                Run(0.5);

                // Carried down past the floor, it stays on it and is slid along it.
                brain.BeginDrag();
                double x = brain.FootX;
                Run(0.6, () => brain.DragTo(x += 4, floor + 260));
                if (brain.State != MateState.Drag || Math.Abs(brain.FootY - floor) > 0.01)
                    Fail($"carried 260 below the floor, the mate is {brain.State} at {brain.FootY:0.#} and the floor is at {floor}");
                if (Math.Abs(brain.FootX - x) > 1) Fail("carried along below the floor, the mate did not go along it");
                // Lifted, it comes up with the hand.
                Run(0.3, () => brain.DragTo(x, floor - 120));
                if (Math.Abs(brain.FootY - (floor - 120)) > 0.01) Fail($"lifted 120 off the floor, the mate is at {brain.FootY:0.#}");
                // Let go below the floor, it is standing on it.
                Run(0.2, () => brain.DragTo(x, floor + 80));
                brain.EndDrag();
                Run(0.1);
                if (!Standing()) Fail($"let go below the floor, the mate is {brain.State} at {brain.FootY:0.#}");

                // Thrown down hard, it lands on the floor and does not go through it.
                brain.Place(1000, floor - 500);
                brain.Drop(3 * h, 40 * h);
                Run(3);
                if (!Standing()) Fail($"thrown at the floor, the mate is {brain.State} at {brain.FootY:0.#}");
                // Knocked flying, the same.
                brain.Knock(5 * h, -4 * h);
                Run(3);
                if (!Standing()) Fail($"knocked flying, the mate is {brain.State} at {brain.FootY:0.#}");
                // Put below the floor, it is on it by the next look.
                brain.Place(1000, floor + 300);
                Run(0.05);
                if (!Standing()) Fail($"put below the floor, the mate is {brain.State} at {brain.FootY:0.#}");
                // The floor comes up under it, and it comes up too. The floor goes back down, and it drops onto it.
                brain.Floor = floor - 100;
                Run(0.05);
                if (!Standing()) Fail($"with the floor raised 100, the mate is {brain.State} at {brain.FootY:0.#}");
                brain.Floor = floor;
                Run(2);
                if (!Standing()) Fail($"with the floor back down, the mate is {brain.State} at {brain.FootY:0.#}");

                // The screen moves under it, as a Mac's displays do when the lid is closed: moved
                // along with it, the mate stands just where it was on it, and neither falls nor slides.
                double before = brain.FootX;
                brain.Shift(-700, -300);
                brain.Left = -700;
                brain.Right = 1700;
                brain.Floor = floor - 300;
                bool fell = false;
                Run(1, () => fell |= brain.State == MateState.Fall);
                if (fell || !Standing()) Fail($"moved with its screen, the mate is {brain.State} at {brain.FootY:0.#} and the floor is at {brain.Floor}");
                if (Math.Abs(brain.FootX - (before - 700)) > 0.25 * h)
                    Fail($"moved 700 to the left with its screen, the mate went from {before:0.#} to {brain.FootX:0.#}");
                brain.Shift(700, 300);
                brain.Left = 0;
                brain.Right = 2400;
                brain.Floor = floor;
                Run(0.1);
                if (!Standing()) Fail($"moved back with its screen, the mate is {brain.State} at {brain.FootY:0.#}");

                // Every dance and every action of both mates' characters, and the feet stay on it throughout.
                int moves = 0, actions = 0;
                foreach (var character in app.Mates.Select(m => m.Character).Distinct())
                {
                    brain.Character = character;
                    foreach (var move in brain.AllMoves())
                    {
                        brain.StartDance([move]);
                        Run(move.Beats * 60 / clock.Bpm + 0.4);
                        moves++;
                    }
                    brain.StopDance();
                    foreach (var action in character.ActionClips)
                    {
                        if (character.Readiness(action.Id) != ClipReadiness.Ready || !brain.DoAction(action.Id)) continue;
                        Run(action.Seconds + 0.5);
                        actions++;
                    }
                    Run(0.5);
                }
                if (under > 0.01) Fail($"a mate's feet went {under:0.#} below the floor");
                if (sunk > 1e-9) Fail($"a move put a mate {sunk * h:0.#} below the floor");

                // Switched off in the settings file, it is as it was before there was a floor:
                // a mate goes where it is carried, and comes back up when it is let go.
                settings.Floor = false;
                brain.BeginDrag();
                Run(0.3, () => brain.DragTo(1000, floor + 260));
                if (brain.FootY < floor + 259) Fail($"with the floor switched off, a mate carried 260 below it is at {brain.FootY:0.#}");
                brain.EndDrag();
                Run(0.2);
                if (!Standing()) Fail($"with the floor switched off, a mate let go below it is {brain.State} at {brain.FootY:0.#}");

                // How high the floor is: a number in the settings file, scaled with the screen
                // and kept to where a mate still fits on it.
                var file = new Settings();
                void Rise(double height, double scaling, double room, double expected)
                {
                    file.FloorHeight = height;
                    double rise = file.FloorRise(scaling, room, 150 * scaling);
                    if (Math.Abs(rise - expected) > 0.001) Fail($"a floor height of {height} at scaling {scaling} raised the floor {rise}, not {expected}");
                }
                Rise(0, 1, 1000, 0);
                Rise(120, 1, 1000, 120);
                Rise(120, 2, 2000, 240);
                Rise(5000, 1, 1000, 1000 - 1.1 * 150);
                Rise(-50, 1, 1000, 0);
                Rise(double.NaN, 1, 1000, 0);
                file.Floor = false;
                Rise(120, 1, 1000, 0);

                // Both are kept in the settings file, which is the only place they are found.
                string path = Path.Combine(outDir, "floor-test.json");
                file.FloorHeight = 64;
                if (!file.SaveTo(path)) Fail("could not write " + path);
                var back = Settings.LoadFrom(path);
                if (back.Floor || back.FloorHeight != 64) Fail($"saved with the floor off and 64 high, read back {(back.Floor ? "on" : "off")} and {back.FloorHeight} high");
                var fresh = new Settings();
                if (!fresh.Floor || fresh.FloorHeight != 0) Fail("a new copy of the settings should have the floor on, and not raised");
                Note($"the floor held: carried, thrown, knocked, put below it, moved with its screen, through {moves} dances and {actions} action(s); off, and how high, are read from the settings file");
            }),
            new(0.5415, "transitions", () =>
            {
                [System.Diagnostics.CodeAnalysis.DoesNotReturn]
                static void Fail(string why) => throw new InvalidOperationException("transitions: " + why);

                double now = 0;
                const double dt = 1.0 / 60, h = 150, floor = 900;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var settings = new Settings
                {
                    Persist = false, Wander = false, AutoDance = false, AutoActions = false,
                    Mingle = false, Collide = false, Effects = true,
                };
                var brain = new MateBrain(clock, conductor, settings, new RemixCharacter(), new Random(17))
                {
                    H = h, Left = 0, Right = 1600, Top = 0, Floor = floor,
                };
                brain.Place(800, floor);

                void Step(double seconds, Action<double>? watch = null)
                {
                    double elapsed = 0;
                    while (elapsed < seconds - 1e-9)
                    {
                        now += dt;
                        elapsed += dt;
                        brain.Update(dt);
                        watch?.Invoke(elapsed);
                    }
                }

                // 1. Clean unwrapped exits (Tornado Turn, Cartwheel X, forced-clip React Spin).
                Step(0.5);
                brain.StartDance([Moves.Tornado]);
                Step(2.5, t =>
                {
                    if (t > 1.65 && Math.Abs(Ease.WrapDegrees(brain.Body.Turn)) >= 2)
                        Fail($"Tornado spun or snapped after settling at {t:0.00}s: Turn={brain.Body.Turn:0.#}");
                });
                if (brain.State != MateState.Idle || Math.Abs(brain.Body.Turn) >= 2)
                    Fail($"Tornado did not exit cleanly to Idle with zero Turn: {brain.State}, Turn={brain.Body.Turn:0.#}");

                brain.Place(800, floor);
                Step(0.5);
                brain.StartDance([Moves.Cartwheel]);
                double prevX = brain.FootX;
                Step(2.5, t =>
                {
                    double stepX = Math.Abs(brain.FootX - prevX);
                    if (stepX >= 0.1 * h)
                        Fail($"Cartwheel jumped {stepX:0.#} px in one frame at {t:0.00}s");
                    prevX = brain.FootX;
                });
                if (brain.State != MateState.Idle) Fail($"Cartwheel did not exit to Idle: {brain.State}");

                var bus = new InProcessMateBus();
                brain.Bus = bus;
                bus.Broadcast(new MateEffectMessage("other-mate", "vulpix", "action_test",
                    new ClipInteraction(ClipInteraction.ForceClip, Target: "all_other_mates_same_monitor", InterruptStates: []),
                    0, 1, new Rect(300, 750, 100, 150), true, now));
                if (brain.State != MateState.React) Fail($"forced clip did not enter React: {brain.State}");
                Step(3.0, t =>
                {
                    if (t > 0.85 && Math.Abs(Ease.WrapDegrees(brain.Body.Spin)) >= 2)
                        Fail($"forced-clip React snapped Spin at {t:0.00}s: Spin={brain.Body.Spin:0.#}");
                });
                if (brain.State != MateState.Idle || Math.Abs(brain.Body.Spin) >= 2)
                    Fail($"forced-clip React did not exit cleanly to Idle: {brain.State}, Spin={brain.Body.Spin:0.#}");
                brain.DetachBus();

                // 2. IsCalm during rest, poke/hearts, and sleep Zzz particles.
                Step(2.0);
                if (!brain.IsCalm) Fail("settled Idle mate should be calm");
                brain.Poke();
                Step(dt);
                if (brain.IsCalm) Fail("poked mate should not be calm");
                Step(2.5);
                if (!brain.IsCalm) Fail("mate should be calm again after hop and hearts settle");
                brain.Sleep();
                Step(1.5);
                if (!brain.Particles.Items.Any(p => p.Kind == ParticleKind.Zzz))
                    Fail("sleeping mate should have floating Zzz particles");
                if (!brain.IsCalm) Fail("sleeping mate with only Zzz particles should stay calm");
                brain.Wake();
                Step(1.0);

                // 3. Smooth card-turn on Facing flip during Shuffle.
                brain.StartDance([Moves.Shuffle]);
                Step(0.85);
                int beforeFacing = brain.Facing;
                bool flipped = false;
                double flipTurn = 0;
                Step(0.35, _ =>
                {
                    if (!flipped && brain.Facing != beforeFacing)
                    {
                        flipped = true;
                        flipTurn = brain.Body.Turn;
                    }
                });
                if (!flipped) Fail("Shuffle did not flip Facing across beat 2");
                if (Math.Abs(flipTurn) <= 100) Fail($"Facing flip did not start a card-turn: Turn={flipTurn:0.#}");
                Step(0.16);
                if (Math.Abs(brain.Body.Turn) >= 1) Fail($"card-turn did not settle back to 0: Turn={brain.Body.Turn:0.#}");
                brain.StopDance();
                Step(1.5);

                // 4. Sprite posture settle, danceBase override, and own-clip re-trigger reset.
                string packDir = Path.Combine(outDir, "dancebase-test");
                if (Directory.Exists(packDir)) Directory.Delete(packDir, recursive: true);
                Directory.CreateDirectory(packDir);
                byte[] picture = Convert.FromBase64String(TinyPng);
                File.WriteAllBytes(Path.Combine(packDir, "idle.png"), picture);
                File.WriteAllBytes(Path.Combine(packDir, "dance.png"), picture);
                File.WriteAllText(Path.Combine(packDir, "character.json"), "{ \"danceBase\": \"idle\" }");

                var loaded = SpritePackLoader.Load("dancebase-test", packDir);
                try
                {
                    loaded.LoadNow(everyClip: true);
                    if (loaded.BuiltInDanceClip != "idle")
                        Fail($"expected danceBase 'idle', got '{loaded.BuiltInDanceClip}'");
                    if (loaded.DanceClips.Count != 1)
                        Fail($"expected 1 own dance clip, got {loaded.DanceClips.Count}");

                    brain.Character = loaded;
                    Step(1.0);
                    brain.Sit();
                    Step(dt);
                    if (brain.IsCalm) Fail("sprite mate sitting down should not be calm on frame 1");
                    if (Math.Abs(brain.Body.ScaleY - 1) <= 0.01)
                        Fail($"sprite mate did not cushion posture shift on Sit: ScaleY={brain.Body.ScaleY:0.###}");
                    Step(0.6);
                    if (!brain.IsCalm) Fail("seated sprite mate should return to calm");
                    brain.Wake();
                    Step(0.6);

                    brain.StartDance([Moves.Bounce]);
                    Step(dt);
                    if (brain.Clip != "idle")
                        Fail($"Bounce should use danceBase 'idle', got '{brain.Clip}'");

                    var ownMove = Moves.FromClip(loaded.DanceClips[0], 4);
                    brain.StartDance([ownMove]);
                    Step(0.4);
                    if (brain.Clip != "dance" || brain.ClipTime <= 0.3)
                        Fail($"own dance clip did not advance: Clip='{brain.Clip}', ClipTime={brain.ClipTime:0.###}");
                    brain.StartDance([ownMove]);
                    Step(dt);
                    if (brain.ClipTime >= 0.05)
                        Fail($"re-triggering own dance clip did not reset ClipTime: {brain.ClipTime:0.###}");
                }
                finally
                {
                    brain.StopDance();
                    brain.Character = new RemixCharacter();
                    loaded.ReleaseUnused(TimeSpan.Zero);
                }

                Note("transitions: unwrapped spin/turn/travel exits, IsCalm, card-turn, posture settle, and danceBase all held");
            }),
            // Mates interacting with other mates: a dance or action that does something to
            // them, and what they do about it. On brains of their own and a clock of their
            // own, like the steps above, so every part of it is repeatable.
            new(0.5425, "mate interactions", () =>
            {
                double now = 0;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var crowd = new Crowd(clock, conductor);
                var settings = new Settings { Persist = false, Wander = false, AutoDance = false, AutoActions = false, Mingle = false, Collide = false };
                var bus = new InProcessMateBus();
                const double floor = 900, height = 150;
                var all = new List<MateBrain>();
                int seed = 3;

                // A world 1600 DIP wide and on a floor 900 DIP down, whatever the scaling:
                // the same DIP distances then hold at 100% and at 150%.
                MateBrain At(ICharacter character, double xDip, double scaling = 1, double yDip = floor)
                {
                    var brain = new MateBrain(clock, conductor, settings, character, new Random(seed++))
                    {
                        H = height * scaling, Left = 0, Right = 1600 * scaling, Top = 0, Floor = floor * scaling,
                        Scaling = scaling, MonitorIndex = 0,
                    };
                    brain.Place(xDip * scaling, yDip * scaling);
                    crowd.Add(brain);
                    all.Add(brain);
                    brain.Bus = bus;
                    return brain;
                }
                void Clear()
                {
                    foreach (var brain in all)
                    {
                        brain.DetachBus();
                        crowd.Remove(brain);
                    }
                    all.Clear();
                }
                void Run(double seconds, Action? each = null)
                {
                    for (double t = 0; t < seconds; t += 1.0 / 60)
                    {
                        now += 1.0 / 60;
                        each?.Invoke();
                        foreach (var brain in all.ToList()) brain.Update(1.0 / 60);
                    }
                }
                [System.Diagnostics.CodeAnalysis.DoesNotReturn]
                static void Fail(string why) => throw new InvalidOperationException("mate interactions: " + why);
                static double Dip(double screen, double scaling) => screen / scaling;
                static double CentreX(MateBrain brain) => brain.CurrentBoundsDip().X + brain.CurrentBoundsDip().Width / 2;

                // The packs are read as the app reads them, and the clips waited for as the
                // steps above wait: everything here runs on a clock far ahead of the real one.
                var vulpix = app.Library.Load("vulpix");
                var kori = app.Library.Load("kori");
                var deerling = app.Library.Load("deerling");
                var munchlax = app.Library.Load("munchlax");
                void Ready(ICharacter character, string clip)
                {
                    var waiting = Stopwatch.StartNew();
                    while (character.Readiness(clip) == ClipReadiness.Coming && waiting.ElapsedMilliseconds < 8000) Thread.Sleep(5);
                }
                Ready(vulpix, "action_sig_ice_twirl");
                Ready(kori, "dance_brr");
                Ready(deerling, "dance_spin");

                // Frame times: frame 0 starts at 0, and each other frame where the one before ended.
                var timed = new OwnClip("x", "X", 2.0, FrameEnds: [0.1, 0.25, 0.6]);
                if (ClipInteraction.TriggerTimeFor(timed, 0) != 0 || Math.Abs(ClipInteraction.TriggerTimeFor(timed, 1) - 0.1) > 1e-9
                    || Math.Abs(ClipInteraction.TriggerTimeFor(timed, 2) - 0.25) > 1e-9 || Math.Abs(ClipInteraction.TriggerTimeFor(timed, 99) - 0.6) > 1e-9)
                    Fail("a frame's start is not where the frame before it ended");

                // 1. Ice Twirl reaches the nearest mate, who reacts with its own fallback clip.
                var iceClip = vulpix.ActionClips.First(c => c.Id == "action_sig_ice_twirl");
                if (iceClip.Interaction is not { } ice || !ice.Type.Equals("force_clip", StringComparison.OrdinalIgnoreCase))
                    Fail("Vulpix's Ice Twirl has no force_clip interaction");
                double iceAt = ice.TriggerTimeFor(iceClip);
                foreach (var (target, expected) in new[] { (kori, "dance_brr"), (deerling, "dance_spin") })
                {
                    Clear();
                    var caster = At(vulpix, 600);
                    var near = At(target, 1000);
                    if (!caster.DoAction("action_sig_ice_twirl")) Fail("Ice Twirl did not start");
                    Run(iceAt + 0.25);
                    if (near.State != MateState.React) Fail($"{target.DisplayName} did not react to Ice Twirl: {near.State}");
                    if (near.Clip != expected) Fail($"{target.DisplayName} should react with '{expected}', and is showing '{near.Clip}'");
                    Note($"Ice Twirl at frame {ice.TriggerFrame} ({iceAt:0.00}s) made {target.DisplayName} react with '{near.Clip}'");
                }

                // 2. A mate in the user's hand is never interrupted, by a clip or by wind.
                Clear();
                var heldCaster = At(vulpix, 600);
                var held = At(kori, 1000);
                held.BeginDrag();
                Run(0.1);
                heldCaster.DoAction("action_sig_ice_twirl");
                Run(iceAt + 0.3);
                if (held.State != MateState.Drag) Fail($"a dragged mate was interrupted by a forced clip: {held.State}");
                var testWind = new ClipInteraction(ClipInteraction.WindGust, Target: "nearest_mate", InterruptStates: []);
                bus.Broadcast(new MateEffectMessage(heldCaster.MateId, "vulpix", "test_wind", testWind, 0, 1,
                    heldCaster.CurrentBoundsDip(), true, now));
                Run(0.2);
                if (held.State != MateState.Drag) Fail($"a dragged mate was blown about by a gust: {held.State}");
                held.EndDrag();
                Note("a mate in the hand is not set off, by a forced clip or by a gust");

                // 3. Out of range is left alone: 900 DIP away is beyond the 650 the pack asks for.
                Clear();
                var farCaster = At(vulpix, 300);
                var far = At(kori, 1200);
                farCaster.DoAction("action_sig_ice_twirl");
                Run(iceAt + 0.3);
                if (far.State == MateState.React) Fail("a mate 900 DIP away reacted to a forced clip that reaches 650");
                Note("a mate beyond maxRangeDip is left alone");

                // 4. A gust of wind attenuates with distance and skids to a stop mid-screen
                //    when there is room, while mates near the downwind edge still bonk the
                //    wall and bounce back. Checked right and left, at 100% and 150%, with a
                //    napping mate included.
                void Gust(bool right, double scaling)
                {
                    Clear();
                    var wind = new ClipInteraction(ClipInteraction.WindGust, Target: "all_other_mates_same_monitor",
                        InterruptStates: [], Direction: right ? "caster_facing" : "left");
                    var move = new DanceMove
                    {
                        Id = "dance_wind_test", Name = "Wind Test", Beats = 4, Clip = "dance", Interaction = wind, FrameEnds = [0.1, 0.2],
                        Eval = (_, _) => MoveFrame.Neutral,
                    };
                    string where = right ? "right" : "left";
                    double lo = 0.42 * height, hi = 1600 - 0.42 * height;

                    // 4a. Mid-screen stop (centered target with plenty of room ahead, sleeping).
                    var midCaster = At(vulpix, right ? 250 : 1350, scaling);
                    double midStart = right ? 500 : 1100;
                    var midTarget = At(munchlax, midStart, scaling);
                    midTarget.Sleep();
                    string? midSound = null;
                    int midBreezes = 0, midHits = 0;
                    midCaster.BreezeTriggered += _ => midBreezes++;
                    midTarget.WallBonked += (_, _, _) => midHits++;
                    midTarget.SoundRequested += s => midSound ??= s;
                    bool napped = midTarget.State == MateState.Sleep, reacted = false;
                    midCaster.StartDance([move]);
                    Run(2.6, () => reacted |= midTarget.State == MateState.React);
                    double midEnd = Dip(midTarget.FootX, scaling);
                    double midSlide = (midEnd - midStart) * (right ? 1 : -1);
                    if (!napped) Fail("the napping mate was not asleep to begin with");
                    if (!reacted) Fail($"the napping mate did not wake and react to the {where} gust: {midTarget.State}");
                    if (midHits != 0) Fail($"a mate with plenty of room hit the wall in the {where} gust ({midHits} hits)");
                    if (midSound != null) Fail($"a mid-screen stop should not ask for a wall sound, got '{midSound}'");
                    if (midSlide < 250 || midSlide > 750) Fail($"the mid-screen slide was {midSlide:0.#} DIP, expected 250..750");
                    if (midBreezes == 0) Fail("no breeze was drawn for a gust the user asked for");
                    if (midTarget.State != MateState.Idle) Fail($"the mid-screen mate did not return to Idle: {midTarget.State}");
                    if (midEnd <= lo + 20 || midEnd >= hi - 20) Fail($"the mid-screen mate stopped right on the edge: {midEnd:0.#}");

                    // 4b. Situational wall hit (mate near the downwind edge).
                    Clear();
                    var edgeCaster = At(vulpix, right ? 950 : 650, scaling);
                    var edgeTarget = At(deerling, right ? 1250 : 350, scaling);
                    string? edgeSound = null;
                    var hits = new List<(double X, int Side)>();
                    edgeTarget.WallBonked += (x, _, side) => hits.Add((x, side));
                    edgeTarget.SoundRequested += s => edgeSound ??= s;
                    edgeCaster.StartDance([move]);
                    double prevEdgeX = Dip(edgeTarget.FootX, scaling), maxStepDip = 0;
                    Run(2.6, () =>
                    {
                        double x = Dip(edgeTarget.FootX, scaling);
                        maxStepDip = Math.Max(maxStepDip, Math.Abs(x - prevEdgeX));
                        prevEdgeX = x;
                    });
                    double edgeEnd = Dip(edgeTarget.FootX, scaling);
                    if (hits.Count != 1) Fail($"the edge mate had {hits.Count} wall hits in the {where} gust, expected 1");
                    if (hits[0].Side != (right ? 1 : -1)) Fail($"the edge mate hit the wrong wall in the {where} gust");
                    if (Math.Abs(Dip(hits[0].X, scaling) - (right ? hi + 0.42 * height : lo - 0.42 * height)) > 0.5)
                        Fail("a wall impact was not reported at the edge of the work area");
                    if (edgeSound != "wall_bonk.wav") Fail($"a wall impact should ask for its sound, not '{edgeSound}'");
                    if (edgeTarget.State != MateState.Idle) Fail($"the edge mate did not return to Idle: {edgeTarget.State}");
                    if (edgeEnd < lo - 0.5 || edgeEnd > hi + 0.5)
                        Fail($"the edge mate blew past the edge of the work area: {edgeEnd:0.#} is not between {lo:0.#} and {hi:0.#}");
                    if (maxStepDip >= 45)
                        Fail($"the edge mate teleported during wind-wall rebound ({maxStepDip:0.#} DIP in one frame)");
                    if ((right ? hi - edgeEnd : edgeEnd - lo) < 20)
                        Fail($"the edge mate stayed stuck on the wall after rebounding ({edgeEnd:0.#} vs {lo:0.#}..{hi:0.#})");

                    // 4c. Distance attenuation & staggered multi-mate stops.
                    Clear();
                    var multiCaster = At(vulpix, right ? 200 : 1400, scaling);
                    double closeStart = right ? 350 : 1250, farStart = right ? 1050 : 550;
                    var closeMate = At(munchlax, closeStart, scaling);
                    var farMate = At(deerling, farStart, scaling);
                    int multiHits = 0;
                    closeMate.WallBonked += (_, _, _) => multiHits++;
                    farMate.WallBonked += (_, _, _) => multiHits++;
                    multiCaster.StartDance([move]);
                    Run(2.6);
                    double closeEnd = Dip(closeMate.FootX, scaling), farEnd = Dip(farMate.FootX, scaling);
                    double closeSlide = (closeEnd - closeStart) * (right ? 1 : -1);
                    double farSlide = (farEnd - farStart) * (right ? 1 : -1);
                    if (multiHits != 0) Fail($"the staggered mid-screen mates hit a wall ({multiHits} hits)");
                    if (farSlide <= 50) Fail($"the far mate barely moved ({farSlide:0.#} DIP)");
                    if (closeSlide <= farSlide + 100)
                        Fail($"the close mate should slide much farther than the far mate: {closeSlide:0.#} vs {farSlide:0.#}");
                    if (Math.Abs(closeEnd - farEnd) < 40)
                        Fail($"the two mates stopped too close together: {closeEnd:0.#} vs {farEnd:0.#}");
                    if (closeMate.State != MateState.Idle || farMate.State != MateState.Idle)
                        Fail($"a staggered mate did not settle to Idle: {closeMate.State}, {farMate.State}");
                    Note($"the {where} gust at {scaling * 100:0}% stopped the centered napper mid-screen ({midSlide:0} DIP), bonked the edge mate, and staggered close ({closeSlide:0} DIP) vs far ({farSlide:0} DIP)");
                }
                Gust(true, 1);
                Gust(false, 1);
                Gust(true, 1.5);
                Gust(false, 1.5);

                // 5. Two Vulpixes cannot set each other off over and over: a cooldown holds a
                //    second gust back, and one the user asked for skips it but still counts.
                Clear();
                var twin1 = At(vulpix, 600);
                var twin2 = At(vulpix, 1000);
                var loopWind = new ClipInteraction(ClipInteraction.WindGust, Target: "nearest_mate", InterruptStates: [], CooldownMs: 10000);
                MateEffectMessage GustFrom(MateBrain from, double at, bool manual) =>
                    new(from.MateId, "vulpix", "dance_wind_test", loopWind, 0, 1, from.CurrentBoundsDip(), manual, at);
                // (The bus's clock has been going since the first gust: advance past the shared screen-wide push cooldown.)
                double at = now + bus.ScreenWidePushCooldownSeconds;
                if (!bus.Broadcast(GustFrom(twin1, at + 1, false))) Fail("the first autonomous gust was held back");
                if (bus.Broadcast(GustFrom(twin2, at + 2, false))) Fail("a second autonomous gust came during the global cooldown");
                if (!bus.Broadcast(GustFrom(twin2, at + 2.5, true))) Fail("a gust the user asked for was held back by the cooldown");
                if (bus.Broadcast(GustFrom(twin1, at + 3, false))) Fail("an autonomous gust came right after one the user asked for");
                bus.GlobalAutonomousCooldownSeconds = 0;
                if (bus.Broadcast(GustFrom(twin2, at + 8, false))) Fail("the clip's own cooldown did not hold a second gust back");
                if (!bus.Broadcast(GustFrom(twin2, at + 13, false))) Fail("after the clip's cooldown a gust was held back");
                Note("two Vulpixes cannot set each other off over and over, but one the user asks for always goes");

                // 6. Switched off, neither what a mate sends nor what it would react to happens.
                Clear();
                settings.AllowInteractions = false;
                var quietCaster = At(vulpix, 600);
                var quiet = At(kori, 1000);
                quietCaster.DoAction("action_sig_ice_twirl");
                Run(iceAt + 0.3);
                if (quiet.State == MateState.React) Fail("with interactions switched off, a mate still reacted to a clip");
                bus.Broadcast(new MateEffectMessage(quietCaster.MateId, "vulpix", "test_wind", testWind, 0, 1,
                    quietCaster.CurrentBoundsDip(), true, now));
                Run(0.2);
                if (quiet.State == MateState.React) Fail("with interactions switched off, a gust still reached a mate");
                settings.AllowInteractions = true;
                Note("switched off, nothing a mate does reaches another");

                // 7. Where the window cannot be moved (some Wayland setups, the phone), a gust
                //    shivers the mate where it stands instead of blowing it into a wall.
                Clear();
                var stillCaster = At(vulpix, 800);
                var still = At(munchlax, 1000);
                still.SupportsWindowMovement = false;
                double wasAt = still.FootX;
                bus.Broadcast(new MateEffectMessage(stillCaster.MateId, "vulpix", "test_wind", testWind, 0, 1,
                    stillCaster.CurrentBoundsDip(), true, now));
                Run(0.3);
                if (still.State != MateState.React) Fail($"a gust did not set off a mate that cannot be moved: {still.State}");
                // The shiver is at most 4 DIP either way; there is no travel across the screen.
                if (Math.Abs(still.FootX - wasAt) > 4.5) Fail($"a mate that cannot be moved went {still.FootX - wasAt:0.#} sideways");
                Run(1.2);
                if (still.State == MateState.React) Fail("a mate that cannot be moved is still reacting after the stun");
                if (Math.Abs(still.FootX - wasAt) > 0.01) Fail($"a mate that cannot be moved did not settle back where it was: {still.FootX - wasAt:0.####} ({still.FootX:0.####} against {wasAt:0.####})");
                Note("a mate whose window cannot be moved shivers where it stands, and does not crash or slide");

                // 8. What the bus is for: each mate finds the others, never itself.
                Clear();
                var one = At(vulpix, 600);
                var two = At(kori, 900);
                var others = bus.GetOtherMates(one.MateId);
                if (others.Count != 1 || others[0].MateId != two.MateId) Fail("the bus does not give a mate the others, and only the others");
                if (one.MateId == two.MateId) Fail("two mates have the same id");
                if (Math.Abs(CentreX(two) - 900) > 1) Fail($"a mate's place on the bus is {CentreX(two):0.#}, not 900");
                Clear();

                // 9. Vulpix's Icy Breeze is a gust of wind, and the sounds it and the wall impacts
                //    ask for are in the program itself - but not among the reminders' sounds.
                var breezeClip = vulpix.ActionClips.FirstOrDefault(c => c.Id == "action_icy_breeze");
                if (breezeClip.Id == null) Fail("Vulpix has no Icy Breeze action");
                if (breezeClip.Interaction is not { } gust || !gust.IsWindGust || gust.TriggerFrame != 5)
                    Fail($"Icy Breeze should be a wind gust at frame 5, and is {breezeClip.Interaction?.Type ?? "nothing"} at frame {breezeClip.Interaction?.TriggerFrame}");
                if (breezeClip.Sound != "icy_breeze.wav") Fail($"Icy Breeze should ask for its own sound, and asks for '{breezeClip.Sound}'");
                foreach (string sound in new[] { "icy_breeze.wav", "icy_breeze", "wall_bonk.wav" })
                    if (app.SoundLibrary.EffectBytes(sound) is not { } bytes || WavSound.Read(bytes) == null)
                        Fail($"the sound '{sound}' should be in the program as a WAV file");
                if (app.SoundLibrary.EffectBytes("no_such_sound") != null || app.SoundLibrary.EffectBytes("../Sounds/chime") != null
                    || app.SoundLibrary.EffectBytes("") != null)
                    Fail("a sound that is not there, or a name that leads out of the sounds folder, was found");
                if (SoundLibrary.BuiltIn.Select(sound => sound.Id).ToList() is not ["chime", "alarm", "eating", "sleeping"])
                    Fail("the sounds a reminder can play should still be only the four that come with the program");
                Note($"Icy Breeze is a wind gust at frame {gust.TriggerFrame}; its sound and the wall's are in the program ({app.SoundLibrary.EffectBytes("icy_breeze.wav")!.Length} and {app.SoundLibrary.EffectBytes("wall_bonk.wav")!.Length} bytes), and not among the reminders' {SoundLibrary.BuiltIn.Length}");

                // 10. The real Icy Breeze: Vulpix's action slides a centered mate to a stop
                //     mid-screen without a wall hit, while blowing a mate near the right edge
                //     into the wall with wall_bonk.wav.
                Clear();
                Ready(vulpix, "action_icy_breeze");
                var breezeCaster = At(vulpix, 400);
                var midMate = At(munchlax, 650);
                var edgeMate = At(deerling, 1400);
                string? castSound = null;
                int breezesDrawn = 0;
                var wallSounds = new List<string>();
                var midHits = new List<(double X, int Side)>();
                var edgeHits = new List<(double X, int Side)>();
                breezeCaster.SoundRequested += s => castSound ??= s;
                breezeCaster.BreezeTriggered += _ => breezesDrawn++;
                midMate.SoundRequested += s => wallSounds.Add(s);
                midMate.WallBonked += (x, _, side) => midHits.Add((x, side));
                edgeMate.SoundRequested += s => wallSounds.Add(s);
                edgeMate.WallBonked += (x, _, side) => edgeHits.Add((x, side));
                if (!breezeCaster.DoAction("action_icy_breeze")) Fail("Icy Breeze did not start");
                bool showedBreeze = false;
                Run(3.0, () => showedBreeze |= breezeCaster.Clip == "action_icy_breeze");
                if (!showedBreeze) Fail("Icy Breeze was never shown by the caster");
                if (castSound != "icy_breeze.wav") Fail($"Icy Breeze should ask for its own sound, not '{castSound}'");
                if (breezesDrawn == 0) Fail("no breeze was drawn for Icy Breeze");
                if (midHits.Count != 0) Fail($"the centered mate should stop mid-screen, not hit a wall {midHits.Count} time(s)");
                if (edgeHits.Count != 1 || edgeHits[0].Side != 1)
                    Fail($"the edge mate had {edgeHits.Count} wall hit(s) in Icy Breeze, expected 1 on the right wall");
                if (wallSounds.Count != 1 || wallSounds[0] != "wall_bonk.wav")
                    Fail("only the edge wall impact should ask for wall_bonk.wav: " + string.Join(", ", wallSounds));
                double midSlideDist = Dip(midMate.FootX, 1) - 650;
                if (midSlideDist < 200) Fail($"the centered mate only slid {midSlideDist:0.#} DIP in Icy Breeze");
                if (midMate.State != MateState.Idle || edgeMate.State != MateState.Idle)
                    Fail($"a mate did not settle after Icy Breeze: {midMate.State}, {edgeMate.State}");
                Note($"Icy Breeze slid the centered mate {midSlideDist:0} DIP to a mid-screen stop and bonked the edge mate off the right wall with '{castSound}' and '{wallSounds[0]}'");
                Clear();

                // 11. Electric shock: parsing/clamping, radial range targeting, opposite-side
                //     knockback + hop + stun, no-movement fallback, drag cancel, and sound.
                using (var shockJson = System.Text.Json.JsonDocument.Parse("""
                    {
                      "type": "electric_shock",
                      "triggerFrame": 6,
                      "target": "all_within_range_same_monitor",
                      "maxRangeDip": 500,
                      "cooldownMs": 45000,
                      "shock": {
                        "hitstopMs": 200,
                        "knockbackSpeedDipPerSec": 520,
                        "knockbackLiftDipPerSec": -260,
                        "dragPerSec": 999,
                        "stunMs": 1100,
                        "wallRestitution": 9
                      },
                      "vfx": { "style": "thunderbolt", "particleCount": 28, "tintHex": "#FFE047" }
                    }
                    """))
                {
                    var parsed = ClipInteraction.Read(shockJson.RootElement);
                    if (parsed is not { IsElectricShock: true, Target: "all_within_range_same_monitor", MaxRangeDip: 500, Shock: { } sp }
                        || sp.DragPerSec != 100 || sp.WallRestitution != 2)
                        Fail("electric_shock JSON did not parse or clamp as expected");
                }
                if (app.SoundLibrary.EffectBytes("thunderbolt.wav") is not { } tbBytes || WavSound.Read(tbBytes) == null)
                    Fail("thunderbolt.wav should be embedded in the program as a readable WAV");
                if (SoundLibrary.BuiltIn.Select(sound => sound.Id).ToList() is not ["chime", "alarm", "eating", "sleeping"])
                    Fail("thunderbolt.wav must not be added to SoundLibrary.BuiltIn");

                foreach (double scaling in new[] { 1.0, 1.5 })
                {
                    Clear();
                    var zap = new ClipInteraction(ClipInteraction.ElectricShock,
                        Target: "all_within_range_same_monitor", MaxRangeDip: 500,
                        InterruptStates: [], Shock: new ShockSpec(HitstopMs: 200, KnockbackSpeedDipPerSec: 520,
                            KnockbackLiftDipPerSec: -260, DragPerSec: 6.5, StunMs: 1100, WallRestitution: 0.25));
                    var zapCaster = At(vulpix, 800, scaling);
                    var leftHit = At(munchlax, 550, scaling);
                    var rightHit = At(deerling, 1050, scaling);
                    var tooFar = At(kori, 1450, scaling);
                    var heldMate = At(kori, 700, scaling);
                    heldMate.BeginDrag();
                    var otherMon = At(kori, 820, scaling);
                    otherMon.MonitorIndex = 1;
                    Run(0.02);

                    var zapMsg = new MateEffectMessage(zapCaster.MateId, "vulpix", "action_thunderbolt", zap, 0, 1,
                        zapCaster.CurrentBoundsDip(), true, now);
                    var zapTargets = bus.ResolveTargets(zapMsg);
                    if (zapTargets.Count != 2 || !zapTargets.Contains(leftHit.MateId) || !zapTargets.Contains(rightHit.MateId))
                        Fail($"electric_shock targeting at {scaling * 100:0}% returned {zapTargets.Count} target(s)");

                    bus.Broadcast(zapMsg);
                    Run(0.1);
                    if (leftHit.State != MateState.React || rightHit.State != MateState.React)
                        Fail("in-range mates did not enter React during shock hitstop");
                    Run(2.2);
                    double leftMove = Dip(leftHit.FootX, scaling) - 550;
                    double rightMove = Dip(rightHit.FootX, scaling) - 1050;
                    if (leftMove >= -40 || rightMove <= 40)
                        Fail($"opposite-side shock targets did not pop outward: left={leftMove:0.#}, right={rightMove:0.#}");
                    if (leftHit.State != MateState.Idle || rightHit.State != MateState.Idle)
                        Fail($"shocked mates did not recover to Idle: {leftHit.State}, {rightHit.State}");
                    if (tooFar.State == MateState.React || otherMon.State == MateState.React)
                        Fail("out-of-range or other-monitor mate reacted to electric_shock");
                    heldMate.EndDrag();
                }

                // In-place fallback when window movement is unsupported + drag cancel mid-shock.
                Clear();
                var fbCaster = At(vulpix, 800);
                var fbTarget = At(munchlax, 1000);
                fbTarget.SupportsWindowMovement = false;
                double fbStart = fbTarget.FootX;
                var fbZap = new ClipInteraction(ClipInteraction.ElectricShock, Target: "all_within_range_same_monitor", MaxRangeDip: 500, InterruptStates: []);
                bus.Broadcast(new MateEffectMessage(fbCaster.MateId, "vulpix", "action_thunderbolt", fbZap, 0, 1,
                    fbCaster.CurrentBoundsDip(), true, now));
                Run(0.35);
                if (fbTarget.State != MateState.React || Math.Abs(fbTarget.FootX - fbStart) > 4.5)
                    Fail("shocked mate without window movement slid sideways");
                Run(1.6);
                if (fbTarget.State != MateState.Idle || Math.Abs(fbTarget.FootX - fbStart) > 0.01)
                    Fail("shocked mate without window movement did not settle back in place");
                bus.Broadcast(new MateEffectMessage(fbCaster.MateId, "vulpix", "action_thunderbolt", fbZap, 0, 1,
                    fbCaster.CurrentBoundsDip(), true, now));
                Run(0.1);
                fbTarget.BeginDrag();
                if (fbTarget.State != MateState.Drag) Fail("dragging a shocked mate did not cancel the shock");
                fbTarget.EndDrag();
                Note("electric_shock parses, targets within range, pops opposite sides radially, respects no-movement fallback and drag cancel, and loads thunderbolt.wav");
                Clear();

                // 12. Piplup Surf (surf_wave): JSON parsing/clamping, water sounds, progressive
                //     domino hit timing, behind-caster immunity, wet skid stop, edge rebound,
                //     shared 45 s screen-wide push cooldown, no-movement fallback, and drag cancel.
                using (var waveJson = System.Text.Json.JsonDocument.Parse("""
                    {
                      "type": "surf_wave",
                      "triggerFrame": 9,
                      "durationMs": 2000,
                      "wave": {
                        "speedDipPerSec": 450,
                        "widthScale": 2.8,
                        "heightScale": 1.5,
                        "carryFactor": 0.72,
                        "maxRideSeconds": 0.55,
                        "skidDecelDipPerSec2": 750,
                        "wallRestitution": 0.25
                      },
                      "vfx": { "style": "surf_wave", "particleCount": 40, "tintHex": "#2E9CCA" }
                    }
                    """))
                {
                    var parsedWave = ClipInteraction.Read(waveJson.RootElement);
                    if (parsedWave is not { IsSurfWave: true, Target: "all_other_mates_same_monitor", Wave: { } wp }
                        || Math.Abs(wp.CarryFactor - 0.72) > 1e-6)
                        Fail("surf_wave JSON did not parse as expected");
                }
                foreach (string wSound in new[] { "surf_swell.wav", "water_splash.wav" })
                    if (app.SoundLibrary.EffectBytes(wSound) is not { } wb || WavSound.Read(wb) == null)
                        Fail($"effect sound '{wSound}' should be embedded as a readable WAV");
                if (SoundLibrary.BuiltIn.Select(sound => sound.Id).ToList() is not ["chime", "alarm", "eating", "sleeping"])
                    Fail("surf sounds must not be added to SoundLibrary.BuiltIn");

                Clear();
                var surfSpec = new ClipInteraction(ClipInteraction.SurfWave, Target: "all_other_mates_same_monitor",
                    DurationMs: 2000, InterruptStates: [],
                    Wave: new WaveSpec(SpeedDipPerSec: 450, WidthScale: 2.8, HeightScale: 1.5,
                        CarryFactor: 0.72, MaxRideSeconds: 0.55, SkidDecelDipPerSec2: 750, WallRestitution: 0.25));
                var surfCaster = At(vulpix, 450);
                var behind = At(kori, 120);
                var nearMate = At(munchlax, 750);
                var farAhead = At(deerling, 1050);
                bool behindReacted = false;
                double nearSplashAt = -1, farSplashAt = -1;
                nearMate.SoundRequested += s => { if (s == "water_splash.wav" && nearSplashAt < 0) nearSplashAt = now; };
                farAhead.SoundRequested += s => { if (s == "water_splash.wav" && farSplashAt < 0) farSplashAt = now; };
                bus.Broadcast(new MateEffectMessage(surfCaster.MateId, "piplup", "action_surf", surfSpec, 0, 1,
                    surfCaster.CurrentBoundsDip(), true, now));
                Run(3.8, () => behindReacted |= behind.State == MateState.React);
                if (behindReacted) Fail("a mate behind the wave start should stay untouched");
                if (nearSplashAt < 0 || farSplashAt < 0 || farSplashAt <= nearSplashAt)
                    Fail($"surf wave did not hit mates in progressive order: near={nearSplashAt:0.00}, far={farSplashAt:0.00}");
                if (nearMate.FootX <= 790 || nearMate.State != MateState.Idle || farAhead.State != MateState.Idle)
                    Fail($"surf wave targets did not slide and recover cleanly: nearX={nearMate.FootX:0.#}, states={nearMate.State}/{farAhead.State}");

                // Shared 45 s autonomous screen-wide push cooldown between wind_gust and surf_wave.
                Clear();
                var cdA = At(vulpix, 500);
                var cdB = At(munchlax, 800);
                bus.GlobalAutonomousCooldownSeconds = 12.0;
                bus.ScreenWidePushCooldownSeconds = 45.0;
                double cdAt = now + 100.0;
                if (!bus.Broadcast(new MateEffectMessage(cdA.MateId, "vulpix", "action_icy_breeze", testWind, 0, 1, cdA.CurrentBoundsDip(), false, cdAt)))
                    Fail("first autonomous screen-wide push should fire");
                if (bus.Broadcast(new MateEffectMessage(cdA.MateId, "piplup", "action_surf", surfSpec, 0, 1, cdA.CurrentBoundsDip(), false, cdAt + 20.0)))
                    Fail("surf_wave should wait for the shared 45 s screen-wide push cooldown");
                if (!bus.Broadcast(new MateEffectMessage(cdA.MateId, "piplup", "action_surf", surfSpec, 0, 1, cdA.CurrentBoundsDip(), true, cdAt + 21.0)))
                    Fail("manual surf_wave should bypass the cooldown");
                if (!bus.Broadcast(new MateEffectMessage(cdA.MateId, "piplup", "action_surf", surfSpec, 0, 1, cdA.CurrentBoundsDip(), false, cdAt + 70.0)))
                    Fail("surf_wave should fire again once the 45 s cooldown passes");
                bus.GlobalAutonomousCooldownSeconds = 0;

                // No-movement fallback + drag cancel mid-surf.
                Clear();
                var surfStill = At(munchlax, 700);
                var surfCast2 = At(vulpix, 500);
                surfStill.SupportsWindowMovement = false;
                double surfStillX = surfStill.FootX;
                bus.Broadcast(new MateEffectMessage(surfCast2.MateId, "piplup", "action_surf", surfSpec, 0, 1, surfCast2.CurrentBoundsDip(), true, now + 120));
                Run(1.0);
                if (Math.Abs(surfStill.FootX - surfStillX) > 0.01) Fail("surf moved a mate without window movement");
                surfStill.SupportsWindowMovement = true;
                var dragSurf = At(deerling, 700);
                bus.Broadcast(new MateEffectMessage(surfCast2.MateId, "piplup", "action_surf", surfSpec, 0, 1, surfCast2.CurrentBoundsDip(), true, now + 140));
                Run(0.35);
                dragSurf.BeginDrag();
                if (dragSurf.State != MateState.Drag) Fail("dragging a riding mate did not cancel surf");
                dragSurf.EndDrag();
                Note("surf_wave parses, plays water SFX, hits progressively, respects 45 s shared push cooldown, no-movement fallback, and drag cancel");
                Clear();

                // 13. Snorlax Body Slam (slam_bounce): JSON parsing (nested and inline),
                //     effect sound, pack clip check, distance falloff, waking sleeping/sitting
                //     mates, velocity-capped double slams, dragged/other-monitor immunity,
                //     no-movement fallback, and drag cancel.
                using (var slamJson = System.Text.Json.JsonDocument.Parse("""
                    {
                      "type": "slam_bounce",
                      "impactFrame": 7,
                      "target": "all_other_mates",
                      "impulseY": -420,
                      "impulseX": 140,
                      "distanceFalloff": true,
                      "minFalloff": 0.45,
                      "restitution": 0.99,
                      "interruptStates": ["idle", "walk", "sit", "nap", "dance"]
                    }
                    """))
                {
                    var parsedSlam = ClipInteraction.Read(slamJson.RootElement);
                    if (parsedSlam is not { IsSlamBounce: true, TriggerFrame: 7, Target: "all_other_mates_same_monitor", CooldownMs: 8000, Slam: { } sp }
                        || Math.Abs(sp.ImpulseYDipPerSec + 420) > 1e-6 || Math.Abs(sp.Restitution - 0.85) > 1e-6)
                        Fail("slam_bounce inline JSON did not parse or clamp as expected");
                }
                if (app.SoundLibrary.EffectBytes("body_slam.wav") is not { } slamBytes || WavSound.Read(slamBytes) == null)
                    Fail("body_slam.wav should be embedded as a readable WAV");
                if (SoundLibrary.BuiltIn.Select(sound => sound.Id).ToList() is not ["chime", "alarm", "eating", "sleeping"])
                    Fail("body_slam.wav must not be added to SoundLibrary.BuiltIn");

                var snorlax = app.Library.Load("snorlax");
                var bodySlamClip = snorlax.ActionClips.FirstOrDefault(c => c.Id == "action_body_slam");
                if (bodySlamClip.Id == null || bodySlamClip.Interaction is not { IsSlamBounce: true, TriggerFrame: 5 }
                    || bodySlamClip.Sound != "body_slam.wav")
                    Fail("Snorlax action_body_slam metadata is missing or incorrect");
                Ready(snorlax, "action_body_slam");

                foreach (double scaling in new[] { 1.0, 1.5 })
                {
                    Clear();
                    var slamCaster = At(snorlax, 400, scaling);
                    var nearSleeper = At(munchlax, 550, scaling);
                    nearSleeper.Sleep();
                    var farSitter = At(deerling, 1300, scaling);
                    farSitter.Sit();
                    var dragged = At(kori, 600, scaling);
                    dragged.BeginDrag();
                    var otherMon = At(kori, 500, scaling);
                    otherMon.MonitorIndex = 1;
                    string? slamSound = null;
                    int slamWaves = 0;
                    slamCaster.SoundRequested += s => slamSound ??= s;
                    slamCaster.SlamTriggered += _ => slamWaves++;
                    Run(0.02);

                    if (!slamCaster.DoAction("action_body_slam")) Fail("Snorlax Body Slam did not start");
                    Run(0.2);
                    if (nearSleeper.State != MateState.Sleep) Fail("Body Slam fired before impact frame");
                    double nearMinY = nearSleeper.FootY / scaling, farMinY = farSitter.FootY / scaling;
                    Run(2.4, () =>
                    {
                        nearMinY = Math.Min(nearMinY, nearSleeper.FootY / scaling);
                        farMinY = Math.Min(farMinY, farSitter.FootY / scaling);
                    });
                    double nearLift = floor - nearMinY, farLift = floor - farMinY;
                    if (slamSound != "body_slam.wav" || slamWaves == 0)
                        Fail($"Body Slam did not emit sound/VFX: sound='{slamSound}', waves={slamWaves}");
                    if (nearLift < 25 || farLift < 5 || nearLift <= farLift)
                        Fail($"Body Slam distance falloff failed at {scaling * 100:0}%: nearLift={nearLift:0.#}, farLift={farLift:0.#}");
                    if (nearSleeper.State != MateState.Idle || farSitter.State != MateState.Idle)
                        Fail($"Slammed mates did not wake and settle to Idle: {nearSleeper.State}/{farSitter.State}");
                    if (dragged.State != MateState.Drag || otherMon.State == MateState.React)
                        Fail("Dragged or other-monitor mate reacted to Body Slam");
                    dragged.EndDrag();
                }

                // Back-to-back double slam stays capped, no-movement fallback bounces in place, drag cancels.
                Clear();
                var dblCaster = At(snorlax, 500);
                var dblTarget = At(munchlax, 700);
                var slamSpec = bodySlamClip.Interaction!;
                bus.Broadcast(new MateEffectMessage(dblCaster.MateId, "snorlax", "action_body_slam", slamSpec, 0, 1, dblCaster.CurrentBoundsDip(), true, now));
                Run(0.05);
                bus.Broadcast(new MateEffectMessage(dblCaster.MateId, "snorlax", "action_body_slam", slamSpec, 0, 1, dblCaster.CurrentBoundsDip(), true, now + 0.05));
                double dblMinY = dblTarget.FootY;
                Run(2.0, () => dblMinY = Math.Min(dblMinY, dblTarget.FootY));
                if (dblMinY < 150 || dblTarget.State != MateState.Idle)
                    Fail($"Back-to-back slam did not stay capped and settle: minY={dblMinY:0.#}, state={dblTarget.State}");

                Clear();
                var stillSlamCaster = At(snorlax, 500);
                var stillSlam = At(munchlax, 700);
                stillSlam.SupportsWindowMovement = false;
                double stillX = stillSlam.FootX, stillY = stillSlam.FootY, maxVisualLift = 0;
                bus.Broadcast(new MateEffectMessage(stillSlamCaster.MateId, "snorlax", "action_body_slam", slamSpec, 0, 1, stillSlamCaster.CurrentBoundsDip(), true, now + 2));
                Run(1.6, () => maxVisualLift = Math.Max(maxVisualLift, stillSlam.Body.Y));
                if (Math.Abs(stillSlam.FootX - stillX) > 0.01 || Math.Abs(stillSlam.FootY - stillY) > 0.01 || maxVisualLift < 0.05)
                    Fail($"No-movement slam fallback failed: lift={maxVisualLift:0.00}, dx={stillSlam.FootX - stillX:0.#}");
                if (stillSlam.State != MateState.Idle) Fail($"No-movement slam mate did not settle: {stillSlam.State}");

                bus.Broadcast(new MateEffectMessage(stillSlamCaster.MateId, "snorlax", "action_body_slam", slamSpec, 0, 1, stillSlamCaster.CurrentBoundsDip(), true, now + 4));
                Run(0.08);
                stillSlam.BeginDrag();
                if (stillSlam.State != MateState.Drag) Fail("dragging a bouncing mate did not cancel slam_bounce");
                stillSlam.EndDrag();
                Note("slam_bounce parses, loads body_slam.wav, fires on frame 10 with distance falloff, wakes sleepers, caps double slams, respects no-movement fallback and drag cancel");
                Clear();
            }),
            // The breeze over the desktop: one window, kept and used again, that is click-through,
            // never takes the focus, and only draws (and asks for frames) while a gust is playing.
            new(0.543, "breeze overlay", () =>
            {
                [System.Diagnostics.CodeAnalysis.DoesNotReturn]
                static void Fail(string why) => throw new InvalidOperationException("breeze overlay: " + why);
                // However it was left by whatever came before, it is at rest now.
                app.BreezeOverlay?.Stop();
                if (app.BreezeOverlay is { IsPlaying: true } or { IsVisible: true }) Fail("it did not stop");

                var interaction = new ClipInteraction(ClipInteraction.WindGust, Target: "all_other_mates_same_monitor",
                    InterruptStates: [], DurationMs: 600, Vfx: new BreezeVfxSpec("icy_breeze", 24, "#C8F0FF"));
                var message = new MateEffectMessage("test-mate", "vulpix", "action_icy_breeze", interaction, 0, 1,
                    First().Brain.CurrentBoundsDip(), true, 0);
                bool drawn = app.TriggerBreeze(First(), message);
                var overlay = app.BreezeOverlay ?? throw new InvalidOperationException("breeze overlay: a gust made no overlay");
                if (overlay.IsActive || overlay.Focusable || overlay.ShowActivated) Fail("it takes the focus");
                if (!drawn)
                {
                    // Where a window cannot be made fully click-through (some Wayland setups), a
                    // whole-screen window that took clicks would be worse than no breeze.
                    if (overlay.IsPlaying || overlay.IsVisible) Fail("it could not be made click-through, and was shown anyway");
                    Note("a window cannot be made fully click-through here, so the breeze stayed hidden");
                }
                else
                {
                    if (!overlay.IsPlaying || !overlay.IsVisible) Fail("it is not playing");
                    if (!overlay.ClickThroughApplied) Fail("it was not made click-through");
                    if (overlay.ActiveParticleCount <= 0) Fail("it has nothing moving");
                    var area = First().ScreenArea;
                    int bursts = overlay.WallBurstCount;
                    overlay.AddWallImpact(area.Right, area.Y + area.Height / 2.0, 1);
                    if (overlay.WallBurstCount != bursts + 1 || overlay.ActiveParticleCount <= 0) Fail("a wall impact made no burst");
                    Note($"the breeze plays over {area.Width}x{area.Height} screen units with {overlay.ActiveParticleCount} pieces moving");
                }

                // Where click-through cannot be had, nothing is shown and nothing goes wrong.
                overlay.Stop();
                overlay.ForceUnsupportedOverlay = true;
                if (overlay.Trigger(null, First().ScreenArea, ScreenUnits.PerDip(First()), -1, null, 400) || overlay.IsPlaying || overlay.IsVisible)
                    Fail("with click-through impossible, it was started anyway");
                var shockInteraction = new ClipInteraction(ClipInteraction.ElectricShock,
                    Target: "all_within_range_same_monitor", MaxRangeDip: 500,
                    InterruptStates: [], Vfx: new BreezeVfxSpec("thunderbolt", 28, "#FFE047"));
                var shockMsg = new MateEffectMessage("test-mate", "vulpix", "action_thunderbolt", shockInteraction, 0, 1,
                    First().Brain.CurrentBoundsDip(), true, 0);
                if (app.TriggerShock(First(), shockMsg) || overlay.IsPlaying || overlay.IsVisible)
                    Fail("with click-through impossible, shock overlay was started anyway");
                var surfInteraction = new ClipInteraction(ClipInteraction.SurfWave,
                    Target: "all_other_mates_same_monitor", DurationMs: 2000,
                    InterruptStates: [], Wave: new WaveSpec(), Vfx: new BreezeVfxSpec("surf_wave", 40, "#2E9CCA"));
                var surfOverlayMsg = new MateEffectMessage("test-mate", "piplup", "action_surf", surfInteraction, 0, 1,
                    First().Brain.CurrentBoundsDip(), true, 0);
                if (app.TriggerSurf(First(), surfOverlayMsg) || overlay.IsPlaying || overlay.IsVisible)
                    Fail("with click-through impossible, surf overlay was started anyway");
                var slamInteraction = new ClipInteraction(ClipInteraction.SlamBounce,
                    Target: "all_other_mates_same_monitor", InterruptStates: [], Slam: new SlamSpec(),
                    Vfx: new BreezeVfxSpec("slam_shockwave", 24, "#D9C3A3"));
                var slamOverlayMsg = new MateEffectMessage("test-mate", "snorlax", "action_body_slam", slamInteraction, 0, 1,
                    First().Brain.CurrentBoundsDip(), true, 0);
                if (app.TriggerSlam(First(), slamOverlayMsg) || overlay.IsPlaying || overlay.IsVisible)
                    Fail("with click-through impossible, slam overlay was started anyway");
                overlay.ForceUnsupportedOverlay = false;

                // And where it can, it starts again (the same window) and stops cleanly, hidden.
                if (drawn)
                {
                    if (!overlay.Trigger(null, First().ScreenArea, ScreenUnits.PerDip(First()), -1, null, 300)) Fail("it did not start again");
                    overlay.Stop();
                    if (overlay.IsPlaying || overlay.IsVisible || overlay.ActiveParticleCount != 0) Fail("it did not stop cleanly");
                    int arcsBefore = overlay.ShockArcCount;
                    if (!app.TriggerShock(First(), shockMsg) || !overlay.IsPlaying || overlay.ShockArcCount <= arcsBefore)
                        Fail("shock overlay did not draw arcs");
                    overlay.Stop();
                    if (overlay.IsPlaying || overlay.IsVisible || overlay.ActiveParticleCount != 0)
                        Fail("shock overlay did not stop cleanly");
                    int wavesBefore = overlay.SurfWaveCount;
                    if (!app.TriggerSurf(First(), surfOverlayMsg) || !overlay.IsPlaying || overlay.SurfWaveCount <= wavesBefore)
                        Fail("surf overlay did not start");
                    overlay.Stop();
                    if (overlay.IsPlaying || overlay.IsVisible || overlay.ActiveParticleCount != 0)
                        Fail("surf overlay did not stop cleanly");
                    int slamsBefore = overlay.SlamWaveCount;
                    if (!app.TriggerSlam(First(), slamOverlayMsg) || !overlay.IsPlaying || overlay.SlamWaveCount <= slamsBefore)
                        Fail("slam overlay did not start");
                    overlay.Stop();
                    if (overlay.IsPlaying || overlay.IsVisible || overlay.ActiveParticleCount != 0)
                        Fail("slam overlay did not stop cleanly");
                }
                Note("the breeze overlay is made when a gust needs it, plays click-through without the focus, and stops hidden");
            }),
            new(0.545, "action on screen", () =>
            {
                var mate = app.Mates[1];
                Snap(mate, "3-action");
                Note($"the second mate is showing '{mate.Brain.Clip}'; in memory: {Held()}");
                if (mate.Character is SpriteCharacter pack && pack.ClipNames.Contains(mate.Brain.Clip) && !pack.InMemory(mate.Brain.Clip))
                    throw new InvalidOperationException("the action's pictures are not in memory");
            }, WaitingFor: () => app.Mates[1].Brain is { IsActing: true } acting && acting.Clip.StartsWith("action", StringComparison.Ordinal)
                ? null : app.Mates[1].Character.ActionClips.Count == 0 ? null : $"the second mate is not acting: {app.Mates[1].Brain.State} showing {app.Mates[1].Brain.Clip}"),
            new(0.55, "party off, resize, menu", () =>
            {
                app.SetParty(false);
                app.SetTempo(140);
                app.Mates[1].SetScale(1.5);
                First().OpenMenu();
            }),
            new(0.63, "menu open", () =>
            {
                // The second mate is a second or so into its action by now.
                Snap(app.Mates[1], "3-action-later");
                int entries = First().ContextMenu!.Items.Count;
                Note($"menu has {entries} entries");
                if (entries < 10) throw new InvalidOperationException("context menu was not populated");
                // Only Sway is switched on, so it is the only move on offer.
                var items = First().ContextMenu!.Items.OfType<MenuItem>().ToList();
                var offered = items.FirstOrDefault(i => i.Header as string == "Dance move")?.Items.Count;
                var boxes = items.FirstOrDefault(i => i.Header as string == "Moves to use")?.Items.OfType<MenuItem>()
                    .Count(i => i.ToggleType == MenuItemToggleType.CheckBox);
                Note($"the Dance move menu offers {offered} move(s); Moves to use has {boxes} to tick");
                if (offered != 1) throw new InvalidOperationException("the Dance move menu should offer Sway alone");
                int expectedBoxes = Moves.All.Count + First().Character.DanceClips.Count + First().Character.ActionClips.Count;
                if (boxes != expectedBoxes) throw new InvalidOperationException($"Moves to use should list {expectedBoxes} built-in moves and the mate's own, found {boxes}");
                // The Actions menu is there for a character with actions, and only then.
                bool hasActions = First().Brain.AvailableActions().Count > 0;
                if (items.FirstOrDefault(i => i.Header as string == "Actions") is not { } actions || actions.IsVisible != hasActions)
                    throw new InvalidOperationException($"the Actions menu should be {(hasActions ? "shown" : "hidden")} for {First().Character.DisplayName}");
                if (!items.Any(i => i.Header as string == "Settings..."))
                    throw new InvalidOperationException("the menu has no Settings... entry");
                First().ContextMenu!.Close();
                app.Settings.DisabledMoves.Clear();
            }, WaitingFor: () => First().ContextMenu?.IsOpen == true ? null : "context menu did not open"),
            // The Settings window, opened as the menu's "Settings..." opens it, for the first mate.
            new(0.635, "settings window", () => app.OpenSettings(First())),
            new(0.645, "settings", () =>
            {
                var window = app.SettingsWindow!;
                var settings = app.Settings;
                void Fail(string why) => throw new InvalidOperationException("Settings window: " + why);
                bool Setting(string name) => (bool)typeof(Settings).GetProperty(name)!.GetValue(settings)!;

                // The floor is not something the user is shown: neither of its settings has a switch here.
                if (window.Switches.Keys.Any(name => name.Contains("Floor", StringComparison.OrdinalIgnoreCase)))
                    Fail("there should be no switch for the floor");

                // It shows the settings as they are. (This test switched wandering off at the start.)
                foreach (var (name, box) in window.Switches)
                    if (box.IsChecked != Setting(name)) Fail($"the {name} switch shows {box.IsChecked} but the setting is {Setting(name)}");
                var lists = window.GetLogicalDescendants().OfType<ComboBox>().ToList();
                if (lists.Count != 4) Fail($"expected lists for the character, the size, the tempo and custom presets, found {lists.Count}");
                var (character, size, tempo) = (lists[0], lists[1], lists[2]);
                string ShownCharacter() => character.SelectedIndex >= 0 ? app.Library.Available[character.SelectedIndex].Id : "nothing";
                // A build can leave the mate's character out (a deployment pack of some packs only).
                // The list then has nothing chosen, rather than the character that is not there.
                string WantedCharacter() => app.Library.Available.Any(c => Same(c.Id, First().Settings.Character)) ? First().Settings.Character : "nothing";
                if (!Same(ShownCharacter(), WantedCharacter())) Fail($"it shows the mate as {ShownCharacter()}, not '{WantedCharacter()}'");
                if (tempo.SelectedIndex != Array.IndexOf(Settings.Tempos, 140)) Fail("it does not show the tempo, which is 140");

                // Flipping a switch changes the setting, there and then.
                foreach (var (name, box) in window.Switches)
                {
                    bool before = Setting(name);
                    box.IsChecked = !before;
                    if (Setting(name) == before) Fail($"flipping the {name} switch did not change the setting");
                    // "Always on top" is one the windows have to be told about.
                    if (name == nameof(Settings.AlwaysOnTop) && app.Mates.Any(m => m.Topmost == before))
                        Fail("switching \"Always on top\" did not reach the mates' windows");
                    box.IsChecked = before;
                    if (Setting(name) != before) Fail($"flipping the {name} switch back did not change the setting back");
                }
                if (app.Mates.Any(m => m.Topmost != settings.AlwaysOnTop)) Fail("the mates' windows were not put back on top");

                // So do the lists: the mate's size, and the tempo, which the clock has to be told about.
                double scale = First().Settings.Scale;
                size.SelectedIndex = Array.IndexOf(MateSettings.Sizes, 1.25);
                if (Math.Abs(First().Settings.Scale - 1.25) > 0.001) Fail("choosing a size did not resize the mate");
                size.SelectedIndex = Array.IndexOf(MateSettings.Sizes, scale);
                tempo.SelectedIndex = Array.IndexOf(Settings.Tempos, 100);
                if (Math.Abs(settings.Bpm - 100) > 0.001 || Math.Abs(app.Clock.Bpm - 100) > 0.001) Fail("choosing a tempo did not change it");

                // Where the user's characters are kept. A folder of the test's own is chosen,
                // with a copy of the smallest pack in it under another name: that character
                // must turn up, alongside the ones that come with the program.
                if (window.ShownFolder != app.Library.SaveFolder) Fail($"it shows the characters folder as {window.ShownFolder}, not {app.Library.SaveFolder}");
                string mine = Path.Combine(outDir, "my characters");
                var smallest = app.Library.Available.Where(c => c.Folder != null)
                    .MinBy(c => Directory.EnumerateFiles(c.Folder!, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length));
                if (smallest?.Folder != null)
                {
                    void CopyPack(string from, string to)
                    {
                        Directory.CreateDirectory(to);
                        foreach (string file in Directory.EnumerateFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
                        foreach (string dir in Directory.EnumerateDirectories(from))
                            if (Path.GetFileName(dir) is var name && !name.StartsWith('_') && !name.StartsWith('.')) CopyPack(dir, Path.Combine(to, name));
                    }
                    CopyPack(smallest.Folder, Path.Combine(mine, "smoke-pal"));
                    int before = app.Library.Available.Count;
                    if (app.SetCharactersFolder(mine) is { } problem) Fail("could not choose a folder: " + problem);
                    window.Refresh();
                    if (window.ShownFolder != Path.GetFullPath(mine)) Fail($"after choosing {mine} it shows {window.ShownFolder}");
                    if (app.Library.Available.Count != before + 1 || !app.Library.Available.Any(c => Same(c.Id, "smoke-pal")))
                        Fail("the character in the chosen folder was not found: " + string.Join(", ", app.Library.Available.Select(c => c.Id)));
                    app.Library.Load("smoke-pal");
                    if (app.Library.ErrorFor("smoke-pal") is { } error) Fail("the character in the chosen folder did not load: " + error);
                    Note($"characters kept in \"{mine}\": found smoke-pal (a copy of {smallest.Id}) next to the {before} there were");

                    // And back to the usual folder: that character goes, the rest stay.
                    if (app.SetCharactersFolder(null) is { } trouble) Fail("could not go back to the usual folder: " + trouble);
                    window.Refresh();
                    if (window.ShownFolder != Characters.CharacterLibrary.UserFolder || settings.CharactersFolder != null)
                        Fail("it did not go back to the usual folder");
                    if (app.Library.Available.Count != before) Fail("going back to the usual folder did not put the list of characters back");
                }

                // Saving. Nothing here may touch the user's own settings file, so what is saved
                // goes to a file of the test's own; and with saving as you go switched off, a
                // change is only noted (that much is safe to try: it writes nothing).
                string file = Path.Combine(outDir, "settings-test.json");
                var kept = new Settings { Wander = false, AutoSave = false, Bpm = 140, CharactersFolder = mine, Mates = [new MateSettings { Character = "kori", Scale = 2 }] };
                kept.SetMoveEnabled("backflip", false);
                if (!kept.SaveTo(file)) Fail("could not write " + file);
                var back = Settings.LoadFrom(file);
                if (back.Wander || back.AutoSave || Math.Abs(back.Bpm - 140) > 0.001 || back.CharactersFolder != mine || back.MoveEnabled("backflip")
                    || back.Mates is not [{ Character: "kori", Scale: 2 }])
                    Fail("settings did not come back from the file as they were saved");
                if (kept.Unsaved || !kept.Save() || !kept.Unsaved) Fail("with saving as you go switched off, a change should only be noted as not saved yet");
                if (!Settings.LoadFrom(Path.Combine(outDir, "no-such-file.json")).AutoSave) Fail("a new copy should save as it goes");

                // Reset to defaults puts the tempo and every switch back, and keeps the mates.
                settings.SetMoveEnabled(Moves.Backflip.Id, false);
                window.ResetToDefaults();
                if (Math.Abs(settings.Bpm - 120) > 0.001 || Math.Abs(app.Clock.Bpm - 120) > 0.001 || !settings.Wander || !settings.AutoDance
                    || !settings.Collide || !settings.Mingle || !settings.AutoSave || settings.DisabledMoves.Count != 0)
                    Fail("Reset to defaults did not put everything back");
                if (app.Mates.Count != 2 || Math.Abs(First().Settings.Scale - scale) > 0.001) Fail("Reset to defaults changed the mates");
                // The rest of this test wants the mates to stay where they are put.
                settings.Wander = false;
                settings.AutoDance = false;
                settings.Collide = false;
                settings.Mingle = false;
                window.Refresh();
                // After all that looking for characters again, the page still shows the mate's.
                if (!Same(ShownCharacter(), WantedCharacter())) Fail($"it ends up showing the mate as {ShownCharacter()}, not '{WantedCharacter()}'");

                // Updates. A copy that Velopack did not put in, such as the one a test is run on,
                // cannot update itself: it says so, and being asked to changes and breaks nothing.
                // (A copy that can is tried out for real by .github/update-test.sh.)
                var updater = app.Updater;
                if (string.IsNullOrWhiteSpace(updater.Version) || updater.Version == "unknown") Fail("it does not know which version it is");
                if (!window.UpdateNote.Contains(updater.CanUpdate ? "version" : "cannot update itself")) Fail("the Updates card says: " + window.UpdateNote);
                if (!updater.CanUpdate)
                {
                    _ = updater.CheckAsync();
                    app.RestartToUpdate();
                    if (updater.State != UpdateState.Unavailable || app.Mates.Count != 2)
                        Fail($"being asked to update changed something in a copy that cannot update itself: its updates are now {updater.State}");
                }
                Note($"updates: this is version {updater.Version}, and {(updater.CanUpdate ? $"it can update itself ({updater.State})" : "this copy cannot update itself, which it says")}");

                Note($"the Settings window ({window.Bounds.Width:0}x{window.Bounds.Height:0}) has {window.Switches.Count} switches, the mate, the tempo and the characters folder; every one of them works");
            }, WaitingFor: () => app.SettingsWindow is { IsVisible: true, Bounds.Width: > 0 } ? null : "the Settings window did not open"),
            // A moment later, once the window has laid itself out again: what it is showing.
            new(0.652, "settings shown", () =>
            {
                var window = app.SettingsWindow!;
                var lists = window.GetLogicalDescendants().OfType<ComboBox>().ToList();
                string Showing(ComboBox list) => list.SelectionBoxItem as string ?? "nothing";
                string mate = app.Library.Available.FirstOrDefault(c => Same(c.Id, First().Settings.Character))?.Name ?? "nothing";
                if (Showing(lists[0]) != mate) throw new InvalidOperationException($"the Settings window shows the mate's character as {Showing(lists[0])}, not {mate}");
                if (Showing(lists[2]) != "120 BPM") throw new InvalidOperationException($"the Settings window shows the tempo as {Showing(lists[2])}, not 120 BPM");
                window.Snapshot(Path.Combine(outDir, "3-settings.png"));
                Note($"it shows the mate as {Showing(lists[0])} at {Showing(lists[1])}, the tempo as {Showing(lists[2])}, and the characters folder as {window.ShownFolder}");
                window.Close();
            }, WaitingFor: () => ++looksAtSettings > 4 ? null : "the Settings window is laying itself out"),
            new(0.657, "settings closed", () => { },
                WaitingFor: () => app.SettingsWindow == null ? null : "the Settings window did not close"),
            // Reminders. First everything that needs no window: calendar files (.ics), what
            // repeats when, time zones, the book and its file, and the words (ReminderChecks).
            new(0.6572, "reminder checks", () =>
                Note($"reminders: {ReminderChecks.Run(outDir)} checks of calendar files, repeating, time zones, the reminder book and its words passed")),
            // Then the real thing: a timer that is up, and the note the first mate holds up for it.
            // What a mate does to catch the eye for a reminder (MateBrain.Alert), on brains of
            // their own and a clock of their own, as the checks of an action are.
            new(0.6574, "catching the eye", () =>
            {
                double now = 0;
                var clock = new BeatClock { TimeSource = () => now };
                var conductor = new Conductor(clock);
                var settings = new Settings { Persist = false, Wander = false, AutoDance = false, AutoActions = false };
                MateBrain Of(ICharacter character)
                {
                    var brain = new MateBrain(clock, conductor, settings, character, new Random(3)) { H = 150, Left = 0, Right = 1600, Top = 0, Floor = 900 };
                    brain.Place(800, 900);
                    return brain;
                }
                void Run(MateBrain brain, double seconds)
                {
                    for (double t = 0; t < seconds; t += 1.0 / 60)
                    {
                        now += 1.0 / 60;
                        brain.Update(1.0 / 60);
                    }
                }
                void Fail(string why) => throw new InvalidOperationException("Catching the eye: " + why);

                // A hop: the mate goes up and comes down, and does nothing else.
                var b = Of(app.Library.BuiltIn);
                Run(b, 0.3);
                double resting = b.Body.Y;
                if (b.Alert(ReminderBook.AlertHop) != "hop" || b.State != MateState.Idle) Fail("a hop should be a hop, and leave the mate standing");
                Run(b, 0.19);
                if (b.Body.Y < resting + 0.05) Fail($"the mate did not hop (it is {b.Body.Y - resting:0.###} of its height up)");
                Run(b, 1.0);
                if (b.Alert("") != "hop" || b.State != MateState.Idle) Fail("no choice at all should be a hop");
                // Asleep or sitting, it gets up for it.
                b.Sleep();
                if (b.Alert(ReminderBook.AlertHop) != "hop" || b.State != MateState.Idle) Fail("a mate that is asleep should wake up for a reminder");
                b.Sit();
                if (b.Alert(ReminderBook.AlertHop) != "hop" || b.State != MateState.Idle) Fail("a mate that is sitting should stand up for a reminder");

                // A dance, picked at random: one of those switched on, and never one that goes off across the screen.
                var seen = new HashSet<string>();
                for (int i = 0; i < 60; i++)
                {
                    if (i % 2 == 0) b.Sleep();
                    if (b.Alert(ReminderBook.AlertDance) != "dance" || !b.IsDancing || b.CurrentMoveName is not { } name) Fail("a dance was chosen, and the mate did not dance");
                    else seen.Add(name);
                    Run(b, 0.1);
                }
                var onTheSpot = Moves.All.Where(m => !m.Travels).Select(m => m.Name).ToList();
                if (seen.Count < 4 || seen.Any(name => !onTheSpot.Contains(name))) Fail("a dance picked at random should be one that stays on the spot: " + string.Join(", ", seen));
                settings.SetMoveEnabled("twirl", false);
                seen.Clear();
                for (int i = 0; i < 80; i++)
                {
                    b.Alert(ReminderBook.AlertDance);
                    seen.Add(b.CurrentMoveName ?? "");
                }
                if (seen.Contains("Twirl") || seen.Count < 4) Fail("a dance picked at random should not be one that is switched off");
                // One dance by name is done whether it is switched on or not, and wherever it goes.
                if (b.Alert("twirl") != "dance" || b.CurrentMoveName != "Twirl" || b.Alert("MOONWALK") != "dance" || b.CurrentMoveName != "Moonwalk")
                    Fail("a dance chosen by name was not danced: " + b.CurrentMoveName);
                settings.SetMoveEnabled("twirl", true);
                // With nothing to dance on the spot, a hop.
                foreach (var move in Moves.All.Where(m => !m.Travels)) settings.SetMoveEnabled(move.Id, false);
                b.StopDance();
                if (b.Alert(ReminderBook.AlertDance) != "hop" || b.IsDancing) Fail("with every dance on the spot switched off, the mate should hop");
                foreach (var move in Moves.All) settings.SetMoveEnabled(move.Id, true);
                // What this character cannot do: a hop.
                if (b.Alert("nobody/dance_of_theirs") != "hop" || b.IsDancing || b.IsActing) Fail("another character's own dance should be a hop");
                if (app.Library.BuiltIn.ActionClips.Count == 0 && (b.Alert(ReminderBook.AlertAction) != "hop" || b.IsActing)) Fail("a character with no actions should hop");
                // In the hand or in the air it only hops, and stays there.
                b.BeginDrag();
                if (b.Alert(ReminderBook.AlertDance) != "hop" || b.Alert("twirl") != "hop" || b.State != MateState.Drag) Fail("a mate in the hand should only hop");
                b.EndDrag();
                b.Place(800, 300);
                b.Drop();
                if (b.State != MateState.Fall || b.Alert(ReminderBook.AlertDance) != "hop" || b.Alert(ReminderBook.AlertAction) != "hop" || b.State != MateState.Fall)
                    Fail("a mate in the air should only hop");

                // A character with dances and actions of its own does those too.
                string? id = packs.FirstOrDefault(p => app.Library.Load(p).ActionClips.Count > 0);
                string own = "no installed character has an action, so those were not tried";
                if (id != null)
                {
                    var character = app.Library.Load(id);
                    var actor = Of(character);
                    var action = character.ActionClips[0];
                    if (actor.Alert(ReminderBook.AlertAction) != "action" || !actor.IsActing) Fail($"{character.DisplayName} has actions, and did none");
                    actor.Sit();
                    if (actor.Alert(actor.KeyOf(action).ToUpperInvariant()) != "action" || actor.CurrentActionName != action.Name) Fail($"{character.DisplayName}'s {action.Name} was chosen by name, and not done");
                    var onlooker = Of(app.Library.BuiltIn);
                    if (onlooker.Alert(actor.KeyOf(action)) != "hop" || onlooker.IsActing) Fail("another character's action should be a hop");
                    foreach (var one in character.ActionClips) settings.SetMoveEnabled(actor.KeyOf(one), false);
                    actor.Sit();
                    if (actor.Alert(ReminderBook.AlertAction) != "hop" || actor.IsActing) Fail("with every action switched off, the mate should hop");
                    if (actor.Alert(actor.KeyOf(action)) != "action") Fail("an action chosen by name should be done though it is switched off");
                    foreach (var one in character.ActionClips) settings.SetMoveEnabled(actor.KeyOf(one), true);
                    own = $"{character.DisplayName} does its {action.Name}";
                    if (actor.AllMoves().FirstOrDefault(m => m.Clip != null) is { } dance)
                    {
                        if (actor.Alert(actor.KeyOf(dance)) != "dance" || actor.CurrentMoveName != dance.Name) Fail($"{character.DisplayName}'s own {dance.Name} was chosen by name, and not danced");
                        own += $" and its own {dance.Name}";
                    }
                }
                Note($"to catch the eye a mate hops, dances on the spot ({seen.Count} of the dances seen) or does one dance by name; in the hand or in the air it only hops; {own}");
            }),
            new(0.6576, "a reminder is due", () =>
            {
                var keeper = app.Reminders ?? throw new InvalidOperationException("Reminders: there is no keeper of them");
                if (!keeper.IsOn || keeper.Showing != null || keeper.Note != null || keeper.Book.Persist || keeper.Book.Reminders.Count > 0 || keeper.Book.Calendars.Count > 0)
                    RemindersFail("a test run should start with reminders on, none to say, and a book that is never saved");
                keeper.Opener = linksOpened.Add;
                // (A timer of one minute, started a minute ago: up now.)
                var made = keeper.Book.AddTimer("Smoke reminder", 1, false, keeper.Book.Now() - 60, "https://example.com/smoke");
                if (made.Problem != "") RemindersFail("a timer could not be made: " + made.Problem);
                keeper.Tick();
                if (keeper.Showing is not { Title: "Smoke reminder", Kind: "timer" } || keeper.Note == null || keeper.Holder != First() || keeper.Waiting != 1)
                    RemindersFail("a timer that is up did not open a note above the first mate");
                // It is heard, too: once, the chime, at the volume a new copy of the program has.
                if (app.Settings is not { Sounds: true, SoundVolume: 70, ReminderSound: "chime" }) RemindersFail("a test run should start with reminder sounds on, at 70, with the chime");
                if (app.SoundPlayer is not { Played: 1, Started: true } || keeper.SoundTimes != 1 || soundsPlayed.Count != 1 || !PlayedLast("chime"))
                    RemindersFail($"a note that opens should play the chime, once (played: {app.SoundPlayer.Played})");
            }),
            new(0.658, "the reminder's note", () =>
            {
                var keeper = app.Reminders!;
                var note = keeper.Note!;
                var mate = First();
                // On top, never taking the keyboard, out of the taskbar; and it says what it is about.
                if (!note.Topmost || note.ShowActivated || note.ShowInTaskbar || note.IsActive) RemindersFail("the note should be on top, and never take the keyboard");
                // In front of the mate that holds it: the mate's window reaches up past the note, and takes clicks there while the mate dances.
                if (!ReferenceEquals(note.Owner, mate)) RemindersFail("the note should belong to the window of the mate that holds it, which keeps it in front of that window");
                if (note.TitleLine.Text != "Smoke reminder" || note.NameLine.Text != $"{mate.Character.DisplayName} reminds you" || note.WhenLine.Text != "Your timer is up"
                    || !note.OpenButton.IsVisible || note.SnoozeButton.Content as string != "In 10 min" || note.MoreLine.IsVisible)
                    RemindersFail($"the note does not say what it is about: \"{note.NameLine.Text}\", \"{note.TitleLine.Text}\", \"{note.WhenLine.Text}\"");
                // Clear of the mate, and whole on the screen the mate is on.
                var size = note.SizeOnScreen;
                var at = new PixelRect(note.Position, size);
                var body = mate.BodyOnScreen;
                var screen = mate.ScreenArea;
                Note($"the note is at {note.Position}, {size.Width}x{size.Height}; the mate's body is {body}; the screen's work area is {screen}");
                if (size.Width < 200 || size.Height < 60) RemindersFail("the note has not been laid out");
                if (at.Intersects(body)) RemindersFail("the note covers the mate that holds it");
                // Nor the part of the mate's window that takes clicks while it rests, which reaches above its head (further, the bigger the mate).
                var solid = mate.SolidOnScreen;
                if (!solid.Contains(body.TopLeft) || solid.Y >= body.Y) RemindersFail($"the part of a resting mate that takes clicks ({solid}) should hold its body ({body}) and reach above it");
                if (at.Intersects(solid)) RemindersFail($"the note ({at}) lies over the part of the mate that takes clicks ({solid}): its buttons could not be clicked there");
                if (at.X < screen.X - 2 || at.Y < screen.Y - 2 || at.Right > screen.Right + 2 || at.Bottom > screen.Bottom + 2) RemindersFail("the note is not whole on the screen");
                // A reminder that was given no colour has a gold note.
                if (note.Colour != "" || EdgeOf(note) != "#ffd166") RemindersFail($"the note of a reminder with no colour of its own should be gold: \"{note.Colour}\", {EdgeOf(note)}");
                note.Snapshot(Path.Combine(outDir, "4-reminder-note.png"));
                // Every mate's menu starts with the same answers.
                app.Mates[1].RefreshMenu();
                var answers = app.Mates[1].ContextMenu!.Items.OfType<MenuItem>().Take(3).Select(item => item.Header as string).ToList();
                if (!answers.SequenceEqual(["Done: Smoke reminder", "Open the link", "Remind me again in 10 min"]))
                    RemindersFail("the mates' menu does not start with the answers to the note: " + string.Join(", ", answers));
                var entries = app.Mates[1].ContextMenu!.Items.OfType<MenuItem>().ToList();
                if (entries.FirstOrDefault(item => item.Header as string == "Reminders") is not { IsChecked: true } || !entries.Any(item => item.Header as string == "Reminders and calendar..."))
                    RemindersFail("the mates' menu has no switch for reminders, or no way to the Reminders window");
                if (entries.FirstOrDefault(item => item.Header as string == "Reminder sounds") is not { IsChecked: true, ToggleType: MenuItemToggleType.CheckBox })
                    RemindersFail("the mates' menu has no switch for the reminders' sounds");

                // "In 10 min": the note goes away, and the timer counts ten minutes from now.
                Press(note.SnoozeButton);
                if (keeper.Showing != null || keeper.Note != null || keeper.Book.Reminders is not [{ Title: "Smoke reminder" } snoozed]
                    || Math.Abs(snoozed.Due - (ReminderBook.UtcNow() + 600)) > 5 || keeper.Book.Due(keeper.Book.Now()).Count > 0)
                    RemindersFail("pressing \"In 10 min\" did not put the note away for ten minutes");
                if (app.SoundPlayer is not { Started: false, Stopped: 1 } || keeper.SoundTimes != 0) RemindersFail("answering a note should stop its sound");
                app.Mates[1].RefreshMenu();
                if (app.Mates[1].ContextMenu!.Items.OfType<MenuItem>().First().Header as string == "Done: Smoke reminder")
                    RemindersFail("the mates' menu still offers answers with no note up");
                // Ten minutes later it is back; "Open the link" opens it, and the reminder is done.
                keeper.Tick(keeper.Book.Now() + 10 * 60 + 1);
                if (keeper.Showing is not { Title: "Smoke reminder" } || keeper.Note is not { } again || again == note) RemindersFail("ten minutes later the note did not come back");
                Press(keeper.Note!.OpenButton);
                if (keeper.Showing != null || !linksOpened.SequenceEqual(["https://example.com/smoke"]) || keeper.Book.Reminders.Count > 0)
                    RemindersFail("pressing \"Open the link\" did not open it and finish the reminder");
                // Nothing but a web address is ever opened.
                foreach (string unsafeLink in new[] { "file:///etc/passwd", "javascript:alert(1)", "C:\\Windows\\System32\\calc.exe", "https://example.com/a b", "", "example.com" })
                    if (keeper.OpenLink(unsafeLink)) RemindersFail($"\"{unsafeLink}\" was taken for a link to open");
                if (linksOpened.Count != 1) RemindersFail("something that is no web address was opened");

                // "Turn reminders off" on the note switches every reminder off at once...
                keeper.Book.AddTimer("Another", 1, false, keeper.Book.Now() - 60);
                keeper.Book.AddDate("And one more", keeper.Book.Now() + 1, "none", keeper.Book.Now());
                keeper.Tick(keeper.Book.Now() + 2);
                if (keeper.Showing is not { Title: "Another" } || keeper.Note is not { MoreLine.IsVisible: true, OpenButton.IsVisible: false } || keeper.Waiting != 2)
                    RemindersFail("the next reminder did not open a note of its own, saying one more is waiting");
                Press(keeper.Note!.OffButton);
                if (app.Settings.Reminders || keeper.IsOn || keeper.Showing != null || keeper.Note != null) RemindersFail("pressing \"Turn reminders off\" did not switch them off");
                keeper.Tick(keeper.Book.Now() + 2);
                if (keeper.Showing != null || keeper.Waiting != 0) RemindersFail("a reminder was said while reminders are off");
                // ...and switched on again (as the menu does), what was not answered is said, one after the other.
                app.SetReminders(true);
                keeper.Tick(keeper.Book.Now() + 2);
                if (!app.Settings.Reminders || keeper.Showing is not { Title: "Another" }) RemindersFail("switched on again, what was not answered was not said");
                keeper.Answer("done", keeper.Book.Now() + 2);
                if (keeper.Showing is not { Title: "And one more", Kind: "date" } || keeper.Book.Reminders.Count != 1) RemindersFail("the one that was waiting did not follow");
                // A reminder that is removed while its note is up takes the note with it.
                keeper.Book.Remove(keeper.Showing!.Id);
                keeper.Tick();
                if (keeper.Showing != null || keeper.Note != null || keeper.Book.Reminders.Count > 0) RemindersFail("the note of a reminder that was removed stayed up");
                Note("a timer that is up opens a note above the mate; \"In 10 min\", \"Open the link\", \"Done\" and \"Turn reminders off\" each do what they say");
            }, WaitingFor: () => app.Reminders?.Note is { IsVisible: true, Bounds.Width: > 0 } && ++looksAtNote > 4 ? null : "the reminder's note did not open"),
            // Which mate holds up the note, and what it does to catch the eye: the user's
            // choice (the Reminders window's "Who tells you").
            new(0.6582, "who tells you", () =>
            {
                var keeper = app.Reminders!;
                var book = keeper.Book;
                var first = First();
                var other = app.Mates.FirstOrDefault(mate => !Same(mate.Character.Id, first.Character.Id));
                if (book is not { Teller: "", Alert: ReminderBook.AlertHop } || keeper.Teller() != first)
                    RemindersFail("to begin with, the first mate out should hold the notes, with a hop");
                // What there is to choose from: the first mate out and each character that is
                // out; a hop, a dance, and what that mate has of its own.
                var ids = new List<string> { "" };
                foreach (var mate in app.Mates)
                    if (!ids.Any(id => Same(id, mate.Character.Id))) ids.Add(mate.Character.Id);
                var who = keeper.TellerChoices();
                if (!who.Select(choice => choice.Id).SequenceEqual(ids) || who[0].Name != "The first mate out" || who[1].Name != first.Character.DisplayName)
                    RemindersFail("the mates to choose from should be the first one out, and each character that is out: " + string.Join(", ", who.Select(choice => choice.Name)));
                List<string> KeysOf(MateWindow mate)
                {
                    var keys = new List<string> { ReminderBook.AlertHop, ReminderBook.AlertDance };
                    if (mate.Brain.AllActions().Count > 0) keys.Add(ReminderBook.AlertAction);
                    keys.AddRange(mate.Brain.AllActions().Select(mate.Brain.KeyOf));
                    keys.AddRange(mate.Brain.AllMoves().Select(mate.Brain.KeyOf));
                    return keys;
                }
                var what = keeper.AlertChoices();
                if (!what.Select(choice => choice.Key).SequenceEqual(KeysOf(first)) || what[0].Name != "A little hop" || what[1].Name != "A dance, picked at random"
                    || !what.Contains(("twirl", "Dance: Twirl")))
                    RemindersFail("what a mate can do should be a hop, a dance, and each dance and action it has: " + string.Join(", ", what.Select(choice => choice.Name)));

                // A reminder: the first mate holds it up, with a hop.
                string timer = book.AddTimer("Who tells", 1, false, book.Now() - 60).Id;
                long at = book.Now() + 2;
                keeper.Tick(at);
                if (keeper.Holder != first || keeper.LastAlert != "hop" || keeper.Note is not { } firstNote || keeper.Showing is not { Title: "Who tells" })
                    RemindersFail("the first mate out did not hold up the note with a hop");
                string told = first.Character.DisplayName;
                if (other != null)
                {
                    // Another mate is chosen: the note goes over to it, and what it can do is its own.
                    book.SetOptions(teller: other.Character.Id.ToUpperInvariant());
                    book.Save();
                    keeper.Tick(at);
                    if (keeper.Teller() != other || keeper.Holder != other || keeper.Note is not { } moved || moved == firstNote || keeper.Showing is not { Title: "Who tells" }
                        || moved.NameLine.Text != $"{other.Character.DisplayName} reminds you")
                        RemindersFail("choosing another mate did not give it the note");
                    if (!keeper.AlertChoices().Select(choice => choice.Key).SequenceEqual(KeysOf(other))) RemindersFail("what the mate that was chosen can do should be listed");
                    told += $", then {other.Character.DisplayName}";
                }
                // A character that is not out: the first mate holds the note meanwhile, and the choice is kept.
                book.SetOptions(teller: "nobody-by-this-name");
                book.Save();
                keeper.Tick(at);
                if (keeper.Teller() != first || keeper.Holder != first || keeper.TellerChoices()[^1] != ("nobody-by-this-name", "nobody-by-this-name (not out just now)")
                    || keeper.TellerChoices().Count != ids.Count + 1 || book.Teller != "nobody-by-this-name")
                    RemindersFail("with the mate that was chosen not out, the first mate should hold the note");
                // Left unanswered with a hop chosen, the mate hops again every few minutes, and not before.
                book.SetOptions(teller: "");
                book.Save();
                keeper.Tick(at);
                var held = keeper.Note;
                // (The mate's own time stands still while this step runs: it is moved on by hand,
                // with nothing it might start by itself meanwhile.)
                bool actsByItself = app.Settings.AutoActions;
                app.Settings.AutoActions = false;
                void Later(double seconds)
                {
                    for (double left = seconds; left > 0; left -= 0.1) first.Brain.Update(0.1);
                }
                Later(2);
                int asked = keeper.TimesAsked;
                keeper.Tick(at + ReminderKeeper.NudgeSeconds - 1);
                if (keeper.Repeats || keeper.TimesAsked != asked || keeper.LastAlert != "hop" || keeper.Note != held)
                    RemindersFail("with a hop chosen, the mate should leave it at that until the note has been up a while");
                keeper.Tick(at + ReminderKeeper.NudgeSeconds + 1);
                if (keeper.TimesAsked != asked + 1 || keeper.LastAlert != "hop" || !first.Brain.CatchingTheEye || keeper.Note != held)
                    RemindersFail("left unanswered for a few minutes, the mate did not hop again");
                // A dance is chosen: the mate dances once its hop is over, and again as soon as each
                // dance is done, until the note is answered. It is not asked again while it dances.
                at += ReminderKeeper.NudgeSeconds + 1;
                book.SetOptions(alert: ReminderBook.AlertDance);
                book.Save();
                asked = keeper.TimesAsked;
                keeper.Tick(at + 1);
                if (!keeper.Repeats || keeper.TimesAsked != asked || first.Brain.IsDancing) RemindersFail("the mate should finish its hop before it starts the dance that was chosen");
                Later(2);
                keeper.Tick(at + 2);
                if (keeper.TimesAsked != asked + 1 || keeper.LastAlert != "dance" || !first.Brain.IsDancing || keeper.Note != held || keeper.Holder != first)
                    RemindersFail($"with a dance chosen, the mate did not dance to catch the eye ({keeper.LastAlert}, {first.Brain.State})");
                keeper.Tick(at + 3);
                keeper.Tick(at + 4);
                if (keeper.TimesAsked != asked + 1 || !first.Brain.IsDancing) RemindersFail("the mate should not be asked again while it is still dancing");
                for (int round = 2; round <= 4; round++)
                {
                    first.Brain.StopDance();        // (its dance is over)
                    if (first.Brain.CatchingTheEye) RemindersFail("a mate whose dance is over should be free for the next");
                    keeper.Tick(at + 3 + round);
                    if (keeper.TimesAsked != asked + round || keeper.LastAlert != "dance" || !first.Brain.IsDancing || keeper.Note != held)
                        RemindersFail($"the mate did not dance again when its dance was over, with the note still unanswered (round {round}: {keeper.LastAlert}, {first.Brain.State})");
                }
                // What it cannot do is a hop, and is still listed as what was chosen. It is then hopped
                // every few minutes, like the hop that is chosen: not once a second.
                first.Brain.StopDance();
                book.SetOptions(alert: "nobody/dance_of_theirs");
                if (keeper.ShowAlert() != "hop" || keeper.AlertChoices()[^1] != ("nobody/dance_of_theirs", "Another mate's own (a hop instead)")) RemindersFail("another mate's own dance should be a hop");
                Later(2);
                asked = keeper.TimesAsked;
                keeper.Tick(at + 10);
                if (keeper.TimesAsked != asked + 1 || keeper.LastAlert != "hop" || keeper.Repeats) RemindersFail("a mate that cannot do what was chosen should hop, and not be asked over and over");
                Later(2);
                keeper.Tick(at + 12);
                keeper.Tick(at + 10 + ReminderKeeper.NudgeSeconds - 1);
                if (keeper.TimesAsked != asked + 1) RemindersFail("a mate that can only hop should hop again every few minutes, and not before");
                keeper.Tick(at + 10 + ReminderKeeper.NudgeSeconds + 1);
                if (keeper.TimesAsked != asked + 2 || keeper.Note != held) RemindersFail("a mate that can only hop did not hop again after a few minutes");
                app.Settings.AutoActions = actsByItself;
                first.Brain.StopDance();
                book.SetOptions(teller: "", alert: "");
                book.Remove(timer);
                keeper.Tick();
                if (keeper.Showing != null || keeper.Note != null || book is not { Teller: "", Alert: ReminderBook.AlertHop }) RemindersFail("the note stayed up, or the choices did not go back");
                Note($"the note is held by the mate that is chosen ({told}), and by the first mate while that one is not out; unanswered, the mate dances the dance that was chosen again and again (4 times here), and with a hop chosen, or a dance it cannot do, hops every {ReminderKeeper.NudgeSeconds / 60} minutes");
            }, WaitingFor: () => app.Mates.Select(NotOnTheFloor).FirstOrDefault(where => where != null) is { } where ? "a mate is not on the floor: " + where : null),
            // What is heard, and in which colour: a reminder's own sound and colour, the sound
            // again every few minutes, the switch, the volume, and the user's own sounds.
            new(0.65825, "a coloured reminder is due", () =>
            {
                var keeper = app.Reminders!;
                var book = keeper.Book;
                if (keeper.Showing != null || book.Reminders.Count > 0 || book.Calendars.Count > 0 || app.SoundPlayer.Started) RemindersFail("the steps before this one left something behind");
                int played = app.SoundPlayer.Played;
                soundAt = book.Now();
                var made = book.AddTimer("Teal, with an alarm", 1, false, soundAt - 60, "", "alarm", "teal");
                keeper.Tick(soundAt);
                if (made.Problem != "" || keeper.Showing is not { Title: "Teal, with an alarm" } || keeper.Note is not { Colour: "teal" } note || EdgeOf(note) != "#3fd6c8")
                    RemindersFail($"a reminder that was made teal did not open a teal note: {(keeper.Note is { } shown ? EdgeOf(shown) : "no note")}");
                if (app.SoundPlayer.Played != played + 1 || keeper.SoundTimes != 1 || !PlayedLast("alarm") || !app.SoundPlayer.Started)
                    RemindersFail("a reminder that was given the alarm did not play it when its note opened");
            }, WaitingFor: () => app.Mates.Select(NotOnTheFloor).FirstOrDefault(where => where != null) is { } where ? "a mate is not on the floor: " + where : null),
            new(0.6583, "reminder sounds and colours", () =>
            {
                var keeper = app.Reminders!;
                var book = keeper.Book;
                var player = app.SoundPlayer;
                var first = First();
                var note = keeper.Note!;
                long nudge = ReminderKeeper.NudgeSeconds, at = soundAt;
                string timer = keeper.Showing!.Id;
                note.Snapshot(Path.Combine(outDir, "4-reminder-note-teal.png"));

                // Left unanswered, the note is heard again every few minutes: five times in all, and then no more.
                int played = player.Played, asked = keeper.TimesAsked;
                keeper.Tick(at + nudge - 1);
                if (player.Played != played || keeper.SoundTimes != 1) RemindersFail("the sound should not come again before the note has been up a few minutes");
                keeper.Tick(at + nudge);
                if (player.Played != played + 1 || keeper.SoundTimes != 2 || !PlayedLast("alarm")) RemindersFail("left unanswered for a few minutes, the note was not heard again");
                keeper.Tick(at + nudge + 1);
                keeper.Tick(at + nudge + 60);
                if (player.Played != played + 1) RemindersFail("the sound came again too soon");
                // (Its sound and its colour are the reminder's as they are now: changed on the Reminders window, the same note takes them.)
                book.SetLook(timer, "pink", "eating");
                keeper.Tick(at + 2 * nudge);
                if (player.Played != played + 2 || !PlayedLast("eating") || keeper.Note != note || note.Colour != "pink" || EdgeOf(note) != "#ff8fc7")
                    RemindersFail($"a note should take its reminder's new sound and colour while it is up ({note.Colour}, {EdgeOf(note)})");
                // (Any colour at all: the edge is in the colour itself, and the words in it too, made lighter where it is too dark to read.)
                book.SetLook(timer, colour: "#3A0050");
                keeper.Tick(at + 2 * nudge);
                if (note.Colour != "#3a0050" || note.Edge is not ISolidColorBrush { Color: var darkEdge } || darkEdge != Color.Parse("#3a0050")
                    || note.NameLine.Foreground is not ISolidColorBrush { Color: var darkWords } || Luma(darkWords) < ReminderColours.LegibleLuma - 1 || Luma(darkEdge) > 60)
                    RemindersFail($"a note in a dark colour of the user's own should have its edge in that colour and its words lightened ({note.Colour}, {note.Edge}, {note.NameLine.Foreground})");
                note.Snapshot(Path.Combine(outDir, "4-reminder-note-own-colour.png"));
                book.SetLook(timer, colour: "#7FE0FF");
                keeper.Tick(at + 2 * nudge);
                if (note.Colour != "#7fe0ff" || EdgeOf(note) != "#7fe0ff") RemindersFail($"a note in a light colour of the user's own should be in that colour, words and all ({note.Colour}, {EdgeOf(note)})");
                book.SetLook(timer, colour: "pink");
                keeper.Tick(at + 2 * nudge);
                if (player.Played != played + 2 || note.Colour != "pink" || EdgeOf(note) != "#ff8fc7") RemindersFail("changing a note's colour should not play its sound again");
                // (Handed to another mate, it is the same note still: not heard afresh, and its count goes on.)
                if (app.Mates.FirstOrDefault(mate => !Same(mate.Character.Id, first.Character.Id)) is { } other)
                {
                    book.SetOptions(teller: other.Character.Id);
                    book.Save();
                    keeper.Tick(at + 2 * nudge + 1);
                    if (keeper.Holder != other || keeper.Note is not { Colour: "pink" } moved || moved == note || player.Played != played + 2 || keeper.SoundTimes != 3 || !player.Started)
                        RemindersFail("a note that moves to another mate should not be heard afresh");
                    book.SetOptions(teller: "");
                    book.Save();
                    keeper.Tick(at + 2 * nudge + 2);
                    if (keeper.Holder != first || player.Played != played + 2 || keeper.SoundTimes != 3) RemindersFail("a note that moves back should not be heard afresh either");
                }
                keeper.Tick(at + 3 * nudge);
                keeper.Tick(at + 4 * nudge);
                if (player.Played != played + 4 || keeper.SoundTimes != ReminderKeeper.MostSounds) RemindersFail($"the note should have been heard {ReminderKeeper.MostSounds} times by now, not {player.Played - played + 1}");
                int hops = keeper.TimesAsked;
                keeper.Tick(at + 5 * nudge);
                keeper.Tick(at + 9 * nudge);
                if (player.Played != played + 4 || keeper.SoundTimes != ReminderKeeper.MostSounds || keeper.Showing?.Id != timer)
                    RemindersFail($"a note is heard {ReminderKeeper.MostSounds} times at most, however long it is left");
                if (keeper.TimesAsked <= hops || keeper.TimesAsked <= asked) RemindersFail("the mate should go on hopping when the sound has had its turns");
                // Answered, its sound stops.
                int stopped = player.Stopped;
                keeper.Answer("done", at + 9 * nudge);
                if (player.Started || player.Stopped != stopped + 1 || keeper.Showing != null || keeper.SoundTimes != 0 || book.Reminders.Count > 0) RemindersFail("answering the note did not stop its sound");

                // Switched off, nothing is heard; the notes come all the same.
                long now = at + 10 * nudge;
                played = player.Played;
                app.SetSounds(false);
                string quiet = book.AddTimer("Quiet", 1, false, now - 60).Id;
                keeper.Tick(now);
                if (app.Settings.Sounds || keeper.Showing?.Id != quiet || keeper.Note is not { Colour: "" } gold || EdgeOf(gold) != "#ffd166" || player.Played != played || player.Started)
                    RemindersFail("with reminder sounds switched off, a note should open and nothing be heard");
                keeper.Tick(now + nudge);
                if (player.Played != played) RemindersFail("with reminder sounds switched off, nothing should be heard later either");
                // ("Play" tries a sound out all the same.)
                if (app.PlaySound("eating") != "" || player.Played != played || app.PlaySound("eating", preview: true) != "eating" || player.Played != played + 1 || !PlayedLast("eating"))
                    RemindersFail("trying a sound out should work while reminder sounds are switched off, and nothing else should");
                // Switched on again, the note that is still up is heard when its turn comes.
                app.SetSounds(true);
                played = player.Played;
                keeper.Tick(now + nudge + 1);
                if (player.Played != played) RemindersFail("switching sounds on should not play one there and then");
                keeper.Tick(now + 2 * nudge);
                if (!app.Settings.Sounds || player.Played != played + 1 || !PlayedLast("chime")) RemindersFail("switched on again, the note that was waiting was not heard at its next turn");
                // Switching them off stops one that is playing.
                app.SetSounds(false);
                if (player.Started) RemindersFail("switching reminder sounds off should stop the one that is playing");
                app.SetSounds(true);
                keeper.Answer("done", now + 2 * nudge);

                // The volume: at nothing, nothing is played; otherwise the file that is played is that much quieter.
                now += 3 * nudge;
                played = player.Played;
                app.SetSoundVolume(0);
                book.AddTimer("Silent", 1, false, now - 60);
                keeper.Tick(now);
                if (app.Settings.SoundVolume != 0 || keeper.Showing is not { Title: "Silent" } || player.Played != played || player.Started) RemindersFail("with the volume at nothing, nothing should be played");
                app.SetSoundVolume(40);
                keeper.Tick(now + nudge);
                if (player.Played != played + 1 || !PlayedLast("chime", 40) || PlayedLast("chime")) RemindersFail("the sound was not played at the volume that was chosen");
                app.SetSoundVolume(700);
                if (app.Settings.SoundVolume != 100) RemindersFail("the volume should stay between 0 and 100");
                app.SetSoundVolume(70);
                keeper.Answer("done", now + nudge);

                // "No sound" for one reminder, and as the usual sound.
                now += 2 * nudge;
                played = player.Played;
                book.AddTimer("Hush", 1, false, now - 60, "", "none");
                keeper.Tick(now);
                if (keeper.Showing is not { Title: "Hush" } || player.Played != played) RemindersFail("a reminder whose sound is \"none\" should be silent");
                keeper.Answer("done", now);
                app.SetUsualSound("none");
                book.AddTimer("Usual", 1, false, now - 60);
                book.AddTimer("Its own", 1, false, now - 59, "", "sleeping");
                keeper.Tick(now + 1);
                if (app.Settings.ReminderSound != "none" || keeper.Showing is not { Title: "Usual" } || player.Played != played) RemindersFail("with no usual sound, a reminder without one of its own should be silent");
                keeper.Answer("done", now + 1);
                if (keeper.Showing is not { Title: "Its own" } || player.Played != played + 1 || !PlayedLast("sleeping")) RemindersFail("with no usual sound, a reminder with a sound of its own should still play it");
                keeper.Answer("done", now + 1);
                app.SetUsualSound("not a sound");
                if (app.Settings.ReminderSound != "none") RemindersFail("what is no sound should not become the usual one");
                app.SetUsualSound("alarm");

                // One of the user's own sounds; and what plays when its file has gone.
                now += 2 * nudge;
                played = player.Played;
                string gongFile = Path.Combine(outDir, "Gong.wav");
                byte[] gong = ReminderChecks.MakeWav(ReminderChecks.Tone(4000, 2), 22050, 2, 24);
                File.WriteAllBytes(gongFile, gong);
                if (app.SoundLibrary.Add(gongFile) != ("", "file:Gong.wav") || !File.Exists(Path.Combine(outDir, "sounds", "Gong.wav"))) RemindersFail("a sound of the user's own could not be added");
                string own = book.AddTimer("With a gong", 1, false, now - 60, "", "file:Gong.wav", "orange").Id;
                keeper.Tick(now);
                if (keeper.Note is not { Colour: "orange" } || player.Played != played + 1 || !soundsPlayed[^1].AsSpan().SequenceEqual(WavSound.Read(gong)!.Write(70)))
                    RemindersFail("a reminder that was given one of the user's own sounds did not play it");
                if (!app.SoundLibrary.Remove("Gong.wav")) RemindersFail("the user's own sound could not be removed");
                keeper.Tick(now + nudge);
                if (book.Find(own)?.Sound != "file:Gong.wav" || player.Played != played + 2 || !PlayedLast("alarm")) RemindersFail("a reminder whose sound has gone should play the usual one");
                app.Settings.ReminderSound = "file:Gong.wav";
                keeper.Tick(now + 2 * nudge);
                if (player.Played != played + 3 || !PlayedLast("chime")) RemindersFail("with the usual sound gone too, a reminder should play the chime");
                app.SetUsualSound("chime");

                // A calendar's colour and sound are those of all its events. (Its events are twenty years on.)
                string calendar = book.AddCalendar(ReminderChecks.CalendarFile.Replace(":2026", ":2046").Replace(":2027", ":2047"), "Work", false, "", book.Now()).Id;
                book.Remove(own);
                book.SetLook(calendar, "blue", "sleeping");
                var soon = book.Occurrences(IcsReader.At(2046, 12, 1), IcsReader.At(2047, 1, 1)).First(one => one.Kind == "event" && !one.AllDay);
                played = player.Played;
                keeper.Tick(soon.Due + 1);
                if (keeper.Showing?.Id != calendar || keeper.Note is not { Colour: "blue" } blue || EdgeOf(blue) != "#6ea8ff" || player.Played != played + 1 || !PlayedLast("sleeping"))
                    RemindersFail("an event of a calendar that was made blue, with the lullaby, did not open a blue note and play it");
                book.RemoveCalendar(calendar);
                keeper.Tick(soon.Due + 2);
                if (keeper.Showing != null || keeper.Note != null || player.Started || book.Calendars.Count > 0 || book.Reminders.Count > 0)
                    RemindersFail("the note of a calendar that was removed stayed up, or went on being heard");
                keeper.Tick();
                if (app.Settings is not { Sounds: true, SoundVolume: 70, ReminderSound: "chime" } || app.SoundLibrary.OwnFiles().Count > 0) RemindersFail("the sounds were not put back as they were");
                Note($"a note has its reminder's or its calendar's colour, and plays its sound when it opens and every {nudge / 60} minutes after, {ReminderKeeper.MostSounds} times at most; " +
                     "nothing is heard with sounds switched off, the volume at nothing or \"no sound\"; a sound that has gone is the usual one, then the chime " +
                     $"({soundsPlayed.Count} sounds would have been played so far, none was heard)");
            }, WaitingFor: () => app.Reminders?.Note is { IsVisible: true, Bounds.Width: > 0 } && ++looksAtColour > 4 ? null : "the coloured reminder's note did not open"),
            new(0.65835, "sounds quiet again", () =>
            {
                if (app.Reminders is not { Showing: null, Note: null, SoundTimes: 0 } || app.SoundPlayer.Started || Directory.Exists(app.SoundPlayer.Folder) && Directory.GetFiles(app.SoundPlayer.Folder).Length > 0)
                    RemindersFail("a note or a sound was left behind");
            }, WaitingFor: () => app.Mates.Select(NotOnTheFloor).FirstOrDefault(where => where != null) is { } where ? "a mate is not on the floor: " + where : null),
            // The Reminders window, opened as the menu's "Reminders and calendar..." opens it.
            new(0.6584, "reminders window", () =>
            {
                var keeper = app.Reminders!;
                var book = keeper.Book;
                var window = app.OpenReminders() ?? throw new InvalidOperationException("Reminders: the window did not open");
                if (app.OpenReminders() != window) RemindersFail("asking for the window again should bring the same one to the front");
                long today = IcsReader.DayOf(book.Now());

                // A calendar file is pulled in. (Its events are moved twenty years on, so that
                // none of them comes due while this runs.)
                string calendarText = ReminderChecks.CalendarFile.Replace(":2026", ":2046").Replace(":2027", ":2047");
                string calendarFile = Path.Combine(outDir, "smoke-calendar.ics");
                File.WriteAllText(calendarFile, calendarText);
                window.AddFiles([calendarFile]);
                if (book.Calendars is not [{ Name: "Work, mostly", FromWeb: false, On: true, Content.Events.Count: 9 } fromFile] || fromFile.Source != Path.GetFullPath(calendarFile)
                    || !window.CalendarStatus.StartsWith("The calendar was read. Events: 9.", StringComparison.Ordinal) || !window.CalendarStatus.Contains("Mars/Olympus"))
                    RemindersFail("a calendar file was not added: " + window.CalendarStatus);
                window.AddFiles([Path.Combine(outDir, "no-such-calendar.ics")]);
                if (book.Calendars.Count != 1 || !window.CalendarStatus.Contains("could not be read")) RemindersFail("a file that is not there should be refused: " + window.CalendarStatus);
                File.WriteAllText(Path.Combine(outDir, "not-a-calendar.ics"), "Dear diary");
                window.AddFiles([Path.Combine(outDir, "not-a-calendar.ics")]);
                if (book.Calendars.Count != 1 || !window.CalendarStatus.Contains("not a calendar file")) RemindersFail("a file that is no calendar should be refused: " + window.CalendarStatus);
                // Its events are in the calendar: Christmas Eve 2046 has the holiday on it, and so have the two days after.
                window.ShowMonth(2046, 12);
                long eve = IcsReader.DayNumber(2046, 12, 24);
                if (window.MonthLabel.Text != "December 2046" || window.DayButtons.Count != 42 || window.DayButtons.Select(button => button.Tag).OfType<long>().ToList() is not { Count: 42 } shown
                    || shown[0] != IcsReader.DayNumber(2046, 11, 26) || shown[41] != shown[0] + 41 || !HasDot(window, eve) || !HasDot(window, eve + 2) || HasDot(window, eve + 3))
                    RemindersFail("the month does not show December 2046 with the holiday on it");
                window.SelectDay(eve);
                if (window.Listed is not [{ Title: "Holiday", AllDay: true }] || window.SelectedDay != eve) RemindersFail("clicking a day does not list what is on it");
                if (!window.ComingHeading.StartsWith("Mon 24 December")) RemindersFail("the heading over a clicked day should be the day alone: " + window.ComingHeading);
                window.SelectDay(today);
                if (window.ComingHeading != "Today") RemindersFail("the heading over today should be \"Today\": " + window.ComingHeading);
                window.SelectDay(eve);
                // And one from a web address, which calendar apps write as webcal://.
                keeper.Fetcher = address => Task.FromResult(address == "https://example.com/team.ics" ? ("", calendarText.Replace("Work\\, mostly", "Team")) : ("not_fetched", ""));
                window.AddressBox.Text = " webcal://example.com/team.ics ";
                var fetched = window.AddFromAddress();
                if (!fetched.IsCompletedSuccessfully || fetched.Result != "" || book.Calendars is not [_, { Name: "Team", FromWeb: true, Source: "https://example.com/team.ics", Content.Events.Count: 9 }]
                    || window.AddressBox.Text != "")
                    RemindersFail("a calendar was not added from a web address: " + window.CalendarStatus);
                window.AddressBox.Text = "https://example.com/gone.ics";
                if (window.AddFromAddress() is not { IsCompletedSuccessfully: true, Result: "not_fetched" } || book.Calendars.Count != 2) RemindersFail("an address that gives nothing should be refused");
                window.AddressBox.Text = "my calendar";
                if (window.AddFromAddress() is not { IsCompletedSuccessfully: true, Result: "bad_address" }) RemindersFail("what is no web address should be refused");
                window.AddressBox.Text = "";
                book.SetCalendarOn(book.Calendars[1].Id, false, book.Now());
                window.Refresh();
                if (window.Listed.Count != 1) RemindersFail("a calendar that is switched off still shows its events");

                // The form: a timer that goes round, and a date that repeats; and what it refuses.
                window.TitleBox.Text = "Stretch";
                window.KindBox.SelectedIndex = 1;
                window.MinutesBox.Value = 45;
                if (window.AddFromForm() != "" || book.Reminders is not [{ Title: "Stretch", IsTimer: true, Again: true, Minutes: 45, On: true }] || window.TitleBox.Text != "")
                    RemindersFail("the form did not make a timer: " + window.FormStatus);
                if (window.AddFromForm() != "no_title") RemindersFail("a reminder with no name should be refused");
                window.TitleBox.Text = "Read";
                window.LinkBox.Text = "not a link";
                if (window.AddFromForm() != "bad_link") RemindersFail("a link that is no web address should be refused");
                window.LinkBox.Text = "";
                window.MinutesBox.Value = null;
                if (window.AddFromForm() != "bad_minutes" || book.Reminders.Count != 1) RemindersFail("a timer with no minutes should be refused");
                window.MinutesBox.Value = 25;
                window.KindBox.SelectedIndex = 2;
                window.SelectDay(today - 1);
                window.RepeatBox.SelectedIndex = 0;
                if (window.AddFromForm() != "in_the_past" || book.Reminders.Count != 1) RemindersFail("a date that has gone by should be refused");
                window.SelectDay(today + 1);
                window.TitleBox.Text = "Weekly review";
                window.HourBox.SelectedIndex = 9;
                window.MinuteBox.SelectedIndex = 30;
                window.RepeatBox.SelectedIndex = Array.IndexOf(ReminderBook.Repeats, "weekly");
                window.LinkBox.Text = "https://example.com/review";
                if (window.AddFromForm() != "" || book.Reminders is not [_, { Title: "Weekly review", IsTimer: false, Repeat: "weekly", Link: "https://example.com/review" } review]
                    || review.At != (today + 1) * IcsReader.Day + 9 * 3600 + 30 * 60 || window.FormDay != today + 1)
                    RemindersFail("the form did not make a date on the day that was clicked: " + window.FormStatus);
                window.Refresh();
                // (Late in the evening the timer, 45 minutes from now, is on that day too.)
                if (window.Listed.Where(one => one.Kind != "timer").ToList() is not [{ Title: "Weekly review", Kind: "date", Repeats: true }]
                    || window.Listed.Count > 2) RemindersFail("the new date is not listed on its day");

                // The options are the book's, and the calendar's weeks start on the day chosen.
                window.WeekBox.SelectedIndex = 0;
                window.LeadBox.SelectedIndex = Array.IndexOf(ReminderBook.Leads, 15);
                window.SnoozeBox.SelectedIndex = Array.IndexOf(ReminderBook.Snoozes, 5);
                window.AllDayBox.SelectedIndex = 7;
                if (book is not { WeekStart: 0, Lead: 15, SnoozeMinutes: 5, AllDayAt: 7 * 60 }) RemindersFail("choosing an option did not change it");
                window.ShowMonth(2027, 2);
                if (window.MonthLabel.Text != "February 2027" || window.DayButtons[0].Tag is not long first || first != IcsReader.DayNumber(2027, 1, 31) || window.ShownMonth != 2)
                    RemindersFail("with weeks starting on Sunday, February 2027 should start on Sunday 31 January");
                window.WeekBox.SelectedIndex = 1;
                window.Refresh();
                if (window.DayButtons[0].Tag is not long monday || monday != IcsReader.DayNumber(2027, 2, 1)) RemindersFail("with weeks starting on Monday, February 2027 should start on Monday 1 February");
                window.ShowToday();
                if (window.SelectedDay != null || window.FormDay != today || window.MonthLabel.Text != ReminderWords.Month(window.ShownYear, window.ShownMonth)
                    || IcsReader.DateOfDay(today) is var (year, month, _) && (year != window.ShownYear || month != window.ShownMonth))
                    RemindersFail("\"Today\" did not go back to this month");

                // Who tells you: the lists are the keeper's, and what is chosen from them is the book's.
                var holder = First();
                if (!window.TellerIds.SequenceEqual(keeper.TellerChoices().Select(choice => choice.Id)) || window.TellerBox.ItemCount != window.TellerIds.Count
                    || window.TellerBox.SelectedIndex != 0 || window.TellerBox.Items[0] as string != "The first mate out"
                    || !window.AlertKeys.SequenceEqual(keeper.AlertChoices().Select(choice => choice.Key)) || window.AlertBox.ItemCount != window.AlertKeys.Count
                    || window.AlertBox.SelectedIndex != 0 || window.AlertBox.Items[0] as string != "A little hop")
                    RemindersFail("the window should list the mates and what they can do, with the first mate out and a hop chosen");
                window.TellerBox.SelectedIndex = 1;
                if (!Same(book.Teller, holder.Character.Id) || keeper.Teller() != holder) RemindersFail("choosing a mate did not change who holds the notes");
                window.AlertBox.SelectedIndex = window.AlertKeys.IndexOf("twirl");
                if (book.Alert != "twirl") RemindersFail("choosing what the mate does did not change it");
                // "Show me": the mate does it there and then, and the window says who did.
                if (window.ShowAlert() != "dance" || holder.Brain.CurrentMoveName != "Twirl" || window.AlertStatus != $"{holder.Character.DisplayName} shows you.")
                    RemindersFail($"\"Show me\" did not have the mate do what was chosen: {window.AlertStatus} ({holder.Brain.State})");
                holder.Brain.StopDance();
                book.SetOptions(alert: "nobody/dance_of_theirs");
                window.Refresh();
                if (window.AlertBox.SelectedIndex != window.AlertKeys.Count - 1 || window.AlertBox.Items[^1] as string != "Another mate's own (a hop instead)"
                    || window.ShowAlert() != "hop" || !window.AlertStatus.Contains("hops instead"))
                    RemindersFail("what the mate cannot do should be listed as a hop, and be one: " + window.AlertStatus);
                window.AlertBox.SelectedIndex = 0;
                window.TellerBox.SelectedIndex = 0;
                window.Refresh();
                if (book is not { Teller: "", Alert: ReminderBook.AlertHop } || window.AlertBox.ItemCount != window.AlertKeys.Count || window.AlertKeys.Contains("nobody/dance_of_theirs"))
                    RemindersFail("choosing the first mate out and a hop again did not put them back");
                if (window.AlertStatus != "") RemindersFail("what \"Show me\" said should go when something else is chosen: " + window.AlertStatus);

                // Sounds and colours. The form gives a new reminder a sound (which "Play" tries out) and a colour.
                string[] soundKeys = ["", "none", "chime", "alarm", "eating", "sleeping"], colourKeys = ["", "red", "orange", "green", "teal", "blue", "purple", "pink"];
                var palette = window.FormColours;
                if (!window.SoundKeys.SequenceEqual(soundKeys) || window.SoundBox.ItemCount != 6 || window.SoundBox.SelectedIndex != 0 || window.SoundBox.Items[0] as string != "The usual sound"
                    || !palette.Swatches.Keys.SequenceEqual(colourKeys) || palette.Swatches.Values.Any(swatch => !swatch.IsVisible || swatch.Content is not Ellipse) || palette.Colour != ""
                    || window.FormColour != "" || !palette.IsRinged("") || colourKeys.Skip(1).Any(palette.IsRinged) || palette.OwnSwatch.IsVisible || palette.Own != ""
                    || palette.PickButton.Content as string != "Custom colour..." || !window.GetLogicalDescendants().Contains(palette))
                    RemindersFail("the form should offer the usual sound, none and the four sounds that come with the program, and a round button for each of the eight colours with \"Custom colour...\" after them, with the usual sound and gold chosen");
                window.KindBox.SelectedIndex = 0;
                window.TitleBox.Text = "Lunch";
                window.MinutesBox.Value = 30;
                window.SoundBox.SelectedIndex = window.SoundKeys.IndexOf("eating");
                Press(palette.Swatches["green"]);
                if (window.FormColour != "green" || !palette.IsRinged("green") || palette.IsRinged("")) RemindersFail("pressing a colour's round button on the form did not choose it");
                int tried = app.SoundPlayer.Played;
                Press(window.SoundPlayButton);
                if (app.SoundPlayer.Played != tried + 1 || !PlayedLast("eating") || window.FormStatus != "Playing: Eating.") RemindersFail("the form's \"Play\" did not try the sound out: " + window.FormStatus);
                if (window.AddFromForm() != "" || book.Reminders is not [_, _, { Title: "Lunch", IsTimer: true, Sound: "eating", Colour: "green" } lunch]
                    || window.SoundBox.SelectedIndex != 0 || window.FormColour != "" || !palette.IsRinged("") || palette.IsRinged("green"))
                    RemindersFail("the form did not make a green reminder that plays \"Eating\", or did not go back to the usual sound and gold: " + window.FormStatus);
                window.Refresh();
                // Each reminder and each calendar starts with a round button in its colour, whose menu changes the colour and the sound.
                if (window.LookButtons.Count != book.Reminders.Count + book.Calendars.Count || !window.LookButtons.TryGetValue(lunch.Id, out var look)
                    || look.Content is not Ellipse { Tag: "green" } || look.Flyout is not MenuFlyout lookMenu
                    || !window.OwnList.GetLogicalDescendants().Contains(look) || !window.CalendarList.GetLogicalDescendants().Contains(window.LookButtons[book.Calendars[0].Id]))
                    RemindersFail("each reminder and each calendar should have a round button in its colour, with a menu");
                var colourEntries = lookMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Header as string == "Colour")?.Items.OfType<MenuItem>().ToList() ?? [];
                var soundEntries = lookMenu.Items.OfType<MenuItem>().FirstOrDefault(item => item.Header as string == "Sound")?.Items.OfType<MenuItem>().ToList() ?? [];
                if (!colourEntries.Select(item => item.Tag as string).SequenceEqual([.. colourKeys, RemindersWindow.PickTag]) || colourEntries[^1].Header as string != "Custom colour..."
                    || colourEntries.Where(item => item.IsChecked).Select(item => item.Tag as string).ToList() is not ["green"]
                    || !soundEntries.Select(item => item.Tag as string).SequenceEqual(soundKeys) || soundEntries.Where(item => item.IsChecked).Select(item => item.Tag as string).ToList() is not ["eating"]
                    || soundEntries[0].Header as string != "The usual sound" || lookMenu.Items.OfType<MenuItem>().LastOrDefault() is not { Header: "Play the sound" } playEntry)
                    RemindersFail("the round button's menu should list the colours (and \"Custom colour...\") and the sounds, with the reminder's own ticked, and \"Play the sound\"");
                tried = app.SoundPlayer.Played;
                Choose(playEntry);
                if (app.SoundPlayer.Played != tried + 1 || !PlayedLast("eating") || window.SoundStatus != "Playing: Eating.") RemindersFail("the menu's \"Play the sound\" did not play the reminder's sound");
                Choose(colourEntries[colourKeys.IndexOf("purple")]);
                Choose(soundEntries[soundKeys.IndexOf("alarm")]);
                if (book.Find(lunch.Id) is not { Colour: "purple", Sound: "alarm" }) RemindersFail("choosing a colour and a sound from the round button's menu did not change the reminder");
                // (A calendar's, and the weekly date's, as the menu does it.)
                if (!window.SetLook(book.Calendars[0].Id, "blue", "sleeping") || book.Calendars[0] is not { Colour: "blue", Sound: "sleeping" } || !window.SetLook(review.Id, colour: "teal")
                    || window.SetLook(review.Id, colour: "ultraviolet") || review.Colour != "teal")
                    RemindersFail("a calendar and a date could not be given a colour and a sound");
                window.Refresh();
                if (window.LookButtons[lunch.Id].Content is not Ellipse { Tag: "purple" } || window.LookButtons[book.Calendars[0].Id].Content is not Ellipse { Tag: "blue" }
                    || window.LookButtons[review.Id].Content is not Ellipse { Tag: "teal" } || window.LookButtons[book.Reminders[0].Id].Content is not Ellipse { Tag: "" })
                    RemindersFail("the round buttons do not show the colours that were chosen");
                // What is coming up has a dot in the colour of its reminder or its calendar.
                var dots = window.ComingList.Children.Select(row => row.GetLogicalDescendants().OfType<Ellipse>().FirstOrDefault()?.Tag as string).ToList();
                if (window.Listed.Count < 3 || !dots.SequenceEqual(window.Listed.Select(book.ColourOf)) || !dots.Contains("purple") || !dots.Contains("teal") || !dots.Contains(""))
                    RemindersFail("what is coming up should have a dot in each reminder's colour: " + string.Join(", ", dots));
                window.ShowMonth(2046, 12);
                window.SelectDay(eve);
                // (On Christmas Eve 2046: the holiday of the calendar, and, when that is the weekday for it, the weekly date.)
                dots = window.ComingList.Children.Select(row => row.GetLogicalDescendants().OfType<Ellipse>().FirstOrDefault()?.Tag as string).ToList();
                int holiday = window.Listed.FindIndex(one => one.Title == "Holiday");
                if (holiday < 0 || !dots.SequenceEqual(window.Listed.Select(book.ColourOf)) || dots[holiday] != "blue")
                    RemindersFail("an event of a calendar should have a dot in the calendar's colour: " + string.Join(", ", dots));
                window.ShowToday();

                // Any colour at all. "Custom colour..." opens the colour picker; here an answer is given in its place.
                var asked = new List<string>();
                string? answer = "#12ABEF";
                window.AskColour = start =>
                {
                    asked.Add(start);
                    return Task.FromResult<string?>(answer);
                };
                Press(palette.PickButton);
                if (asked is not [""] || window.FormColour != "#12abef" || palette.Colour != "#12abef" || palette.Own != "#12abef" || !palette.OwnSwatch.IsVisible
                    || palette.OwnSwatch.Content is not Ellipse { Tag: "#12abef" } || !palette.IsRinged("#12abef") || palette.IsRinged(""))
                    RemindersFail($"\"Custom colour...\" on the form should take the colour picked, and show a round button for it ({window.FormColour})");
                Press(palette.Swatches["red"]);
                if (window.FormColour != "red" || !palette.IsRinged("red") || palette.IsRinged("#12abef") || !palette.OwnSwatch.IsVisible)
                    RemindersFail("one of the eight chosen after a colour of the user's own should leave their own on offer");
                Press(palette.OwnSwatch);
                if (window.FormColour != "#12abef" || !palette.IsRinged("#12abef") || palette.IsRinged("red")) RemindersFail("the round button of the user's own colour did not choose it again");
                answer = null;
                Press(palette.PickButton);
                if (asked is not ["", "#12abef"] || window.FormColour != "#12abef") RemindersFail("leaving the colour picker without a colour should change nothing, and it should start on the colour in use");
                window.KindBox.SelectedIndex = 0;
                window.TitleBox.Text = "Any colour";
                window.MinutesBox.Value = 20;
                if (window.AddFromForm() != "" || book.Reminders[^1] is not { Title: "Any colour", Colour: "#12abef", Sound: "" } any || window.FormColour != "" || !palette.IsRinged(""))
                {
                    RemindersFail("the form did not make a reminder in a colour of the user's own, or did not go back to gold: " + window.FormStatus);
                    return;
                }
                window.Refresh();
                if (window.LookButtons[any.Id] is not { Content: Ellipse { Tag: "#12abef" }, Flyout: MenuFlyout anyMenu })
                {
                    RemindersFail("a reminder in a colour of the user's own should have a round button in that colour");
                    return;
                }
                var anyColours = anyMenu.Items.OfType<MenuItem>().First(item => item.Header as string == "Colour").Items.OfType<MenuItem>().ToList();
                if (!anyColours.Select(item => item.Tag as string).SequenceEqual([.. colourKeys, "#12abef", RemindersWindow.PickTag])
                    || anyColours.Where(item => item.IsChecked).Select(item => item.Tag as string).ToList() is not ["#12abef"])
                    RemindersFail("the menu of a reminder in a colour of the user's own should list that colour after the eight, ticked");
                answer = "#3A0050";
                Choose(anyColours[^1]);
                if (asked[^1] != "#12abef" || book.Find(any.Id)!.Colour != "#3a0050") RemindersFail("\"Custom colour...\" in a row's menu should give the reminder the colour picked: " + book.Find(any.Id)!.Colour);
                answer = null;
                if (window.PickLook(any.Id).Result != null || book.Find(any.Id)!.Colour != "#3a0050") RemindersFail("leaving the colour picker without a colour should leave the reminder as it is");
                answer = "#3a0050";
                if (window.PickLook(any.Id).Result != "#3a0050" || asked[^1] != "#3a0050") RemindersFail("picking the colour a reminder already has is still an answer");
                answer = "not a colour";
                if (window.PickLook(any.Id).Result != null || window.PickLook("r999").Result != null || book.Find(any.Id)!.Colour != "#3a0050") RemindersFail("what is no colour should change nothing");
                // (A calendar can have one too, and its events' dots are in it.)
                answer = "#00C2A8";
                if (window.PickLook(book.Calendars[0].Id).Result != "#00c2a8" || book.Calendars[0].Colour != "#00c2a8") RemindersFail("a calendar could not be given a colour of the user's own");
                window.Refresh();
                if (window.LookButtons[any.Id].Content is not Ellipse { Tag: "#3a0050" } || window.LookButtons[book.Calendars[0].Id].Content is not Ellipse { Tag: "#00c2a8" }
                    || !window.ComingList.Children.Select(row => row.GetLogicalDescendants().OfType<Ellipse>().FirstOrDefault()?.Tag as string).Contains("#3a0050"))
                    RemindersFail("the round buttons and the dots do not show the colours that were picked");
                window.SetLook(book.Calendars[0].Id, colour: "blue");
                book.Remove(any.Id);
                window.AskColour = start => ColourDialog.Ask(window, start);

                // The colour picker itself: opened here on teal, and looked at in the next step, once it has laid itself out.
                colourPicker = new ColourDialog("teal");
                colourPicker.Show(window);
                if (colourPicker.Colour != "#3fd6c8" || colourPicker.Result != null || colourPicker.Title != "Choose a colour" || colourPicker.View.IsAlphaEnabled || colourPicker.View.IsAlphaVisible)
                    RemindersFail("the colour picker should start on the colour in use, with nothing see-through about it: " + colourPicker.Colour);

                // (The reminder made here goes again: the next step counts what is left. The date stays teal, and the calendar blue.)
                book.Remove(lunch.Id);
                window.Refresh();
                if (window.LookButtons.ContainsKey(lunch.Id) || window.LookButtons.Count != 4) RemindersFail("a reminder that was removed still has its round button");
            }, WaitingFor: () => NotOnTheFloor(First()) is { } where ? "the first mate is not on the floor: " + where : null),
            // A moment later, once the window has laid itself out: what it is showing.
            new(0.6588, "reminders window shown", () =>
            {
                var keeper = app.Reminders!;
                var book = keeper.Book;
                var window = app.RemindersWindow!;
                // (As it stands on the screen, before anything here touches it.)
                window.Snapshot(Path.Combine(outDir, "5-reminders.png"));

                // The colour picker that the step before opened: Avalonia's own, with a sample of a note under it.
                if (colourPicker is not { IsVisible: true, Bounds: { Width: > 200, Height: > 200 } } picker)
                {
                    RemindersFail("the colour picker did not open");
                    return;
                }
                var spectrum = picker.View.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ColorSpectrum>().FirstOrDefault();
                if (spectrum is not { IsVisible: true, Bounds: { Width: > 100, Height: > 100 } } || picker.View.GetVisualDescendants().OfType<TabItem>().Count() != 3
                    || !picker.View.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ColorSlider>().Any(slider => slider.IsVisible))
                    RemindersFail("the colour picker has nothing to pick a colour with (a spectrum, a slider, and its three pages): its look was not found");
                if (picker.Sample.BorderBrush is not ISolidColorBrush { Color: var tealEdge } || tealEdge != Color.Parse("#3fd6c8") || picker.SampleLine.Foreground is not ISolidColorBrush { Color: var tealWords }
                    || tealWords != tealEdge || picker.HexLine.Text != "#3fd6c8")
                    RemindersFail("the colour picker's sample should be in the colour it is on: " + picker.HexLine.Text);
                ReminderLook.Snapshot(picker, Path.Combine(outDir, "5-colour-picker.png"));
                // (A colour with something see-through about it is taken as the colour alone.)
                picker.View.Color = Color.FromArgb(40, 0x3a, 0x00, 0x50);
                if (picker.Colour != "#3a0050" || picker.View.Color.A != 255 || picker.Sample.BorderBrush is not ISolidColorBrush { Color: var plumEdge } || plumEdge != Color.Parse("#3a0050")
                    || picker.SampleLine.Foreground is not ISolidColorBrush { Color: var plumWords } || Luma(plumWords) < ReminderColours.LegibleLuma - 1
                    || picker.HexLine.Text?.StartsWith("#3a0050 (the words on a note are made lighter", StringComparison.Ordinal) != true)
                    RemindersFail($"the colour picker's sample should follow the colour, with the words of a dark one lightened ({picker.Colour}, {picker.HexLine.Text})");
                Press(picker.UseButton);
                if (picker.Result != "#3a0050" || picker.IsVisible) RemindersFail("\"Use this colour\" should answer with the colour and close the colour picker");
                var unused = new ColourDialog("#12ABEF");
                unused.Show(window);
                bool began = unused.Colour == "#12abef";
                Press(unused.CancelButton);
                if (!began || unused.Result != null || unused.IsVisible) RemindersFail("Cancel should close the colour picker with no colour");
                colourPicker = null;
                window.Refresh();
                // Coming up: the timer, in 45 minutes, and the weekly date, tomorrow at 09:30 and the
                // four weeks after it that fall within the thirty days.
                if (window.Listed.Select(one => one.Title).ToList() is not ["Stretch", "Weekly review", "Weekly review", "Weekly review", "Weekly review", "Weekly review"]
                    || window.Listed[5].Start - window.Listed[1].Start != 28 * IcsReader.Day || window.ComingList.Children.Count != 6 || window.OwnList.Children.Count != 2
                    || window.CalendarList.Children.Count != 2 || window.MasterSwitch.IsChecked != true)
                    RemindersFail("the window does not show what is coming up, the two reminders and the two calendars: " + string.Join(", ", window.Listed.Select(one => one.Title)));
                long tomorrow = IcsReader.DayOf(book.Now()) + 1;
                if (!HasDot(window, tomorrow) || !HasDot(window, IcsReader.DayOf(book.WallOf(book.Reminders[0].Due)))) RemindersFail("the days with something on them have no dot");
                // Its switch is the same switch as the menu's and the Settings window's.
                window.MasterSwitch.IsChecked = false;
                if (app.Settings.Reminders || keeper.IsOn) RemindersFail("the window's switch did not switch reminders off");
                window.MasterSwitch.IsChecked = true;
                if (!app.Settings.Reminders) RemindersFail("the window's switch did not switch reminders on again");
                // Each reminder and each calendar has a switch and a Remove button of its own.
                var rows = window.OwnList.GetLogicalDescendants().OfType<ToggleSwitch>().ToList();
                if (rows.Count != 2 || rows[0].IsChecked != true) RemindersFail("each reminder should have a switch");
                rows[0].IsChecked = false;
                if (book.Reminders[0].On || book.Upcoming(book.Now()).Any(one => one.Title == "Stretch")) RemindersFail("a reminder's switch did not switch it off");
                foreach (var remove in window.OwnList.GetLogicalDescendants().OfType<Button>().Where(button => button.Content as string == "Remove").ToList()) Press(remove);
                foreach (var remove in window.CalendarList.GetLogicalDescendants().OfType<Button>().Where(button => button.Content as string == "Remove").ToList()) Press(remove);
                if (book.Reminders.Count > 0 || book.Calendars.Count > 0 || book.Snoozed.Count > 0 || book.Occurrences(0, IcsReader.At(2100, 1, 1)).Count > 0)
                    RemindersFail("the Remove buttons did not remove everything");
                Note($"the Reminders window ({window.Bounds.Width:0}x{window.Bounds.Height:0}) takes calendar files and web addresses, shows the month and what is coming up, and makes timers and dates");
                keeper.Fetcher = null;
                keeper.Opener = null;
                book.SetOptions(lead: 10, allDayAt: 9 * 60, snooze: 10, weekStart: 1, teller: "", alert: "");
                // (Further down the page, with "When to say it" and "Who tells you" on it.)
                window.Refresh();
                var scroller = window.GetLogicalDescendants().OfType<ScrollViewer>().First();
                scroller.ScrollToEnd();
                window.UpdateLayout();
                // (The Sounds card is the foot of the page: up a little from there, to where "When to say it" starts.)
                if (scroller.Content is Control cards && window.LeadBox.TranslatePoint(default, cards) is { } lead)
                    scroller.Offset = new Vector(0, Math.Clamp(lead.Y - 60, 0, scroller.Offset.Y));
                window.UpdateLayout();
                window.Snapshot(Path.Combine(outDir, "6-reminders-who-tells-you.png"));

                // The Sounds card: the switch, how loud, the usual sound, and the user's own sounds.
                var player = app.SoundPlayer;
                if (window.SoundSwitch.IsChecked != true || window.VolumeBox.ItemCount != 11 || window.VolumeBox.SelectedIndex != 7 || window.VolumeBox.Items[0] as string != "Off"
                    || window.VolumeBox.Items[7] as string != "70%" || !window.UsualKeys.SequenceEqual(["none", "chime", "alarm", "eating", "sleeping"]) || window.UsualBox.SelectedIndex != 1
                    || window.OwnSounds.Count != 0 || window.OwnSoundList.Children is not [TextBlock])
                    RemindersFail("the Sounds card should show sounds on, at 70%, with the chime, and no sounds of the user's own");
                int heard = player.Played;
                window.VolumeBox.SelectedIndex = 3;
                Press(window.UsualPlayButton);
                if (app.Settings.SoundVolume != 30 || player.Played != heard + 1 || !PlayedLast("chime", 30) || window.SoundStatus != "Playing: Chime.")
                    RemindersFail("choosing a volume did not change how loud a sound is played: " + window.SoundStatus);
                window.VolumeBox.SelectedIndex = 0;
                Press(window.UsualPlayButton);
                if (app.Settings.SoundVolume != 0 || player.Played != heard + 1 || !window.SoundStatus.Contains("volume is off")) RemindersFail("with the volume off, \"Play\" should say so and play nothing: " + window.SoundStatus);
                window.VolumeBox.SelectedIndex = 7;
                window.UsualBox.SelectedIndex = window.UsualKeys.IndexOf("alarm");
                Press(window.UsualPlayButton);
                if (app.Settings is not { SoundVolume: 70, ReminderSound: "alarm" } || !PlayedLast("alarm")) RemindersFail("choosing the usual sound did not change it");
                window.UsualBox.SelectedIndex = window.UsualKeys.IndexOf("none");
                heard = player.Played;
                Press(window.UsualPlayButton);
                if (app.Settings.ReminderSound != "none" || player.Played != heard || !window.SoundStatus.Contains("No sound is chosen")) RemindersFail("with no usual sound, \"Play\" should say so: " + window.SoundStatus);
                // The user's own sounds: a .wav file is taken, listed, can be chosen and played, and removed.
                string bellFile = Path.Combine(outDir, "Dinner bell.wav"), letterFile = Path.Combine(outDir, "not-a-sound.wav");
                byte[] bell = ReminderChecks.MakeWav(ReminderChecks.Tone(6000, 1), 44100, 1, 32, floating: true);
                File.WriteAllBytes(bellFile, bell);
                File.WriteAllText(letterFile, "Dear mate, this is not a sound.");
                var taken = window.AddSounds([bellFile, letterFile, Path.Combine(outDir, "nothing-here.wav")]);
                if (taken is not ["file:Dinner bell.wav"] || window.OwnSounds is not ["Dinner bell.wav"] || window.OwnSoundList.Children.Count != 1 || !window.SoundStatus.Contains("Added: Dinner bell.")
                    || !window.SoundStatus.Contains("not-a-sound.wav: That is not a WAV file") || !window.SoundStatus.Contains("nothing-here.wav: The file could not be read")
                    || window.UsualKeys[^1] != "file:Dinner bell.wav" || window.SoundKeys[^1] != "file:Dinner bell.wav" || window.UsualBox.Items[^1] as string != "Dinner bell"
                    || !File.Exists(Path.Combine(outDir, "sounds", "Dinner bell.wav")) || File.Exists(Path.Combine(outDir, "sounds", "not-a-sound.wav")))
                    RemindersFail("a .wav file should be taken as a sound of the user's own, and what is none refused: " + window.SoundStatus);
                window.UsualBox.SelectedIndex = window.UsualKeys.Count - 1;
                heard = player.Played;
                Press(window.UsualPlayButton);
                if (app.Settings.ReminderSound != "file:Dinner bell.wav" || player.Played != heard + 1 || !soundsPlayed[^1].AsSpan().SequenceEqual(WavSound.Read(bell)!.Write(70))
                    || window.SoundStatus != "Playing: Dinner bell.")
                    RemindersFail("one of the user's own sounds could not be chosen as the usual sound and played: " + window.SoundStatus);
                var ownButtons = window.OwnSoundList.GetLogicalDescendants().OfType<Button>().ToList();
                if (ownButtons.Select(button => button.Content as string).ToList() is not ["Play", "Remove"]) RemindersFail("each of the user's sounds should have \"Play\" and \"Remove\"");
                Press(ownButtons[0]);
                if (player.Played != heard + 2) RemindersFail("the \"Play\" beside one of the user's sounds did not play it");
                // (The foot of the page again, now with the Sounds card filled in.)
                window.Refresh();
                window.GetLogicalDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
                window.UpdateLayout();
                window.Snapshot(Path.Combine(outDir, "7-reminders-sounds.png"));
                // Its switch is the same switch as the menu's and the Settings window's; "Play" works whatever it says.
                window.SoundSwitch.IsChecked = false;
                heard = player.Played;
                Press(window.UsualPlayButton);
                if (app.Settings.Sounds || player.Played != heard + 1 || window.SoundStatus != "Playing: Dinner bell.")
                    RemindersFail("the Sounds card's switch did not switch sounds off, or \"Play\" did not play with them off: " + window.SoundStatus);
                window.SoundSwitch.IsChecked = true;
                app.SetSounds(false);
                if (window.SoundSwitch.IsChecked != false) RemindersFail("the Sounds card's switch does not show what the menu's did");
                app.SetSounds(true);
                if (!app.Settings.Sounds || window.SoundSwitch.IsChecked != true) RemindersFail("the Sounds card's switch did not switch sounds on again");
                Press(ownButtons[1]);
                if (window.OwnSounds.Count != 0 || File.Exists(Path.Combine(outDir, "sounds", "Dinner bell.wav")) || !File.Exists(bellFile) || window.SoundStatus != "Removed: Dinner bell."
                    || window.UsualKeys[^1] != "file:Dinner bell.wav" || window.UsualBox.Items[^1] as string != "Dinner bell (gone: the chime instead)" || window.SoundKeys.Contains("file:Dinner bell.wav"))
                    RemindersFail("removing one of the user's sounds should take its file away, and show it as gone where it was chosen: " + window.SoundStatus);
                Press(window.UsualPlayButton);
                if (!PlayedLast("chime") || window.SoundStatus != "Playing: Chime.") RemindersFail("with the usual sound gone, the chime should play in its place");
                window.UsualBox.SelectedIndex = window.UsualKeys.IndexOf("chime");
                window.Refresh();
                if (app.Settings is not { Sounds: true, SoundVolume: 70, ReminderSound: "chime" } || !window.UsualKeys.SequenceEqual(["none", "chime", "alarm", "eating", "sleeping"]))
                    RemindersFail("the Sounds card did not go back to how it was");

                // Another folder: one of sounds the user already has. Its .wav files are the ones to choose from, and nothing in it is deleted or written over.
                string mine = Path.Combine(outDir, "my-sounds"), away = Path.Combine(outDir, "my-sounds-away");
                foreach (string old in new[] { mine, away })
                    if (Directory.Exists(old)) Directory.Delete(old, true);
                Directory.CreateDirectory(Path.Combine(mine, "deeper"));
                byte[] horn = ReminderChecks.MakeWav(ReminderChecks.Tone(3000, 1), 22050, 1, 16);
                File.WriteAllBytes(Path.Combine(mine, "Horn.wav"), horn);
                File.WriteAllBytes(Path.Combine(mine, "Dinner bell.wav"), horn);
                File.WriteAllBytes(Path.Combine(mine, "deeper", "Hidden.wav"), horn);
                File.WriteAllText(Path.Combine(mine, "notes.txt"), "not a sound");
                string where = window.SoundsFolderLine.Text ?? "";
                if (window.UsualFolderButton.IsVisible || where != "In the usual sounds folder: " + Path.Combine(outDir, "sounds") || window.ChooseFolderButton.Content as string != "Choose a folder..."
                    || window.ScanButton.Content as string != "Scan again" || !window.ChooseFolderButton.IsVisible || !window.ScanButton.IsVisible)
                    RemindersFail("the Sounds card should say where the sounds are, and offer another folder and another look: " + where);
                if (window.SetSoundsFolder(Path.Combine(outDir, "no-such-folder")) || app.Settings.SoundsFolder != null || app.SoundLibrary.Chosen != "" || !window.SoundStatus.StartsWith("There is no folder ", StringComparison.Ordinal))
                    RemindersFail("a folder that is not there should not be taken as the sounds folder: " + window.SoundStatus);
                if (!window.SetSoundsFolder(mine) || app.Settings.SoundsFolder != Path.GetFullPath(mine) || window.OwnSounds is not ["Dinner bell.wav", "Horn.wav"] || !window.UsualFolderButton.IsVisible
                    || window.SoundsFolderLine.Text != "In the folder you chose: " + Path.GetFullPath(mine) || !window.SoundStatus.EndsWith("Found 2 sounds.", StringComparison.Ordinal)
                    || !window.UsualKeys.SequenceEqual(["none", "chime", "alarm", "eating", "sleeping", "file:Dinner bell.wav", "file:Horn.wav"])
                    || window.OwnSoundList.GetLogicalDescendants().OfType<Button>().Select(button => button.Content as string).ToList() is not ["Play", "Play"])
                    RemindersFail("choosing a folder should list its .wav files (not those of the folders inside it), each with \"Play\" and no \"Remove\": " + window.SoundStatus);
                taken = window.AddSounds([bellFile]);
                if (taken.Count != 0 || !window.SoundStatus.Contains("There is already a sound of that name in the folder: it was left as it is.") || !File.ReadAllBytes(Path.Combine(mine, "Dinner bell.wav")).AsSpan().SequenceEqual(horn))
                    RemindersFail("a file in a folder the user chose should never be written over: " + window.SoundStatus);
                if (window.RemoveSound("Horn.wav") || !File.Exists(Path.Combine(mine, "Horn.wav")) || !window.SoundStatus.StartsWith("Nothing is deleted from a folder you chose", StringComparison.Ordinal))
                    RemindersFail("nothing should be deleted from a folder the user chose: " + window.SoundStatus);
                // (A sound put into the folder while the window is open is found by "Scan again".)
                File.WriteAllBytes(Path.Combine(mine, "Whistle.wav"), horn);
                Press(window.ScanButton);
                if (window.OwnSounds is not ["Dinner bell.wav", "Horn.wav", "Whistle.wav"] || window.SoundStatus != "Found 3 sounds." || window.SoundKeys[^1] != "file:Whistle.wav")
                    RemindersFail("\"Scan again\" should find a sound put into the folder since: " + window.SoundStatus);
                window.UsualBox.SelectedIndex = window.UsualKeys.IndexOf("file:Whistle.wav");
                heard = player.Played;
                Press(window.UsualPlayButton);
                if (app.Settings.ReminderSound != "file:Whistle.wav" || player.Played != heard + 1 || !soundsPlayed[^1].AsSpan().SequenceEqual(WavSound.Read(horn)!.Write(70)) || window.SoundStatus != "Playing: Whistle.")
                    RemindersFail("a sound of the folder the user chose could not be chosen as the usual sound and played: " + window.SoundStatus);
                window.Refresh();
                window.GetLogicalDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
                window.UpdateLayout();
                window.Snapshot(Path.Combine(outDir, "7-reminders-sounds-folder.png"));
                // (While the folder is not there, an unplugged drive say, the usual one stands in, and the card says so.)
                Directory.Move(mine, away);
                Press(window.ScanButton);
                Press(window.UsualPlayButton);
                if (window.SoundsFolderLine.Text?.StartsWith("The folder you chose is not there: " + Path.GetFullPath(mine), StringComparison.Ordinal) != true || window.OwnSounds.Count != 0
                    || !window.UsualFolderButton.IsVisible || app.Settings.SoundsFolder != Path.GetFullPath(mine) || !PlayedLast("chime") || window.UsualBox.Items[^1] as string != "Whistle (gone: the chime instead)")
                    RemindersFail("while the folder the user chose is not there, the card should say so and the usual folder stand in: " + window.SoundsFolderLine.Text);
                Directory.Move(away, mine);
                Press(window.ScanButton);
                if (window.OwnSounds.Count != 3 || window.SoundsFolderLine.Text != "In the folder you chose: " + Path.GetFullPath(mine)) RemindersFail("a chosen folder that is back should be used again");
                Press(window.UsualFolderButton);
                if (app.Settings.SoundsFolder != null || app.SoundLibrary.Chosen != "" || window.UsualFolderButton.IsVisible || window.OwnSounds.Count != 0
                    || !window.SoundStatus.StartsWith("Your sounds are in the usual folder again: ", StringComparison.Ordinal) || Directory.GetFiles(mine).Length != 4 || !File.Exists(Path.Combine(mine, "deeper", "Hidden.wav")))
                    RemindersFail("\"Use the usual folder\" should go back to it, and leave the chosen folder as it was: " + window.SoundStatus);
                window.UsualBox.SelectedIndex = window.UsualKeys.IndexOf("chime");
                window.Refresh();
                if (app.Settings is not { Sounds: true, SoundVolume: 70, ReminderSound: "chime", SoundsFolder: null } || !window.UsualKeys.SequenceEqual(["none", "chime", "alarm", "eating", "sleeping"]))
                    RemindersFail("the Sounds card did not go back to how it was after another folder was tried");

                // "Choose the sounds..." on the Settings window opens this window at its Sounds card, which is at the foot of a long page.
                var wholePage = window.GetLogicalDescendants().OfType<ScrollViewer>().First();
                wholePage.Offset = default;
                window.UpdateLayout();
                bool sameWindow = window.PageOffset == 0 && app.OpenReminderSounds() == window;
                window.UpdateLayout();
                double switchAt = window.SoundSwitch.TranslatePoint(default, wholePage)?.Y ?? -1;
                if (!sameWindow || window.PageOffset <= 0 || window.SoundsCardAt < window.PageOffset || switchAt < 0 || switchAt > wholePage.Bounds.Height - 30)
                    RemindersFail($"opening the window at its Sounds card should bring that card into view (the page is at {window.PageOffset:0}, the card at {window.SoundsCardAt:0}, its switch {switchAt:0} down the window)");
                player.Stop();
                Note("the Reminders window gives each reminder and calendar a colour (one of eight, or any colour from the colour picker) and a sound (in the form, and from the round button on its row), and its Sounds card switches sounds off, sets how loud, chooses the usual sound, takes the user's own .wav files, and can use a folder of sounds the user already has and look in it again");
                window.Close();
            }, WaitingFor: () => app.RemindersWindow is { IsVisible: true, Bounds.Width: > 0 } && ++looksAtReminders > 4 ? null : "the Reminders window did not open"),
            new(0.6592, "reminders closed", () =>
            {
                if (app.Reminders is not { Showing: null, Note: null, IsOn: true }) throw new InvalidOperationException("Reminders: something was left showing");
            }, WaitingFor: () => app.RemindersWindow == null ? null : "the Reminders window did not close"),
            new(0.66, "drag and throw", () =>
            {
                var b = First().Brain;
                b.BeginDrag();
                b.DragTo(b.FootX + 60, b.FootY - 220);
            }),
            new(0.70, "release", () =>
            {
                var b = First().Brain;
                if (b.State != MateState.Drag) throw new InvalidOperationException($"expected Drag, was {b.State}");
                Snap(First(), "4-carried");
                // And the second mate is well into its action: for Domo's Apple Tree, the tree is up.
                Snap(app.Mates[1], "4-action-on");
                b.EndDrag();
            }, WaitingFor: ClipNotInMemory),
            // The floor's height, in the real app: raised in the settings, the mate is
            // standing that much higher at once, window and all, and put back, it drops.
            new(0.76, "raise the floor", () =>
            {
                lowFloor = First().Brain.Floor;
                lowWindow = First().Position.Y;
                app.Settings.FloorHeight = 90;
            }, WaitingFor: () => NotOnTheFloor(First()) is { } where ? "the thrown mate did not land: " + where : null),
            new(0.80, "floor raised", () =>
            {
                var b = First().Brain;
                var area = MainScreen()!.WorkingArea;
                double rise = lowFloor - b.Floor, expected = app.Settings.FloorRise(ScreenUnits.PerDip(First()), area.Height, b.H);
                if (expected < 1 || Math.Abs(rise - expected) > 0.5)
                    throw new InvalidOperationException($"a floor height of 90 should raise the floor {expected:0.#}, and it rose {rise:0.#}");
                Note($"with a floor height of 90 the mate stands {rise:0} pixels higher, and its window moved up {lowWindow - First().Position.Y}");
                Snap(First(), "4-floor-raised");
                app.Settings.FloorHeight = 0;
            }, WaitingFor: () => First().Brain.Floor > lowFloor - 1 ? "the floor has not been raised"
                : NotOnTheFloor(First()) is { } where ? "the mate is not standing on the raised floor: " + where
                : Math.Abs(lowWindow - First().Position.Y - (lowFloor - First().Brain.Floor)) > 3 ? $"the mate's window moved up {lowWindow - First().Position.Y}, not {lowFloor - First().Brain.Floor:0}"
                : null),
            new(0.86, "sit, swap character", () =>
            {
                First().Brain.Sit();

                // Turn the second mate into a character neither mate has been yet, where there
                // is one, so that every kind that is installed gets loaded and drawn.
                var second = app.Mates[1];
                string id = packs.FirstOrDefault(p => !Same(p, First().Character.Id) && !Same(p, second.Character.Id))
                            ?? (second.Character.IsRigged ? packs.FirstOrDefault() : null)
                            ?? CharacterIds.BuiltIn;
                second.SetCharacter(id);
                app.ReloadCharacters();
                Note($"second mate is now '{second.Character.Id}' ({second.Character.DisplayName})");
                MustBe(second, id);
            }, WaitingFor: () => NotOnTheFloor(First()) is { } where ? "mate did not fall back to the floor: " + where : null),
            new(0.94, "remove mate", () =>
            {
                Snap(First(), "5-sitting");
                Snap(app.Mates[1], "5-swapped");
                var gone = app.Mates[1];
                app.RemoveMate(gone);
                if (app.Mates.Count != 1) throw new InvalidOperationException("second mate was not removed");
                if (app.Crowd.Mates.Count != 1 || gone.Brain.Crowd != null) throw new InvalidOperationException("the mate that was removed is still in the crowd");
            }),
            // Loading a pack decodes its idle clip and no more; the rest are gone through
            // behind the scenes. Every pack is loaded here, in case the reload above left
            // one out, and the run ends once all of them have been through that check: a
            // clip that cannot be decoded has to fail this test, whether or not a mate
            // happened to show it.
            new(0.96, "load every pack", () =>
            {
                foreach (string id in packs) app.Library.Load(id);
            }),
            new(0.97, "every clip", () =>
            {
                foreach (string id in packs)
                    if (app.Library.ErrorFor(id) is { } error)
                        throw new InvalidOperationException($"character '{id}' has a clip that cannot be read: {error}");
                Note($"every clip of {string.Join(", ", packs)} can be decoded");
            }, WaitingFor: () => app.Library.LoadedPacks.FirstOrDefault(p => !p.Checked) is { } pack
                ? $"the clips of '{pack.Id}' are still being checked" : null, WaitUpTo: EveryClipLimit),

            // Issue #61: asset packs in subfolders, installing them, and the searchable browser.
            new(0.975, "asset pack subfolders", () =>
            {
                string root = Path.Combine(outDir, "test-packs");
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                // A 4x4 picture, enough for a pack to be found, and to load.
                byte[] picture = Convert.FromBase64String(TinyPng);
                void MakePack(string folder, bool framesOnly = false)
                {
                    if (framesOnly)
                    {
                        Directory.CreateDirectory(Path.Combine(folder, "idle"));
                        File.WriteAllBytes(Path.Combine(folder, "idle", "001.png"), picture);
                        File.WriteAllBytes(Path.Combine(folder, "idle", "002.png"), picture);
                    }
                    else
                    {
                        Directory.CreateDirectory(folder);
                        File.WriteAllBytes(Path.Combine(folder, "idle.png"), picture);
                    }
                }

                string pokemon = Path.Combine(root, "pokemon");
                Directory.CreateDirectory(pokemon);
                File.WriteAllText(Path.Combine(pokemon, "pack.json"), "{ \"name\": \"Pokemon Pack\" }");
                for (int i = 0; i < 20; i++) MakePack(Path.Combine(pokemon, i == 0 ? "vulpix" : $"poke{i:00}"));
                string digimon = Path.Combine(root, "digimon");
                for (int i = 0; i < 20; i++) MakePack(Path.Combine(digimon, i == 0 ? "agumon" : $"digi{i:00}"));
                string misc = Path.Combine(root, "misc");
                Directory.CreateDirectory(misc);
                File.WriteAllText(Path.Combine(misc, "pack.json"), "{ \"name\": \"Misc Pack\" }");
                for (int i = 0; i < 14; i++) MakePack(Path.Combine(misc, $"odd{i:00}"));
                MakePack(Path.Combine(misc, "framesy"), framesOnly: true);

                string emptyA = Path.Combine(outDir, "scan-empty-a"), emptyB = Path.Combine(outDir, "scan-empty-b");
                Directory.CreateDirectory(emptyA);
                Directory.CreateDirectory(emptyB);
                var library = new CharacterLibrary { ExtraFolder = root, ChosenFolder = emptyA, ShippedFolder = emptyB };
                var loading = Stopwatch.StartNew();
                library.Scan();
                loading.Stop();

                string rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
                bool FromRoot(CharacterInfo c) => c.Folder != null && Path.GetFullPath(c.Folder).StartsWith(rootFull, StringComparison.Ordinal);
                var found = library.Available.Where(FromRoot).ToList();
                CharacterInfo Need(string id) => found.FirstOrDefault(c => Same(c.Id, id))
                    ?? throw new InvalidOperationException($"'{id}' was not found: {string.Join(", ", found.Select(c => c.Id))}");
                if (found.Count != 55)
                    throw new InvalidOperationException($"expected 55 characters in the asset packs, found {found.Count}: {string.Join(", ", found.Select(c => c.Id))}");
                if (Need("pokemon/vulpix") is not { Pack: "pokemon", PackName: "Pokemon Pack" })
                    throw new InvalidOperationException($"pokemon/vulpix is {Need("pokemon/vulpix").Pack} / {Need("pokemon/vulpix").PackName}");
                if (Need("digimon/agumon") is not { Pack: "digimon", PackName: "Digimon" })
                    throw new InvalidOperationException($"digimon/agumon is {Need("digimon/agumon").Pack} / {Need("digimon/agumon").PackName}");
                if (Need("misc/framesy") is not { Pack: "misc", PackName: "Misc Pack" })
                    throw new InvalidOperationException("the frames-only character was not found in its pack");
                if (found.Any(c => Same(c.Id, "pokemon") || Same(c.Id, "digimon") || Same(c.Id, "misc")))
                    throw new InvalidOperationException("an asset pack folder was taken for a character");
                if (loading.ElapsedMilliseconds > 3000)
                    throw new InvalidOperationException($"looking for 55 characters took {loading.ElapsedMilliseconds} ms");
                testCharacters = found;
                Note($"55 characters in 3 asset packs (one with a pack.json, one without, one with a frames-only character) were found in {loading.ElapsedMilliseconds} ms; no pack folder was taken for a character");
            }),
            new(0.977, "installing asset packs", () =>
            {
                string work = Path.Combine(outDir, "install");
                if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
                Directory.CreateDirectory(work);
                byte[] picture = Convert.FromBase64String(TinyPng);
                void MakePack(string folder)
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, "idle.png"), picture);
                }

                // A zip of one asset pack folder, holding two characters, installs as that pack.
                string source = Path.Combine(work, "zip-source");
                MakePack(Path.Combine(source, "pokemon", "vulpix"));
                MakePack(Path.Combine(source, "pokemon", "deerling"));
                File.WriteAllText(Path.Combine(source, "pokemon", "pack.json"), "{ \"name\": \"Pokemon Pack\" }");
                string zip = Path.Combine(work, "pokemon.zip");
                ZipFile.CreateFromDirectory(source, zip);
                string destination = Path.Combine(work, "installed");
                var installed = AssetPackInstaller.InstallFromZip(zip, destination);
                if (!installed.Success) throw new InvalidOperationException(installed.Error);
                if (!File.Exists(Path.Combine(destination, "pokemon", "vulpix", "idle.png")))
                    throw new InvalidOperationException("the pack's files are not in the characters folder after installing");
                if (!installed.Characters.Any(c => Same(c.Id, "pokemon/vulpix") && Same(c.Pack ?? "", "pokemon")))
                    throw new InvalidOperationException("the installed characters were not reported: " + string.Join(", ", installed.Characters.Select(c => c.Id)));

                // And the installed pack loads.
                string noneA = Path.Combine(work, "none-a"), noneB = Path.Combine(work, "none-b");
                Directory.CreateDirectory(noneA);
                Directory.CreateDirectory(noneB);
                var library = new CharacterLibrary { ExtraFolder = destination, ChosenFolder = noneA, ShippedFolder = noneB };
                library.Scan();
                var character = library.Load("pokemon/vulpix");
                if (library.ErrorFor("pokemon/vulpix") is { } error)
                    throw new InvalidOperationException("the installed character did not load: " + error);
                if (!Same(character.Id, "pokemon/vulpix"))
                    throw new InvalidOperationException($"the installed character is '{character.Id}'");

                // Several character folders loose at the top are kept together in a pack named after the zip.
                string multi = Path.Combine(work, "multi-source");
                MakePack(Path.Combine(multi, "alpha"));
                MakePack(Path.Combine(multi, "beta"));
                string multiZip = Path.Combine(work, "My Pack.zip");
                ZipFile.CreateFromDirectory(multi, multiZip);
                string grouped = Path.Combine(work, "grouped");
                var groupResult = AssetPackInstaller.InstallFromZip(multiZip, grouped);
                if (!groupResult.Success) throw new InvalidOperationException(groupResult.Error);
                if (!File.Exists(Path.Combine(grouped, "My Pack", "alpha", "idle.png")))
                    throw new InvalidOperationException("loose characters were not kept together under the zip's name");
                if (!groupResult.Characters.Any(c => Same(c.Id, "My Pack/alpha")) || !groupResult.Characters.Any(c => Same(c.Id, "My Pack/beta")))
                    throw new InvalidOperationException("the grouped characters were not reported: " + string.Join(", ", groupResult.Characters.Select(c => c.Id)));

                // A zip entry that climbs out of the folder is refused, and nothing is written outside it.
                string evil = Path.Combine(work, "evil.zip");
                using (var archive = ZipFile.Open(evil, ZipArchiveMode.Create))
                {
                    var entry = archive.CreateEntry("../escaped.txt");
                    using var writer = new StreamWriter(entry.Open());
                    writer.Write("This must never be written.");
                }
                string evilDestination = Path.Combine(work, "evil-destination");
                var slipped = AssetPackInstaller.InstallFromZip(evil, evilDestination);
                if (slipped.Success) throw new InvalidOperationException("a zip entry going outside the destination was accepted");
                if (File.Exists(Path.Combine(evilDestination, "escaped.txt"))) throw new InvalidOperationException("a zip entry was written outside the destination");

                // A file that is not a zip is refused with a message.
                string notZip = Path.Combine(work, "not.zip");
                File.WriteAllText(notZip, "this is not a zip file");
                var broken = AssetPackInstaller.InstallFromZip(notZip, Path.Combine(work, "broken-destination"));
                if (broken.Success || string.IsNullOrEmpty(broken.Error))
                    throw new InvalidOperationException("a file that is not a zip was accepted");

                // A folder installs under its own name, and one inside its destination is refused.
                string folderSource = Path.Combine(work, "folder-pack");
                MakePack(Path.Combine(folderSource, "pikachu"));
                string folderDestination = Path.Combine(work, "folder-installed");
                var fromFolder = AssetPackInstaller.InstallFromFolder(folderSource, folderDestination);
                if (!fromFolder.Success) throw new InvalidOperationException(fromFolder.Error);
                if (!File.Exists(Path.Combine(folderDestination, "folder-pack", "pikachu", "idle.png")))
                    throw new InvalidOperationException("the folder was not installed under its own name");
                var intoItself = AssetPackInstaller.InstallFromFolder(Path.Combine(folderDestination, "folder-pack"), folderDestination);
                if (intoItself.Success) throw new InvalidOperationException("installing a folder inside its destination was accepted");

                // A folder with no character in it is refused with a message.
                string empty = Path.Combine(work, "empty");
                Directory.CreateDirectory(empty);
                var nothing = AssetPackInstaller.InstallFromFolder(empty, Path.Combine(work, "nothing-installed"));
                if (nothing.Success || string.IsNullOrEmpty(nothing.Error))
                    throw new InvalidOperationException("an empty folder was accepted as an asset pack");

                Note("a multi-character .zip installed as its pack and loaded; loose characters were grouped under the zip's name; zip-slip, a bad zip, a folder inside its destination and an empty folder were all refused; a downloaded folder installed under its own name");
            }),
            new(0.979, "character browser", () => app.OpenCharacterBrowser(First())),
            new(0.981, "searching characters", () =>
            {
                var window = app.CharacterBrowserWindow!;
                int all = app.Library.Available.Count;
                if (window.VisibleCharacters.Count != all)
                    throw new InvalidOperationException($"the browser shows {window.VisibleCharacters.Count} of {all} characters");
                var sample = app.Library.Available[0];
                window.SetSearch(sample.Name);
                if (window.SearchText != sample.Name || window.VisibleCharacters.Count == 0)
                    throw new InvalidOperationException($"searching for '{sample.Name}' shows nothing");
                foreach (var c in window.VisibleCharacters)
                    if (!new[] { c.Name, c.Id, c.Pack, c.PackName }.Any(text => text != null && text.Contains(sample.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException($"'{c.Id}' does not match the search '{sample.Name}'");
                window.SetSearch("");

                // The pack filter, on the made-up packs: the shipped characters are in none.
                window.SetCharacters(testCharacters);
                window.SetPackFilter("pokemon");
                if (window.SelectedPack != "pokemon" || window.VisibleCharacters.Count != 20
                    || window.VisibleCharacters.Any(c => !Same(c.Pack ?? "", "pokemon")))
                    throw new InvalidOperationException($"the pack filter shows {window.VisibleCharacters.Count} characters, not the 20 in pokemon");
                window.SetPackFilter(CharacterBrowserWindow.Ungrouped);
                if (window.VisibleCharacters.Count != 0)
                    throw new InvalidOperationException("the ungrouped filter should show none of the made-up characters");
                window.SetPackFilter(null);
                window.SetSearch("vulpix");
                if (window.VisibleCharacters is not [{ } only] || !Same(only.Id, "pokemon/vulpix"))
                    throw new InvalidOperationException("searching in all packs does not find vulpix alone: " + string.Join(", ", window.VisibleCharacters.Select(c => c.Id)));
                Note($"the browser searched by name, filtered by asset pack, and found vulpix alone among the {testCharacters.Count} made-up characters");
                window.SetSearch("");
                window.SetCharacters(null);
                window.Close();
            }, WaitingFor: () => app.CharacterBrowserWindow is { IsVisible: true, Bounds.Width: > 0 } ? null : "the Character browser did not open"),
            new(0.983, "character browser closed", () => { },
                WaitingFor: () => app.CharacterBrowserWindow == null ? null : "the Character browser did not close"),
            new(0.986, "presets", () =>
            {
                // Shipped presets load from embedded JSON without hardcoded character lists in C#.
                var builtIn = PresetLibrary.BuiltIn;
                var munchlax = PresetLibrary.Find(app.Settings, "munchlax")
                    ?? throw new InvalidOperationException("built-in preset 'munchlax' was not loaded");
                var allPokemon = PresetLibrary.Find(app.Settings, "all-pokemon")
                    ?? throw new InvalidOperationException("built-in preset 'all-pokemon' was not loaded");
                if (!munchlax.BuiltIn || !allPokemon.BuiltIn)
                    throw new InvalidOperationException("shipped presets must be marked BuiltIn");

                // Save frames already drawn before ApplyPreset replaces the original mate window.
                priorMateFrames += First().FrameCount;

                // Disable a built-in move and verify applying 'all-pokemon' spawns every installed
                // Pokemon from the preset and re-enables all moves.
                app.Settings.SetMoveEnabled(Moves.All[0].Id, false);
                int expectedPokemon = allPokemon.Mates.Count(m => app.Library.ResolveId(m.Character) != null);
                if (expectedPokemon > 0)
                {
                    var resAll = app.ApplyPreset(allPokemon);
                    if (!resAll.Success || app.Mates.Count != expectedPokemon)
                        throw new InvalidOperationException($"all-pokemon preset expected {expectedPokemon} mate(s), got {app.Mates.Count} ({resAll.Message})");
                    if (app.Settings.DisabledMoves.Count != 0)
                        throw new InvalidOperationException("all-pokemon preset did not enable all moves");
                }

                // Applying 'munchlax' replaces the crowd with Munchlax alone (if installed).
                if (app.Library.ResolveId(munchlax.Mates[0].Character) != null)
                {
                    var resOne = app.ApplyPreset(munchlax);
                    if (!resOne.Success || app.Mates.Count != 1 || !Same(First().Character.Id, munchlax.Mates[0].Character))
                        throw new InvalidOperationException($"munchlax preset did not spawn munchlax alone ({resOne.Message})");
                    if (app.Settings.DisabledMoves.Count != 0)
                        throw new InvalidOperationException("munchlax preset did not enable all moves");
                }

                // Verify 'enabled' move policy restricts moves while keeping at least one built-in move on.
                string keepMove = Moves.All[0].Id;
                var filteredPreset = new MatePreset
                {
                    Id = "smoke-filtered",
                    Name = "Smoke Filtered",
                    Mates = [new MateSettings { Character = First().Character.Id, Scale = 1.0 }],
                    MovesMode = MatePreset.MovesEnabled,
                    EnabledMoves = [keepMove],
                };
                var resFiltered = app.ApplyPreset(filteredPreset);
                if (!resFiltered.Success || !app.Settings.MoveEnabled(keepMove) || app.Settings.MoveEnabled(Moves.All[1].Id))
                    throw new InvalidOperationException("enabled-moves preset did not restrict moves as configured");

                // Save current setup as a custom preset, switch away, re-apply it, and delete it.
                var saved = app.SaveCurrentAsPreset("Smoke Custom")
                    ?? throw new InvalidOperationException("could not save custom preset");
                app.Settings.DisabledMoves.Clear();
                var resCustom = app.ApplyPreset(saved.Id);
                if (!resCustom.Success || app.Settings.MoveEnabled(Moves.All[1].Id))
                    throw new InvalidOperationException("re-applying custom preset did not restore its disabled moves");
                if (!app.DeletePreset(saved.Id) || PresetLibrary.Find(app.Settings, saved.Id) != null)
                    throw new InvalidOperationException("custom preset was not deleted cleanly");
                if (app.DeletePreset(munchlax.Id))
                    throw new InvalidOperationException("built-in preset should not be deletable");

                // Verify SettingsWindow shows one-click buttons for every preset.
                var sw = app.OpenSettings(First());
                if (sw.PresetButtons.Count < builtIn.Count)
                    throw new InvalidOperationException($"Settings window shows {sw.PresetButtons.Count} preset button(s), expected at least {builtIn.Count}");
                sw.Close();
                app.Settings.DisabledMoves.Clear();
                Note($"presets verified: {builtIn.Count} built-in ({string.Join(", ", builtIn.Select(p => p.Name))}), all-pokemon spawned {expectedPokemon}, munchlax solo + custom save/apply/delete passed");
            }),
        };

        // On macOS the window takes the mouse only while the pointer is on the character, so
        // the pointer is really moved: onto the mate, off onto the empty corner, and back.
        // After each move the system is asked what a click there would land on. The trip back
        // matters most: a window that is ignoring the mouse is told nothing about it, and
        // must notice for itself that the pointer has returned.
        if (OperatingSystem.IsMacOS() && ClickThrough.Supported)
        {
            IEnumerable<Step> Pointer(double at, string where, Func<PixelPoint> spot, bool lands, string problem) =>
            [
                new(at, $"pointer onto {where}", () =>
                {
                    if (!ClickThrough.MovePointerTo(First(), spot())) throw new InvalidOperationException("could not move the pointer");
                }, WaitingFor: AreaNotApplied),
                new(at + 0.001, $"click on {where}",
                    () => Note($"a click there {(lands ? "lands on the mate" : "passes through")}: {ClickThrough.DescribePointer(First())}"),
                    WaitingFor: () => ClickThrough.IsWindowAt(First(), spot()) == lands ? null : $"{problem}: {ClickThrough.DescribePointer(First())}"),
            ];
            steps.AddRange(Pointer(0.171, "the mate", OnCharacter, true, "the character is not clickable with the pointer on it"));
            steps.AddRange(Pointer(0.174, "the empty corner", OnEmptyCorner, false, "clicks on the empty corner are not passing through"));
            steps.AddRange(Pointer(0.177, "the mate again", OnCharacter, true, "the mate did not take clicks again when the pointer came back"));
            steps = [.. steps.OrderBy(step => step.At)];
        }

        // The run has a clock of its own, in seconds, and the steps go by it. It starts at the
        // first frame drawn, so a slow start does not eat into the run. After that it counts
        // only time in which the app was free to get on with things: a hold-up (a screenshot,
        // a character loading, a slow machine catching up) counts for half a second at most,
        // and time a step spends waiting does not count. So what comes after a hold-up still
        // gets the time it was given: a dance is not checked the moment it starts.
        int next = 0;
        double clock = 0;
        // On the watch, in seconds, and negative until it happens: the first frame, the last
        // tick, and when the next step was first found waiting.
        double began = -1, lastTick = -1, held = -1;
        bool waited = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (finished) return;
            double now = watch.Elapsed.TotalSeconds;
            try
            {
                if (began < 0)
                {
                    if (First().FrameCount == 0)
                    {
                        if (now > StartUpLimit) throw new InvalidOperationException($"no frame was drawn in the first {StartUpLimit:0} seconds");
                        return;
                    }
                    began = now;
                    Note("first frame drawn" + (SinceLaunch() is { } seconds ? $", {seconds:0.0}s after the program was started" : ""));
                }
                else if (held < 0)
                {
                    clock += Math.Min(now - lastTick, LongestTick);
                }
                lastTick = now;

                while (next < steps.Count && clock >= steps[next].At * total)
                {
                    var step = steps[next];
                    // The watch is read afresh: a step before this one, in the same tick, may have taken a while.
                    if (held < 0)
                    {
                        Note($"step: {step.Name}");
                        held = watch.Elapsed.TotalSeconds;
                    }
                    if (step.WaitingFor?.Invoke() is { } problem)
                    {
                        if (watch.Elapsed.TotalSeconds - held > step.WaitUpTo) throw new InvalidOperationException($"{problem} (waited {step.WaitUpTo:0}s)");
                        waited = true;
                        return;     // look again on the next tick
                    }
                    if (waited) Note($"waited {watch.Elapsed.TotalSeconds - held:0.00}s for that");
                    waited = false;
                    held = -1;
                    step.Run();
                    next++;
                }
                if (clock >= total)
                {
                    timer.Stop();
                    int frames = priorMateFrames + First().FrameCount;
                    double seconds = watch.Elapsed.TotalSeconds - began;
                    if (frames < total * 5) Finish(false, $"only {frames} frames were drawn in {seconds:0}s");
                    else Finish(true, $"{steps.Count} steps, {frames} frames in {seconds:0.0}s ({frames / seconds:0} fps)");
                }
            }
            catch (Exception ex)
            {
                timer.Stop();
                Finish(false, ex.ToString());
            }
        };
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Finish(false, "unhandled UI exception: " + e.Exception);
        };
        timer.Start();
    }
}
