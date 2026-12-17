using Avalonia;
using Avalonia.Controls;
using System.Globalization;
using Avalonia.Media;
using DeskDancer.Characters;
using DeskDancer.Engine;

namespace DeskDancer.Ui;

/// <summary>The drawing surface inside a mate's window.</summary>
public sealed class MateView : Control
{
    public MateBrain? Brain { get; set; }
    public ICharacter? Character { get; set; }
    /// <summary>Character height in device-independent pixels.</summary>
    public double CharacterHeight { get; set; } = 150;
    /// <summary>Debug mode: draw a label naming the animation being shown. Set by the window, which owns the settings; this view is also compiled into the Android app, where there is no desktop App type to ask.</summary>
    public bool DebugLabels { get; set; }
    /// <summary>Screen pixels per device-independent pixel.</summary>
    public double Scaling { get; set; } = 1;
    /// <summary>Top-left corner of the window in screen pixels.</summary>
    public double OriginX { get; set; }
    public double OriginY { get; set; }

    static readonly IBrush DebugLabelBackground = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0));
    string? _debugText;
    FormattedText? _debugFormatted;

    /// <summary>The debug label: the mate's state and the clip it is showing, with the move's or
    /// action's own name where it has one - e.g. "Dance · Star Jump (dance_star_jump)".</summary>
    void DrawDebugLabel(DrawingContext ctx, MateBrain brain)
    {
        string? name = brain.CurrentMoveName ?? brain.CurrentActionName;
        string text = name != null ? $"{brain.State} · {name} ({brain.Clip})" : $"{brain.State} · {brain.Clip}";
        // Rebuilt only when the label changes: making one of these every frame is slow.
        if (_debugFormatted == null || _debugText != text)
        {
            _debugText = text;
            _debugFormatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
        }
        var formatted = _debugFormatted;
        double w = formatted.Width + 12, h = formatted.Height + 6;
        double x = Bounds.Width > w ? (Bounds.Width - w) / 2 : 2, y = 4;
        ctx.DrawRectangle(DebugLabelBackground, null, new Rect(x, y, w, h), 4, 4);
        ctx.DrawText(formatted, new Point(x + 6, y + 3));
    }

    public MateView()
    {
        // Mouse input is handled by the window, which is hit-testable everywhere.
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext ctx)
    {
        var brain = Brain;
        var character = Character;
        if (brain == null || character == null) return;

        double s = Scaling <= 0 ? 1 : Scaling, h = CharacterHeight;
        var feet = new Point((brain.FootX - OriginX) / s, (brain.FootY - OriginY) / s);

        // A mate blown into a wall bounces through the air too, so its shadow stays on the floor.
        bool airborne = brain.State is MateState.Drag or MateState.Fall
                        || (brain.State == MateState.React && brain.FootY < brain.Floor - 1);
        double floorY = airborne ? (brain.Floor - OriginY) / s : feet.Y;
        double lift = airborne ? Math.Max(0, (brain.Floor - brain.FootY) / brain.H) : brain.Body.Y;
        MateRenderer.DrawFloor(ctx, new Point(feet.X, floorY), h, character.AspectRatio, lift, brain.Energy, brain.Beat);

        var frame = new CharacterFrame
        {
            Clip = brain.Clip,
            ClipTime = brain.ClipTime,
            Limbs = brain.Limbs,
            Time = brain.Time,
            Beat = brain.Beat,
            Energy = brain.Energy,
            Trail = brain.Trail,
        };
        MateRenderer.DrawCharacter(ctx, character, h, feet, brain.Body, brain.Facing, frame);

        var particles = brain.Particles.Items;
        for (int i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            MateRenderer.DrawParticle(ctx, p, new Point((p.X - OriginX) / s, (p.Y - OriginY) / s), h);
        }

        if (DebugLabels) DrawDebugLabel(ctx, brain);
    }
}
