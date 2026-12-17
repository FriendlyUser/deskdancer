using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using DeskDancer.Characters;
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

    readonly BreezeView _view;
    readonly Stopwatch _watch = Stopwatch.StartNew();
    readonly Random _rng = new();
    readonly List<Flake> _flakes = [];
    readonly List<Ribbon> _ribbons = [];
    readonly List<WallBurst> _bursts = [];

    bool _playing, _framePending;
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

    /// <summary>What is moving now: the drifting flakes, the ribbons, and sparks still flying.</summary>
    public int ActiveParticleCount =>
        _flakes.Count + _ribbons.Count + _bursts.Sum(burst => burst.Sparks.Count(spark => spark.Life < spark.MaxLife));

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
        _playing = true;
        RequestFrame();
        return true;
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
        _flakes.Clear();
        _ribbons.Clear();
        _bursts.Clear();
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
        if (_elapsed < EndAt || _bursts.Any(burst => _elapsed - burst.At < WallBurstSeconds)) RequestFrame();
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

        if (fade > 0.001)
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
    }
}
