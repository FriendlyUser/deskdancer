using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using DeskDancer.Characters;
using DeskDancer.Engine;
using DeskDancer.Platform;
using DeskDancer.Reminders;
using DeskDancer.Sounds;
using DeskDancer.Tools;
using DeskDancer.Ui;
using DeskDancer.Updates;

namespace DeskDancer;

/// <summary>Owns the shared state (settings, characters, beat clock) and every mate window.</summary>
public sealed class App : Application
{
    IClassicDesktopStyleApplicationLifetime? _desktop;

    public static App Instance => (App)Current!;
    public static CliOptions Options { get; set; } = new();

    public Settings Settings { get; private set; } = new();
    /// <summary>Debug labels are on: either saved in the settings, or asked for with --debug for this run.</summary>
    public bool DebugLabels => Settings.Debug || Options.Debug;
    public CharacterLibrary Library { get; } = new();
    public BeatClock Clock { get; } = new();
    public Conductor Conductor { get; private set; } = null!;
    /// <summary>Every mate on the desktop, for each to find the others by.</summary>
    public Crowd Crowd { get; private set; } = null!;
    /// <summary>The bus the mates tell each other what they are doing over (see <see cref="InProcessMateBus"/>).</summary>
    public InProcessMateBus MateBus { get; } = new();
    public List<MateWindow> Mates { get; } = [];
    /// <summary>The Settings window while it is open.</summary>
    public SettingsWindow? SettingsWindow { get; private set; }
    /// <summary>The searchable Character browser while it is open.</summary>
    public CharacterBrowserWindow? CharacterBrowserWindow { get; private set; }
    /// <summary>
    /// The timers, dates and calendars a mate reminds the user of; see
    /// <see cref="ReminderKeeper"/>. Null until the mates are on the desktop, and in a tool run.
    /// </summary>
    public ReminderKeeper? Reminders { get; private set; }
    /// <summary>The Reminders window, with the calendar, while it is open.</summary>
    public RemindersWindow? RemindersWindow { get; private set; }

    /// <summary>The sounds a reminder can play (those that come with the program, and the user's own), and what plays them.</summary>
    public SoundLibrary SoundLibrary { get; } = new();
    public SoundPlayer SoundPlayer { get; } = new();

    BreezeOverlayWindow? _breezeOverlay;
    /// <summary>
    /// The one window every breeze is drawn in, made the first time a gust needs it and used
    /// again after that: null until then, so no window exists if no gust ever comes.
    /// </summary>
    public BreezeOverlayWindow? BreezeOverlay => _breezeOverlay;

    Updater? _updater;
    /// <summary>Keeps the program up to date from its releases; see <see cref="Updates.Updater"/>.</summary>
    public Updater Updater => _updater ??= new Updater(Options.UpdateFeed, Environment.GetCommandLineArgs().Skip(1).ToArray());

    /// <summary>How long after starting the first look for a newer version is taken, and how often after that.</summary>
    static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromSeconds(30), UpdateCheckEvery = TimeSpan.FromHours(6);

    public override void Initialize()
    {
        Name = "DeskDancer";
        RequestedThemeVariant = ThemeVariant.Dark;
        // The party dances only the moves that are switched on; Settings is read each time, as
        // it is replaced once the saved settings are loaded.
        Conductor = new Conductor(Clock) { Pool = () => Settings.BuiltInMoves() };
        Crowd = new Crowd(Clock, Conductor);
        if (!Options.IsTool)
        {
            // Test runs start from defaults and never write to the user's settings file.
            bool throwaway = Options.SmokeTest || Options.Fresh;
            Settings = throwaway ? new Settings { Persist = false } : Settings.Load();
            if (Options.Character != null)
            {
                Settings.Mates = [new MateSettings { Character = Options.Character }];
                Settings.Persist = false;
            }
            // The settings say where the user keeps their own characters, so they are read first.
            Library.ChosenFolder = Settings.CharactersFolder;
            // And their own sounds, if they chose a folder for those.
            SoundLibrary.Chosen = SoundLibrary.CleanFolder(Settings.SoundsFolder);
        }
        Library.ExtraFolder = Options.CharactersFolder;
        Library.Scan();

        if (!Options.IsTool)
        {
            Clock.Bpm = Settings.Bpm;

            // With mates on screen an image pack holds only the clips it is showing; see
            // CharacterLibrary. The mates' packs start being read here, on a thread of
            // their own, while this one gets on with the theme and the windows. By the time
            // the first window asks for its character, there is usually nothing left to
            // wait for. A mate arrives by dropping in, so falling is the clip it shows first.
            Library.ClipsOnDemand = true;
            foreach (var mate in Settings.Mates) Library.Preload(mate.Character, "fall");
        }

        Styles.Add(new FluentTheme());
        // The colour picker of the Reminders window is in a package of its own, with a look of its own to go with the theme.
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://DeskDancer/"))
        {
            Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml"),
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Every so often the clips that have gone unshown for a while are dropped.
            DispatcherTimer.Run(() =>
            {
                Library.ReleaseUnusedClips();
                return true;
            }, TimeSpan.FromSeconds(10));

            int index = 0, count = Settings.Mates.Count;
            foreach (var mate in Settings.Mates.ToList())
                Spawn(mate, count > 1 ? (index++ + 1.0) / (count + 1) : null);

            // A test run starts with no reminders and never writes to the user's own.
            Reminders = new ReminderKeeper(this, persist: !Options.SmokeTest && !Options.Fresh);
            Reminders.Start();

            if (Options.SmokeTest)
            {
                SmokeTest.Start(this, Options);
            }
            else
            {
                // A bug in one menu action should not take the mate off the desktop.
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    Log.Error("Unhandled error", e.Exception);
                    e.Handled = true;
                };
                KeepUpToDate();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    MateWindow Spawn(MateSettings settings, double? fraction = null)
    {
        var window = new MateWindow(this, settings);
        Mates.Add(window);
        Crowd.Add(window.Brain);
        window.PlaceOnScreen(fraction);
        // Now that it is somewhere, it can be found there by the other mates.
        window.Brain.Bus = MateBus;
        // What this mate's clips ask for: a sound, a breeze over the desktop, a burst of frost
        // where one of them hits a wall. Let go of when the window closes, so nothing is left
        // holding on to it.
        void SoundRequested(string sound) => PlayEffectSound(sound);
        void BreezeRequested(MateEffectMessage message) => TriggerBreeze(window, message);
        void ShockRequested(MateEffectMessage message) => TriggerShock(window, message);
        void SurfRequested(MateEffectMessage message) => TriggerSurf(window, message);
        void SlamRequested(MateEffectMessage message) => TriggerSlam(window, message);
        void SurfCancelled() => _breezeOverlay?.CancelSurf();
        void WallBonked(double x, double y, int side) => _breezeOverlay?.AddWallImpact(x, y, side);
        window.Brain.SoundRequested += SoundRequested;
        window.Brain.BreezeTriggered += BreezeRequested;
        window.Brain.ShockTriggered += ShockRequested;
        window.Brain.SurfTriggered += SurfRequested;
        window.Brain.SlamTriggered += SlamRequested;
        window.Brain.SurfCancelled += SurfCancelled;
        window.Brain.WallBonked += WallBonked;
        window.Closed += (_, _) =>
        {
            window.Brain.SoundRequested -= SoundRequested;
            window.Brain.BreezeTriggered -= BreezeRequested;
            window.Brain.ShockTriggered -= ShockRequested;
            window.Brain.SurfTriggered -= SurfRequested;
            window.Brain.SlamTriggered -= SlamRequested;
            window.Brain.SurfCancelled -= SurfCancelled;
            window.Brain.WallBonked -= WallBonked;
        };
        window.Show();
        return window;
    }

    public MateWindow AddMate(string characterId)
    {
        var settings = new MateSettings { Character = characterId };
        Settings.Mates.Add(settings);
        Settings.Save();
        return Spawn(settings);
    }

    public void RemoveMate(MateWindow window)
    {
        if (Mates.Count <= 1) return;
        Mates.Remove(window);
        Crowd.Remove(window.Brain);
        window.Brain.DetachBus();
        Settings.Mates.Remove(window.Settings);
        Settings.Save();
        window.Close();
    }

    /// <summary>Every available preset: shipped built-in presets followed by user-saved ones.</summary>
    public IReadOnlyList<MatePreset> Presets => PresetLibrary.All(Settings);

    /// <summary>Loads a preset by its id or display name.</summary>
    public PresetApplyResult ApplyPreset(string idOrName) =>
        PresetLibrary.Find(Settings, idOrName) is { } preset
            ? ApplyPreset(preset)
            : new PresetApplyResult(false, 0, 0, $"Preset '{idOrName}' was not found.");

    /// <summary>
    /// Replaces the current mates with those defined by <paramref name="preset"/> and applies
    /// its move switches, spreading multiple mates evenly across the screen. Characters not
    /// installed in this build are skipped rather than spawning fallback robots.
    /// </summary>
    public PresetApplyResult ApplyPreset(MatePreset preset)
    {
        var resolved = new List<MateSettings>();
        int skipped = 0;
        foreach (var entry in preset.Mates)
        {
            if (Library.ResolveId(entry.Character) is { } canonical)
                resolved.Add(new MateSettings { Character = canonical, Scale = Math.Clamp(entry.Scale, 0.25, 4) });
            else
                skipped++;
        }
        if (resolved.Count == 0)
            return new PresetApplyResult(false, 0, skipped, $"None of the characters in preset '{preset.Name}' are installed.");

        // Start decoding every target pack in parallel before creating windows.
        foreach (var mate in resolved) Library.Preload(mate.Character, "fall");

        var oldMates = Mates.ToList();
        Mates.Clear();
        foreach (var old in oldMates)
        {
            Crowd.Remove(old.Brain);
            old.Brain.DetachBus();
            old.Close();
        }

        Settings.Mates = resolved;
        int index = 0, count = resolved.Count;
        foreach (var mate in resolved)
            Spawn(mate, count > 1 ? (index++ + 1.0) / (count + 1) : null);

        PresetLibrary.ApplyMoves(Settings, preset, Mates.Select(m => m.Character));
        Settings.Save();
        ApplySettings();
        if (Mates.Count > 0) SettingsWindow?.ShowFor(Mates[0]);
        else SettingsWindow?.Refresh();
        CharacterBrowserWindow?.Refresh();

        string matesText = resolved.Count == 1 ? "1 mate" : $"{resolved.Count} mates";
        string skipText = skipped > 0 ? $", {skipped} not installed" : "";
        string message = $"Loaded preset \"{preset.Name}\" ({matesText}, {PresetLibrary.DescribeMoves(preset)}{skipText}).";
        return new PresetApplyResult(true, resolved.Count, skipped, message);
    }

    /// <summary>
    /// Saves the active mates and move switches as a custom preset. Updating an existing custom
    /// preset with the same name replaces it in place. Returns null if <paramref name="name"/> is blank.
    /// </summary>
    public MatePreset? SaveCurrentAsPreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string trimmed = name.Trim();
        var captured = PresetLibrary.CaptureFrom(Settings, trimmed);
        int existing = Settings.Presets.FindIndex(p => p.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            captured.Id = Settings.Presets[existing].Id;
            Settings.Presets[existing] = captured;
        }
        else
        {
            Settings.Presets.Add(captured);
        }
        Settings.Save();
        SettingsWindow?.Refresh();
        return captured.Clone();
    }

    /// <summary>Deletes a user-saved custom preset by id. Shipped built-in presets cannot be deleted.</summary>
    public bool DeletePreset(string id)
    {
        int removed = Settings.Presets.RemoveAll(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return false;
        Settings.Save();
        SettingsWindow?.Refresh();
        return true;
    }

    /// <summary>
    /// Lets the mates interact with each other, or not: both what they set off and how they
    /// react to it. Switched off, nothing they do reaches another mate.
    /// </summary>
    public void SetAllowInteractions(bool on)
    {
        if (Settings.AllowInteractions == on) return;
        Settings.AllowInteractions = on;
        Settings.Save();
        SettingsWindow?.Refresh();
    }

    public void SetParty(bool on) => Conductor.SetParty(on);

    public void SetTempo(double bpm)
    {
        Settings.Bpm = bpm;
        Settings.Save();
        ApplySettings();
    }

    public void SetAlwaysOnTop(bool on)
    {
        Settings.AlwaysOnTop = on;
        Settings.Save();
        ApplySettings();
    }

    /// <summary>
    /// Passes on the settings that something other than <see cref="Settings"/> has to know
    /// about: the tempo to the clock, and "always on top" to the windows. The rest are read
    /// from it as they are needed. Called after any setting has changed.
    /// </summary>
    public void ApplySettings()
    {
        if (Math.Abs(Clock.Bpm - Math.Clamp(Settings.Bpm, 40, 240)) > 0.001) Clock.Bpm = Settings.Bpm;
        foreach (var mate in Mates) { mate.Topmost = Settings.AlwaysOnTop; mate.SetDebugLabels(DebugLabels); }
        // Reminders switched off put their note away at once; switched on, say what is due.
        Reminders?.Tick();
    }

    /// <summary>Switches every reminder on or off, as the mates' menu and the note itself do.</summary>
    public void SetReminders(bool on)
    {
        if (Reminders != null) Reminders.SetOn(on);
        else
        {
            Settings.Reminders = on;
            Settings.Save();
        }
    }

    /// <summary>
    /// Plays the sound of a reminder: <paramref name="choice"/> as it is kept (see
    /// <see cref="SoundLibrary"/>: "" for the usual sound, <see cref="Settings.ReminderSound"/>),
    /// at the volume the settings say, in place of any that is playing. Nothing is played
    /// while sounds are switched off (<see cref="Settings.Sounds"/>), with the volume at
    /// nothing, or for "none". With <paramref name="preview"/> (the "Play" buttons, which try
    /// a sound out) it is played even while sounds are switched off. Returns what was played
    /// (one that comes with the program, or "file:" and one of the user's own), or "" for nothing.
    /// </summary>
    public string PlaySound(string? choice, bool preview = false)
    {
        try
        {
            if (!preview && !Settings.Sounds) return "";
            string sound = SoundLibrary.Resolve(choice, Settings.ReminderSound);
            if (sound == SoundLibrary.None)
            {
                if (preview) SoundPlayer.Stop();
                return "";
            }
            return SoundPlayer.Play(SoundLibrary.Bytes(sound), Settings.SoundVolume) ? sound : "";
        }
        catch (Exception ex)
        {
            Log.Error("A sound could not be played", ex);
            return "";
        }
    }

    /// <summary>Stops the sound that is playing, if one is.</summary>
    public void StopSound() => SoundPlayer.Stop();

    /// <summary>
    /// Plays one of the sounds the mates' clips ask for ("icy_breeze.wav", "wall_bonk.wav"),
    /// at the volume the settings say. Nothing is played while sounds are switched off or the
    /// volume is at nothing. Returns false when nothing was played. A sound that cannot be
    /// played is noted in the log and never gets in the way of what the mate is doing.
    /// </summary>
    public bool PlayEffectSound(string? name)
    {
        try
        {
            if (!Settings.Sounds || Settings.SoundVolume <= 0 || string.IsNullOrWhiteSpace(name)) return false;
            byte[]? bytes = SoundLibrary.EffectBytes(name);
            return bytes != null && SoundPlayer.Play(bytes, Settings.SoundVolume);
        }
        catch (Exception ex)
        {
            Log.Error("A sound effect could not be played", ex);
            return false;
        }
    }

    /// <summary>
    /// Draws the breeze of a gust of wind over <paramref name="caster"/>'s screen, with a burst
    /// of frost wherever a mate is blown into a wall. Nothing is drawn while visual effects are
    /// switched off: what the wind does to the mates happens all the same. Returns true if a
    /// breeze was drawn.
    /// </summary>
    public bool TriggerBreeze(MateWindow caster, MateEffectMessage message)
    {
        if (!Settings.Effects) return false;
        _breezeOverlay ??= new BreezeOverlayWindow();
        int direction = message.Interaction.Direction.ToLowerInvariant() switch
        {
            "left" => -1,
            "right" => 1,
            _ => message.FacingSign >= 0 ? 1 : -1,
        };
        var screen = caster.Screens.ScreenFromWindow(caster) ?? caster.Screens.Primary;
        return _breezeOverlay.Trigger(screen, caster.ScreenArea, ScreenUnits.PerDip(caster), direction,
            message.Interaction.Vfx, message.Interaction.DurationMs);
    }

    /// <summary>
    /// Draws lightning arcs and sparks for an electric shock over <paramref name="caster"/>'s
    /// screen. Nothing is drawn while visual effects are switched off: the shock physics run
    /// all the same. Returns true if the overlay was shown.
    /// </summary>
    public bool TriggerShock(MateWindow caster, MateEffectMessage message)
    {
        if (!Settings.Effects) return false;
        _breezeOverlay ??= new BreezeOverlayWindow();
        var ids = MateBus.ResolveTargets(message);
        var byId = MateBus.GetOtherMates(message.SourceMateId).ToDictionary(m => m.MateId, StringComparer.Ordinal);
        var casterCentre = new Point(
            message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0,
            message.SourceBoundsDip.Y + message.SourceBoundsDip.Height / 2.0);
        var targets = new List<Point>(ids.Count);
        foreach (string id in ids)
        {
            if (byId.TryGetValue(id, out var mate))
                targets.Add(new Point(mate.BoundsDip.X + mate.BoundsDip.Width / 2.0,
                    mate.BoundsDip.Y + mate.BoundsDip.Height / 2.0));
        }
        var screen = caster.Screens.ScreenFromWindow(caster) ?? caster.Screens.Primary;
        return _breezeOverlay.TriggerShock(screen, caster.ScreenArea, ScreenUnits.PerDip(caster),
            casterCentre, targets, message.Interaction.Vfx);
    }

    /// <summary>
    /// Draws a traveling ocean wave for a surf interaction over <paramref name="caster"/>'s
    /// screen. Nothing is drawn while visual effects are switched off: the wave physics run
    /// all the same. Returns true if the overlay was shown.
    /// </summary>
    public bool TriggerSurf(MateWindow caster, MateEffectMessage message)
    {
        if (!Settings.Effects) return false;
        _breezeOverlay ??= new BreezeOverlayWindow();
        int direction = message.Interaction.Direction.ToLowerInvariant() switch
        {
            "left" => -1,
            "right" => 1,
            _ => message.FacingSign >= 0 ? 1 : -1,
        };
        var casterFoot = new Point(
            message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0,
            message.SourceBoundsDip.Y + message.SourceBoundsDip.Height);
        var screen = caster.Screens.ScreenFromWindow(caster) ?? caster.Screens.Primary;
        return _breezeOverlay.TriggerSurf(screen, caster.ScreenArea, ScreenUnits.PerDip(caster),
            casterFoot, message.SourceBoundsDip.Width, message.SourceBoundsDip.Height,
            direction, message.Interaction.Wave, message.Interaction.DurationMs, message.Interaction.Vfx);
    }

    /// <summary>
    /// Draws an expanding floor shockwave and dust puffs for a body slam interaction over
    /// <paramref name="caster"/>'s screen. Nothing is drawn while visual effects are switched
    /// off: the bounce physics run all the same. Returns true if the overlay was shown.
    /// </summary>
    public bool TriggerSlam(MateWindow caster, MateEffectMessage message)
    {
        if (!Settings.Effects) return false;
        _breezeOverlay ??= new BreezeOverlayWindow();
        var casterFoot = new Point(
            message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0,
            message.SourceBoundsDip.Y + message.SourceBoundsDip.Height);
        var screen = caster.Screens.ScreenFromWindow(caster) ?? caster.Screens.Primary;
        return _breezeOverlay.TriggerSlam(screen, caster.ScreenArea, ScreenUnits.PerDip(caster),
            casterFoot, message.Interaction.Vfx);
    }

    /// <summary>Switches the reminders' sounds on or off, as the mates' menu and the Reminders window do.</summary>
    public void SetSounds(bool on)
    {
        if (Settings.Sounds == on) return;
        Settings.Sounds = on;
        Settings.Save();
        if (!on) SoundPlayer.Stop();
        SettingsWindow?.Refresh();
        RemindersWindow?.Refresh();
    }

    /// <summary>Sets how loud the sounds are, from 0 (none at all) to 100.</summary>
    public void SetSoundVolume(int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        if (Settings.SoundVolume == volume) return;
        Settings.SoundVolume = volume;
        Settings.Save();
        if (volume == 0) SoundPlayer.Stop();
        RemindersWindow?.RefreshSoon();
    }

    /// <summary>
    /// Takes the user's own sounds from <paramref name="folder"/> from now on (a folder of
    /// sounds they already have), or from the usual sounds folder for null or "". The folder
    /// has to be there: it is not made, and nothing in it is ever deleted or written over.
    /// Returns what went wrong, or null if nothing did.
    /// </summary>
    public string? SetSoundsFolder(string? folder)
    {
        string clean = "";
        if (!string.IsNullOrWhiteSpace(folder))
        {
            clean = SoundLibrary.CleanFolder(folder);
            bool there = false;
            try
            {
                // (Choosing the usual folder is the same as choosing none, and that one need not be there yet.)
                there = clean == "" ? Path.GetFullPath(folder.Trim()) != "" : Directory.Exists(clean);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or System.Security.SecurityException)
            {
                there = false;
            }
            if (!there) return $"There is no folder {folder.Trim()}.";
        }
        if (SoundLibrary.Chosen != clean || (Settings.SoundsFolder ?? "") != clean)
        {
            SoundLibrary.Chosen = clean;
            Settings.SoundsFolder = clean == "" ? null : clean;
            Settings.Save();
        }
        RemindersWindow?.RefreshSoon();
        return null;
    }

    /// <summary>
    /// Chooses the usual sound of a reminder: "none", one that comes with the program, or
    /// "file:" and one of the user's own. Anything else leaves it as it is.
    /// </summary>
    public void SetUsualSound(string choice)
    {
        string clean = SoundLibrary.Clean(choice);
        if (clean == SoundLibrary.Usual || Settings.ReminderSound == clean) return;
        Settings.ReminderSound = clean;
        Settings.Save();
        // (A moment later: this is called from the window's own list, which cannot be filled afresh while it is being chosen from.)
        RemindersWindow?.RefreshSoon();
    }

    /// <summary>
    /// Opens the Reminders window (the calendar, what is coming up, the user's own timers and
    /// dates, and their calendars), or brings it to the front. Null where there are no reminders.
    /// </summary>
    public RemindersWindow? OpenReminders()
    {
        if (Reminders == null) return null;
        if (RemindersWindow is { } open)
        {
            open.Activate();
            return open;
        }
        var window = new RemindersWindow(this, Reminders);
        window.Closed += (_, _) => RemindersWindow = null;
        RemindersWindow = window;
        window.Show();
        return window;
    }

    /// <summary>
    /// Opens the Reminders window (or brings it to the front) at its Sounds card: the switch,
    /// the volume, the usual sound, and the user's own sounds and their folder. Null where
    /// there are no reminders.
    /// </summary>
    public RemindersWindow? OpenReminderSounds()
    {
        var window = OpenReminders();
        window?.ShowSounds();
        return window;
    }

    /// <summary>
    /// Opens the Settings window, or brings it to the front. <paramref name="mate"/> is the
    /// mate whose menu asked for it: the window can change that mate's character and size.
    /// </summary>
    public SettingsWindow OpenSettings(MateWindow? mate = null)
    {
        if (SettingsWindow is { } open)
        {
            if (mate != null) open.ShowFor(mate);
            open.Activate();
            return open;
        }
        var window = new SettingsWindow(this, mate ?? Mates.FirstOrDefault());
        window.Closed += (_, _) => SettingsWindow = null;
        SettingsWindow = window;
        window.Show();
        return window;
    }

    /// <summary>
    /// Opens the searchable Character browser (or brings it to the front). <paramref name="mate"/>
    /// is the mate whose character can be changed from it.
    /// </summary>
    public CharacterBrowserWindow OpenCharacterBrowser(MateWindow? mate = null)
    {
        if (CharacterBrowserWindow is { } open)
        {
            if (mate != null) open.ShowFor(mate);
            open.Activate();
            return open;
        }
        var window = new CharacterBrowserWindow(this, mate ?? Mates.FirstOrDefault());
        window.Closed += (_, _) => CharacterBrowserWindow = null;
        CharacterBrowserWindow = window;
        window.Show();
        return window;
    }

    /// <summary>Installs the asset pack in a .zip file into the user's characters folder, and finds the characters in it again.</summary>
    public AssetPackInstallResult InstallAssetPackZip(string zipPath) =>
        InstallPack(() => AssetPackInstaller.InstallFromZip(zipPath, Library.SaveFolder));

    /// <summary>Installs the asset pack in a folder into the user's characters folder, and finds the characters in it again.</summary>
    public AssetPackInstallResult InstallAssetPackFolder(string folderPath) =>
        InstallPack(() => AssetPackInstaller.InstallFromFolder(folderPath, Library.SaveFolder));

    AssetPackInstallResult InstallPack(Func<AssetPackInstallResult> install)
    {
        var result = install();
        if (!result.Success) return result;
        try
        {
            Library.EnsureSaveFolder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not make the characters folder", ex);
        }
        ReloadCharacters();
        SettingsWindow?.Refresh();
        CharacterBrowserWindow?.Refresh();
        return result;
    }

    /// <summary>
    /// Keeps the user's own characters in <paramref name="folder"/> from now on, or in the
    /// usual folder for null, and looks for characters again. The folder is made if it is
    /// not there. Returns what went wrong, or null if nothing did (and then nothing changes).
    /// </summary>
    public string? SetCharactersFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) folder = null;
        if (folder != null)
        {
            try
            {
                folder = Path.GetFullPath(folder.Trim());
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return $"Characters cannot be kept in {folder}: {ex.Message}";
            }
            // Choosing the usual folder is the same as choosing none.
            if (Path.GetFullPath(CharacterLibrary.UserFolder).Equals(folder, PathComparison)) folder = null;
        }
        Settings.CharactersFolder = folder;
        Library.ChosenFolder = folder;
        Settings.Save();
        ReloadCharacters();
        return null;
    }

    /// <summary>How folder names are compared here: Windows and macOS do not tell capitals apart, Linux does.</summary>
    static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public void ReloadCharacters()
    {
        Library.Scan();
        // Start on all of them now, so none waits for the window of the one before it.
        foreach (var mate in Mates) Library.Preload(mate.Settings.Character);
        foreach (var mate in Mates) mate.ReloadCharacter();
        CharacterBrowserWindow?.Refresh();
    }

    /// <summary>Shows the folder the user's own characters are kept in, making it first if need be.</summary>
    public string? OpenCharactersFolder()
    {
        try
        {
            return OpenFolder(Library.EnsureSaveFolder());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not make the characters folder", ex);
            return "Could not make the characters folder: " + ex.Message;
        }
    }

    /// <summary>Shows a folder in the system's file manager. Returns what went wrong, or null.</summary>
    public string? OpenFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open the folder {folder}", ex);
            return $"Could not open the folder {folder}: {ex.Message}";
        }
    }

    /// <summary>Shows a web page in the browser. Returns what went wrong, or null.</summary>
    public string? OpenPage(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open {address}", ex);
            return $"Could not open {address}: {ex.Message}";
        }
    }

    /// <summary>
    /// The self-update loop. A mate can be left on the desktop for weeks, so being up to date
    /// cannot wait for the program to be started again: it looks for a newer version shortly
    /// after starting and a few times a day after that, downloads one it finds, and restarts
    /// into it at a quiet moment. All of that is switched off by "Update automatically" on the
    /// Settings window, which then only looks when asked.
    /// </summary>
    void KeepUpToDate()
    {
        if (!Updater.CanUpdate) return;
        void Look()
        {
            if (Settings.AutoUpdate) _ = Updater.CheckAsync();
        }
        // A feed given on the command line is there to try updates out, so it is looked at straight away.
        DispatcherTimer.RunOnce(Look, Options.UpdateFeed != null ? TimeSpan.FromSeconds(2) : FirstUpdateCheck);
        DispatcherTimer.Run(() =>
        {
            Look();
            return true;
        }, UpdateCheckEvery);
        DispatcherTimer.Run(() =>
        {
            if (Settings.AutoUpdate && Updater.State == UpdateState.Ready && AtRest()) RestartToUpdate();
            return true;
        }, TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// True when nobody would mind the mates going away for a moment: none is being carried,
    /// thrown, or in the middle of a dance or an action, no menu or Settings window is open,
    /// and nothing has been changed that would be lost by closing.
    /// </summary>
    bool AtRest() =>
        SettingsWindow == null && !Settings.Unsaved
        && Mates.All(m => !m.MenuOpen && m.Brain.State is MateState.Idle or MateState.Walk or MateState.Sit or MateState.Sleep);

    /// <summary>
    /// Closes the program so that the version that has been downloaded can go in; Velopack's
    /// updater then starts the new one. Nothing happens if no newer version is ready.
    /// </summary>
    public void RestartToUpdate()
    {
        if (Updater.State != UpdateState.Ready) return;
        Settings.Save();
        if (Updater.BeginRestart()) Quit();
    }

    public void Quit(int exitCode = 0)
    {
        Settings.Save();
        Reminders?.Stop();
        SoundPlayer.Stop();
        // The breeze's window is the app's own, not a mate's, so nothing else would close it.
        _breezeOverlay?.Close();
        _breezeOverlay = null;
        _desktop?.Shutdown(exitCode);
    }
}
