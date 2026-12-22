using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using DeskDancer.Characters;
using DeskDancer.Engine;
using DeskDancer.Platform;

namespace DeskDancer.Ui;

/// <summary>
/// The wintry breeze a gust of wind draws, over a whole screen: ribbons of wind sweeping
/// the way the gust blows, frost flakes drifting with them, and a frost burst where a mate
/// is blown into a wall. There is one of these, kept by <see cref="App"/> and used again for
/// every gust. It is only shown, and only drawing, while a breeze is playing: as soon as the
/// gust and its fade have finished, and every wall burst has faded, it stops asking for
/// frames and hides itself, so it costs nothing at all the rest of the time. It is fully
/// click-through and never takes the focus, so it is no more in the way than a shadow.
/// </summary>
public sealed class BreezeOverlayWindow : Window
{
    /// <summary>How long the breeze takes to appear, and to fade away at the end, in seconds.</summary>
    const double FadeInSeconds = 0.12, FadeOutSeconds = 0.45;
    /// <summary>How long a burst of frost where a mate hit a wall lasts, in seconds.</summary>
    const double WallBurstSeconds = 0.9;
    /// <summary>How long an electric shock arc flashes, and how often its jagged shape re-rolls.</summary>
    const double ShockArcSeconds = 0.26, ShockJitterSeconds = 0.05;
    /// <summary>How long a body slam floor shockwave expands and its dust settles.</summary>
    const double SlamWaveSeconds = 0.65;

    readonly BreezeView _view;
    readonly Stopwatch _watch = Stopwatch.StartNew();
    readonly Random _rng = new();
    readonly List<Flake> _flakes = [];
    readonly List<Ribbon> _ribbons = [];
    readonly List<WallBurst> _bursts = [];
    readonly List<ShockArc> _shockArcs = [];
    readonly List<Spark> _shockSparks = [];
    readonly List<SlamWaveVisual> _slamWaves = [];
    SurfWaveVisual? _surfWave;

    bool _playing, _breezeActive, _framePending;
    double _elapsed, _lastTick, _duration, _width = 1, _height = 1, _scaling = 1;
    PixelPoint _origin;
    int _direction = 1;
    Color _tint = Color.Parse("#C8F0FF");

    public BreezeOverlayWindow()
    {
        Title = "DeskDancer breeze";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        CanResize = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        _view = new BreezeView(this) { IsHitTestVisible = false };
        Content = _view;
    }

    /// <summary>True while a breeze is playing: from a gust until its fade and wall bursts are over.</summary>
    public bool IsPlaying => _playing;

    /// <summary>True if the window was made fully click-through the last time it was shown.</summary>
    public bool ClickThroughApplied { get; private set; }

    /// <summary>How many bursts of frost at a wall have been made in all.</summary>
    public int WallBurstCount { get; private set; }

    /// <summary>How many electric shock lightning arcs have been made in all.</summary>
    public int ShockArcCount { get; private set; }

    /// <summary>How many traveling surf waves have been drawn in all.</summary>
    public int SurfWaveCount { get; private set; }

    /// <summary>How many body slam floor shockwaves have been drawn in all.</summary>
    public int SlamWaveCount { get; private set; }

    /// <summary>What is moving now: drifting flakes, ribbons, wall sparks, shock arcs, electric sparks, surf spray, and slam waves.</summary>
    public int ActiveParticleCount =>
        _flakes.Count + _ribbons.Count
        + _bursts.Sum(burst => burst.Sparks.Count(spark => spark.Life < spark.MaxLife))
        + _shockArcs.Count(arc => _elapsed - arc.At < ShockArcSeconds)
        + _shockSparks.Count(spark => spark.Life < spark.MaxLife)
        + (_surfWave is { } w ? 1 + w.Drops.Count(d => d.Life < d.MaxLife) : 0)
        + _slamWaves.Sum(sw => 1 + sw.Dust.Count(d => d.Life < d.MaxLife));

    /// <summary>
    /// For the checks: true makes <see cref="Trigger"/> behave as it does where a window cannot
    /// be made click-through (some Wayland setups), to prove that nothing is shown there and
    /// nothing goes wrong.
    /// </summary>
    public bool ForceUnsupportedOverlay { get; set; }

    /// <summary>
    /// Starts a breeze over <paramref name="area"/> (the work area of the caster's screen, in
    /// screen units), blowing <paramref name="direction"/> (1 right, -1 left), for
    /// <paramref name="durationMs"/>, with the look <paramref name="vfx"/> asks for. Returns
    /// false, having shown nothing, where the window cannot be made fully click-through: a
    /// whole-screen window that took clicks would be worse than no breeze at all.
    /// </summary>
    public bool Trigger(Screen? screen, PixelRect area, double scaling, int direction, BreezeVfxSpec? vfx, int durationMs)
    {
        if (ForceUnsupportedOverlay) return false;
        if (area.Width <= 0 || area.Height <= 0)
        {
            if (screen == null) return false;
            area = screen.WorkingArea;
            if (area.Width <= 0 || area.Height <= 0) return false;
        }
        _scaling = scaling > 0 ? scaling : 1;
        _origin = area.Position;
        _width = area.Width / _scaling;
        _height = area.Height / _scaling;
        _direction = direction >= 0 ? 1 : -1;
        _tint = Color.TryParse(vfx?.TintHex ?? "", out var tint) ? tint : Color.Parse("#C8F0FF");
        _duration = Math.Max(0, durationMs) / 1000.0;

        Width = _width;
        Height = _height;
        if (!IsVisible) Show();
        Position = area.Position;
        ClickThroughApplied = ClickThrough.MakeFullyClickThrough(this);
        if (!ClickThroughApplied)
        {
            Stop();
            return false;
        }

        _flakes.Clear();
        _ribbons.Clear();
        _bursts.Clear();
        _elapsed = 0;
        _lastTick = _watch.Elapsed.TotalSeconds;
        Spawn(vfx?.ParticleCount ?? 48);
        _breezeActive = true;
        _playing = true;
        RequestFrame();
        return true;
    }

    /// <summary>
    /// Draws jagged lightning arcs from <paramref name="casterDip"/> to each target in
    /// <paramref name="targetsDip"/> (or short self-discharge arcs when empty), plus radial
    /// electric spark bursts. Coordinates are desktop device-independent pixels. Returns
    /// false without showing anything when click-through is unavailable.
    /// </summary>
    public bool TriggerShock(Screen? screen, PixelRect area, double scaling, Point casterDip,
        IReadOnlyList<Point> targetsDip, BreezeVfxSpec? vfx)
    {
        if (ForceUnsupportedOverlay) return false;
        if (area.Width <= 0 || area.Height <= 0)
        {
            if (screen == null) return false;
            area = screen.WorkingArea;
            if (area.Width <= 0 || area.Height <= 0) return false;
        }
        _scaling = scaling > 0 ? scaling : 1;
        _origin = area.Position;
        _width = area.Width / _scaling;
        _height = area.Height / _scaling;
        var tint = Color.TryParse(vfx?.TintHex ?? "", out var parsed) ? parsed : Color.Parse("#FFE047");

        Width = _width;
        Height = _height;
        if (!IsVisible) Show();
        Position = area.Position;
        ClickThroughApplied = ClickThrough.MakeFullyClickThrough(this);
        if (!ClickThroughApplied)
        {
            Stop();
            return false;
        }

        if (!_playing)
        {
            _elapsed = 0;
            _lastTick = _watch.Elapsed.TotalSeconds;
        }

        Point ToLocal(Point dip) => new(
            Math.Clamp(dip.X - _origin.X / _scaling, 0, _width),
            Math.Clamp(dip.Y - _origin.Y / _scaling, 0, _height));

        var from = ToLocal(casterDip);
        if (targetsDip.Count == 0)
        {
            // Solo cast: short self-discharge arcs radiating around the caster.
            int soloArcs = 3;
            for (int i = 0; i < soloArcs; i++)
            {
                double angle = _rng.NextDouble() * Math.PI * 2;
                double reach = 75 + _rng.NextDouble() * 40;
                var end = new Point(
                    Math.Clamp(from.X + Math.Cos(angle) * reach, 0, _width),
                    Math.Clamp(from.Y + Math.Sin(angle) * reach, 0, _height));
                _shockArcs.Add(new ShockArc { From = from, To = end, At = _elapsed, Tint = tint, Seed = _rng.Next() });
                ShockArcCount++;
            }
        }
        else
        {
            foreach (var targetDip in targetsDip)
            {
                var to = ToLocal(targetDip);
                _shockArcs.Add(new ShockArc { From = from, To = to, At = _elapsed, Tint = tint, Seed = _rng.Next() });
                ShockArcCount++;
            }
        }

        int totalSparks = Math.Clamp(vfx?.ParticleCount ?? 28, 0, 200);
        int origins = 1 + targetsDip.Count;
        int perOrigin = Math.Max(4, totalSparks / origins);
        SpawnElectricSparks(from, perOrigin, tint);
        foreach (var targetDip in targetsDip)
            SpawnElectricSparks(ToLocal(targetDip), perOrigin, tint);

        _playing = true;
        RequestFrame();
        return true;
    }

    /// <summary>
    /// Draws a translucent curling ocean wave matching <see cref="SurfWaveMath.WaveX"/> across
    /// the caster's monitor. Returns false without showing anything when click-through is unavailable.
    /// </summary>
    public bool TriggerSurf(Screen? screen, PixelRect area, double scaling, Point casterDip,
        double casterWidthDip, double casterHeightDip, int direction, WaveSpec? wave, int durationMs, BreezeVfxSpec? vfx)
    {
        if (ForceUnsupportedOverlay) return false;
        if (area.Width <= 0 || area.Height <= 0)
        {
            if (screen == null) return false;
            area = screen.WorkingArea;
            if (area.Width <= 0 || area.Height <= 0) return false;
        }
        _scaling = scaling > 0 ? scaling : 1;
        _origin = area.Position;
        _width = area.Width / _scaling;
        _height = area.Height / _scaling;

        Width = _width;
        Height = _height;
        if (!IsVisible) Show();
        Position = area.Position;
        ClickThroughApplied = ClickThrough.MakeFullyClickThrough(this);
        if (!ClickThroughApplied)
        {
            Stop();
            return false;
        }

        if (!_playing)
        {
            _elapsed = 0;
            _lastTick = _watch.Elapsed.TotalSeconds;
        }

        var spec = wave ?? new WaveSpec();
        double originLocalX = casterDip.X - _origin.X / _scaling;
        double floorLocalY = Math.Clamp(casterDip.Y - _origin.Y / _scaling, 40, _height);
        var tint = Color.TryParse(vfx?.TintHex ?? "", out var parsed) ? parsed : Color.Parse("#2E9CCA");
        _surfWave = new SurfWaveVisual
        {
            OriginX = originLocalX,
            FloorY = floorLocalY,
            Dir = direction >= 0 ? 1 : -1,
            Speed = spec.SpeedDipPerSec,
            Width = Math.Max(60, casterWidthDip) * spec.WidthScale,
            Height = Math.Max(80, casterHeightDip) * spec.HeightScale,
            Duration = Math.Max(0.4, durationMs / 1000.0),
            StartAt = _elapsed,
            CancelAt = double.PositiveInfinity,
            Tint = tint,
        };
        SurfWaveCount++;
        _playing = true;
        RequestFrame();
        return true;
    }

    /// <summary>Fades out an active surf wave over 0.2 s when the caster stops surfing early.</summary>
    public void CancelSurf()
    {
        if (_surfWave is { } w && double.IsPositiveInfinity(w.CancelAt))
            w.CancelAt = _elapsed;
    }

    /// <summary>
    /// Draws an expanding floor shockwave ring and dust puffs centered at <paramref name="casterFootDip"/>
    /// when a mate lands a body slam. Returns false without showing anything when click-through is unavailable.
    /// </summary>
    public bool TriggerSlam(Screen? screen, PixelRect area, double scaling, Point casterFootDip, BreezeVfxSpec? vfx)
    {
        if (ForceUnsupportedOverlay) return false;
        if (area.Width <= 0 || area.Height <= 0)
        {
            if (screen == null) return false;
            area = screen.WorkingArea;
            if (area.Width <= 0 || area.Height <= 0) return false;
        }
        _scaling = scaling > 0 ? scaling : 1;
        _origin = area.Position;
        _width = area.Width / _scaling;
        _height = area.Height / _scaling;

        Width = _width;
        Height = _height;
        if (!IsVisible) Show();
        Position = area.Position;
        ClickThroughApplied = ClickThrough.MakeFullyClickThrough(this);
        if (!ClickThroughApplied)
        {
            Stop();
            return false;
        }

        if (!_playing)
        {
            _elapsed = 0;
            _lastTick = _watch.Elapsed.TotalSeconds;
        }

        double x = Math.Clamp(casterFootDip.X - _origin.X / _scaling, 0, _width);
        double y = Math.Clamp(casterFootDip.Y - _origin.Y / _scaling, 12, _height);
        var tint = Color.TryParse(vfx?.TintHex ?? "", out var parsed) ? parsed : Color.Parse("#D9C3A3");
        var wave = new SlamWaveVisual { X = x, Y = y, At = _elapsed, Tint = tint };
        int dustCount = Math.Clamp(vfx?.ParticleCount ?? 24, 0, 120);
        for (int i = 0; i < dustCount; i++)
        {
            int side = i % 2 == 0 ? 1 : -1;
            double speed = 80 + _rng.NextDouble() * 240;
            wave.Dust.Add(new Spark
            {
                X = x + side * (10 + _rng.NextDouble() * 24),
                Y = y - 2 - _rng.NextDouble() * 8,
                Vx = side * speed,
                Vy = -(65 + _rng.NextDouble() * 145),
                MaxLife = 0.35 + _rng.NextDouble() * 0.30,
                Size = 2.6 + _rng.NextDouble() * 3.8,
                Tint = i % 3 == 0 ? Color.Parse("#FFF4DE") : tint,
            });
        }
        _slamWaves.Add(wave);
        SlamWaveCount++;
        _playing = true;
        RequestFrame();
        return true;
    }

    void SpawnElectricSparks(Point at, int count, Color tint)
    {
        for (int i = 0; i < count; i++)
        {
            double angle = _rng.NextDouble() * Math.PI * 2;
            double speed = 110 + _rng.NextDouble() * 250;
            _shockSparks.Add(new Spark
            {
                X = at.X,
                Y = at.Y,
                Vx = Math.Cos(angle) * speed,
                Vy = Math.Sin(angle) * speed - 45,
                MaxLife = 0.35 + _rng.NextDouble() * 0.25,
                Size = 1.4 + _rng.NextDouble() * 1.8,
                Tint = i % 3 == 0 ? Color.Parse("#FFFDE7") : tint,
            });
        }
    }

    /// <summary>
    /// Adds a burst of frost where a mate hit a wall: <paramref name="wallXScreen"/> and
    /// <paramref name="impactYScreen"/> are on the screen, in screen units, and
    /// <paramref name="wallSide"/> is the wall (±1). Nothing happens when no breeze is playing.
    /// </summary>
    public void AddWallImpact(double wallXScreen, double impactYScreen, int wallSide)
    {
        if (!_playing || !IsVisible) return;
        double s = _scaling > 0 ? _scaling : 1;
        double x = Math.Clamp((wallXScreen - _origin.X) / s, 0, _width);
        double y = Math.Clamp((impactYScreen - _origin.Y) / s, 0, _height);
        var burst = new WallBurst { X = x, Y = y, At = _elapsed };
        // Sparks fly away from the wall, into the screen, as the mate bounces off it.
        double inward = wallSide >= 0 ? Math.PI : 0;
        int count = 14 + _rng.Next(5);
        for (int i = 0; i < count; i++)
        {
            double angle = inward + (_rng.NextDouble() - 0.5) * 1.7;
            double speed = 90 + _rng.NextDouble() * 260;
            burst.Sparks.Add(new Spark
            {
                X = x,
                Y = y,
                Vx = Math.Cos(angle) * speed,
                Vy = Math.Sin(angle) * speed - 40,
                MaxLife = 0.35 + _rng.NextDouble() * 0.45,
                Size = 1 + _rng.NextDouble() * 2,
            });
        }
        _bursts.Add(burst);
        WallBurstCount++;
    }

    /// <summary>Ends the breeze at once, and hides the window. The next gust starts afresh.</summary>
    public void Stop()
    {
        _playing = false;
        _breezeActive = false;
        _flakes.Clear();
        _ribbons.Clear();
        _bursts.Clear();
        _shockArcs.Clear();
        _shockSparks.Clear();
        _slamWaves.Clear();
        _surfWave = null;
        _view.InvalidateVisual();
        if (IsVisible) Hide();
    }

    // ---- The animation, which runs only while a breeze is playing ----

    void RequestFrame()
    {
        if (_framePending) return;
        _framePending = true;
        RequestAnimationFrame(OnFrame);
    }

    void OnFrame(TimeSpan _)
    {
        _framePending = false;
        if (!_playing) return;
        double now = _watch.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTick, 0, 0.1);
        _lastTick = now;
        _elapsed += dt;
        Update(dt);
        _view.InvalidateVisual();
        bool keepBreeze = _breezeActive && _elapsed < EndAt;
        bool keepBursts = _bursts.Any(burst => _elapsed - burst.At < WallBurstSeconds);
        bool keepShock = _shockArcs.Any(arc => _elapsed - arc.At < ShockArcSeconds)
            || _shockSparks.Any(spark => spark.Life < spark.MaxLife);
        bool keepSurf = _surfWave != null;
        bool keepSlam = _slamWaves.Any(sw => _elapsed - sw.At < SlamWaveSeconds || sw.Dust.Any(d => d.Life < d.MaxLife));
        if (keepBreeze || keepBursts || keepShock || keepSurf || keepSlam) RequestFrame();
        else Stop();
    }

    /// <summary>When the gust and its fade are over. A wall burst may keep the window up a little longer.</summary>
    double EndAt => _duration + FadeOutSeconds;

    void Update(double dt)
    {
        foreach (var flake in _flakes)
        {
            flake.X += flake.Vx * dt;
            flake.Y += flake.Vy * dt;
            flake.Rot += flake.Spin * dt;
            flake.Bob += flake.BobSpeed * dt;
            // Blown off one side, it comes back on the other.
            if (_direction > 0 && flake.X > _width + 12) flake.X = -12;
            else if (_direction < 0 && flake.X < -12) flake.X = _width + 12;
            if (flake.Y < -12) flake.Y = _height + 12;
            else if (flake.Y > _height + 12) flake.Y = -12;
        }
        foreach (var burst in _bursts)
        {
            foreach (var spark in burst.Sparks)
            {
                if (spark.Life >= spark.MaxLife) continue;
                spark.Life += dt;
                spark.X += spark.Vx * dt;
                spark.Y += spark.Vy * dt;
                spark.Vx *= Math.Exp(-1.5 * dt);
                spark.Vy = spark.Vy * Math.Exp(-1.5 * dt) + 120 * dt;
            }
        }
        _bursts.RemoveAll(burst => _elapsed - burst.At > WallBurstSeconds + 0.5);
        foreach (var spark in _shockSparks)
        {
            if (spark.Life >= spark.MaxLife) continue;
            spark.Life += dt;
            spark.X += spark.Vx * dt;
            spark.Y += spark.Vy * dt;
            spark.Vx *= Math.Exp(-3.0 * dt);
            spark.Vy = spark.Vy * Math.Exp(-3.0 * dt) + 220 * dt;
        }
        _shockArcs.RemoveAll(arc => _elapsed - arc.At > ShockArcSeconds + 0.1);
        _shockSparks.RemoveAll(spark => spark.Life >= spark.MaxLife);
        if (_breezeActive && _elapsed >= EndAt)
        {
            _breezeActive = false;
            _flakes.Clear();
            _ribbons.Clear();
        }
        if (_surfWave is { } sw)
        {
            double age = _elapsed - sw.StartAt;
            double end = Math.Min(sw.Duration + 0.45, sw.CancelAt - sw.StartAt + 0.20);
            if (age < sw.Duration && age < sw.CancelAt - sw.StartAt && _rng.NextDouble() < 0.75)
            {
                double wx = SurfWaveMath.WaveX(sw.OriginX, sw.Dir, sw.Speed, age);
                sw.Drops.Add(new Spark
                {
                    X = wx + sw.Dir * sw.Width * (0.20 + _rng.NextDouble() * 0.22),
                    Y = sw.FloorY - 6 - _rng.NextDouble() * 20,
                    Vx = sw.Dir * (60 + _rng.NextDouble() * 140),
                    Vy = -(70 + _rng.NextDouble() * 150),
                    MaxLife = 0.35 + _rng.NextDouble() * 0.25,
                    Size = 2.0 + _rng.NextDouble() * 2.5,
                    Tint = Color.Parse("#A8EDFF"),
                });
            }
            foreach (var d in sw.Drops)
            {
                if (d.Life >= d.MaxLife) continue;
                d.Life += dt;
                d.X += d.Vx * dt;
                d.Y += d.Vy * dt;
                d.Vy += 420 * dt;
            }
            sw.Drops.RemoveAll(d => d.Life >= d.MaxLife);
            if (age >= end && sw.Drops.Count == 0) _surfWave = null;
        }
        foreach (var slam in _slamWaves)
        {
            foreach (var d in slam.Dust)
            {
                if (d.Life >= d.MaxLife) continue;
                d.Life += dt;
                d.X += d.Vx * dt;
                d.Y += d.Vy * dt;
                d.Vx *= Math.Exp(-2.2 * dt);
                d.Vy += 320 * dt;
            }
            slam.Dust.RemoveAll(d => d.Life >= d.MaxLife);
        }
        _slamWaves.RemoveAll(slam => _elapsed - slam.At >= SlamWaveSeconds && slam.Dust.Count == 0);
    }

    void Spawn(int particleCount)
    {
        int flakes = Math.Clamp(particleCount, 0, 500);
        for (int i = 0; i < flakes; i++)
        {
            _flakes.Add(new Flake
            {
                X = _rng.NextDouble() * _width,
                Y = _rng.NextDouble() * _height,
                Vx = _direction * (40 + _rng.NextDouble() * 120),
                Vy = (_rng.NextDouble() - 0.5) * 30,
                Size = 2 + _rng.NextDouble() * 5,
                Rot = _rng.NextDouble() * Math.PI * 2,
                Spin = (_rng.NextDouble() - 0.5) * 2.5,
                Bob = _rng.NextDouble() * Math.PI * 2,
                BobSpeed = 1 + _rng.NextDouble() * 2,
                Alpha = 0.35 + _rng.NextDouble() * 0.5,
            });
        }
        int ribbons = 8 + _rng.Next(5);
        for (int i = 0; i < ribbons; i++)
        {
            _ribbons.Add(new Ribbon
            {
                Y = (0.08 + 0.84 * _rng.NextDouble()) * _height,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Speed = 120 + _rng.NextDouble() * 220,
                Length = Math.Max(60, _width * (0.25 + _rng.NextDouble() * 0.35)),
                Thickness = 1.5 + _rng.NextDouble() * 2.5,
                Alpha = 0.10 + _rng.NextDouble() * 0.16,
            });
        }
    }

    /// <summary>How solid the breeze is now: up over the first moment, full, then away at the end.</summary>
    double Fade()
    {
        double inPart = Math.Clamp(_elapsed / FadeInSeconds, 0, 1);
        double outPart = _elapsed <= _duration ? 1 : Math.Clamp((EndAt - _elapsed) / FadeOutSeconds, 0, 1);
        return Math.Min(inPart, outPart);
    }

    // ---- Drawing: all vectors, no bitmaps ----

    static Color Fade(Color colour, double alpha) =>
        Color.FromArgb((byte)Math.Clamp(colour.A * alpha, 0, 255), colour.R, colour.G, colour.B);

    private void Draw(DrawingContext ctx)
    {
        if (!_playing) return;
        double fade = Fade();
        double w = Math.Max(1, _width), h = Math.Max(1, _height);

        if (_breezeActive && fade > 0.001)
        {
            // A breath of frost over the whole screen.
            ctx.DrawRectangle(new SolidColorBrush(Fade(_tint, 0.05 * fade)), null, new Rect(0, 0, w, h));

            foreach (var ribbon in _ribbons)
            {
                double span = w + 2 * ribbon.Length;
                double sweep = (_elapsed * ribbon.Speed * _direction + ribbon.Phase * 80) % span;
                if (sweep < 0) sweep += span;
                double start = _direction > 0 ? sweep - ribbon.Length : w + ribbon.Length - sweep;
                double y = ribbon.Y + 6 * Math.Sin(ribbon.Phase + _elapsed * 1.7);
                double end = start + _direction * ribbon.Length;

                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(start, y), false);
                    g.CubicBezierTo(new Point(start + _direction * ribbon.Length / 3, y - 14),
                        new Point(start + _direction * 2 * ribbon.Length / 3, y + 14), new Point(end, y), true);
                    g.EndFigure(false);
                }
                var soft = new Pen(new SolidColorBrush(Fade(_tint, fade * ribbon.Alpha)), ribbon.Thickness, lineCap: PenLineCap.Round);
                ctx.DrawGeometry(null, soft, geometry);
                var core = new Pen(new SolidColorBrush(Fade(Colors.White, fade * ribbon.Alpha * 0.7)), Math.Max(0.7, ribbon.Thickness * 0.4), lineCap: PenLineCap.Round);
                ctx.DrawGeometry(null, core, geometry);
            }

            foreach (var flake in _flakes)
            {
                double alpha = fade * flake.Alpha, r = flake.Size;
                double bob = 1.5 * Math.Sin(flake.Bob);
                ctx.DrawEllipse(new SolidColorBrush(Fade(_tint, alpha * 0.25)), null, new Point(flake.X, flake.Y + bob), r * 1.5, r * 1.5);
                var pen = new Pen(new SolidColorBrush(Fade(Colors.White, alpha)), 1, lineCap: PenLineCap.Round);
                for (int k = 0; k < 3; k++)
                {
                    double a = flake.Rot + k * Math.PI / 3;
                    double dx = Math.Cos(a) * r, dy = Math.Sin(a) * r;
                    ctx.DrawLine(pen, new Point(flake.X - dx, flake.Y + bob - dy), new Point(flake.X + dx, flake.Y + bob + dy));
                }
            }
        }

        foreach (var burst in _bursts)
        {
            double age = _elapsed - burst.At;
            if (age < 0 || age > WallBurstSeconds) continue;
            double left = 1 - age / WallBurstSeconds;
            double grow = Math.Clamp(age / 0.55, 0, 1);
            double ringAlpha = (1 - grow) * left;
            if (ringAlpha > 0.01)
            {
                double radius = 8 + 90 * Math.Sqrt(grow);
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Fade(_tint, ringAlpha * 0.8)), 1.6),
                    new Point(burst.X, burst.Y), radius, radius);
            }
            foreach (var spark in burst.Sparks)
            {
                if (spark.Life >= spark.MaxLife) continue;
                double alpha = 1 - spark.Life / spark.MaxLife;
                var pen = new Pen(new SolidColorBrush(Fade(Colors.White, alpha)), spark.Size, lineCap: PenLineCap.Round);
                ctx.DrawLine(pen, new Point(spark.X, spark.Y), new Point(spark.X - spark.Vx * 0.03, spark.Y - spark.Vy * 0.03));
            }
        }

        var coreWhite = Color.Parse("#FFFDE7");
        foreach (var arc in _shockArcs)
        {
            double age = _elapsed - arc.At;
            if (age < 0 || age >= ShockArcSeconds) continue;
            double alpha = 1.0 - Math.Clamp((age - ShockArcSeconds * 0.4) / (ShockArcSeconds * 0.6), 0, 1);
            int step = (int)(age / ShockJitterSeconds);
            var arcRng = new Random(arc.Seed ^ (step * 7919));
            var main = BuildBolt(arc.From, arc.To, 4, 28, arcRng);
            var glowPen = new Pen(new SolidColorBrush(Fade(arc.Tint, alpha * 0.65)), 7.0, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var midPen = new Pen(new SolidColorBrush(Fade(arc.Tint, alpha * 0.95)), 3.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var corePen = new Pen(new SolidColorBrush(Fade(coreWhite, alpha)), 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            DrawPolyline(ctx, main, glowPen);
            DrawPolyline(ctx, main, midPen);
            DrawPolyline(ctx, main, corePen);

            int branches = 1 + arcRng.Next(2);
            for (int b = 0; b < branches && main.Count > 2; b++)
            {
                var start = main[1 + arcRng.Next(main.Count - 2)];
                double ang = Math.Atan2(arc.To.Y - arc.From.Y, arc.To.X - arc.From.X) + (arcRng.NextDouble() - 0.5) * 1.4;
                double len = 28 + arcRng.NextDouble() * 44;
                var end = new Point(start.X + Math.Cos(ang) * len, start.Y + Math.Sin(ang) * len);
                var sub = BuildBolt(start, end, 2, 12, arcRng);
                var subGlow = new Pen(new SolidColorBrush(Fade(arc.Tint, alpha * 0.45)), 3.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                var subCore = new Pen(new SolidColorBrush(Fade(coreWhite, alpha * 0.85)), 1.0, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                DrawPolyline(ctx, sub, subGlow);
                DrawPolyline(ctx, sub, subCore);
            }
        }

        foreach (var spark in _shockSparks)
        {
            if (spark.Life >= spark.MaxLife) continue;
            double alpha = 1 - spark.Life / spark.MaxLife;
            var pen = new Pen(new SolidColorBrush(Fade(spark.Tint, alpha)), spark.Size, lineCap: PenLineCap.Round);
            ctx.DrawLine(pen, new Point(spark.X, spark.Y), new Point(spark.X - spark.Vx * 0.032, spark.Y - spark.Vy * 0.032));
        }

        if (_surfWave is { } sw)
        {
            double age = _elapsed - sw.StartAt;
            double rise = Math.Clamp(age / 0.30, 0, 1);
            double collapse = age <= sw.Duration ? 1.0 : Math.Clamp(1.0 - (age - sw.Duration) / 0.45, 0, 1);
            double cancelFade = double.IsPositiveInfinity(sw.CancelAt) ? 1.0 : Math.Clamp(1.0 - (_elapsed - sw.CancelAt) / 0.20, 0, 1);
            double env = rise * collapse * cancelFade;
            if (env > 0.01)
            {
                double wx = SurfWaveMath.WaveX(sw.OriginX, sw.Dir, sw.Speed, age);
                double ww = sw.Width, wh = sw.Height * (0.25 + 0.75 * env);
                double fy = sw.FloorY;
                double d = sw.Dir;

                // Soft floor shadow under the wave body.
                ctx.DrawEllipse(new SolidColorBrush(Fade(Color.Parse("#0B2A45"), 0.20 * env)), null,
                    new Point(wx - d * ww * 0.05, fy), ww * 0.52, 8);

                var bodyGeo = new StreamGeometry();
                using (var g = bodyGeo.Open())
                {
                    g.BeginFigure(new Point(wx - d * ww * 0.55, fy), true);
                    g.CubicBezierTo(
                        new Point(wx - d * ww * 0.28, fy - wh * (0.18 + 0.06 * Math.Sin(age * 6))),
                        new Point(wx - d * ww * 0.05, fy - wh * 1.05),
                        new Point(wx + d * ww * 0.22, fy - wh * 0.96), true);
                    g.CubicBezierTo(
                        new Point(wx + d * ww * 0.42, fy - wh * 0.85),
                        new Point(wx + d * ww * 0.26, fy - wh * 0.35),
                        new Point(wx + d * ww * 0.45, fy), true);
                    g.EndFigure(true);
                }
                var bodyBrush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    GradientStops =
                    [
                        new GradientStop(Fade(Color.Parse("#1B6CA8"), 0.55 * env), 0),
                        new GradientStop(Fade(sw.Tint, 0.58 * env), 1),
                    ],
                };
                ctx.DrawGeometry(bodyBrush, null, bodyGeo);

                // Bright curling crest lip + specular highlight.
                var crestGeo = new StreamGeometry();
                using (var g = crestGeo.Open())
                {
                    g.BeginFigure(new Point(wx - d * ww * 0.16, fy - wh * 0.80), false);
                    g.CubicBezierTo(
                        new Point(wx + d * ww * 0.08, fy - wh * 1.12),
                        new Point(wx + d * ww * 0.36, fy - wh * 1.02),
                        new Point(wx + d * ww * 0.40, fy - wh * 0.66), true);
                    g.EndFigure(false);
                }
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(Fade(Color.Parse("#56CCF2"), 0.85 * env)), 10, lineCap: PenLineCap.Round), crestGeo);
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(Fade(Color.Parse("#A8EDFF"), 0.92 * env)), 4.5, lineCap: PenLineCap.Round), crestGeo);

                // Crest foam puffs & trailing wake ripples.
                var foamBrush = new SolidColorBrush(Fade(Colors.White, 0.78 * env));
                for (int i = 0; i < 6; i++)
                {
                    double u = i / 5.0;
                    double px = wx + d * ww * (-0.12 + 0.50 * u);
                    double py = fy - wh * (0.86 + 0.14 * Math.Sin(u * Math.PI)) + 3 * Math.Sin(age * 10 + i);
                    double r = 5 + 4 * Math.Sin(u * Math.PI);
                    ctx.DrawEllipse(foamBrush, null, new Point(px, py), r, r * 0.75);
                }
                var ripplePen = new Pen(new SolidColorBrush(Fade(Color.Parse("#A8EDFF"), 0.55 * env)), 2.2, lineCap: PenLineCap.Round);
                for (int i = 0; i < 3; i++)
                {
                    double rx = wx - d * ww * (0.28 + 0.12 * i);
                    double ry = fy - 4 - 5 * i + 2.5 * Math.Sin(age * 8 + i * 2);
                    ctx.DrawLine(ripplePen, new Point(rx - 14, ry), new Point(rx + 14, ry));
                }
            }

            foreach (var drop in sw.Drops)
            {
                if (drop.Life >= drop.MaxLife) continue;
                double a = 1 - drop.Life / drop.MaxLife;
                ctx.DrawEllipse(new SolidColorBrush(Fade(drop.Tint, a * 0.85)), null,
                    new Point(drop.X, drop.Y), drop.Size, drop.Size);
            }
        }

        foreach (var slam in _slamWaves)
        {
            double age = _elapsed - slam.At;
            if (age >= 0 && age < SlamWaveSeconds)
            {
                double t = Math.Clamp(age / SlamWaveSeconds, 0, 1);
                double ease = 1.0 - Math.Pow(1.0 - t, 3);
                double alpha = (1.0 - t);
                double rx = 36 + 380 * ease;
                double ry = 8 + 26 * ease;
                if (alpha > 0.01)
                {
                    // Ground impact flash fading quickly.
                    double flash = Math.Clamp(1.0 - age / 0.16, 0, 1);
                    if (flash > 0.01)
                        ctx.DrawEllipse(new SolidColorBrush(Fade(Color.Parse("#FFF4DE"), 0.55 * flash)), null,
                            new Point(slam.X, slam.Y), 46 + 52 * (1 - flash), 10 + 10 * (1 - flash));
                    ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Fade(slam.Tint, alpha * 0.85)), 4.2 * (1 - 0.5 * t)),
                        new Point(slam.X, slam.Y), rx, ry);
                    ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Fade(Color.Parse("#FFF4DE"), alpha * 0.7)), 1.8),
                        new Point(slam.X, slam.Y), rx * 0.72, ry * 0.72);
                }
            }
            foreach (var d in slam.Dust)
            {
                if (d.Life >= d.MaxLife) continue;
                double a = 1 - d.Life / d.MaxLife;
                ctx.DrawEllipse(new SolidColorBrush(Fade(d.Tint, a * 0.65)), null,
                    new Point(d.X, d.Y), d.Size, d.Size * 0.82);
            }
        }
    }

    static List<Point> BuildBolt(Point from, Point to, int subdivisions, double displacement, Random rng)
    {
        var pts = new List<Point> { from, to };
        double disp = displacement;
        for (int pass = 0; pass < subdivisions; pass++)
        {
            var next = new List<Point>(pts.Count * 2 - 1);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var a = pts[i];
                var b = pts[i + 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                double nx = len > 1e-3 ? -dy / len : 0;
                double ny = len > 1e-3 ? dx / len : 0;
                double off = (rng.NextDouble() - 0.5) * 2.0 * disp;
                next.Add(a);
                next.Add(new Point((a.X + b.X) * 0.5 + nx * off, (a.Y + b.Y) * 0.5 + ny * off));
            }
            next.Add(pts[^1]);
            pts = next;
            disp *= 0.55;
        }
        return pts;
    }

    static void DrawPolyline(DrawingContext ctx, IReadOnlyList<Point> points, Pen pen)
    {
        if (points.Count < 2) return;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(points[0], false);
            for (int i = 1; i < points.Count; i++) g.LineTo(points[i]);
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geometry);
    }

    sealed class BreezeView(BreezeOverlayWindow owner) : Control
    {
        public override void Render(DrawingContext context) => owner.Draw(context);
    }

    sealed class Flake
    {
        public double X, Y, Vx, Vy, Size, Rot, Spin, Bob, BobSpeed, Alpha;
    }

    sealed class Ribbon
    {
        public double Y, Phase, Speed, Length, Thickness, Alpha;
    }

    sealed class WallBurst
    {
        public double X, Y, At;
        public readonly List<Spark> Sparks = [];
    }

    sealed class Spark
    {
        public double X, Y, Vx, Vy, Life, MaxLife, Size;
        public Color Tint = Colors.White;
    }

    sealed class ShockArc
    {
        public Point From, To;
        public double At;
        public Color Tint = Color.Parse("#FFE047");
        public int Seed;
    }

    sealed class SurfWaveVisual
    {
        public double OriginX, FloorY, Speed, Width, Height, Duration, StartAt, CancelAt;
        public int Dir;
        public Color Tint = Color.Parse("#2E9CCA");
        public readonly List<Spark> Drops = [];
    }

    sealed class SlamWaveVisual
    {
        public double X, Y, At;
        public Color Tint = Color.Parse("#D9C3A3");
        public readonly List<Spark> Dust = [];
    }
}
