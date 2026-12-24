using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeskDancer.Characters;
using DeskDancer.Engine;
using DeskDancer.Platform;
using DeskDancer.Updates;

namespace DeskDancer.Ui;

/// <summary>
/// One mate: a borderless, transparent, always-on-top window that follows its brain
/// around the screen. The window is a small "stage" around the character; walking moves
/// the window, while jumps and spins are drawn inside it.
/// </summary>
public sealed class MateWindow : Window
{
    /// <summary>
    /// macOS takes displays away and gives them back while a mate stands still: when the lid
    /// is closed or opened, when the Mac sleeps and wakes, and when a monitor comes or goes.
    /// It moves the windows that were on a display that has gone, and when the main display
    /// changes, where every other one is changes with it. On macOS the window keeps up with
    /// all of that; see <see cref="KeepUpWithDisplays"/>.
    /// </summary>
    static readonly bool FollowDisplays = OperatingSystem.IsMacOS();

    /// <summary>Not a position the window has been given, so the next one is always applied.</summary>
    static readonly PixelPoint Unplaced = new(int.MinValue, int.MinValue);

    readonly App _app;
    readonly MateView _view = new();
    readonly ContextMenu _menu = new();
    readonly Stopwatch _watch = Stopwatch.StartNew();
    readonly Random _rng = new();

    ICharacter _character;
    double _lastTick, _stageW, _stageH, _feetY, _heightDip, _screenCheckIn, _lastScaling, _lastBodyY;
    Screen? _screen;
    // macOS only: the last work area the mate was given that a display really had.
    PixelRect? _area;
    PixelPoint _lastPos = Unplaced;
    bool _closed, _pressed, _dragging, _lastClickThrough;
    int _skippedFrames;
    PixelRect? _solidArea;
    bool _solidAreaApplied;
    PixelPoint _pressAt;
    double _grabDx, _grabDy;

    /// <summary>Switches this mate's debug label on or off, as the settings do.</summary>
    public void SetDebugLabels(bool on) => _view.DebugLabels = on;

    public MateWindow(App app, MateSettings settings)
    {
        _app = app;
        Settings = settings;
        // Many mates starting at once must not all ask the screen where they are on the same frame.
        _screenCheckIn = _rng.NextDouble() * 0.5;

        Title = "DeskDancer";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = app.Settings.AlwaysOnTop;
        _view.DebugLabels = app.DebugLabels;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _view;

        _character = app.Library.Load(settings.Character);
        Brain = new MateBrain(app.Clock, app.Conductor, app.Settings, _character, _rng);
        _view.Brain = Brain;
        ApplyCharacter();

        // Refresh the menu just before it opens. This handler is added before the menu is
        // attached so that it runs ahead of the one that actually shows the menu. The menu
        // is not built now: with many mates and characters that would be wasted work on
        // every spawn, and it is only needed when it opens.
        ContextRequested += (_, _) => RebuildMenu();
        ContextMenu = _menu;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => FinishPress(clicked: false);
        PointerExited += (_, _) => Brain.SetHover(false);

        // macOS moves windows by itself, as when it gathers them off a display that has gone.
        // Wherever it put this one, the window goes back to where the mate is on the next frame.
        if (FollowDisplays)
            PositionChanged += (_, e) =>
            {
                if (e.Point != _lastPos) _lastPos = Unplaced;
            };

        Opened += (_, _) =>
        {
            ApplyPosition();
            _lastTick = _watch.Elapsed.TotalSeconds;
            RequestAnimationFrame(OnFrame);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            Brain.DetachBus();
        };
    }

    public MateSettings Settings { get; }
    public MateBrain Brain { get; }
    public ICharacter Character => _character;
    /// <summary>Frames drawn so far; the smoke test uses this to prove the window is alive.</summary>
    public int FrameCount { get; private set; }

    /// <summary>True while the right-click menu is showing.</summary>
    public bool MenuOpen => _menu.IsOpen;

    /// <summary>Opens the right-click menu as if the user had asked for it.</summary>
    public void OpenMenu()
    {
        RebuildMenu();
        _menu.Open(this);
    }

    // ---- Layout ----

    void ApplyCharacter()
    {
        _view.Character = _character;
        Brain.Character = _character;
        RenderOptions.SetBitmapInterpolationMode(_view,
            _character.PixelArt ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
        ApplyLayout();
    }

    /// <summary>Sizes the stage: wide enough for arms and side steps, tall enough for a backflip.</summary>
    void ApplyLayout()
    {
        double h = _heightDip = Math.Clamp(_character.PreferredHeight * Settings.Scale, 24, 1200);
        _stageW = Math.Ceiling(Math.Max(1.7 * h, (_character.AspectRatio + 1.0) * h));
        _stageH = Math.Ceiling(1.95 * h);
        _feetY = _stageH - Math.Round(0.14 * h);
        Width = _stageW;
        Height = _stageH;
        _view.CharacterHeight = h;
        _lastPos = Unplaced;
    }

    /// <summary>Picks a starting spot on the primary screen and lets the mate drop in from above.</summary>
    public void PlaceOnScreen(double? fraction = null)
    {
        _screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var area = _screen?.WorkingArea ?? new PixelRect(0, 0, 1280, 720);
        double scaling = _screen?.Scaling ?? 1;
        UpdateWorld(scaling);
        double x = area.X + area.Width * (fraction ?? 0.2 + 0.6 * _rng.NextDouble());
        Brain.Place(x, area.Y + area.Height * 0.4);
        Brain.Drop();
        ApplyPosition(scaling);
    }

    void UpdateWorld(double scaling)
    {
        var area = WorkArea();
        Brain.H = _heightDip * scaling;
        Brain.Left = area.X;
        Brain.Right = area.Right;
        Brain.Top = area.Y;
        // Stand a few pixels above the edge of the work area so the whole shadow is visible,
        // and as far above that as the settings file raises the floor.
        Brain.Floor = area.Bottom - Math.Round(0.04 * Brain.H) - _app.Settings.FloorRise(scaling, area.Height, Brain.H);
        // What the interactions need to know: how big a device-independent pixel is here,
        // and which screen this is, so the others can tell whether they share it.
        Brain.Scaling = scaling;
        int monitor = 0;
        if (_screen != null)
        {
            var screens = Screens.All;
            for (int i = 0; i < screens.Count; i++)
                if (screens[i].Equals(_screen))
                {
                    monitor = i;
                    break;
                }
        }
        Brain.MonitorIndex = monitor;
    }

    /// <summary>The work area of the screen the mate is on: what it may walk across and stand on.</summary>
    PixelRect WorkArea()
    {
        var area = _screen?.WorkingArea ?? new PixelRect(0, 0, 1280, 720);
        if (!FollowDisplays) return area;
        // A display that has gone is left with an empty work area, which would pin the mate
        // to the top-left corner of the main screen, just off its edge. On macOS every display
        // can be gone for a moment while the Mac goes to sleep or wakes, so until there is
        // one again the mate carries on in the last real area it had.
        if (HasRoom(area)) _area = area;
        return _area ?? area;
    }

    static bool HasRoom(PixelRect area) => area.Width > 0 && area.Height > 0;

    /// <summary>
    /// macOS: keeps the mate on a display that is there, in the same place on it, when the
    /// displays change under it. Its own display, if that is still there, may have moved:
    /// when the main display changes, so do the positions of all the others. If it has gone,
    /// the mate goes to the display the system moved its window to, or else the main one.
    /// Either way it ends up as far across the work area as it was, and as high above the
    /// bottom of it, and its window goes there with it.
    /// </summary>
    void KeepUpWithDisplays()
    {
        var all = Screens.All;
        // With no display at all, mid-sleep or mid-wake, there is nowhere to go yet.
        if (all.Count == 0 || _area is not { } was) return;

        // The display is looked up again because a display that is unplugged and plugged back
        // in comes back as a new one, and the old one is left empty.
        var screen = all.FirstOrDefault(s => s.Equals(_screen) && HasRoom(s.WorkingArea))
                     ?? new[] { Screens.ScreenFromWindow(this), Screens.Primary }.FirstOrDefault(s => s != null && HasRoom(s.WorkingArea))
                     ?? all.FirstOrDefault(s => HasRoom(s.WorkingArea));
        if (screen == null) return;
        _screen = screen;
        var now = screen.WorkingArea;
        if (now == was) return;

        double across = Math.Clamp((Brain.FootX - was.X) / was.Width, 0, 1);
        double x = now.X + across * now.Width;
        // Not Math.Clamp: on a work area shorter than the mate, the top would be below the bottom.
        double y = Math.Min(Math.Max(now.Bottom - (was.Bottom - Brain.FootY), now.Y + Brain.H), now.Bottom);
        Brain.Shift(x - Brain.FootX, y - Brain.FootY);
        _area = now;
        _lastPos = Unplaced;
    }

    void ApplyPosition(double? scalingOverride = null)
    {
        double scaling = scalingOverride ?? ScreenUnits.PerDip(this);
        var pos = new PixelPoint(
            (int)Math.Round(Brain.FootX - _stageW / 2 * scaling),
            (int)Math.Round(Brain.FootY - _feetY * scaling));
        if (pos == _lastPos && scaling == _lastScaling) return;
        if (pos != _lastPos)
        {
            Position = pos;
            _lastPos = pos;
        }
        _lastScaling = scaling;
        // Whatever fraction of a pixel the window could not move is made up when drawing.
        _view.Scaling = scaling;
        _view.OriginX = pos.X;
        _view.OriginY = pos.Y;
    }

    // ---- Frame loop ----

    void OnFrame(TimeSpan _)
    {
        if (_closed) return;
        // Standing around does not need 60 frames a second: while nothing is moving fast,
        // skip every other frame, and two of three when the desktop is crowded.
        int skip = IsCalm && !_pressed ? _app.Mates.Count > 6 ? 2 : 1 : 0;
        if (skip > 0 && ++_skippedFrames <= skip)
        {
            RequestAnimationFrame(OnFrame);
            return;
        }
        _skippedFrames = 0;

        double now = _watch.Elapsed.TotalSeconds, dt = now - _lastTick;
        _lastTick = now;
        try
        {
            Step(dt);
        }
        catch (Exception ex)
        {
            Log.Error("Frame update failed", ex);
        }
        RequestAnimationFrame(OnFrame);
    }

    void Step(double dt)
    {
        double scaling = ScreenUnits.PerDip(this);

        // Before anything else, so that the mate is somewhere real to be looked for.
        if (FollowDisplays) KeepUpWithDisplays();

        // Work out which monitor the mate is on. While it is being carried or thrown it can
        // cross monitors, so check every frame then and only occasionally otherwise.
        _screenCheckIn -= dt;
        if (_screen == null || _screenCheckIn <= 0 || Brain.State is MateState.Drag or MateState.Fall)
        {
            var probe = new PixelPoint((int)Brain.FootX, (int)(Brain.FootY - Brain.H * 0.5));
            _screen = Screens.ScreenFromPoint(probe) ?? _screen ?? Screens.Primary ?? Screens.All.FirstOrDefault();
            _screenCheckIn = 0.5;
        }

        UpdateWorld(scaling);
        double wasX = Brain.FootX, wasY = Brain.FootY, wasHeight = Brain.H;
        var wasState = Brain.State;
        int wasParticles = Brain.Particles.Items.Count;
        bool wasLow = Brain.Energy < 0.02;
        Brain.Update(dt);

        bool moved = _lastPos == Unplaced || wasX != Brain.FootX || wasY != Brain.FootY
                     || wasHeight != Brain.H || scaling != _lastScaling;
        if (moved) ApplyPosition(scaling);
        _lastScaling = scaling;

        // The clickable area only has to be worked out again if something it is made of changed.
        bool areaChanged = moved || wasState != Brain.State || wasParticles != Brain.Particles.Items.Count
                           || wasLow != (Brain.Energy < 0.02) || _lastBodyY != Brain.Body.Y
                           || _lastClickThrough != _app.Settings.ClickThrough || !_solidAreaApplied;
        _lastBodyY = Brain.Body.Y;
        _lastClickThrough = _app.Settings.ClickThrough;
        UpdateClickThrough(areaChanged);
        _view.InvalidateVisual();
        FrameCount++;
    }

    /// <summary>Nothing energetic going on: not dancing, walking or being carried.</summary>
    bool IsCalm => Brain.State is MateState.Idle or MateState.Sit or MateState.Sleep && Brain.Energy < 0.02;

    /// <summary>The rectangle of the window, in pixels, that holds the character and its shadow.</summary>
    public PixelRect? SolidArea => _solidArea;

    /// <summary>Where the mate's body is on the screen, from its head to its feet, in the units screens are measured in.</summary>
    public PixelRect BodyOnScreen
    {
        get
        {
            int left = (int)Math.Round(Brain.FootX - Brain.HalfWidth), top = (int)Math.Round(Brain.FootY - Brain.H);
            return new PixelRect(left, top, Math.Max(1, (int)Math.Round(2 * Brain.HalfWidth)), Math.Max(1, (int)Math.Round(Brain.H)));
        }
    }

    /// <summary>
    /// The part of the stage that takes clicks while the mate rests (see
    /// <see cref="UpdateClickThrough"/>), on the screen, in the same units: wider than the
    /// mate's body and 0.22 of its height taller, so the bigger the mate, the further it
    /// reaches above its head. A reminder's note is held up clear of all of it: a note placed
    /// just above the body had its buttons, which are along its bottom, under this box
    /// whenever the mate was big enough.
    /// </summary>
    public PixelRect SolidOnScreen
    {
        get
        {
            double h = Brain.H;
            double halfW = (Math.Max(0.5 * _character.AspectRatio, 0.2 + 0.2 * _character.AspectRatio) + 0.16) * h;
            // (One step of the grid the box is snapped to, each way.)
            int grid = Math.Max(4, (int)(h * 0.06));
            int left = (int)Math.Floor(Brain.FootX - halfW) - grid, right = (int)Math.Ceiling(Brain.FootX + halfW) + grid;
            int top = (int)Math.Floor(Brain.FootY - 1.22 * h) - grid, bottom = (int)Math.Ceiling(Brain.FootY + 0.1 * h) + grid;
            return new PixelRect(left, top, right - left, bottom - top);
        }
    }

    /// <summary>The work area of the screen the mate is on, in the same units.</summary>
    public PixelRect ScreenArea => WorkArea();

    /// <summary>
    /// Keeps clicks on the empty part of the stage from being swallowed. Where narrowing the
    /// clickable area would also clip drawing, it is only narrowed while the character is
    /// within its resting outline.
    /// </summary>
    void UpdateClickThrough(bool mayHaveChanged)
    {
        if (mayHaveChanged)
        {
            PixelRect? wanted = null;
            bool resting = Brain.State is MateState.Idle or MateState.Walk or MateState.Sit or MateState.Sleep
                           && Brain.Particles.Items.Count == 0 && Brain.Energy < 0.02;
            if (_app.Settings.ClickThrough && (resting || !ClickThrough.ClipsDrawing))
            {
                double h = Brain.H;
                double halfW = (Math.Max(0.5 * _character.AspectRatio, 0.2 + 0.2 * _character.AspectRatio) + 0.16) * h;
                double feetX = Brain.FootX - _view.OriginX, feetY = Brain.FootY - _view.OriginY;
                double top = feetY - (Brain.Body.Y + 1.22) * h, bottom = feetY + 0.1 * h;
                // Snap to a coarse grid so tiny movements do not make a new region every frame.
                int grid = Math.Max(4, (int)(h * 0.06));
                int Snap(double v, bool up) => (int)(up ? Math.Ceiling(v / grid) : Math.Floor(v / grid)) * grid;
                int x0 = Snap(feetX - halfW, false), x1 = Snap(feetX + halfW, true);
                int y0 = Snap(top, false), y1 = Snap(bottom, true);
                wanted = new PixelRect(x0, y0, x1 - x0, y1 - y0);
            }

            if (!(wanted == _solidArea && _solidAreaApplied) && !(wanted == null && !_solidAreaApplied))
            {
                if (ClickThrough.Apply(this, wanted))
                {
                    _solidArea = wanted;
                    _solidAreaApplied = wanted != null;
                }
                else
                {
                    _solidArea = null;
                    _solidAreaApplied = false;
                }
            }
        }

        // On macOS the area is not something the window can be given once: it is switched to
        // take or ignore the mouse as the pointer comes and goes. While it is ignoring the
        // mouse it never hears that the pointer has left, so say so here.
        if (ClickThrough.FollowPointer(this, _pressed) == false) Brain.SetHover(false);
    }

    // ---- Mouse ----

    void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        e.Handled = true;

        if (e.ClickCount >= 2)
        {
            FinishPress(clicked: false);
            ToggleDance();
            return;
        }

        var at = this.PointToScreen(point.Position);
        _pressed = true;
        _dragging = false;
        _pressAt = at;
        _grabDx = at.X - Brain.FootX;
        _grabDy = at.Y - Brain.FootY;
        e.Pointer.Capture(this);
    }

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var local = e.GetPosition(this);
        if (!_pressed)
        {
            // Eyes follow the pointer while it is over the stage.
            double s = ScreenUnits.PerDip(this), h = _heightDip;
            double feetX = (Brain.FootX - _view.OriginX) / s, feetY = (Brain.FootY - _view.OriginY) / s;
            Brain.SetHover(true, (local.X - feetX) / (0.5 * h), (feetY - 0.72 * h - local.Y) / (0.5 * h));
            return;
        }

        var at = this.PointToScreen(local);
        if (!_dragging && (Math.Abs(at.X - _pressAt.X) > 4 || Math.Abs(at.Y - _pressAt.Y) > 4))
        {
            _dragging = true;
            Brain.BeginDrag();
        }
        if (_dragging) Brain.DragTo(at.X - _grabDx, at.Y - _grabDy);
    }

    void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        // Settle the press before letting go of the pointer: releasing the capture raises
        // PointerCaptureLost, which would otherwise cancel it and swallow the click.
        FinishPress(clicked: true);
        e.Pointer.Capture(null);
    }

    void FinishPress(bool clicked)
    {
        if (!_pressed) return;
        _pressed = false;
        if (_dragging)
        {
            _dragging = false;
            Brain.EndDrag();
        }
        else if (clicked)
        {
            Brain.Poke();
        }
    }

    // ---- Commands ----

    public void ToggleDance()
    {
        if (Brain.IsDancing)
        {
            if (_app.Conductor.PartyOn) _app.SetParty(false);
            Brain.StopDance();
        }
        else
        {
            Brain.StartRandomDance();
        }
    }

    public void SetCharacter(string id)
    {
        Settings.Character = id;
        _character = _app.Library.Load(id);
        ApplyCharacter();
        _app.Settings.Save();
    }

    /// <summary>Re-reads this mate's character after the library was rescanned.</summary>
    public void ReloadCharacter()
    {
        _character = _app.Library.Load(Settings.Character);
        ApplyCharacter();
    }

    public void SetScale(double scale)
    {
        Settings.Scale = scale;
        ApplyLayout();
        _app.Settings.Save();
    }

    /// <summary>Saves what this mate currently looks like to a PNG.</summary>
    public void Snapshot(string path)
    {
        double s = RenderScaling;
        using var target = new RenderTargetBitmap(
            new PixelSize((int)Math.Ceiling(_stageW * s), (int)Math.Ceiling(_stageH * s)), new Vector(96 * s, 96 * s));
        target.Render(_view);
        target.Save(path, new PngBitmapEncoderOptions());
    }

    // ---- Right-click menu ----

    /// <summary>Fills the right-click menu in as it would be if it were opened now, without opening it.</summary>
    public void RefreshMenu() => RebuildMenu();

    static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    static MenuItem Check(string header, bool on, Action<bool> action)
    {
        var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = on };
        item.Click += (_, _) => action(!on);
        return item;
    }

    static MenuItem Sub(string header, IEnumerable<Control> children)
    {
        var item = new MenuItem { Header = header };
        foreach (var child in children) item.Items.Add(child);
        return item;
    }

    static string PackLabel(CharacterInfo c) =>
        c.PackName is { Length: > 0 } name ? name
        : c.Pack is { Length: > 0 } path ? SpritePackLoader.FriendlyName(path.Split('/')[^1])
        : c.Id.Equals(CharacterIds.BuiltIn, StringComparison.OrdinalIgnoreCase) ? "Built-in"
        : "General";

    /// <summary>
    /// The characters as menu entries, grouped by asset pack. Characters in no pack are
    /// listed as they are, unless there are more than sixteen of them: then they are put
    /// into submenus by their first letter, so the menu never runs off the screen.
    /// </summary>
    IEnumerable<Control> CharacterChoices(Func<CharacterInfo, Control> make)
    {
        var characters = _app.Library.Available;
        foreach (var group in characters.Where(c => c.Pack != null)
                     .GroupBy(c => c.Pack!, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => PackLabel(g.First()), StringComparer.OrdinalIgnoreCase))
            yield return Sub(PackLabel(group.First()),
                group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(make));

        var loose = characters.Where(c => c.Pack == null).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (loose.Count <= 16)
        {
            foreach (var c in loose) yield return make(c);
            yield break;
        }
        string[] labels = ["A-F", "G-M", "N-S", "T-Z"];
        var buckets = new List<CharacterInfo>[labels.Length];
        for (int i = 0; i < buckets.Length; i++) buckets[i] = [];
        foreach (var c in loose)
        {
            char first = char.ToUpperInvariant(c.Name.FirstOrDefault());
            buckets[first < 'G' ? 0 : first < 'N' ? 1 : first < 'T' ? 2 : 3].Add(c);
        }
        for (int i = 0; i < labels.Length; i++)
            if (buckets[i].Count > 0) yield return Sub(labels[i], buckets[i].Select(make));
    }

    async void InstallZip()
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an asset pack (.zip)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Zip files") { Patterns = ["*.zip"] }],
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        _app.OpenCharacterBrowser(this).ShowInstallResult(_app.InstallAssetPackZip(path));
    }

    async void InstallFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose an asset pack folder",
            AllowMultiple = false,
        });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        _app.OpenCharacterBrowser(this).ShowInstallResult(_app.InstallAssetPackFolder(path));
    }

    void RebuildMenu()
    {
        var menu = _menu;
        var settings = _app.Settings;
        void Toggle(Action<bool> set, bool value)
        {
            set(value);
            settings.Save();
        }

        // The dances on offer leave out the moves that are switched off, and are filled in
        // again whenever one is switched on or off from the checklist below.
        var moveMenu = new MenuItem { Header = "Dance move" };
        var routineMenu = new MenuItem { Header = "Routine" };
        // The character's own actions, such as having a drink: not dances, so no beat and no notes.
        var actionMenu = new MenuItem { Header = "Actions" };
        void FillDances()
        {
            actionMenu.Items.Clear();
            foreach (var a in Brain.AvailableActions()) actionMenu.Items.Add(Item(a.Name, () => Brain.DoAction(a.Id)));
            actionMenu.IsVisible = actionMenu.Items.Count > 0;

            moveMenu.Items.Clear();
            foreach (var m in Brain.AvailableMoves()) moveMenu.Items.Add(Item(m.Name, () => Brain.StartDance([m, m])));
            // A routine plays without its switched-off moves, and goes if that leaves none.
            routineMenu.Items.Clear();
            var builtIn = settings.BuiltInMoves();
            foreach (var routine in Routine.All)
            {
                var steps = routine.Resolve(builtIn);
                if (steps.Count > 0) routineMenu.Items.Add(Item(routine.Name, () => Brain.StartDance(steps)));
            }
            routineMenu.IsVisible = routineMenu.Items.Count > 0;
        }
        FillDances();

        menu.Items.Clear();
        // While a mate holds up a reminder, every mate's menu starts with the answers to it.
        if (_app.Reminders is { Showing: { } due } keeper)
        {
            string about = DeskDancer.Reminders.ReminderWords.Title(due);
            if (about.Length > 40) about = about[..40].TrimEnd() + "...";
            menu.Items.Add(Item($"Done: {about}", () => keeper.Answer("done")));
            if (due.Link != "") menu.Items.Add(Item("Open the link", () => keeper.Answer("open")));
            menu.Items.Add(Item($"Remind me again in {keeper.Book.SnoozeMinutes} min", () => keeper.Answer("snooze")));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(Item(Brain.IsDancing ? "Stop dancing" : "Dance!", ToggleDance));
        menu.Items.Add(moveMenu);
        menu.Items.Add(routineMenu);
        menu.Items.Add(MovesToUse(FillDances));
        menu.Items.Add(Check("Dance party (everyone, non-stop)", _app.Conductor.PartyOn, _app.SetParty));
        menu.Items.Add(Sub("Tempo", DeskDancer.Settings.Tempos.Select(bpm =>
            (Control)Check($"{bpm} BPM", Math.Abs(settings.Bpm - bpm) < 0.5, _ => _app.SetTempo(bpm)))));
        menu.Items.Add(new Separator());

        menu.Items.Add(actionMenu);

        menu.Items.Add(Item("Sit down", Brain.Sit));
        menu.Items.Add(Item("Take a nap", Brain.Sleep));
        menu.Items.Add(Check("Wander around", settings.Wander, v => Toggle(x => settings.Wander = x, v)));
        menu.Items.Add(Check("Dance on its own", settings.AutoDance, v => Toggle(x => settings.AutoDance = x, v)));
        if (Brain.AllActions().Count > 0)
            menu.Items.Add(Check("Do actions on its own", settings.AutoActions, v => Toggle(x => settings.AutoActions = x, v)));
        if (_app.Mates.Count > 1)
        {
            // What the mates do about one another, which takes more than one of them.
            menu.Items.Add(Check("Bump into each other", settings.Collide, v => Toggle(x => settings.Collide = x, v)));
            menu.Items.Add(Check("Meet up and dance together", settings.Mingle, v => Toggle(x => settings.Mingle = x, v)));
        }
        // Always there, so it can be switched back on whenever it was switched off.
        menu.Items.Add(Check("Allow mate interactions", settings.AllowInteractions, _app.SetAllowInteractions));
        menu.Items.Add(Check("Fall to the floor when dropped", settings.Gravity, v => Toggle(x => settings.Gravity = x, v)));
        menu.Items.Add(Check("Notes and sparkles", settings.Effects, v => Toggle(x => settings.Effects = x, v)));
        menu.Items.Add(new Separator());

        string Label(CharacterInfo c) => _app.Library.ErrorFor(c.Id) == null ? c.Name : $"{c.Name} (could not load, see log)";
        var characterItems = new List<Control> { Item("Browse & search characters...", () => _app.OpenCharacterBrowser(this)) };
        characterItems.AddRange(CharacterChoices(c =>
            Check(Label(c), c.Id.Equals(_character.Id, StringComparison.OrdinalIgnoreCase), _ => SetCharacter(c.Id))));
        characterItems.Add(new Separator());
        characterItems.Add(Item("Install asset pack (.zip)...", InstallZip));
        characterItems.Add(Item("Install asset pack (folder)...", InstallFolder));
        characterItems.Add(Item("Open characters folder", () => _app.OpenCharactersFolder()));
        characterItems.Add(Item("Reload characters", _app.ReloadCharacters));
        menu.Items.Add(Sub("Character", characterItems));

        menu.Items.Add(Sub("Size", MateSettings.Sizes.Select(scale =>
            (Control)Check($"{scale * 100:0}%", Math.Abs(Settings.Scale - scale) < 0.01, _ => SetScale(scale)))));
        var addItems = new List<Control> { Item("Browse & add mate...", () => _app.OpenCharacterBrowser()) };
        addItems.AddRange(CharacterChoices(c => Item(c.Name, () => _app.AddMate(c.Id))));
        menu.Items.Add(Sub("Add another mate", addItems));

        var presetItems = new List<Control>();
        foreach (var preset in _app.Presets)
        {
            var captured = preset;
            presetItems.Add(Item(captured.Name, () => _app.ApplyPreset(captured)));
        }
        if (presetItems.Count > 0) presetItems.Add(new Separator());
        presetItems.Add(Item("Save / manage presets...", () => _app.OpenSettings(this)));
        menu.Items.Add(Sub("Presets", presetItems));

        if (_app.Mates.Count > 1) menu.Items.Add(Item("Remove this mate", () => _app.RemoveMate(this)));
        menu.Items.Add(Check("Always on top", settings.AlwaysOnTop, _app.SetAlwaysOnTop));
        if (ClickThrough.Supported)
            menu.Items.Add(Check("Click through empty space", settings.ClickThrough, v => Toggle(x => settings.ClickThrough = x, v)));
        menu.Items.Add(new Separator());
        // A newer version that has been downloaded goes in by itself when the mates are at rest; this is for now.
        if (_app.Updater is { State: UpdateState.Ready, NewVersion: { } newer })
            menu.Items.Add(Item($"Restart to update to {newer}", _app.RestartToUpdate));
        menu.Items.Add(Check("Reminders", settings.Reminders, _app.SetReminders));
        menu.Items.Add(Check("Reminder sounds", settings.Sounds, _app.SetSounds));
        menu.Items.Add(Item("Reminders and calendar...", () => _app.OpenReminders()));
        menu.Items.Add(Item("Settings...", () => _app.OpenSettings(this)));
        menu.Items.Add(Item("Quit", () => _app.Quit()));
    }

    /// <summary>
    /// The "Moves to use" checklist: this character's own dances and actions and the
    /// built-in moves, each ticked if it is switched on. It stays open while boxes are ticked, so several can
    /// be changed in one go. The last built-in move still on cannot be switched off, so there
    /// is always something to dance. <paramref name="changed"/> runs after every change.
    /// </summary>
    MenuItem MovesToUse(Action changed)
    {
        var settings = _app.Settings;
        var all = Brain.AllMoves();
        var builtIn = all.Where(m => m.Clip == null).ToList();
        var boxes = new List<(MenuItem Box, string Key, bool BuiltIn)>();

        bool LastBuiltIn(string key) => settings.MoveEnabled(key) && builtIn.Count(m => settings.MoveEnabled(m.Id)) <= 1;

        void Refresh()
        {
            foreach (var (box, key, isBuiltIn) in boxes)
            {
                box.IsChecked = settings.MoveEnabled(key);
                box.IsEnabled = !(isBuiltIn && LastBuiltIn(key));
            }
        }

        void Changed()
        {
            settings.Save();
            changed();
            // Posted, so it comes after whatever ticking the menu item does by itself.
            Dispatcher.UIThread.Post(Refresh);
        }

        MenuItem Box(DanceMove move) => BoxFor(move.Name, Brain.KeyOf(move), move.Clip == null);

        MenuItem BoxFor(string name, string key, bool isBuiltIn)
        {
            var box = new MenuItem { Header = name, ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true };
            box.Click += (_, _) =>
            {
                if (!(isBuiltIn && LastBuiltIn(key))) settings.SetMoveEnabled(key, !settings.MoveEnabled(key));
                Changed();
            };
            boxes.Add((box, key, isBuiltIn));
            return box;
        }

        static MenuItem Heading(string text) => new() { Header = text, IsEnabled = false };

        var items = new List<Control>();
        var own = all.Where(m => m.Clip != null).ToList();
        if (own.Count > 0)
        {
            items.Add(Heading($"{_character.DisplayName}'s own dances"));
            items.AddRange(own.Select(Box));
            items.Add(new Separator());
        }
        var actions = Brain.AllActions();
        if (actions.Count > 0)
        {
            items.Add(Heading($"{_character.DisplayName}'s actions"));
            items.AddRange(actions.Select(a => BoxFor(a.Name, Brain.KeyOf(a), false)));
            items.Add(new Separator());
        }
        items.Add(Heading("Built-in moves"));
        items.AddRange(builtIn.Select(Box));
        items.Add(new Separator());
        var allOn = new MenuItem { Header = "Switch them all back on", StaysOpenOnClick = true };
        allOn.Click += (_, _) =>
        {
            foreach (var (_, key, _) in boxes) settings.SetMoveEnabled(key, true);
            Changed();
        };
        items.Add(allOn);
        Refresh();
        return Sub("Moves to use", items);
    }
}
