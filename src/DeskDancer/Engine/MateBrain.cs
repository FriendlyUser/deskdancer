using Avalonia;
using DeskDancer.Characters;
using static DeskDancer.Engine.Ease;

namespace DeskDancer.Engine;

/// <summary>
/// What a mate is doing. <see cref="Act"/> is one of the character's own actions, such as
/// having a drink: played once through, off the beat, with no notes and no dance floor.
/// <see cref="React"/> is being set off by another mate: a forced clip, or blown by a gust
/// of wind. It is at the end so the numbers of the others stay as they were.
/// </summary>
public enum MateState { Idle, Walk, Sit, Sleep, Dance, Act, Drag, Fall, React }

/// <summary>
/// Shared wavefront kinematics used by both <see cref="MateBrain"/> physics and the
/// screen-wide wave overlay so visual contact matches physics contact frame-for-frame.
/// All positions and sizes are in device-independent pixels.
/// </summary>
public static class SurfWaveMath
{
    public static double WaveX(double originDip, int dir, double speedDip, double elapsed) =>
        originDip + (dir >= 0 ? 1 : -1) * speedDip * Math.Max(0, elapsed);

    public static bool InHitZone(double xDip, double waveXDip, double waveWidthDip, int dir)
    {
        double ahead = (xDip - waveXDip) * (dir >= 0 ? 1 : -1);
        return ahead >= -0.25 * waveWidthDip && ahead <= 0.45 * waveWidthDip;
    }

    public static double SampleWaveHeightAt(double xDip, double waveXDip, double waveWidthDip, double waveHeightDip, int dir)
    {
        if (waveWidthDip <= 1 || waveHeightDip <= 0) return 0;
        double ahead = (xDip - waveXDip) * (dir >= 0 ? 1 : -1) / waveWidthDip;
        if (ahead < -0.55 || ahead > 0.45) return 0;
        double crest = 0.18;
        if (ahead >= crest)
        {
            double u = (ahead - crest) / (0.45 - crest);
            return waveHeightDip * Math.Cos(u * Math.PI * 0.5);
        }
        double back = (crest - ahead) / (crest - (-0.55));
        return waveHeightDip * Math.Pow(Math.Max(0, 1 - back), 1.35);
    }
}

/// <summary>
/// Decides what one mate is doing and where it is. Knows nothing about windows or
/// drawing: it takes the usable screen area in pixels and produces a foot position,
/// a pose and some particles each frame.
/// </summary>
public sealed class MateBrain
{
    const double WalkSpeed = 0.55;     // character heights per second
    const double GravityAccel = 15;    // character heights per second squared
    const double EdgeMargin = 0.42;    // how close the feet may get to a screen edge, in heights
    const double BodyTall = 0.88;      // how much of its height a mate takes up when another runs into it
    const double KnockSpeed = 3.2;     // hit faster than this, in heights per second, a mate is knocked flying
    const double NoticeFrom = 4.5;     // how far off a mate sees another and goes over, in heights

    readonly BeatClock _clock;
    readonly Conductor _conductor;
    readonly Settings _settings;
    readonly Random _rng;
    ICharacter _character;

    double _baseX, _baseY;
    double _time, _stateTime, _stateDuration, _clipTime, _awake;
    string _clip = "idle";

    MoveFrame _last = MoveFrame.Neutral, _blendFrom = MoveFrame.Neutral;
    double _blendT = 1, _blendDur;

    DanceSession? _session;
    OwnClip _action;
    // An action waits for its pictures before it starts, and is played as drawn (1) or the
    // other way round (-1), whichever leaves it room to go where it goes.
    bool _actionWaiting;
    double _actionWait;
    int _actionSide = 1;
    int _seenSerial = -1, _moveDir = 1;
    double _prevMoveT;
    long _lastNoteBeat = long.MinValue;

    double _walkTarget, _walkPhase;
    double _dragX, _dragY, _swing, _swingV, _vx, _vy;
    readonly List<(double T, double X, double Y)> _samples = [];

    // The other mates: bumping into them, and meeting them.
    double _shove, _dragSpeed, _bumpRest, _mingleRest, _greetIn;
    Gathering? _gathering;
    MateBrain? _visiting;
    int _visitSide;

    double _landT = 10, _impact, _pokeT = 10, _blinkIn = 2, _blinkT, _zzzIn;
    const double SettleSeconds = 0.18, TurnSeconds = 0.11;
    double _settleT = 10, _settleAmount, _turnT = 10;
    bool _clipComing;
    bool _hover;
    double _lookX, _lookY;
    double _prevFootX, _trailV;

    // What other mates do to this one, and what it does to them.
    IMateEventBus? _bus;
    bool _actionManual = true, _danceManual = true, _actionInteractionFired, _danceInteractionFired;
    double _danceClipTime;
    ClipInteraction? _wind;
    WallImpactSpec _wallImpact = new();
    WindPhase _windPhase;
    double _windPhaseTime, _windFlightTime, _windVxDip, _windVyDip;
    double _windDistanceScale = 1.0, _windPeakSpeedDip, _windPushSeconds;
    bool _windHitWall;
    int _windDir = 1, _windTargetIndex;
    ClipInteraction? _shock;
    ShockSpec _shockSpec = new();
    ShockPhase _shockPhase;
    double _shockPhaseTime, _shockVxDip, _shockVyDip;
    int _shockDir = 1;
    bool _shockLanded;
    ClipInteraction? _surf;
    WaveSpec _waveSpec = new();
    SurfPhase _surfPhase;
    double _surfPhaseTime, _surfWaveElapsed, _surfRideElapsed;
    double _surfWaveOriginDip, _surfWaveSpeedDip, _surfWaveWidthDip, _surfWaveHeightDip, _surfWaveDurationSec;
    double _surfVxDip, _surfVyDip, _surfYOffsetDip;
    int _surfDir = 1;
    bool _castingSurf;
    ClipInteraction? _slam;
    SlamSpec _slamSpec = new();
    double _slamPhaseTime, _slamVxDip, _slamVyDip, _slamYOffsetDip;
    bool _slamBounced;
    int _slamDir = 1;
    string? _reactClip;
    double _reactTime, _reactDuration;

    enum WindPhase { Flight, Skid, WallSquash, Rebound, Recovery }
    enum ShockPhase { Hitstop, Knockback, Stun }
    enum SurfPhase { WaitingForWave, Riding, SplashDown, Skidding, Recovering }

    public MateBrain(BeatClock clock, Conductor conductor, Settings settings, ICharacter character, Random? rng = null)
    {
        _clock = clock;
        _conductor = conductor;
        _settings = settings;
        _character = character;
        _rng = rng ?? new Random();
        _stateDuration = 2;
    }

    // ---- Other mates ----

    /// <summary>This mate's name on the event bus, which no other mate shares.</summary>
    public string MateId { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Screen units (pixels, as the screen counts them) per device-independent pixel.</summary>
    public double Scaling { get; set; } = 1;

    /// <summary>Which screen this mate is on, as the bus tells one screen from another.</summary>
    public int MonitorIndex { get; set; }

    /// <summary>
    /// False where the program cannot move the mate's window (some Wayland setups, and the
    /// phone): a gust of wind then shivers the mate where it stands instead of blowing it
    /// into a wall.
    /// </summary>
    public bool SupportsWindowMovement { get; set; } = true;

    /// <summary>
    /// The bus this mate talks to the others over, or null for none. Setting it registers
    /// the mate and listens for what the others send; clearing it (see
    /// <see cref="DetachBus"/>) lets go of both.
    /// </summary>
    public IMateEventBus? Bus
    {
        get => _bus;
        set
        {
            if (ReferenceEquals(_bus, value)) return;
            if (_bus != null)
            {
                _bus.EffectReceived -= HandleEffect;
                _bus.Unregister(MateId);
            }
            _bus = value;
            if (_bus != null)
            {
                _bus.EffectReceived += HandleEffect;
                _bus.Register(Snapshot());
            }
        }
    }

    /// <summary>Leaves the bus, cancelling any active surf wave first so no orphan wave remains on screen.</summary>
    public void DetachBus()
    {
        CancelCastingSurf();
        Bus = null;
    }

    /// <summary>A sound a clip or a wall impact asks for. Nothing plays it unless the program listens.</summary>
    public event Action<string>? SoundRequested;

    /// <summary>Raised when this mate lets off a gust of wind, for the breeze drawn over the desktop.</summary>
    public event Action<MateEffectMessage>? BreezeTriggered;

    /// <summary>Raised when this mate discharges an electric shock, for the lightning arcs drawn over the desktop.</summary>
    public event Action<MateEffectMessage>? ShockTriggered;

    /// <summary>Raised when this mate summons a traveling surf wave, for the wave overlay.</summary>
    public event Action<MateEffectMessage>? SurfTriggered;

    /// <summary>Raised when a casting mate cancels its surf early (drag or character switch).</summary>
    public event Action? SurfCancelled;

    /// <summary>Raised when a body slam fires, so the desktop can draw a floor shockwave.</summary>
    public event Action<MateEffectMessage>? SlamTriggered;

    /// <summary>Raised on hitting a wall in a gust: the wall in screen units, the height hit, and which wall (±1).</summary>
    public event Action<double, double, int>? WallBonked;

    /// <summary>Where this mate is, in device-independent pixels.</summary>
    public Rect CurrentBoundsDip()
    {
        double s = Scaling > 0 ? Scaling : 1;
        return new Rect((FootX - HalfWidth) / s, (FootY - H) / s, 2 * HalfWidth / s, H / s);
    }

    /// <summary>How the other mates see this one now.</summary>
    public MateSnapshot Snapshot() => new(
        MateId, _character.Id, CurrentBoundsDip(), MonitorIndex, Facing, State == MateState.Drag,
        State is MateState.Dance or MateState.Act or MateState.React or MateState.Fall);

    // ---- World, in screen pixels. The window refreshes these before every update. ----

    /// <summary>Character height in pixels.</summary>
    public double H { get; set; } = 150;
    public double Left { get; set; }
    public double Right { get; set; } = 1920;
    public double Top { get; set; }
    /// <summary>The level the mate stands on. With <see cref="Settings.Floor"/> on, nothing takes it below this.</summary>
    public double Floor { get; set; } = 1080;

    // ---- Output ----

    public double FootX { get; private set; }
    public double FootY { get; private set; }
    public MateState State { get; private set; }
    public BodyPose Body { get; private set; } = BodyPose.Identity;
    public LimbPose Limbs { get; private set; } = LimbPose.Rest;
    public int Facing { get; private set; } = 1;
    public string Clip => _clip;
    public double ClipTime => _clipTime;
    public double Time => _time;
    public double Beat { get; private set; }
    /// <summary>Eases between 0 (resting) and 1 (dancing).</summary>
    public double Energy { get; private set; }
    /// <summary>Angle in degrees that loose parts trail behind the body.</summary>
    public double Trail { get; private set; }
    public ParticleSystem Particles { get; } = new();
    public bool IsDancing => State == MateState.Dance;
    public string? CurrentMoveName => State == MateState.Dance ? _session?.Current.Name : null;
    /// <summary>The other mates on the desktop, if this one is among them. Set by <see cref="Engine.Crowd"/>.</summary>
    public Crowd? Crowd { get; internal set; }
    /// <summary>The get-together this mate is at: saying hello, or dancing.</summary>
    public Gathering? Gathering => _gathering;
    /// <summary>Half the width it takes up when another mate runs into it, in pixels.</summary>
    public double HalfWidth => 0.37 * H * Math.Clamp(_character.AspectRatio, 0.45, 1.15);
    /// <summary>How fast it is moving sideways through the air or in the hand, in pixels a second.</summary>
    public double VelocityX => State == MateState.Fall ? _vx : State == MateState.Drag ? _dragSpeed : 0;
    public bool IsActing => State == MateState.Act;
    /// <summary>The menu name of the action the mate is doing, if it is doing one.</summary>
    public string? CurrentActionName => State == MateState.Act ? _action.Name : null;

    public ICharacter Character
    {
        get => _character;
        set
        {
            _character = value;
            // A clip-based move from the old character means nothing to the new one, and nor
            // does an action, unless the new one has an action by that name too.
            if (_session != null && !ReferenceEquals(_session, _conductor.Session)) StopOwnSession();
            if (State == MateState.Act && !value.ActionClips.Any(a => a.Id == _action.Id))
            {
                CancelCastingSurf();
                SetState(MateState.Idle, RandomIdle(), 0.3);
            }
        }
    }

    public void Place(double footX, double footY)
    {
        _baseX = FootX = _prevFootX = footX;
        _baseY = FootY = footY;
    }

    /// <summary>Lets go of the mate in mid-air so it falls to the floor.</summary>
    public void Drop(double vx = 0, double vy = 0)
    {
        _vx = vx;
        _vy = vy;
        if (State != MateState.Drag) _swing = _swingV = 0;
        // A new mate drops in before its first frame is drawn, so this is early notice.
        _character.Prepare("fall");
        SetState(MateState.Fall, 0, 0.1);
    }

    /// <summary>
    /// Moves the mate, and everything of it that is somewhere on the screen, by the same
    /// amount, without its doing anything about it: the screen has moved under it, as when
    /// displays are taken away or put back. It carries on with whatever it was doing.
    /// </summary>
    public void Shift(double dx, double dy)
    {
        _baseX += dx;
        _baseY += dy;
        FootX += dx;
        FootY += dy;
        _prevFootX += dx;
        _walkTarget += dx;
        _dragX += dx;
        _dragY += dy;
        for (int i = 0; i < _samples.Count; i++)
        {
            var (t, x, y) = _samples[i];
            _samples[i] = (t, x + dx, y + dy);
        }
        var particles = Particles.Items;
        for (int i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            p.X += dx;
            p.Y += dy;
            particles[i] = p;
        }
    }

    // ---- Commands ----

    /// <summary>Every dance this mate knows, switched on or not: the character's own clips first, then the built-in moves.</summary>
    public IReadOnlyList<DanceMove> AllMoves() => Moves.ForCharacter(_character, _clock.Bpm);

    /// <summary>
    /// The dances this mate does: its own and the built-in ones, less any that are switched
    /// off. Never empty, because some built-in move is always on.
    /// </summary>
    public IReadOnlyList<DanceMove> AvailableMoves()
    {
        var builtIn = _settings.BuiltInMoves();
        return AllMoves().Where(m => m.Clip == null ? builtIn.Contains(m) : _settings.MoveEnabled(KeyOf(m))).ToList();
    }

    /// <summary>
    /// How a move is named in the settings: a built-in move by its id, the character's own
    /// dance by the character and its clip, as its clips are no one else's.
    /// </summary>
    public string KeyOf(DanceMove move) => Moves.KeyOf(move, _character.Id);

    /// <summary>Every action this mate's character has, switched on or not.</summary>
    public IReadOnlyList<OwnClip> AllActions() => _character.ActionClips;

    /// <summary>The character's actions, less any that are switched off. Often empty.</summary>
    public IReadOnlyList<OwnClip> AvailableActions() => AllActions().Where(a => _settings.MoveEnabled(KeyOf(a))).ToList();

    /// <summary>How an action is named in the settings, by the character and its clip.</summary>
    public string KeyOf(OwnClip action) => Moves.KeyOf(action, _character.Id);

    /// <summary>
    /// Does one of the character's actions: plays its clip once from the start, at its own
    /// speed, and then goes back to standing about. It keeps no beat, so there are no notes
    /// and no dance floor, and a dance party leaves the mate be until it is done. Being
    /// picked up, or told to sit, nap or dance, cuts it short. An action that goes somewhere
    /// takes the mate there, and is played the other way round if that is the way with
    /// room for it. It starts once its pictures have been read, so that none of it is
    /// missed; until then the mate stands as it was. False if the character has no action by
    /// that name.
    /// </summary>
    public bool DoAction(string id, bool manual = true)
    {
        var action = AllActions().FirstOrDefault(a => a.Id == id);
        if (action.Id == null) return false;
        StopOwnSession();
        _character.Prepare(action.Id);
        _action = action;
        _actionManual = manual;
        _actionInteractionFired = false;
        _awake = 0;
        _actionWaiting = true;
        _actionWait = 0;
        _actionSide = action.Travel is { } travel ? SideWithRoom(travel) : 1;
        SetState(MateState.Act, action.Seconds, 0.25);
        return true;
    }

    /// <summary>How long an action waits for its pictures before it is given up on, in seconds.</summary>
    const double LongestActionWait = 10;

    /// <summary>
    /// Which way round to play an action that travels: as it is showing now (1 as drawn, -1
    /// mirrored) if that keeps it on the screen, and if not, whichever way goes less far off it.
    /// </summary>
    int SideWithRoom(ClipTravel travel)
    {
        int now = Facing * _character.NaturalFacing < 0 ? -1 : 1;
        double lo = Left + EdgeMargin * H, hi = Right - EdgeMargin * H;
        double Over(int side)
        {
            double a = FootX + side * travel.Min * H, b = FootX + side * travel.Max * H;
            return Math.Max(0, lo - Math.Min(a, b)) + Math.Max(0, Math.Max(a, b) - hi);
        }
        return Over(-now) < Over(now) - 1 ? -now : now;
    }

    /// <summary>Does one of the actions that are switched on, picked at random. False if there are none.</summary>
    public bool StartRandomAction(bool manual = true)
    {
        var pool = AvailableActions();
        return pool.Count > 0 && DoAction(pool[_rng.Next(pool.Count)].Id, manual);
    }

    public void StartDance(IEnumerable<DanceMove> moves, bool manual = true)
    {
        var list = moves.ToList();
        // The later moves are still beats away: time for their pictures to be fetched.
        foreach (var move in list) _character.Prepare(move.Clip ?? _character.BuiltInDanceClip);
        var session = DanceSession.FromList(_clock.Beat, list);
        if (session != null)
        {
            BeginSession(session);
            _danceManual = manual;
        }
    }

    public void StartRandomDance(int count = 4, bool allowTravel = true, bool manual = true)
    {
        var pool = AvailableMoves().Where(m => allowTravel || !m.Travels).ToList();
        var picks = new List<DanceMove>();
        while (picks.Count < count && pool.Count > 0)
        {
            var pick = pool[_rng.Next(pool.Count)];
            pool.Remove(pick);
            picks.Add(pick);
        }
        StartDance(picks, manual);
    }

    public void StopDance()
    {
        if (State != MateState.Dance) return;
        LeaveGathering(rest: true);
        StopOwnSession();
        SetState(MateState.Idle, RandomIdle(), 0.3);
    }

    public void Sit()
    {
        StopOwnSession();
        _character.Prepare("sit");
        SetState(MateState.Sit, 6 + _rng.NextDouble() * 8, 0.35);
    }

    public void Sleep()
    {
        StopOwnSession();
        _zzzIn = 0.8;
        _character.Prepare("sleep");
        SetState(MateState.Sleep, 25 + _rng.NextDouble() * 30, 0.5);
    }

    public void Wake()
    {
        _awake = 0;
        SetState(MateState.Idle, RandomIdle(), 0.3);
    }

    public void BeginDrag()
    {
        // The user's hand always wins: whatever another mate set off is over at once.
        CancelReaction();
        StopOwnSession();
        _dragX = FootX;
        _dragY = FootY;
        _swing = _swingV = _dragSpeed = 0;
        _samples.Clear();
        // Queue drag ahead of fall so the clip being drawn right now decodes first.
        _character.Prepare("drag");
        // What is carried is dropped sooner or later.
        _character.Prepare("fall");
        SetState(MateState.Drag, 0, 0.12);
    }

    public void DragTo(double footX, double footY)
    {
        _dragX = footX;
        _dragY = footY;
    }

    public void EndDrag()
    {
        if (State != MateState.Drag) return;
        double vx = 0, vy = 0;
        if (_samples.Count >= 2)
        {
            var a = _samples[0];
            var b = _samples[^1];
            double span = b.T - a.T;
            if (span > 0.015)
            {
                vx = (b.X - a.X) / span;
                vy = (b.Y - a.Y) / span;
            }
        }
        double limit = 26 * H;
        vx = Math.Clamp(vx, -limit, limit);
        vy = Math.Clamp(vy, -limit, limit);
        _awake = 0;

        if (!_settings.Gravity || _baseY >= Floor - 1)
        {
            if (_baseY > Floor) _baseY = Floor;
            _impact = 0.35;
            _landT = 0;
            SetState(MateState.Idle, RandomIdle(), 0.2);
        }
        else
        {
            Drop(vx, vy);
        }
    }

    /// <summary>A single click: a happy little hop.</summary>
    public void Poke()
    {
        Emit(Fx.Hearts);
        Nudge();
    }

    /// <summary>
    /// A hop to catch the eye, as when the mate has a reminder to hold up. A mate that is
    /// asleep wakes up for it, and one that is sitting stands up.
    /// </summary>
    public void Nudge()
    {
        _pokeT = 0;
        if (State == MateState.Sleep) Wake();
        else if (State == MateState.Sit) SetState(MateState.Idle, RandomIdle(), 0.3);
    }

    /// <summary>Ways to catch the eye (see <see cref="Alert"/>): a hop, a dance picked at random, or one of the character's own actions.</summary>
    public const string AlertHop = "hop", AlertDance = "dance", AlertAction = "action";

    /// <summary>How long the hop of <see cref="Nudge"/> takes, in seconds.</summary>
    const double HopSeconds = 0.9;

    /// <summary>
    /// True while the mate is still at what <see cref="Alert"/> had it do: dancing, in the
    /// middle of an action, or in its hop. (Whatever started the dance or the action: a
    /// mate that is busy is not asked again.)
    /// </summary>
    public bool CatchingTheEye => State is MateState.Dance or MateState.Act || _pokeT < HopSeconds;

    /// <summary>True while the mate is in the hand or in the air, where all it can do to catch the eye is hop.</summary>
    public bool InHandOrAir => State is MateState.Drag or MateState.Fall;

    /// <summary>
    /// True while nothing energetic or transitional is going on, so the host window can safely
    /// skip frames: resting in Idle, Sit or Sleep with low energy, no active pose blend, hop,
    /// landing bounce, posture settle, turn flip, floor shove or gathering greeting, loose parts
    /// nearly at rest, and no fast particles (anything other than floating sleep Zs).
    /// </summary>
    public bool IsCalm
    {
        get
        {
            if (State is not (MateState.Idle or MateState.Sit or MateState.Sleep) || Energy >= 0.02)
                return false;
            if (_blendT < _blendDur || _pokeT < HopSeconds || _landT < 1.2
                || _settleT < SettleSeconds || _turnT < TurnSeconds
                || Math.Abs(_shove) > 0.02 * H || _gathering != null
                || Math.Abs(Trail) > 0.5 || Math.Abs(_trailV) > 0.5)
                return false;
            var items = Particles.Items;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind != ParticleKind.Zzz) return false;
            return true;
        }
    }

    /// <summary>
    /// Catches the eye for a reminder the way the user chose: <see cref="AlertHop"/>, the hop
    /// of <see cref="Nudge"/>; <see cref="AlertDance"/>, one of the dances that are switched
    /// on, picked at random from those that stay on the spot; <see cref="AlertAction"/>, one
    /// of the character's actions that are switched on; or one dance or action by its key
    /// (<see cref="KeyOf(DanceMove)"/>), which was asked for by name and so is done whether it
    /// is switched on or not. A mate that is asleep or sitting gets up for any of them. A mate
    /// that cannot do what was chosen (its character has no such dance or action, or it is in
    /// the hand or in the air) hops instead. Returns what it did: "hop", "dance" or "action".
    /// (The reminders call it, on the desktop and on the phone; this knows nothing of them.)
    /// </summary>
    public string Alert(string how)
    {
        if (State is not (MateState.Drag or MateState.Fall))
        {
            if (how == AlertDance)
            {
                var pool = AvailableMoves().Where(m => !m.Travels).ToList();
                if (pool.Count > 0)
                {
                    StartDance([pool[_rng.Next(pool.Count)]]);
                    return AlertDance;
                }
            }
            else if (how == AlertAction)
            {
                if (StartRandomAction()) return AlertAction;
            }
            else if (how is not ("" or AlertHop))
            {
                if (AllMoves().FirstOrDefault(m => string.Equals(KeyOf(m), how, StringComparison.OrdinalIgnoreCase)) is { } move)
                {
                    StartDance([move]);
                    return AlertDance;
                }
                var action = AllActions().FirstOrDefault(a => string.Equals(KeyOf(a), how, StringComparison.OrdinalIgnoreCase));
                if (action.Id != null && DoAction(action.Id)) return AlertAction;
            }
        }
        Nudge();
        return AlertHop;
    }

    public void SetHover(bool hover, double lookX = 0, double lookY = 0)
    {
        _hover = hover;
        _lookX = Math.Clamp(lookX, -1, 1);
        _lookY = Math.Clamp(lookY, -1, 1);
    }

    // ---- Simulation ----

    public void Update(double dt)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        _time += dt;
        _stateTime += dt;
        _clipTime += dt;
        _awake += dt;
        Beat = _clock.Beat;

        if (_bumpRest > 0) _bumpRest -= dt;
        if (_mingleRest > 0) _mingleRest -= dt;
        if (Crowd is { Mates.Count: > 1 } crowd)
        {
            if (_settings.Collide) Collide(crowd, dt);
            Mingle(crowd);
        }
        else if (_gathering != null)
        {
            LeaveGathering(rest: false);
        }

        bool onFloor = State is MateState.Idle or MateState.Walk or MateState.Sit or MateState.Sleep or MateState.Dance or MateState.Act;
        if (onFloor)
        {
            // Shoved along the floor, it slides a little way and stops.
            if (Math.Abs(_shove) > 0.02 * H)
            {
                _baseX += _shove * dt;
                _shove *= Math.Exp(-7 * dt);
            }
            else
            {
                _shove = 0;
            }

            // The floor can move: gravity toggled, taskbar resized, or dropped on another monitor.
            if (_baseY > Floor) _baseY = Floor;
            else if (_settings.Gravity && _baseY < Floor - 1) Drop();

            // A mate in the middle of an action finishes it before it joins in.
            if (_conductor.PartyOn && _conductor.Session is { } party && !ReferenceEquals(_session, party)
                && State is not (MateState.Fall or MateState.Act))
                BeginSession(party);
        }

        var target = MoveFrame.Neutral;
        string clip = "idle";
        switch (State)
        {
            case MateState.Idle:
                target = IdleFrame();
                if (_gathering is { } gathering) Greet(gathering, ref target, dt);
                else if (_stateTime >= _stateDuration) ChooseNext();
                break;
            case MateState.Walk:
                target = WalkFrame(dt);
                clip = "walk";
                break;
            case MateState.Sit:
                target = SitFrame();
                clip = "sit";
                if (_stateTime >= _stateDuration) SetState(MateState.Idle, RandomIdle(), 0.35);
                break;
            case MateState.Sleep:
                target = SleepFrame(dt);
                clip = "sleep";
                if (_stateTime >= _stateDuration) Wake();
                break;
            case MateState.Dance:
                target = DanceFrame(dt, out clip);
                break;
            case MateState.Act:
                target = ActFrame(dt, out clip);
                break;
            case MateState.Drag:
                target = DragFrame(dt);
                clip = "drag";
                break;
            case MateState.Fall:
                target = FallFrame(dt);
                clip = "fall";
                break;
            case MateState.React:
                target = ReactFrame(dt, out clip);
                break;
        }

        bool coming = _character.Readiness(clip) == ClipReadiness.Coming;
        if (clip != _clip)
        {
            _clip = clip;
            _clipTime = 0;
            _clipComing = coming;
        }
        else if (_clipComing && !coming)
        {
            // Its own frames have just arrived to take over from idle: start from the first frame,
            // and blend out any stand-in motion (such as the walk waddle).
            _clipComing = false;
            _clipTime = 0;
            BlendPose(0.12);
        }

        MoveFrame frame;
        if (_blendT < _blendDur)
        {
            _blendT += dt;
            frame = MoveFrame.Lerp(_blendFrom, target, InOut(_blendT / _blendDur));
        }
        else
        {
            frame = target;
        }
        _last = frame;

        // Short-lived reactions layered on top of whatever the state is doing.
        if (_landT < 1.2)
        {
            _landT += dt;
            frame.Body.Squash(0.24 * _impact * Decay(_landT, 7) * Math.Cos(_landT * 13));
        }
        if (_pokeT < HopSeconds)
        {
            _pokeT += dt;
            double hop = Arc(_pokeT / 0.38);
            frame.Body.Y += 0.14 * hop;
            frame.Body.Squash(-0.05 * hop + 0.10 * Decay(_pokeT - 0.38, 9) * (_pokeT > 0.38 ? 1 : 0));
            if (State != MateState.Sleep) frame.Limbs.Face = Face.Love;
        }
        if (_settleT < SettleSeconds)
        {
            _settleT += dt;
            double u = Span(_settleT, 0, SettleSeconds);
            frame.Body.Squash(_settleAmount * (1 - InOut(u)) * Math.Cos(u * Math.PI * 0.85));
        }

        _blinkIn -= dt;
        if (_blinkIn <= 0)
        {
            _blinkT = 0.13;
            _blinkIn = 2.4 + _rng.NextDouble() * 3.2;
        }
        if (_blinkT > 0)
        {
            _blinkT -= dt;
            frame.Limbs.EyeOpen = Math.Min(frame.Limbs.EyeOpen, 0.08);
        }

        // Nothing takes a mate below the floor: not where it is, and not what it is doing there.
        if (_settings.Floor)
        {
            if (_baseY > Floor) _baseY = Floor;
            if (frame.Body.Y < 0) frame.Body.Y = 0;
        }

        if (frame.Body.Facing != 0 && frame.Body.Facing != Facing)
        {
            Facing = frame.Body.Facing;
            // Full-scene actions (an apple tree or bowl beside the mate) mirror from frame 0
            // rather than card-flipping the scene; everything else turns round smoothly.
            if (State != MateState.Act)
                _turnT = _turnT < TurnSeconds ? TurnSeconds - _turnT : 0;
        }
        if (_turnT < TurnSeconds)
        {
            _turnT += dt;
            if (_turnT < TurnSeconds && Math.Abs(frame.Body.Turn) < 1)
            {
                double u = _turnT / TurnSeconds;
                frame.Body.Turn += 180 * (1 - InOut(u));
                frame.Body.Squash(-0.025 * Arc(u));
            }
        }
        Body = frame.Body;
        Limbs = frame.Limbs;

        double x = _baseX + frame.Body.X * H;
        if (State != MateState.Drag) x = ClampX(x);
        FootX = x;
        FootY = _baseY;

        // The other mates find this one by what is here.
        _bus?.UpdateSnapshot(Snapshot());

        // Loose parts lag behind sideways movement, on a soft spring.
        double speed = dt > 0 ? (FootX - _prevFootX) / dt / H : 0;
        _prevFootX = FootX;
        double trailTarget = Math.Clamp(-speed * 16 - frame.Body.Lean * 0.6, -55, 55);
        _trailV += ((trailTarget - Trail) * 70 - _trailV * 9) * dt;
        Trail = Math.Clamp(Trail + _trailV * dt, -70, 70);

        Energy = Lerp(Energy, State == MateState.Dance ? 1 : 0, 1 - Math.Exp(-dt * 5));

        if (State == MateState.Dance && _settings.Effects)
        {
            long whole = (long)Math.Floor(Beat);
            if (whole != _lastNoteBeat)
            {
                _lastNoteBeat = whole;
                EmitNote(whole % 2 == 0 ? 1 : -1);
            }
        }

        Particles.Update(dt);
    }

    double ClampX(double x)
    {
        double lo = Left + EdgeMargin * H, hi = Right - EdgeMargin * H;
        return hi > lo ? Math.Clamp(x, lo, hi) : (Left + Right) / 2;
    }

    double RandomIdle() => 2.5 + _rng.NextDouble() * 5;

    void SetState(MateState state, double duration, double blend)
    {
        // Leaving a reaction by any other route (a menu, being dropped or knocked) ends it
        // here, so no wind or forced clip is left hanging over the mate's next state.
        if (state != MateState.React) CancelReaction();
        if (state != MateState.Act && _castingSurf) CancelCastingSurf();
        StartBlend(blend);
        // Leaving the dance floor always drops the session, so a party can pull the mate back in later.
        if (state != MateState.Dance) _session = null;
        // Standing and dancing are what is done at a get-together; anything else is leaving it.
        if (state is not (MateState.Idle or MateState.Dance)) LeaveGathering(rest: true);
        if (state != MateState.Walk) _visiting = null;
        if (state == MateState.Act) _turnT = TurnSeconds;
        if (!_character.IsRigged && state != State
            && State is not (MateState.Drag or MateState.Fall)
            && state is not (MateState.Drag or MateState.Fall)
            && _pokeT >= 0.05 && _landT >= 0.4)
        {
            bool wasLow = State is MateState.Sit or MateState.Sleep;
            bool nowLow = state is MateState.Sit or MateState.Sleep;
            if (wasLow != nowLow)
            {
                _settleAmount = nowLow ? 0.075 : 0.085;
                _settleT = 0;
            }
            else if (State == MateState.Walk || state == MateState.Walk || state == MateState.Act)
            {
                _settleAmount = 0.035;
                _settleT = 0;
            }
        }
        State = state;
        _stateTime = 0;
        _stateDuration = duration;
    }

    /// <summary>Freezes the current pose as the start of a cross-fade and makes "here" the new origin.</summary>
    void StartBlend(double seconds)
    {
        _baseX = FootX;
        BlendPose(seconds);
    }

    /// <summary>Cross-fades from the last drawn pose into a new sub-phase without moving the mate's origin.</summary>
    void BlendPose(double seconds)
    {
        _blendFrom = _last;
        _blendFrom.Body = _last.Body.Settled();
        _blendT = 0;
        _blendDur = seconds;
    }

    void StopOwnSession()
    {
        // A routine it shares with others, the party's or a get-together's, goes on without it.
        if (_session != null && !ReferenceEquals(_session, _conductor.Session) && !ReferenceEquals(_session, _gathering?.Session))
            _session.Stop();
        _session = null;
    }

    void BeginSession(DanceSession session)
    {
        // Any dance but the get-together's own is a reason to leave it.
        if (!ReferenceEquals(session, _gathering?.Session)) LeaveGathering(rest: true);
        _session = session;
        _seenSerial = -1;
        _awake = 0;
        // A dance the party or a get-together started was not asked for by the user.
        _danceManual = false;
        _character.Prepare(session.Current.Clip ?? _character.BuiltInDanceClip);
        if (State != MateState.Dance) SetState(MateState.Dance, 0, 0.2);
    }

    void ChooseNext()
    {
        double r = _rng.NextDouble();
        // Sometimes the walk it would have gone on is over to another mate.
        if (_settings.Wander && r < 0.16 && TryVisit()) return;
        if (_settings.Wander && r < 0.45 && TryStartWalk()) return;
        if (_settings.AutoDance && r < 0.63)
        {
            StartRandomDance(1 + _rng.Next(2), manual: false);
            return;
        }
        // A character with no actions sits down instead, as it always has.
        if (_settings.AutoActions && r is >= 0.63 and < 0.68 && StartRandomAction(manual: false)) return;
        if (r < 0.78) Sit();
        else if (r < 0.86 && _awake > 120) Sleep();
        else SetState(MateState.Idle, RandomIdle(), 0);
    }

    bool TryStartWalk()
    {
        double lo = Left + EdgeMargin * H, hi = Right - EdgeMargin * H;
        if (hi - lo < H) return false;
        double target = lo + _rng.NextDouble() * (hi - lo);
        if (Math.Abs(target - _baseX) < 0.8 * H) return false;
        _walkTarget = target;
        _walkPhase = 0;
        _character.Prepare("walk");
        SetState(MateState.Walk, 0, 0.2);
        return true;
    }

    void ApplyHover(ref MoveFrame f)
    {
        if (!_hover) return;
        f.Limbs.Face = Face.Happy;
        f.Limbs.LookX = _lookX;
        f.Limbs.LookY = _lookY;
    }

    MoveFrame IdleFrame()
    {
        var f = MoveFrame.Neutral;
        double breath = Math.Sin(_time * 1.9);
        f.Body.Squash(0.012 * breath);
        f.Limbs.ArmL = f.Limbs.ArmR = 12 + 2.5 * breath;
        f.Limbs.HeadTilt = 5 * Math.Sin(_time * 0.43) * Math.Sin(_time * 0.17);
        f.Limbs.HeadBob = 0.004 * breath;
        f.Limbs.LookX = 0.6 * Math.Sin(_time * 0.31) * Math.Sin(_time * 0.11);
        ApplyHover(ref f);
        return f;
    }

    MoveFrame WalkFrame(double dt)
    {
        // Walking over to another mate, it heads for wherever that one is now.
        if (_visiting is { } friend)
        {
            if (friend.OpenTo(this)) _walkTarget = ClampX(friend.FootX + _visitSide * MeetingGap(friend));
            else _visiting = null;
        }
        double dx = _walkTarget - _baseX;
        int d = dx >= 0 ? 1 : -1;
        double step = WalkSpeed * H * dt;
        if (Math.Abs(dx) <= step)
        {
            _baseX = _walkTarget;
            FootX = ClampX(_baseX);
            SetState(MateState.Idle, RandomIdle(), 0.25);
            return IdleFrame();
        }

        _baseX += d * step;
        _walkPhase += dt * 1.9;
        double s = Math.Sin(_walkPhase * Tau);

        var f = MoveFrame.Neutral;
        f.Body.Facing = d;
        if (_character.IsRigged)
        {
            f.Body.Y = 0.025 * Math.Abs(s);
            f.Body.Lean = d * 3;
            f.Limbs.LegL = 3 + 10 * Math.Max(0, s); f.Limbs.LiftL = 0.5 * Math.Max(0, s);
            f.Limbs.LegR = 3 + 10 * Math.Max(0, -s); f.Limbs.LiftR = 0.5 * Math.Max(0, -s);
            f.Limbs.ArmL = 16 + 14 * s; f.Limbs.ArmR = 16 - 14 * s;
            f.Limbs.ElbowL = f.Limbs.ElbowR = 28;
            f.Limbs.HeadTilt = 3 * s;
            f.Limbs.LookX = d * 0.7;
        }
        else if (!_character.HasClip("walk") || _character.Readiness("walk") != ClipReadiness.Ready)
        {
            // No walk animation ready yet: waddle the still image instead of sliding rigidly.
            f.Body.Lean = 6 * s;
            f.Body.Y = 0.035 * Math.Abs(s);
            f.Body.Squash(0.03 * Math.Cos(_walkPhase * 2 * Tau));
        }
        return f;
    }

    MoveFrame SitFrame()
    {
        var f = MoveFrame.Neutral;
        double breath = Math.Sin(_time * 1.7);
        f.Limbs.Crouch = 1;
        f.Limbs.LegL = f.Limbs.LegR = 68;
        f.Limbs.ArmL = f.Limbs.ArmR = 28;
        f.Limbs.ElbowL = f.Limbs.ElbowR = -40;
        f.Limbs.HeadTilt = 4 * Math.Sin(_time * 0.6);
        bool fake = !_character.IsRigged && (!_character.HasClip("sit") || _character.Readiness("sit") == ClipReadiness.Lost);
        f.Body.Squash(0.012 * breath + (fake ? 0.10 : 0));
        ApplyHover(ref f);
        return f;
    }

    MoveFrame SleepFrame(double dt)
    {
        var f = MoveFrame.Neutral;
        double breath = Math.Sin(_time * 1.1);
        bool fake = !_character.IsRigged && (!_character.HasClip("sleep") || _character.Readiness("sleep") == ClipReadiness.Lost);
        f.Limbs.Crouch = 1;
        f.Limbs.LegL = f.Limbs.LegR = 68;
        f.Limbs.ArmL = f.Limbs.ArmR = 20;
        f.Limbs.ElbowL = f.Limbs.ElbowR = -20;
        f.Limbs.HeadTilt = 13 + 2 * breath;
        f.Limbs.HeadBob = -0.02;
        f.Limbs.EyeOpen = 0;
        f.Limbs.Face = Face.Sleepy;
        f.Body.Squash(0.02 * breath + (fake ? 0.14 : 0));
        if (fake) f.Body.Lean = 7;

        _zzzIn -= dt;
        if (_zzzIn <= 0 && _settings.Effects)
        {
            _zzzIn = 1.5;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Zzz,
                X = FootX + 0.22 * H, Y = FootY - 0.75 * H,
                Vx = 0.10 * H, Vy = -0.22 * H,
                Life = 2.4, MaxLife = 2.4, Size = 0.07, Color = 0xFFB9C4FF,
                Wobble = _rng.NextDouble() * Tau,
            });
        }
        return f;
    }

    MoveFrame ActFrame(double dt, out string clip)
    {
        clip = "idle";
        if (_actionWaiting)
        {
            // Its pictures are still being read: stand as before until they are there. If
            // they cannot be read, or are taking for ever, there is nothing to act out.
            _actionWait += dt;
            var pictures = _character.Readiness(_action.Id);
            if (pictures != ClipReadiness.Ready)
            {
                if (pictures == ClipReadiness.Coming && _actionWait < LongestActionWait) _stateTime = 0;
                else SetState(MateState.Idle, RandomIdle(), 0);
                return IdleFrame();
            }
            _actionWaiting = false;
            StartBlend(0.2);
            // Straight from the first frame, even when it is the same action again.
            _stateTime = 0;
            _clip = _action.Id;
            _clipTime = 0;
        }

        clip = _action.Id;
        // Once the clip has got to the frame the pack named, it does what that says to the others.
        if (!_actionInteractionFired && _action.Interaction is { } interaction)
        {
            double trigger = interaction.TriggerTimeFor(_action);
            if (_settings.AllowInteractions && Bus != null && _stateTime >= trigger)
            {
                _actionInteractionFired = true;
                FireInteraction(interaction, _action.Id, _action.Sound, _actionManual);
            }
        }
        if (_stateTime >= _stateDuration)
        {
            // Where it has got to is where it now stands.
            SetState(MateState.Idle, RandomIdle(), 0.3);
            return IdleFrame();
        }

        // The clip has all the motion in it, so the app adds none of its own, bar taking
        // the mate where the action goes.
        var f = MoveFrame.Neutral;
        if (_action.Travel is { } travel)
        {
            f.Body.X = _actionSide * travel.At(_stateTime);
            f.Body.Facing = _actionSide * _character.NaturalFacing;
        }
        return f;
    }

    MoveFrame DanceFrame(double dt, out string clip)
    {
        clip = "idle";
        var s = _session;
        if (s == null)
        {
            SetState(MateState.Idle, RandomIdle(), 0.3);
            return IdleFrame();
        }

        s.Update(Beat);
        if (s.Finished)
        {
            if (ReferenceEquals(s, _gathering?.Session)) LeaveGathering(rest: true);
            _session = null;
            SetState(MateState.Idle, RandomIdle(), 0.3);
            return IdleFrame();
        }

        double t = Beat - s.StartBeat;
        if (s.Serial != _seenSerial)
        {
            _seenSerial = s.Serial;
            StartBlend(Math.Min(0.3, 0.35 * 60 / _clock.Bpm));
            _moveDir = PickDirection(s);
            _prevMoveT = t - 1e-6;
            _danceClipTime = 0;
            _danceInteractionFired = false;
            _character.Prepare(s.Current.Clip ?? _character.BuiltInDanceClip);
            if (s.Current.Clip != null) _clipTime = 0;
        }
        _danceClipTime += dt;

        var f = s.Current.Eval(t, _moveDir);
        if (_settings.Effects)
        {
            foreach (var (beat, kind) in s.Current.Effects)
                if (beat > _prevMoveT && beat <= t) Emit(kind);
        }
        _prevMoveT = t;
        clip = s.Current.Clip ?? _character.BuiltInDanceClip;

        // A dance's own clip can do something to the others too, once, at the frame it names.
        if (!_danceInteractionFired && s.Current.Interaction is { } interaction)
        {
            double trigger = interaction.TriggerSeconds is { } seconds
                ? Math.Clamp(seconds, 0, s.Current.FrameEnds is { Length: > 0 } ends ? ends[^1] : seconds)
                : ClipInteraction.TriggerTimeFor(s.Current.FrameEnds, s.Current.FrameEnds is { Length: > 0 } e ? e[^1] : 0, interaction.TriggerFrame);
            if (_settings.AllowInteractions && Bus != null && _danceClipTime >= trigger)
            {
                _danceInteractionFired = true;
                FireInteraction(interaction, s.Current.Id, s.Current.Sound, _danceManual);
            }
        }
        return f;
    }

    /// <summary>Travelling moves head towards whichever side has room for them.</summary>
    int PickDirection(DanceSession s)
    {
        double roomRight = Right - EdgeMargin * H - FootX, roomLeft = FootX - Left - EdgeMargin * H;
        bool shared = ReferenceEquals(s, _conductor.Session) || ReferenceEquals(s, _gathering?.Session);
        int preferred = shared ? s.Dir : roomRight >= roomLeft ? 1 : -1;
        if (!s.Current.Travels) return preferred;

        double need = Math.Abs(s.Current.NetTravel(1)) * H;
        double Room(int d) => d > 0 ? roomRight : roomLeft;
        if (Room(preferred) >= need) return preferred;
        if (Room(-preferred) >= need) return -preferred;
        return roomRight >= roomLeft ? 1 : -1;
    }

    MoveFrame DragFrame(double dt)
    {
        double vx = dt > 0 ? (_dragX - _baseX) / dt : 0;
        _dragSpeed = Lerp(_dragSpeed, vx, 1 - Math.Exp(-dt * 18));
        _baseX = _dragX;
        // Carried down past the floor, it stays on the floor and is slid along it.
        _baseY = _settings.Floor ? Math.Min(_dragY, Floor) : _dragY;
        _samples.Add((_time, _baseX, _baseY));
        while (_samples.Count > 2 && _time - _samples[0].T > 0.12) _samples.RemoveAt(0);

        // Held by the scruff, the feet swing out behind the direction of travel.
        double target = Math.Clamp(vx / H * 9, -40, 40);
        _swingV += ((target - _swing) * 90 - _swingV * 9) * dt;
        _swing = Math.Clamp(_swing + _swingV * dt, -60, 60);

        var f = MoveFrame.Neutral;
        f.Body.Spin = _swing;
        f.Body.Squash(-0.04);
        f.Limbs.ArmL = f.Limbs.ArmR = 26 + Math.Abs(_swing) * 0.4;
        f.Limbs.LegL = 6 - _swing * 0.3;
        f.Limbs.LegR = 6 + _swing * 0.3;
        f.Limbs.LiftL = f.Limbs.LiftR = 0.15;
        f.Limbs.HeadTilt = -_swing * 0.3;
        f.Limbs.Face = Face.Wide;
        return f;
    }

    MoveFrame FallFrame(double dt)
    {
        _vy += GravityAccel * H * dt;
        _vx *= Math.Exp(-0.4 * dt);
        _baseX += _vx * dt;
        _baseY += _vy * dt;

        double lo = Left + EdgeMargin * H, hi = Right - EdgeMargin * H;
        if (hi > lo)
        {
            if (_baseX < lo) { _baseX = lo; _vx = Math.Abs(_vx) * 0.55; }
            else if (_baseX > hi) { _baseX = hi; _vx = -Math.Abs(_vx) * 0.55; }
        }
        if (_baseY < Top + H && _vy < 0)
        {
            _baseY = Top + H;
            _vy = Math.Abs(_vy) * 0.3;
        }

        double spinTarget = Math.Clamp(_vx / H * 6, -35, 35);
        _swingV += ((spinTarget - _swing) * 60 - _swingV * 8) * dt;
        _swing += _swingV * dt;

        var f = MoveFrame.Neutral;
        f.Body.Spin = _swing;
        f.Body.Squash(-0.05);
        f.Limbs.ArmL = 150 + 20 * Math.Sin(_time * 18);
        f.Limbs.ArmR = 150 + 20 * Math.Sin(_time * 18 + 2);
        f.Limbs.LegL = 10 + 10 * Math.Sin(_time * 14);
        f.Limbs.LegR = 10 + 10 * Math.Sin(_time * 14 + 3);
        f.Limbs.Face = Face.Wide;

        if (_baseY >= Floor)
        {
            _baseY = Floor;
            if (_vy > 5.5 * H)
            {
                // A hard landing gets one bounce.
                _vy = -_vy * 0.36;
                _vx *= 0.7;
                Emit(Fx.Stomp);
            }
            else
            {
                _impact = Math.Clamp(_vy / (6 * H), 0.3, 1);
                _landT = 0;
                _vx = _vy = 0;
                Emit(Fx.Stomp);
                SetState(MateState.Idle, 1.2 + _rng.NextDouble() * 2, 0.18);
            }
        }
        return f;
    }

    // ---- Being set off by another mate ----

    /// <summary>
    /// Sends what this mate's clip does to the others over the bus, and asks for its sound.
    /// A gust of wind is drawn as well when the user asked for it, or when there is another
    /// mate on this screen for it to blow.
    /// </summary>
    void FireInteraction(ClipInteraction interaction, string clipId, string? sound, bool manual)
    {
        if (Bus is not { } bus) return;
        if (sound is { Length: > 0 } sfx) SoundRequested?.Invoke(sfx);
        int facing = interaction.IsSurfWave && _action.Travel != null
            ? (_actionSide * _character.NaturalFacing >= 0 ? 1 : -1)
            : Facing;
        var message = new MateEffectMessage(MateId, _character.Id, clipId, interaction, MonitorIndex, facing,
            CurrentBoundsDip(), manual, _time, null, sound);
        bool sent = bus.Broadcast(message);
        if (interaction.IsWindGust
            && (manual || sent || bus.GetOtherMates(MateId).Any(m => m.MonitorIndex == MonitorIndex)))
            BreezeTriggered?.Invoke(message);
        if (interaction.IsElectricShock && (manual || sent))
            ShockTriggered?.Invoke(message);
        if (interaction.IsSurfWave
            && (manual || sent || bus.GetOtherMates(MateId).Any(m => m.MonitorIndex == MonitorIndex)))
        {
            _castingSurf = true;
            SurfTriggered?.Invoke(message);
        }
        if (interaction.IsSlamBounce
            && (manual || sent || bus.GetOtherMates(MateId).Any(m => m.MonitorIndex == MonitorIndex)))
            SlamTriggered?.Invoke(message);
    }

    void CancelCastingSurf()
    {
        if (!_castingSurf) return;
        _castingSurf = false;
        SurfCancelled?.Invoke();
    }

    /// <summary>
    /// Another mate did something that may reach this one. It is ignored when the user has
    /// switched interactions off, when it is from this mate itself, while this one is in the
    /// user's hand, when this one is not among the targets, or when what it is doing may not
    /// be interrupted.
    /// </summary>
    void HandleEffect(MateEffectMessage message)
    {
        if (!_settings.AllowInteractions) return;
        if (message.SourceMateId == MateId) return;                  // the caster is immune to its own
        if (State == MateState.Drag) return;                          // the hand wins
        if (message.TargetMateIds is { } targets && !targets.Contains(MateId)) return;
        // A reaction already running for the same push type is not stacked.
        if (_wind != null && message.Interaction.IsWindGust) return;
        if (_shock != null && message.Interaction.IsElectricShock) return;
        if (_surf != null && message.Interaction.IsSurfWave) return;
        if (_slam != null && message.Interaction.IsSlamBounce)
        {
            StartSlamBounce(message);
            return;
        }
        if (!MayInterrupt(message.Interaction)) return;

        if (message.Interaction.IsWindGust) StartWindGust(message);
        else if (message.Interaction.IsElectricShock) StartElectricShock(message);
        else if (message.Interaction.IsSurfWave) StartSurfWave(message);
        else if (message.Interaction.IsSlamBounce) StartSlamBounce(message);
        else StartForcedClip(message);
    }

    /// <summary>Whether what this mate is doing is one the interaction may interrupt.</summary>
    bool MayInterrupt(ClipInteraction interaction)
    {
        var states = interaction.Interrupts;
        if (states == null)
        {
            // No list of its own: a gust, shock, wave, or slam may interrupt anything but the hand
            // (and one already running), which is seen to above; a forced clip the usual states.
            if (interaction.IsWindGust || interaction.IsElectricShock || interaction.IsSurfWave || interaction.IsSlamBounce) return true;
            states = ClipInteraction.DefaultInterruptStates;
        }
        if (states.Count == 0) return true;
        string name = StateName(State);
        // A nap and being asleep are the same thing, whichever word the pack uses.
        if (name == "sleep") return states.Contains("sleep") || states.Contains("nap");
        return states.Contains(name);
    }

    /// <summary>What a state is called in a pack's list of the states an interaction may interrupt.</summary>
    public static string StateName(MateState state) => state switch
    {
        MateState.Idle => "idle",
        MateState.Walk => "walk",
        MateState.Sit => "sit",
        MateState.Sleep => "sleep",
        MateState.Dance => "dance",
        MateState.Act => "act",
        MateState.Drag => "drag",
        MateState.Fall => "fall",
        _ => "react",
    };

    /// <summary>
    /// The first clip in <paramref name="chain"/> that <paramref name="character"/> has,
    /// looking for each name as it is, as a dance, as an action, as the ending of one of its
    /// own clips ("brr" finds dance_brr), and by the usual other names for things ("stand"
    /// is idle, "nap" is sleep). Null when it has none of them: a mate drawn in code has no
    /// clips, and reacts by posing instead.
    /// </summary>
    public static string? ResolveReactionClip(ICharacter character, IReadOnlyList<string>? chain)
    {
        if (chain == null) return null;
        foreach (var raw in chain)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string k = raw.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (k.Length == 0) continue;
            if (character.HasClip(k)) return k;
            if (character.HasClip(SpritePackLoader.DancePrefix + "_" + k)) return SpritePackLoader.DancePrefix + "_" + k;
            if (character.HasClip(SpritePackLoader.ActionPrefix + "_" + k)) return SpritePackLoader.ActionPrefix + "_" + k;
            foreach (var clip in character.DanceClips.Concat(character.ActionClips))
                if (clip.Id.EndsWith("_" + k, StringComparison.Ordinal)) return clip.Id;
            if (Alias(k) is { } alias && character.HasClip(alias)) return alias;
        }
        return null;
    }

    /// <summary>The everyday names for a clip that a pack may use instead.</summary>
    static string? Alias(string k) => k switch
    {
        "stand" or "standing" or "default" or "rest" => "idle",
        "walking" or "run" or "running" => "walk",
        "sitting" => "sit",
        "sleeping" or "nap" => "sleep",
        "dancing" => "dance",
        _ => null,
    };

    /// <summary>Plays a clip another mate forced, for a while, or poses in code if there is no such clip.</summary>
    void StartForcedClip(MateEffectMessage message)
    {
        _wind = null;
        string? resolved = ResolveReactionClip(_character, message.Interaction.FallbackChain);
        _reactClip = resolved;
        double seconds = 2.5;
        if (resolved != null)
        {
            _character.Prepare(resolved);
            var clip = _character.ActionClips.Concat(_character.DanceClips).FirstOrDefault(c => c.Id == resolved);
            if (clip.Id != null) seconds = clip.Seconds;
        }
        _reactDuration = Math.Clamp(seconds, 1.5, 4.0);
        _reactTime = 0;
        _windPhaseTime = 0;
        SetState(MateState.React, _reactDuration, 0.15);
    }

    /// <summary>Starts a gust of wind: pushed along by the breeze, then skidding to a stop or bouncing off a wall if it reaches one.</summary>
    void StartWindGust(MateEffectMessage message)
    {
        var interaction = message.Interaction;
        _wind = interaction;
        _wallImpact = interaction.WallImpact ?? new WallImpactSpec();
        _windDir = interaction.Direction.ToLowerInvariant() switch
        {
            "left" => -1,
            "right" => 1,
            _ => message.FacingSign >= 0 ? 1 : -1,
        };
        _windTargetIndex = 0;
        if (message.TargetMateIds is { } targets)
        {
            int index = 0;
            foreach (string id in targets)
            {
                if (id == MateId)
                {
                    _windTargetIndex = index;
                    break;
                }
                index++;
            }
        }
        _reactClip = _character.HasClip("walk") ? "walk" : _character.HasClip("fall") ? "fall" : _character.HasClip("drag") ? "drag" : "idle";
        _character.Prepare(_reactClip);

        double s = Scaling > 0 ? Scaling : 1;
        double loDip = (Left + EdgeMargin * H) / s, hiDip = (Right - EdgeMargin * H) / s;
        double spanDip = Math.Max(400.0, hiDip - loDip);
        double casterXDip = message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0;
        double mateXDip = FootX / s;
        double signedDx = (mateXDip - casterXDip) * _windDir;
        // Mates downwind take the full front of the gust; mates behind the caster still get nudged, just softer.
        double effectiveDist = signedDx >= 0 ? signedDx : Math.Abs(signedDx) * 1.35 + 220.0;
        double falloff = interaction.DistanceFalloffDip > 0 ? interaction.DistanceFalloffDip : Math.Max(600.0, spanDip * 0.65);
        double frac = Math.Clamp(effectiveDist / falloff, 0.0, 1.0);
        _windDistanceScale = Lerp(1.0, interaction.MinDistanceScale, frac);
        // Scale peak speed with the monitor width so a typical slide covers a sensible fraction of the desktop.
        double baseSpeed = Math.Min(interaction.MaxWindSpeedDipPerSec, Math.Clamp(0.80 * spanDip, 950.0, 1450.0));
        _windPeakSpeedDip = baseSpeed * _windDistanceScale;
        double durationSec = Math.Max(0.05, interaction.DurationMs / 1000.0);
        _windPushSeconds = Math.Min(Math.Max(0.05, interaction.GustPushMs / 1000.0), durationSec);
        _windHitWall = false;

        _windPhaseTime = 0;
        _windFlightTime = 0;
        _windVxDip = 0;
        _windVyDip = 0;
        _reactTime = 0;

        if (!SupportsWindowMovement)
        {
            // Nothing can move the mate here (some Wayland setups, the phone): it shivers
            // where it stands instead.
            EnterRecovery();
            _reactDuration = Math.Max(0.05, _wallImpact.StunMs / 1000.0);
            SetState(MateState.React, _reactDuration, 0.15);
            return;
        }

        _windPhase = WindPhase.Flight;
        _reactDuration = _windPushSeconds + 3.0 + _wallImpact.SquashMs / 1000.0 + _wallImpact.StunMs / 1000.0;
        SetState(MateState.React, _reactDuration, 0.15);
    }

    /// <summary>Starts an electric shock: brief hitstop jitter, short radial pop and hop, then static stun.</summary>
    void StartElectricShock(MateEffectMessage message)
    {
        _wind = null;
        _windHitWall = false;
        var interaction = message.Interaction;
        _shock = interaction;
        _shockSpec = interaction.Shock ?? new ShockSpec();
        double s = Scaling > 0 ? Scaling : 1;
        double casterXDip = message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0;
        double dx = FootX / s - casterXDip;
        _shockDir = dx > 0.5 ? 1 : dx < -0.5 ? -1 : (message.FacingSign >= 0 ? 1 : -1);

        _reactClip = _character.HasClip("fall") ? "fall" : _character.HasClip("drag") ? "drag" : "idle";
        _character.Prepare(_reactClip);
        _shockPhase = ShockPhase.Hitstop;
        _shockPhaseTime = 0;
        _shockVxDip = 0;
        _shockVyDip = 0;
        _shockLanded = false;
        _reactTime = 0;
        ShockSparks();

        _reactDuration = (_shockSpec.HitstopMs + _shockSpec.StunMs) / 1000.0 + 3.0;
        SetState(MateState.React, _reactDuration, 0.08);
    }

    /// <summary>The static stun after a shock knockback, showing the first matching reaction clip.</summary>
    void EnterShockStun()
    {
        _shockPhase = ShockPhase.Stun;
        _shockPhaseTime = 0;
        _shockVxDip = 0;
        _shockVyDip = 0;
        if (State == MateState.React) BlendPose(0.12);
        if (ResolveReactionClip(_character, _shockSpec.ReactionFallbackChain ?? ClipInteraction.DefaultShockReaction) is { } clip)
        {
            _reactClip = clip;
            _character.Prepare(clip);
        }
    }

    /// <summary>Prepares this mate to wait for a traveling surf wave and ride it when the crest arrives.</summary>
    void StartSurfWave(MateEffectMessage message)
    {
        if (!SupportsWindowMovement) return;
        var interaction = message.Interaction;
        var wave = interaction.Wave ?? new WaveSpec();
        int dir = interaction.Direction.ToLowerInvariant() switch
        {
            "left" => -1,
            "right" => 1,
            _ => message.FacingSign >= 0 ? 1 : -1,
        };
        double s = Scaling > 0 ? Scaling : 1;
        double originX = message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0;
        double casterW = Math.Max(60.0, message.SourceBoundsDip.Width);
        double casterH = Math.Max(80.0, message.SourceBoundsDip.Height);
        double waveW = casterW * wave.WidthScale;
        double waveH = casterH * wave.HeightScale;
        // Mates already behind the wave's starting edge are untouched.
        if ((FootX / s - originX) * dir < -0.25 * waveW) return;

        _wind = null;
        _windHitWall = false;
        _shock = null;
        _surf = interaction;
        _waveSpec = wave;
        _surfDir = dir;
        _surfWaveOriginDip = originX;
        _surfWaveSpeedDip = wave.SpeedDipPerSec;
        _surfWaveWidthDip = waveW;
        _surfWaveHeightDip = waveH;
        _surfWaveDurationSec = Math.Max(0.4, interaction.DurationMs / 1000.0);
        _surfPhase = SurfPhase.WaitingForWave;
        _surfPhaseTime = 0;
        _surfWaveElapsed = 0;
        _surfRideElapsed = 0;
        _surfVxDip = 0;
        _surfVyDip = 0;
        _surfYOffsetDip = 0;
        _reactClip = "idle";
        _reactTime = 0;
        _reactDuration = _surfWaveDurationSec + 4.0;
        SetState(MateState.React, _reactDuration, 0.08);
    }

    /// <summary>Starts or stacks a floor shockwave bounce triggered by another mate's body slam.</summary>
    void StartSlamBounce(MateEffectMessage message)
    {
        _wind = null;
        _windHitWall = false;
        _shock = null;
        _surf = null;
        var spec = message.Interaction.Slam ?? new SlamSpec();
        double s = Scaling > 0 ? Scaling : 1;
        double viewportWidth = Math.Max(400.0, (Right - Left) / s);
        double originX = message.SourceBoundsDip.X + message.SourceBoundsDip.Width / 2.0;
        double mateX = FootX / s;
        double falloff = spec.DistanceFalloff
            ? Math.Max(spec.MinFalloff, 1.0 - Math.Abs(mateX - originX) / viewportWidth)
            : 1.0;
        double impY = spec.ImpulseYDipPerSec * falloff;
        int dir = mateX > originX + 0.5 ? 1 : mateX < originX - 0.5 ? -1 : 1;
        double impX = SupportsWindowMovement ? dir * spec.ImpulseXDipPerSec * falloff : 0;

        if (_slam != null)
        {
            _slamVyDip = Math.Max(_slamVyDip + impY, -spec.MaxUpwardSpeedDipPerSec);
            _slamVxDip = SupportsWindowMovement
                ? Math.Clamp(_slamVxDip + impX * 0.5, -spec.ImpulseXDipPerSec * 1.5, spec.ImpulseXDipPerSec * 1.5)
                : 0;
            _slamBounced = false;
            _slamSpec = spec;
            _slam = message.Interaction;
            _slamDir = dir;
            _reactDuration = Math.Max(_reactDuration, _reactTime + 3.5);
            Emit(Fx.Stomp);
            return;
        }

        _slam = message.Interaction;
        _slamSpec = spec;
        _slamDir = dir;
        _slamBounced = false;
        _slamPhaseTime = 0;
        _slamYOffsetDip = 0;
        _slamVyDip = Math.Max(impY, -spec.MaxUpwardSpeedDipPerSec);
        _slamVxDip = impX;
        _reactClip = _character.HasClip("fall") ? "fall" : _character.HasClip("drag") ? "drag" : "idle";
        _character.Prepare(_reactClip);
        _reactTime = 0;
        _reactDuration = 3.5;
        Emit(Fx.Stomp);
        SetState(MateState.React, _reactDuration, 0.08);
    }

    /// <summary>Ends whatever another mate set off, as the user taking the mate does.</summary>
    void CancelReaction()
    {
        _wind = null;
        _windHitWall = false;
        _windDistanceScale = 1.0;
        _windPeakSpeedDip = 0;
        _windPushSeconds = 0;
        _shock = null;
        _shockPhaseTime = 0;
        _shockVxDip = 0;
        _shockVyDip = 0;
        _shockLanded = false;
        _surf = null;
        _surfPhaseTime = 0;
        _surfWaveElapsed = 0;
        _surfRideElapsed = 0;
        _surfVxDip = 0;
        _surfVyDip = 0;
        _surfYOffsetDip = 0;
        _slam = null;
        _slamPhaseTime = 0;
        _slamVxDip = 0;
        _slamVyDip = 0;
        _slamYOffsetDip = 0;
        _slamBounced = false;
        _reactClip = null;
        _reactTime = 0;
        _windPhaseTime = 0;
    }

    /// <summary>The shiver after a wall, showing the first reaction clip the character has.</summary>
    void EnterRecovery()
    {
        _windPhase = WindPhase.Recovery;
        _windPhaseTime = 0;
        if (State == MateState.React) BlendPose(0.12);
        if (ResolveReactionClip(_character, _wallImpact.ReactionFallbackChain ?? ClipInteraction.DefaultWallReaction) is { } clip)
        {
            _reactClip = clip;
            _character.Prepare(clip);
        }
    }

    /// <summary>The frame of a mate that another one set off: a forced clip, or a gust of wind.</summary>
    MoveFrame ReactFrame(double dt, out string clip)
    {
        if (_wind != null) return WindFrame(dt, out clip);
        if (_shock != null) return ShockFrame(dt, out clip);
        if (_surf != null) return SurfFrame(dt, out clip);
        if (_slam != null) return SlamFrame(dt, out clip);
        clip = _reactClip ?? "idle";
        _reactTime += dt;

        var f = MoveFrame.Neutral;
        if (_reactClip != null && _character.HasClip(_reactClip))
        {
            // The clip has it all; just look pleased about it.
            f.Limbs.Face = Face.Happy;
        }
        else
        {
            // Drawn in code, or no clip to be found: a lively spin and shiver in its place.
            double t = _reactTime;
            f.Body.Spin = 360 * InOut(Span(t, 0, Math.Min(0.8, _reactDuration)));
            f.Body.Lean = 10 * Math.Sin(t * 22) * Math.Exp(-t * 0.7);
            f.Body.Squash(0.07 * Math.Abs(Math.Sin(t * 18)));
            f.Limbs.Face = Face.Dizzy;
            f.Limbs.ArmL = 130 + 40 * Math.Sin(t * 20);
            f.Limbs.ArmR = 130 - 40 * Math.Sin(t * 20);
            f.Limbs.HeadTilt = 8 * Math.Sin(t * 16);
        }

        if (_reactTime >= _reactDuration)
        {
            _reactClip = null;
            SetState(MateState.Idle, RandomIdle(), 0.3);
            clip = "idle";
            return IdleFrame();
        }
        return f;
    }

    /// <summary>Stops the mate against a wall during a gust and plans the rebound away from it.</summary>
    void HitWindWall(double xDip, double loDip, double hiDip, double s)
    {
        _windHitWall = true;
        xDip = Math.Clamp(xDip, loDip, hiDip);
        _baseX = xDip * s;
        _windPhase = WindPhase.WallSquash;
        _windPhaseTime = 0;
        BlendPose(0.05);
        SoundRequested?.Invoke("wall_bonk.wav");
        WallBonked?.Invoke(_windDir > 0 ? Right : Left, FootY - H * 0.5, _windDir);
        FrostPuff();
        double rebound = Math.Max(Math.Abs(_windVxDip * _wallImpact.Restitution), 260) + _windTargetIndex * 140.0;
        _windVxDip = -_windDir * Math.Min(rebound, 900);
        _windVyDip = _wallImpact.BounceLiftDipPerSec;
    }

    /// <summary>
    /// The gust of wind, in five parts: pushed along by the breeze, skidding down under floor
    /// friction, and either stopping mid-screen or—when it reaches the edge—squashing against
    /// the wall and bouncing back before shivering to a settle. All of it is worked out in
    /// device-independent pixels, so it looks the same at every display scaling, and the feet
    /// are kept on the screen's floor throughout.
    /// </summary>
    MoveFrame WindFrame(double dt, out string clip)
    {
        var wind = _wind!;
        clip = _reactClip ?? "idle";
        double s = Scaling > 0 ? Scaling : 1;
        double loDip = (Left + EdgeMargin * H) / s, hiDip = (Right - EdgeMargin * H) / s, floorDip = Floor / s;
        var f = MoveFrame.Neutral;

        switch (_windPhase)
        {
            case WindPhase.Flight:
            {
                _windFlightTime += dt;
                double accel = wind.GustAccelDipPerSec2 * (0.65 + 0.35 * _windDistanceScale);
                _windVxDip = Math.Clamp(_windVxDip + _windDir * accel * dt,
                    -_windPeakSpeedDip, _windPeakSpeedDip);
                double xDip = FootX / s + _windVxDip * dt;
                if (_windDir > 0 ? xDip >= hiDip : xDip <= loDip)
                {
                    HitWindWall(xDip, loDip, hiDip, s);
                }
                else
                {
                    _baseX = xDip * s;
                    if (_windFlightTime >= _windPushSeconds)
                    {
                        _windPhase = WindPhase.Skid;
                        _windPhaseTime = 0;
                        BlendPose(0.14);
                    }
                }

                f.Body.Lean = _windDir * 14;
                f.Body.ScaleX = 1.08;
                f.Body.ScaleY = 0.94;
                f.Body.Facing = _windDir;
                f.Body.Y = 0.04 * Math.Abs(Math.Sin(_stateTime * 22));
                f.Limbs.Face = Face.Wide;
                f.Limbs.ArmL = 150 + 20 * Math.Sin(_stateTime * 24);
                f.Limbs.ArmR = 150 - 20 * Math.Sin(_stateTime * 24);
                break;
            }

            case WindPhase.Skid:
            {
                _windPhaseTime += dt;
                double decel = wind.SkidDecelDipPerSec2 * dt;
                if (Math.Abs(_windVxDip) <= decel) _windVxDip = 0;
                else _windVxDip -= Math.Sign(_windVxDip) * decel;

                double xDip = FootX / s + _windVxDip * dt;
                if (_windDir > 0 ? xDip >= hiDip : xDip <= loDip)
                {
                    HitWindWall(xDip, loDip, hiDip, s);
                }
                else
                {
                    _baseX = xDip * s;
                }

                double speedFrac = _windPeakSpeedDip > 1 ? Math.Clamp(Math.Abs(_windVxDip) / _windPeakSpeedDip, 0, 1) : 0;
                f.Body.Lean = -_windDir * 10 * speedFrac;
                f.Body.ScaleX = 1 + 0.04 * speedFrac;
                f.Body.ScaleY = 1 - 0.04 * speedFrac;
                f.Body.Facing = _windDir;
                f.Body.Y = 0;
                f.Limbs.Face = Face.Dizzy;
                f.Limbs.ArmL = 120 + 25 * speedFrac;
                f.Limbs.ArmR = 120 + 25 * speedFrac;

                if (_windPhase == WindPhase.Skid && (Math.Abs(_windVxDip) <= 15.0 || _windPhaseTime > 3.0))
                {
                    _windVxDip = 0;
                    _windHitWall = false;
                    EnterRecovery();
                }
                break;
            }

            case WindPhase.WallSquash:
            {
                _windPhaseTime += dt;
                f.Body.ScaleX = 0.70;
                f.Body.ScaleY = 1.22;
                f.Body.Lean = _windDir * 6;
                f.Limbs.Face = Face.Dizzy;
                if (_windPhaseTime >= _wallImpact.SquashMs / 1000.0)
                {
                    _windPhase = WindPhase.Rebound;
                    _windPhaseTime = 0;
                    BlendPose(0.09);
                }
                break;
            }

            case WindPhase.Rebound:
            {
                _windPhaseTime += dt;
                _windVxDip *= Math.Exp(-1.5 * dt);
                double xDip = FootX / s + _windVxDip * dt;
                double yDip = FootY / s + _windVyDip * dt;
                _windVyDip += GravityAccel * (H / s) * dt;
                xDip = Math.Clamp(xDip, loDip, hiDip);
                yDip = Math.Min(yDip, floorDip);
                _baseX = xDip * s;
                _baseY = yDip * s;

                f.Body.ScaleX = 1.05;
                f.Body.ScaleY = 0.95;
                f.Body.Facing = _windDir;
                f.Limbs.Face = Face.Dizzy;
                f.Limbs.ArmL = 130 + 30 * Math.Sin(_stateTime * 20);
                f.Limbs.ArmR = 130 - 30 * Math.Sin(_stateTime * 20);

                if (yDip >= floorDip - 1e-6 && _windVyDip >= 0)
                {
                    // Settle at the exact touchdown position rather than snapping back toward the wall.
                    _baseY = Floor;
                    _vx = _vy = 0;
                    _impact = 0.5;
                    _landT = 0;
                    EnterRecovery();
                }
                break;
            }

            case WindPhase.Recovery:
            {
                _windPhaseTime += dt;
                double baseStun = Math.Max(0.05, _wallImpact.StunMs / 1000.0);
                double stunSec = _windHitWall || !SupportsWindowMovement ? baseStun : Math.Clamp(baseStun * 0.5, 0.25, 0.45);
                double decay = Math.Max(0, 1 - _windPhaseTime / stunSec);
                double amp = _windHitWall || !SupportsWindowMovement ? 4.0 : 2.0;
                double shiverDip = Math.Sin(_windPhaseTime * 45.0) * amp * decay;
                // Body.X is in heights, so this is exactly the same shiver at every scaling.
                f.Body.X = shiverDip * s / H;
                f.Body.ScaleX = 1 + 0.02 * Math.Sin(_windPhaseTime * 30);
                f.Limbs.Face = Face.Dizzy;
                f.Limbs.HeadTilt = 6 * Math.Sin(_windPhaseTime * 20) * decay;
                if (_windPhaseTime >= stunSec)
                {
                    // The shiver is only a drawing: where it stands is where it settled.
                    double settledX = _baseX;
                    _wind = null;
                    _windHitWall = false;
                    _reactClip = null;
                    SetState(MateState.Idle, RandomIdle(), 0.3);
                    _baseX = settledX;
                    clip = "idle";
                    return IdleFrame();
                }
                break;
            }
        }
        return f;
    }

    /// <summary>
    /// The electric shock, in three parts: hitstop jitter in place, a short radial knockback
    /// hop under high drag (skipped where the window cannot be moved), and a decaying static
    /// stun before returning to standing.
    /// </summary>
    MoveFrame ShockFrame(double dt, out string clip)
    {
        clip = _reactClip ?? "idle";
        double s = Scaling > 0 ? Scaling : 1;
        double loDip = (Left + EdgeMargin * H) / s, hiDip = (Right - EdgeMargin * H) / s, floorDip = Floor / s;
        var f = MoveFrame.Neutral;

        switch (_shockPhase)
        {
            case ShockPhase.Hitstop:
            {
                _shockPhaseTime += dt;
                double jitterDip = Math.Sin(_shockPhaseTime * 110.0) * 4.0;
                f.Body.X = jitterDip * s / H;
                f.Body.ScaleX = 0.94;
                f.Body.ScaleY = 1.07;
                f.Body.Facing = -_shockDir;
                f.Limbs.Face = _shockPhaseTime * 20 % 2 < 1 ? Face.Wide : Face.Dizzy;
                f.Limbs.ArmL = 140;
                f.Limbs.ArmR = 140;
                if (_shockPhaseTime >= _shockSpec.HitstopMs / 1000.0)
                {
                    if (!SupportsWindowMovement)
                    {
                        EnterShockStun();
                    }
                    else
                    {
                        _shockPhase = ShockPhase.Knockback;
                        _shockPhaseTime = 0;
                        _shockLanded = false;
                        _shockVxDip = _shockDir * _shockSpec.KnockbackSpeedDipPerSec;
                        _shockVyDip = _shockSpec.KnockbackLiftDipPerSec;
                        BlendPose(0.06);
                    }
                }
                break;
            }

            case ShockPhase.Knockback:
            {
                _shockPhaseTime += dt;
                double drag = _shockLanded ? _shockSpec.DragPerSec : _shockSpec.DragPerSec * 0.40;
                _shockVxDip *= Math.Exp(-drag * dt);
                double xDip = FootX / s + _shockVxDip * dt;
                if (xDip <= loDip || xDip >= hiDip)
                {
                    xDip = Math.Clamp(xDip, loDip, hiDip);
                    _shockVxDip = -_shockVxDip * _shockSpec.WallRestitution;
                }
                _baseX = xDip * s;

                if (!_shockLanded)
                {
                    double yDip = FootY / s + _shockVyDip * dt;
                    _shockVyDip += GravityAccel * (H / s) * dt;
                    if (yDip >= floorDip && _shockVyDip >= 0)
                    {
                        yDip = floorDip;
                        _shockVyDip = 0;
                        _shockLanded = true;
                        _impact = 0.45;
                        _landT = 0;
                    }
                    _baseY = yDip * s;
                }
                else
                {
                    _baseY = Floor;
                }

                f.Body.Lean = -_shockDir * 12;
                f.Body.ScaleX = 1.04;
                f.Body.ScaleY = 0.96;
                f.Body.Facing = -_shockDir;
                f.Limbs.Face = Face.Dizzy;
                f.Limbs.ArmL = 135 + 20 * Math.Sin(_stateTime * 22);
                f.Limbs.ArmR = 135 - 20 * Math.Sin(_stateTime * 22);

                if (_shockLanded && (Math.Abs(_shockVxDip) <= 25.0 || _shockPhaseTime > 1.8))
                {
                    _baseY = Floor;
                    EnterShockStun();
                }
                break;
            }

            case ShockPhase.Stun:
            {
                _shockPhaseTime += dt;
                double stunSec = Math.Max(0.05, _shockSpec.StunMs / 1000.0);
                double decay = Math.Max(0, 1 - _shockPhaseTime / stunSec);
                double twitchDip = Math.Sin(_shockPhaseTime * 55.0) * 3.0 * decay;
                f.Body.X = twitchDip * s / H;
                f.Body.ScaleX = 1 + 0.025 * Math.Sin(_shockPhaseTime * 36) * decay;
                f.Limbs.Face = Face.Dizzy;
                f.Limbs.HeadTilt = 7 * Math.Sin(_shockPhaseTime * 28) * decay;
                if (_shockPhaseTime >= stunSec)
                {
                    double settledX = _baseX;
                    _shock = null;
                    _reactClip = null;
                    SetState(MateState.Idle, RandomIdle(), 0.3);
                    _baseX = settledX;
                    clip = "idle";
                    return IdleFrame();
                }
                break;
            }
        }
        return f;
    }

    /// <summary>
    /// Progressive surf wave reaction: wait untouched until the wavefront arrives, lift and
    /// ride buoyantly at carryFactor &lt; 1.0 so the crest overtakes mid-screen, splash down,
    /// wet-skid to a stop, and shake off before returning to Idle.
    /// </summary>
    MoveFrame SurfFrame(double dt, out string clip)
    {
        clip = _reactClip ?? "idle";
        double s = Scaling > 0 ? Scaling : 1;
        double loDip = (Left + EdgeMargin * H) / s, hiDip = (Right - EdgeMargin * H) / s;
        _surfWaveElapsed += dt;
        double waveXDip = SurfWaveMath.WaveX(_surfWaveOriginDip, _surfDir, _surfWaveSpeedDip, _surfWaveElapsed);
        var f = MoveFrame.Neutral;

        switch (_surfPhase)
        {
            case SurfPhase.WaitingForWave:
            {
                if (SurfWaveMath.InHitZone(FootX / s, waveXDip, _surfWaveWidthDip, _surfDir))
                {
                    _surfPhase = SurfPhase.Riding;
                    _surfPhaseTime = 0;
                    _surfRideElapsed = 0;
                    SoundRequested?.Invoke("water_splash.wav");
                    SplashDroplets(8);
                    _reactClip = _character.HasClip("fall") ? "fall" : _character.HasClip("drag") ? "drag" : "idle";
                    _character.Prepare(_reactClip);
                    clip = _reactClip;
                    BlendPose(0.10);
                    f.Limbs.Face = Face.Wide;
                    f.Body.Squash(0.10);
                }
                else if (_surfWaveElapsed >= _surfWaveDurationSec)
                {
                    double settledX = _baseX;
                    _surf = null;
                    _reactClip = null;
                    SetState(MateState.Idle, RandomIdle(), 0.25);
                    _baseX = settledX;
                    clip = "idle";
                    return IdleFrame();
                }
                break;
            }

            case SurfPhase.Riding:
            {
                _surfPhaseTime += dt;
                _surfRideElapsed += dt;
                double targetVx = _surfDir * _surfWaveSpeedDip * _waveSpec.CarryFactor;
                _surfVxDip = Lerp(_surfVxDip, targetVx, 1.0 - Math.Exp(-10.0 * dt));

                double xDip = FootX / s + _surfVxDip * dt;
                double surfaceY = SurfWaveMath.SampleWaveHeightAt(xDip, waveXDip, _surfWaveWidthDip, _surfWaveHeightDip, _surfDir);
                double targetY = surfaceY * 0.65;
                double accelY = (targetY - _surfYOffsetDip) * 45.0 - _surfVyDip * 9.0;
                _surfVyDip += accelY * dt;
                _surfYOffsetDip = Math.Max(0, _surfYOffsetDip + _surfVyDip * dt);

                bool hitWall = xDip <= loDip || xDip >= hiDip;
                if (hitWall)
                {
                    xDip = Math.Clamp(xDip, loDip, hiDip);
                    _surfVxDip = -_surfVxDip * _waveSpec.WallRestitution;
                    SplashDroplets(8);
                    _surfPhase = _surfYOffsetDip > 1.0 ? SurfPhase.SplashDown : SurfPhase.Skidding;
                    _surfPhaseTime = 0;
                    BlendPose(0.12);
                }
                else if (_surfRideElapsed >= _waveSpec.MaxRideSeconds
                    || (waveXDip - xDip) * _surfDir > 0.55 * _surfWaveWidthDip
                    || _surfWaveElapsed >= _surfWaveDurationSec)
                {
                    _surfPhase = SurfPhase.SplashDown;
                    _surfPhaseTime = 0;
                    BlendPose(0.12);
                }
                _baseX = xDip * s;

                f.Body.Y = _surfYOffsetDip * s / H;
                f.Body.Lean = _surfDir * (14 + 6 * Math.Sin(_surfRideElapsed * 9.0));
                f.Body.Facing = _surfDir;
                f.Limbs.Face = Face.Wide;
                f.Limbs.ArmL = 140 + 25 * Math.Sin(_surfRideElapsed * 12.0);
                f.Limbs.ArmR = 140 - 25 * Math.Sin(_surfRideElapsed * 12.0);
                break;
            }

            case SurfPhase.SplashDown:
            {
                _surfPhaseTime += dt;
                _surfVxDip *= Math.Exp(-1.5 * dt);
                double xDip = FootX / s + _surfVxDip * dt;
                if (xDip <= loDip || xDip >= hiDip)
                {
                    xDip = Math.Clamp(xDip, loDip, hiDip);
                    _surfVxDip = -_surfVxDip * _waveSpec.WallRestitution;
                    SplashDroplets(6);
                }
                _baseX = xDip * s;

                _surfVyDip -= 1400.0 * dt;
                _surfYOffsetDip += _surfVyDip * dt;
                if (_surfYOffsetDip <= 0)
                {
                    _surfYOffsetDip = 0;
                    _surfVyDip = 0;
                    _impact = 0.40;
                    _landT = 0;
                    SplashDroplets(6);
                    _surfPhase = SurfPhase.Skidding;
                    _surfPhaseTime = 0;
                }
                f.Body.Y = _surfYOffsetDip * s / H;
                f.Body.Lean = _surfDir * 10;
                f.Body.Facing = _surfDir;
                f.Limbs.Face = Face.Dizzy;
                break;
            }

            case SurfPhase.Skidding:
            {
                _surfPhaseTime += dt;
                double decel = _waveSpec.SkidDecelDipPerSec2 * dt;
                if (Math.Abs(_surfVxDip) <= decel) _surfVxDip = 0;
                else _surfVxDip -= Math.Sign(_surfVxDip) * decel;
                double xDip = FootX / s + _surfVxDip * dt;
                if (xDip <= loDip || xDip >= hiDip)
                {
                    xDip = Math.Clamp(xDip, loDip, hiDip);
                    _surfVxDip = -_surfVxDip * _waveSpec.WallRestitution;
                    SplashDroplets(5);
                }
                _baseX = xDip * s;
                double speedFrac = Math.Clamp(Math.Abs(_surfVxDip) / Math.Max(1.0, _surfWaveSpeedDip), 0, 1);
                f.Body.Lean = -_surfDir * 8 * speedFrac;
                f.Body.Facing = _surfDir;
                f.Limbs.Face = Face.Dizzy;
                if (Math.Abs(_surfVxDip) < 15.0 || _surfPhaseTime > 2.5)
                {
                    _surfVxDip = 0;
                    _surfPhase = SurfPhase.Recovering;
                    _surfPhaseTime = 0;
                    BlendPose(0.12);
                    SplashDroplets(4);
                }
                break;
            }

            case SurfPhase.Recovering:
            {
                _surfPhaseTime += dt;
                const double recoverSec = 0.42;
                double decay = Math.Max(0, 1 - _surfPhaseTime / recoverSec);
                f.Body.X = Math.Sin(_surfPhaseTime * 42.0) * 2.5 * decay * s / H;
                f.Limbs.HeadTilt = 7 * Math.Sin(_surfPhaseTime * 28.0) * decay;
                f.Limbs.Face = Face.Happy;
                if (_surfPhaseTime >= recoverSec)
                {
                    double settledX = _baseX;
                    _surf = null;
                    _reactClip = null;
                    SetState(MateState.Idle, RandomIdle(), 0.3);
                    _baseX = settledX;
                    clip = "idle";
                    return IdleFrame();
                }
                break;
            }
        }
        return f;
    }

    /// <summary>
    /// Floor shockwave bounce reaction: upward launch scaled by distance falloff, outward
    /// scatter, gravity, and a single dampened mini-bounce before returning to Idle. When
    /// window movement is unavailable, bounces in place visually via <see cref="BodyPose.Y"/>.
    /// </summary>
    MoveFrame SlamFrame(double dt, out string clip)
    {
        clip = _reactClip ?? "idle";
        double s = Scaling > 0 ? Scaling : 1;
        double loDip = (Left + EdgeMargin * H) / s, hiDip = (Right - EdgeMargin * H) / s;
        double topDip = (Top + H) / s, floorDip = Floor / s;
        _slamPhaseTime += dt;
        var f = MoveFrame.Neutral;

        _slamVyDip += _slamSpec.GravityDipPerSec2 * dt;
        _slamVxDip *= Math.Exp(-1.2 * dt);

        if (SupportsWindowMovement)
        {
            double xDip = FootX / s + _slamVxDip * dt;
            if (xDip <= loDip || xDip >= hiDip)
            {
                xDip = Math.Clamp(xDip, loDip, hiDip);
                _slamVxDip = -_slamVxDip * _slamSpec.Restitution;
            }
            _baseX = xDip * s;

            double yDip = FootY / s + _slamVyDip * dt;
            if (yDip < topDip)
            {
                yDip = topDip;
                if (_slamVyDip < 0) _slamVyDip = 0;
            }
            if (yDip >= floorDip && _slamVyDip > 0)
            {
                yDip = floorDip;
                _baseY = Floor;
                if (!_slamBounced && _slamSpec.Restitution > 0 && Math.Abs(_slamVyDip) > _slamSpec.MinBounceSpeedDipPerSec)
                {
                    _slamBounced = true;
                    _slamVyDip = -_slamVyDip * _slamSpec.Restitution;
                    _slamVxDip *= 0.45;
                    _impact = 0.45;
                    _landT = 0;
                    Emit(Fx.Stomp);
                }
                else
                {
                    double settledX = _baseX;
                    _slam = null;
                    _reactClip = null;
                    _slamVxDip = _slamVyDip = 0;
                    _impact = 0.35;
                    _landT = 0;
                    Emit(Fx.Stomp);
                    f.Body.Squash(0.12);
                    SetState(MateState.Idle, RandomIdle(), 0.25);
                    _baseX = settledX;
                    return f;
                }
            }
            else
            {
                _baseY = yDip * s;
            }
        }
        else
        {
            _slamYOffsetDip = Math.Max(0, _slamYOffsetDip - _slamVyDip * dt);
            if (_slamYOffsetDip <= 0 && _slamVyDip > 0)
            {
                if (!_slamBounced && _slamSpec.Restitution > 0 && Math.Abs(_slamVyDip) > _slamSpec.MinBounceSpeedDipPerSec)
                {
                    _slamBounced = true;
                    _slamVyDip = -_slamVyDip * _slamSpec.Restitution;
                    _impact = 0.45;
                    _landT = 0;
                    Emit(Fx.Stomp);
                }
                else
                {
                    _slam = null;
                    _reactClip = null;
                    _slamVyDip = 0;
                    _slamYOffsetDip = 0;
                    _impact = 0.35;
                    _landT = 0;
                    Emit(Fx.Stomp);
                    f.Body.Squash(0.12);
                    SetState(MateState.Idle, RandomIdle(), 0.25);
                    return f;
                }
            }
            f.Body.Y = Math.Min(0.75, _slamYOffsetDip * s / H);
        }

        double speedFrac = Math.Clamp(Math.Abs(_slamVyDip) / Math.Max(1.0, _slamSpec.MaxUpwardSpeedDipPerSec), 0, 1);
        f.Body.ScaleX = _slamVyDip < 0 ? 1 - 0.06 * speedFrac : 1 + 0.05 * speedFrac;
        f.Body.ScaleY = _slamVyDip < 0 ? 1 + 0.07 * speedFrac : 1 - 0.05 * speedFrac;
        f.Body.Lean = _slamDir * 10;
        f.Limbs.Face = Face.Wide;
        f.Limbs.ArmL = 145 + 15 * Math.Sin(_slamPhaseTime * 18);
        f.Limbs.ArmR = 145 - 15 * Math.Sin(_slamPhaseTime * 18);

        if (_slamPhaseTime > 3.2)
        {
            double settledX = _baseX;
            _baseY = Floor;
            _slam = null;
            _reactClip = null;
            _slamVxDip = _slamVyDip = _slamYOffsetDip = 0;
            SetState(MateState.Idle, RandomIdle(), 0.25);
            _baseX = settledX;
            clip = "idle";
            return IdleFrame();
        }
        return f;
    }

    /// <summary>A splash of water droplets around the mate's base.</summary>
    void SplashDroplets(int count)
    {
        if (!_settings.Effects) return;
        double cx = FootX, cy = FootY - 0.15 * H;
        for (int i = 0; i < count; i++)
        {
            double a = -Math.PI * (0.15 + 0.70 * _rng.NextDouble());
            double v = (0.45 + _rng.NextDouble() * 0.65) * H;
            double life = 0.32 + _rng.NextDouble() * 0.25;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Star,
                X = cx + (_rng.NextDouble() - 0.5) * 0.25 * H,
                Y = cy,
                Vx = Math.Cos(a) * v,
                Vy = Math.Sin(a) * v - 0.25 * H,
                Gravity = 3.2 * H,
                Life = life,
                MaxLife = life,
                Size = 0.03 + _rng.NextDouble() * 0.025,
                Color = i % 2 == 0 ? 0xFF56CCF2u : 0xFFA8EDFFu,
            });
        }
    }

    /// <summary>A burst of yellow electric sparks when a mate is shocked.</summary>
    void ShockSparks()
    {
        if (!_settings.Effects) return;
        double cx = FootX, cy = FootY - 0.5 * H;
        for (int i = 0; i < 10; i++)
        {
            double a = _rng.NextDouble() * Tau, v = (0.45 + _rng.NextDouble() * 0.85) * H;
            double life = 0.28 + _rng.NextDouble() * 0.28;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Star,
                X = cx, Y = cy,
                Vx = Math.Cos(a) * v,
                Vy = Math.Sin(a) * v - 0.2 * H,
                Life = life, MaxLife = life,
                Size = 0.04 + _rng.NextDouble() * 0.035,
                VRot = (_rng.NextDouble() - 0.5) * 10,
                Color = i % 2 == 0 ? 0xFFFFE047u : 0xFFFFFDE7u,
            });
        }
    }

    /// <summary>A puff of ice-blue sparks where the mate hits the wall.</summary>
    void FrostPuff()
    {
        if (!_settings.Effects) return;
        double x = _windDir > 0 ? Right : Left, y = FootY - 0.5 * H;
        for (int i = 0; i < 10; i++)
        {
            double a = _rng.NextDouble() * Tau, v = (0.4 + _rng.NextDouble() * 0.7) * H;
            double life = 0.4 + _rng.NextDouble() * 0.35;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Star,
                X = x - _windDir * 0.1 * H, Y = y,
                Vx = Math.Cos(a) * v - _windDir * 0.6 * H,
                Vy = Math.Sin(a) * v - 0.25 * H,
                Life = life, MaxLife = life,
                Size = 0.04 + _rng.NextDouble() * 0.04,
                VRot = (_rng.NextDouble() - 0.5) * 8,
                Color = 0xFFC8F0FF,
            });
        }
    }

    // ---- The other mates ----

    /// <summary>True for a mate that is staying where it is: not walking by, and not being taken somewhere by a dance or an action.</summary>
    bool Standing => State is MateState.Idle or MateState.Sit or MateState.Sleep
                     || (State == MateState.Dance && _session?.Current.Travels != true);

    /// <summary>
    /// Keeps this mate out of the others. In the air it bounces off whatever it hits, and
    /// what it hits is knocked flying, or shoved if it was hit gently. On the floor it is
    /// pushed along by a mate that is being carried, or batted away by one swung at it, and
    /// two mates standing in the same place step apart. A mate that is walking, or that a
    /// dance or an action is taking somewhere, goes past the others as if behind them.
    /// </summary>
    void Collide(Crowd crowd, double dt)
    {
        // In the hand, it is the others that give way; blown by a gust of wind, or set off by
        // another mate, it is left alone to go where that takes it.
        if (State is MateState.Drag or MateState.React) return;
        int mine = -1;
        foreach (var other in crowd.Mates)
        {
            if (ReferenceEquals(other, this)) continue;
            // Each is a box standing on its feet. They have collided if the boxes overlap.
            double dx = FootX - other.FootX, overX = HalfWidth + other.HalfWidth - Math.Abs(dx);
            if (overX <= 0) continue;
            double bottom = FootY - Body.Y * H, theirs = other.FootY - other.Body.Y * other.H;
            double overY = Math.Min(bottom, theirs) - Math.Max(bottom - BodyTall * H, theirs - BodyTall * other.H);
            if (overY <= 0) continue;
            if (dx == 0 && mine < 0) mine = crowd.IndexOf(this);
            int away = dx > 0 ? 1 : dx < 0 ? -1 : mine < crowd.IndexOf(other) ? -1 : 1;

            if (State == MateState.Fall) Bounce(other, away, overX, overY, bottom, theirs);
            else if (other.State == MateState.Drag) GiveWay(other, away, overX);
            else if (Standing && other.Standing) _baseX += away * Math.Min(overX / 2, 2.2 * H * dt);
        }
    }

    /// <summary>In the air, and into another mate: off it, and it feels the blow.</summary>
    void Bounce(MateBrain other, int away, double overX, double overY, double bottom, double theirs)
    {
        // Coming down on top of it: up off its head, and to one side.
        if (_vy > 0 && overY < overX && bottom < theirs - 0.45 * other.H)
        {
            _baseY -= overY;
            if (_bumpRest > 0) return;
            _bumpRest = 0.12;
            double hard = Math.Abs(_vy) / H;
            _vy = -Math.Max(Math.Abs(_vy) * 0.5, 4.5 * H);
            _vx += away * (1.0 + _rng.NextDouble()) * H;
            other.Squashed(Math.Clamp(hard / 9, 0.4, 1));
            Bonk(FootX, theirs - BodyTall * other.H);
            return;
        }

        _baseX += away * overX;
        double closing = -away * (_vx - other.VelocityX);    // how fast the two are coming together
        if (closing <= 0 || _bumpRest > 0) return;
        _bumpRest = 0.12;
        _vx = other.VelocityX + away * closing * 0.5;
        Bonk(FootX - away * HalfWidth, Math.Min(bottom, theirs) - 0.5 * Math.Min(H, other.H));
        other.Hit(-away * closing);
    }

    /// <summary>On the floor, with a mate that is being carried pushed into this one.</summary>
    void GiveWay(MateBrain other, int away, double overX)
    {
        double swing = other.VelocityX * away;                // how fast it is being swung this way
        if (swing > KnockSpeed * H && _settings.Gravity && _bumpRest <= 0)
        {
            Bonk(FootX - away * HalfWidth, FootY - 0.5 * H);
            Knock(away * swing * 0.6, -(2.2 + Math.Min(swing / H * 0.25, 4)) * H);
            return;
        }
        _baseX += away * overX;
        if (_bumpRest <= 0 && swing > 0.4 * H)
        {
            _bumpRest = 0.5;
            Squashed(0.35);
        }
    }

    /// <summary>
    /// Another mate has run into this one, at so many pixels a second (less than nothing is
    /// from the right). Hit hard, it is knocked flying; hit gently, it is shoved along.
    /// </summary>
    void Hit(double speed)
    {
        _bumpRest = 0.12;
        if (State is MateState.Drag or MateState.React) return;
        if (State == MateState.Fall)
        {
            _vx += speed * 0.5;
            return;
        }
        if (Math.Abs(speed) > KnockSpeed * H && _settings.Gravity)
        {
            Knock(speed * 0.55, -Math.Min(1.5 + Math.Abs(speed) / H * 0.3, 7) * H);
        }
        else
        {
            _shove += speed * 0.45;
            Squashed(0.5);
        }
    }

    /// <summary>Sends the mate flying, as when another is thrown at it. It drops whatever it was doing.</summary>
    public void Knock(double vx, double vy)
    {
        StopOwnSession();
        _awake = 0;
        _swing = _swingV = _shove = 0;
        _bumpRest = 0.15;
        // Clear of the floor, or it would land before it had left.
        _baseY = Math.Min(_baseY, Floor) - 2;
        Drop(vx, Math.Min(vy, -0.5 * H));
    }

    /// <summary>Squashes and springs back, as it does on landing: something has come down on it or bumped it.</summary>
    void Squashed(double strength)
    {
        _impact = strength;
        _landT = 0;
    }

    /// <summary>A few stars where two mates have knocked together.</summary>
    void Bonk(double x, double y)
    {
        if (!_settings.Effects) return;
        for (int i = 0; i < 5; i++)
        {
            double a = _rng.NextDouble() * Tau, v = (0.5 + _rng.NextDouble() * 0.7) * H, life = 0.35 + _rng.NextDouble() * 0.25;
            Particles.Add(new Particle
            {
                Kind = ParticleKind.Star, X = x, Y = y,
                Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v - 0.3 * H,
                Life = life, MaxLife = life,
                Size = 0.04 + _rng.NextDouble() * 0.035,
                VRot = (_rng.NextDouble() - 0.5) * 8,
                Color = 0xFFFFE27A,
            });
        }
    }

    /// <summary>How far apart two mates stand when they get together, feet to feet, in pixels.</summary>
    double MeetingGap(MateBrain other) => HalfWidth + other.HalfWidth + 0.2 * Math.Max(H, other.H);

    /// <summary>Whether another mate could get together with this one now.</summary>
    bool OpenTo(MateBrain asker)
    {
        // On the same floor: another monitor's can be higher or lower.
        if (Math.Abs(FootY - asker.FootY) > 0.4 * Math.Min(H, asker.H)) return false;
        if (_gathering is { } going) return !going.Over(Beat) && State is MateState.Idle or MateState.Dance;
        return _mingleRest <= 0 && State is MateState.Idle or MateState.Walk or MateState.Sit;
    }

    /// <summary>
    /// Has this mate take notice of the others. One that is right beside it, it gets
    /// together with: they say hello and dance (see <see cref="Engine.Gathering"/>). One
    /// that is a little way off, it walks over to. After a get-together it has had enough
    /// company for a while.
    /// </summary>
    void Mingle(Crowd crowd)
    {
        if (!_settings.Mingle || _conductor.PartyOn)
        {
            // Not wanted; or the party is on, and everyone is dancing already.
            LeaveGathering(rest: false);
            return;
        }
        if (_gathering != null || _mingleRest > 0 || State is not (MateState.Idle or MateState.Walk)) return;

        MateBrain? nearest = null;
        double best = double.MaxValue;
        foreach (var other in crowd.Mates)
        {
            if (ReferenceEquals(other, this) || !other.OpenTo(this)) continue;
            double far = Math.Abs(other.FootX - FootX) - MeetingGap(other);     // further apart than they would stand, by this much
            if (far < best) (best, nearest) = (far, other);
        }
        if (nearest == null) return;

        if (best <= 0.25 * H)
        {
            if (State == MateState.Walk) SetState(MateState.Idle, RandomIdle(), 0.25);
            crowd.Gather(this, nearest);
        }
        else if (State == MateState.Idle && _settings.Wander && _stateTime > 0.8 && best <= NoticeFrom * H)
        {
            Visit(nearest);
        }
    }

    /// <summary>Sets off to see one of the other mates, wherever on the floor it is. False if there is none to see.</summary>
    bool TryVisit()
    {
        if (!_settings.Mingle || _mingleRest > 0 || _conductor.PartyOn || Crowd is not { Mates.Count: > 1 } crowd) return false;
        // One of the mates that are open to a visit, picked without making a list of them:
        // this runs while the mates are moving, and a list each time is rubbish to collect.
        MateBrain? chosen = null;
        int seen = 0;
        foreach (var mate in crowd.Mates)
        {
            if (ReferenceEquals(mate, this) || !mate.OpenTo(this)) continue;
            seen++;
            if (_rng.Next(seen) == 0) chosen = mate;
        }
        if (chosen == null) return false;
        Visit(chosen);
        return State == MateState.Walk;
    }

    /// <summary>Walks over to stand beside another mate, on the side of it this one is on already.</summary>
    void Visit(MateBrain other)
    {
        int side = FootX >= other.FootX ? 1 : -1;
        double target = ClampX(other.FootX + side * MeetingGap(other));
        if (Math.Abs(target - _baseX) < 0.1 * H) return;      // as near as it can get
        _walkTarget = target;
        _walkPhase = 0;
        _character.Prepare("walk");
        SetState(MateState.Walk, 0, 0.2);
        _visiting = other;
        _visitSide = side;
    }

    /// <summary>Called by a <see cref="Engine.Gathering"/> as this mate joins it; <paramref name="place"/> is how many were there first.</summary>
    internal void JoinGathering(Gathering gathering, int place)
    {
        if (!ReferenceEquals(_gathering, gathering)) LeaveGathering(rest: false);
        if (State is MateState.Walk or MateState.Sit) SetState(MateState.Idle, RandomIdle(), 0.3);
        _gathering = gathering;
        _visiting = null;
        _awake = 0;
        // They say hello one after another, not all at once.
        _greetIn = 0.1 + 0.3 * Math.Min(place, 3);
    }

    /// <summary>Leaves the get-together, if it is at one. With <paramref name="rest"/>, it wants no more company for a while.</summary>
    internal void LeaveGathering(bool rest)
    {
        if (_gathering == null) return;
        _gathering.Remove(this);
        _gathering = null;
        if (rest) _mingleRest = 35 + _rng.NextDouble() * 25;
    }

    /// <summary>
    /// At a get-together, before the dancing: turns to the others, says hello with a happy
    /// hop, and starts dancing on the beat the get-together starts on.
    /// </summary>
    void Greet(Gathering gathering, ref MoveFrame f, double dt)
    {
        var friend = gathering.Members.FirstOrDefault(m => !ReferenceEquals(m, this));
        if (friend == null || gathering.Over(Beat))
        {
            // Left on its own there, or it is all over.
            LeaveGathering(rest: friend != null);
            return;
        }

        f.Body.Facing = friend.FootX >= FootX ? 1 : -1;
        f.Limbs.LookX = 0.8 * f.Body.Facing;
        f.Limbs.Face = Face.Happy;
        if (_greetIn >= 0 && (_greetIn -= dt) < 0)
        {
            _pokeT = 0;                                       // the hop it does when it is clicked
            Emit(Fx.Hearts);
        }
        if (Beat >= gathering.StartBeat)
        {
            if (ReferenceEquals(gathering.Members[0], this)) Emit(Fx.Confetti);
            BeginSession(gathering.Session);
        }
    }

    // ---- Effects ----

    uint RandomNeon() => ParticleSystem.Neon[_rng.Next(ParticleSystem.Neon.Length)];

    void EmitNote(int side)
    {
        Particles.Add(new Particle
        {
            Kind = ParticleKind.Note,
            X = FootX + side * (0.30 + _rng.NextDouble() * 0.12) * H,
            Y = FootY - (0.72 + Body.Y + _rng.NextDouble() * 0.15) * H,
            Vx = side * (0.10 + _rng.NextDouble() * 0.18) * H,
            Vy = -(0.42 + _rng.NextDouble() * 0.2) * H,
            Life = 1.5, MaxLife = 1.5,
            Size = 0.075 + _rng.NextDouble() * 0.03,
            Rot = (_rng.NextDouble() - 0.5) * 0.5,
            Color = RandomNeon(),
            Wobble = _rng.NextDouble() * Tau,
        });
    }

    void Emit(Fx kind)
    {
        if (!_settings.Effects) return;
        double cx = FootX, cy = FootY - (Body.Y + 0.5) * H;
        switch (kind)
        {
            case Fx.Sparkle:
                for (int i = 0; i < 8; i++)
                {
                    double a = _rng.NextDouble() * Tau, v = (0.5 + _rng.NextDouble() * 0.8) * H;
                    double life = 0.5 + _rng.NextDouble() * 0.35;
                    Particles.Add(new Particle
                    {
                        Kind = ParticleKind.Star,
                        X = cx + Math.Cos(a) * 0.28 * H, Y = cy + Math.Sin(a) * 0.34 * H,
                        Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v,
                        Life = life, MaxLife = life,
                        Size = 0.045 + _rng.NextDouble() * 0.05,
                        VRot = (_rng.NextDouble() - 0.5) * 6,
                        Color = RandomNeon(),
                    });
                }
                break;

            case Fx.Confetti:
                for (int i = 0; i < 28; i++)
                {
                    double life = 1.2 + _rng.NextDouble() * 0.8;
                    Particles.Add(new Particle
                    {
                        Kind = ParticleKind.Confetti,
                        X = cx + (_rng.NextDouble() - 0.5) * 0.4 * H, Y = FootY - 0.15 * H,
                        Vx = (_rng.NextDouble() - 0.5) * 2.6 * H,
                        Vy = -(1.8 + _rng.NextDouble() * 1.9) * H,
                        Gravity = 4.2 * H,
                        Life = life, MaxLife = life,
                        Size = 0.035 + _rng.NextDouble() * 0.03,
                        Rot = _rng.NextDouble() * Tau, VRot = (_rng.NextDouble() - 0.5) * 22,
                        Color = RandomNeon(),
                    });
                }
                break;

            case Fx.Stomp:
                Particles.Add(new Particle
                {
                    Kind = ParticleKind.Ring, X = cx, Y = FootY,
                    Life = 0.45, MaxLife = 0.45, Size = 0.22, Color = 0xFFFFFFFF,
                });
                break;

            case Fx.Hearts:
                for (int i = 0; i < 3; i++)
                {
                    double life = 1.0 + _rng.NextDouble() * 0.5;
                    Particles.Add(new Particle
                    {
                        Kind = ParticleKind.Heart,
                        X = cx + (_rng.NextDouble() - 0.5) * 0.5 * H, Y = FootY - (0.85 + _rng.NextDouble() * 0.1) * H,
                        Vx = (_rng.NextDouble() - 0.5) * 0.25 * H, Vy = -(0.35 + _rng.NextDouble() * 0.25) * H,
                        Life = life, MaxLife = life,
                        Size = 0.06 + _rng.NextDouble() * 0.03,
                        Color = 0xFFFF6B9D,
                        Wobble = _rng.NextDouble() * Tau,
                    });
                }
                break;
        }
    }
}
