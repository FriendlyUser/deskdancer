using System.Text.Json;

namespace DeskDancer.Characters;

/// <summary>
/// What a mate does when a gust of wind blows it into a wall: how much of the speed it
/// keeps, how hard it is thrown back up, how long it is squashed against the wall, and how
/// long it goes on shivering afterwards. Distances are in device-independent pixels, speeds
/// in device-independent pixels a second, and a lift that is negative throws the mate up.
/// </summary>
public sealed record WallImpactSpec(
    double Restitution = 0.35,
    double BounceLiftDipPerSec = -260,
    int SquashMs = 130,
    int StunMs = 850,
    IReadOnlyList<string>? ReactionFallbackChain = null)
{
    /// <summary>Reads a "wallImpact" block; anything missing keeps its usual value, and every number is kept to a safe range.</summary>
    public static WallImpactSpec Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return new WallImpactSpec();
        return new WallImpactSpec(
            Restitution: Math.Clamp(Number(e, "restitution") ?? 0.35, 0, 2),
            BounceLiftDipPerSec: Math.Clamp(Number(e, "bounceLiftDipPerSec") ?? -260, -10_000, 10_000),
            SquashMs: (int)Math.Clamp(Number(e, "squashMs") ?? 130, 0, 5000),
            StunMs: (int)Math.Clamp(Number(e, "stunMs") ?? 850, 0, 60_000),
            ReactionFallbackChain: Words(e, "reactionFallbackChain"));
    }

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static IReadOnlyList<string>? Words(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } word)
                list.Add(word.ToLowerInvariant());
        return list;
    }
}

/// <summary>The look of the breeze a wind gust draws, for the overlay window that shows it.</summary>
public sealed record BreezeVfxSpec(string Style = "icy_breeze", int ParticleCount = 48, string TintHex = "#C8F0FF")
{
    /// <summary>Reads a "vfx" block; anything missing keeps its usual value.</summary>
    public static BreezeVfxSpec Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return new BreezeVfxSpec();
        string style = Text(e, "style") is { Length: > 0 } s ? s : "icy_breeze";
        string tint = Text(e, "tintHex") is { Length: > 0 } t ? t : "#C8F0FF";
        return new BreezeVfxSpec(style, (int)Math.Clamp(Number(e, "particleCount") ?? 48, 0, 500), tint);
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>
/// What a mate does when struck by an electric shock: brief hitstop jitter, a short radial
/// knockback hop under high drag, and a static stun afterwards. Distances are in
/// device-independent pixels, speeds in device-independent pixels a second, and a negative
/// lift throws the mate up.
/// </summary>
public sealed record ShockSpec(
    int HitstopMs = 200,
    double KnockbackSpeedDipPerSec = 520,
    double KnockbackLiftDipPerSec = -260,
    double DragPerSec = 6.5,
    int StunMs = 1100,
    double WallRestitution = 0.25,
    IReadOnlyList<string>? ReactionFallbackChain = null)
{
    /// <summary>Reads a "shock" block; anything missing keeps its usual value, and every number is kept to a safe range.</summary>
    public static ShockSpec Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return new ShockSpec();
        return new ShockSpec(
            HitstopMs: (int)Math.Clamp(Number(e, "hitstopMs") ?? 200, 0, 2000),
            KnockbackSpeedDipPerSec: Math.Clamp(Number(e, "knockbackSpeedDipPerSec") ?? 520, 0, 10_000),
            KnockbackLiftDipPerSec: Math.Clamp(Number(e, "knockbackLiftDipPerSec") ?? -260, -10_000, 10_000),
            DragPerSec: Math.Clamp(Number(e, "dragPerSec") ?? 6.5, 0.1, 100),
            StunMs: (int)Math.Clamp(Number(e, "stunMs") ?? 1100, 0, 60_000),
            WallRestitution: Math.Clamp(Number(e, "wallRestitution") ?? 0.25, 0, 2),
            ReactionFallbackChain: Words(e, "reactionFallbackChain"));
    }

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static IReadOnlyList<string>? Words(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } word)
                list.Add(word.ToLowerInvariant());
        return list;
    }
}

/// <summary>
/// What a mate does when caught in a traveling surf wave: how fast the wave moves, its size
/// relative to the caster, how strongly it carries mates, how long they ride before slipping
/// off mid-screen, wet skid deceleration, and soft wall rebound.
/// </summary>
public sealed record WaveSpec(
    double SpeedDipPerSec = 450,
    double WidthScale = 2.8,
    double HeightScale = 1.5,
    double CarryFactor = 0.72,
    double MaxRideSeconds = 0.55,
    double SkidDecelDipPerSec2 = 750,
    double WallRestitution = 0.25)
{
    /// <summary>Reads a "wave" block; anything missing keeps its usual value, and every number is kept to a safe range.</summary>
    public static WaveSpec Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return new WaveSpec();
        return new WaveSpec(
            SpeedDipPerSec: Math.Clamp(Number(e, "speedDipPerSec") ?? 450, 50, 5000),
            WidthScale: Math.Clamp(Number(e, "widthScale") ?? 2.8, 0.5, 10),
            HeightScale: Math.Clamp(Number(e, "heightScale") ?? 1.5, 0.3, 5),
            CarryFactor: Math.Clamp(Number(e, "carryFactor") ?? 0.72, 0.1, 0.95),
            MaxRideSeconds: Math.Clamp(Number(e, "maxRideSeconds") ?? 0.55, 0.1, 3.0),
            SkidDecelDipPerSec2: Math.Clamp(Number(e, "skidDecelDipPerSec2") ?? 750, 50, 20_000),
            WallRestitution: Math.Clamp(Number(e, "wallRestitution") ?? 0.25, 0, 2));
    }

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>
/// What other mates do when a heavy mate lands a body slam: an upward launch scaled by
/// horizontal distance, outward horizontal scatter, gravity, and a single dampened landing
/// hop. Distances are in device-independent pixels and negative vertical speeds move upward.
/// </summary>
public sealed record SlamSpec(
    double ImpulseYDipPerSec = -420,
    double ImpulseXDipPerSec = 140,
    bool DistanceFalloff = true,
    double MinFalloff = 0.45,
    double Restitution = 0.25,
    double GravityDipPerSec2 = 1600,
    double MaxUpwardSpeedDipPerSec = 650,
    double MinBounceSpeedDipPerSec = 60,
    IReadOnlyList<string>? ReactionFallbackChain = null)
{
    /// <summary>Reads a "slam" block (or inline slam fields); anything missing keeps its usual value, and every number is kept to a safe range.</summary>
    public static SlamSpec Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return new SlamSpec();
        bool falloff = true;
        if (e.TryGetProperty("distanceFalloff", out var df) && df.ValueKind is JsonValueKind.True or JsonValueKind.False)
            falloff = df.GetBoolean();
        return new SlamSpec(
            ImpulseYDipPerSec: Math.Clamp(Number(e, "impulseY") ?? Number(e, "impulseYDipPerSec") ?? -420, -2000, 0),
            ImpulseXDipPerSec: Math.Clamp(Number(e, "impulseX") ?? Number(e, "impulseXDipPerSec") ?? 140, 0, 2000),
            DistanceFalloff: falloff,
            MinFalloff: Math.Clamp(Number(e, "minFalloff") ?? 0.45, 0.1, 1.0),
            Restitution: Math.Clamp(Number(e, "restitution") ?? 0.25, 0, 0.85),
            GravityDipPerSec2: Math.Clamp(Number(e, "gravityDipPerSec2") ?? 1600, 200, 10_000),
            MaxUpwardSpeedDipPerSec: Math.Clamp(Number(e, "maxUpwardSpeedDipPerSec") ?? 650, 100, 2500),
            MinBounceSpeedDipPerSec: Math.Clamp(Number(e, "minBounceSpeedDipPerSec") ?? 60, 10, 500),
            ReactionFallbackChain: Words(e, "reactionFallbackChain"));
    }

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static IReadOnlyList<string>? Words(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } word)
                list.Add(word.ToLowerInvariant());
        return list;
    }
}

/// <summary>
/// One thing a dance or action clip does to the other mates, declared on the clip in
/// character.json. <see cref="Type"/> is "force_clip", "wind_gust", "electric_shock",
/// "surf_wave", or "slam_bounce" (a floor shockwave that bounces other mates into the air
/// with distance falloff and a dampened landing hop). The trigger fires once,
/// <see cref="TriggerFrame"/> frames in, or at <see cref="TriggerSeconds"/> if that is given.
/// Nothing here knows about windows or the UI: it is what a mate reads, and what travels over
/// the event bus.
/// </summary>
public sealed record ClipInteraction(
    string Type,
    int TriggerFrame = 0,
    double? TriggerSeconds = null,
    string Target = "nearest_mate",
    double MaxRangeDip = 650,
    IReadOnlyList<string>? ClipFallbackChain = null,
    IReadOnlyList<string>? InterruptStates = null,
    int CooldownMs = 10000,
    int DurationMs = 1400,
    string Direction = "caster_facing",
    double GustAccelDipPerSec2 = 3200,
    double MaxWindSpeedDipPerSec = 1500,
    WallImpactSpec? WallImpact = null,
    BreezeVfxSpec? Vfx = null,
    int GustPushMs = 420,
    double SkidDecelDipPerSec2 = 1500,
    double DistanceFalloffDip = 950,
    double MinDistanceScale = 0.42,
    ShockSpec? Shock = null,
    WaveSpec? Wave = null,
    SlamSpec? Slam = null)
{
    /// <summary>The type that makes the target play a clip.</summary>
    public const string ForceClip = "force_clip";
    /// <summary>The type that blows the target across the screen into a wall.</summary>
    public const string WindGust = "wind_gust";
    /// <summary>The type that zaps nearby mates with a radial shock and stun.</summary>
    public const string ElectricShock = "electric_shock";
    /// <summary>The type that sweeps a buoyant wave across the desktop.</summary>
    public const string SurfWave = "surf_wave";
    /// <summary>The type that sends a floor shockwave bouncing other mates into the air.</summary>
    public const string SlamBounce = "slam_bounce";

    /// <summary>The clips a force_clip looks for when the pack names none.</summary>
    public static readonly IReadOnlyList<string> DefaultClipFallback = ["dance", "idle"];

    /// <summary>The states an interaction may interrupt when the pack names none.</summary>
    public static readonly IReadOnlyList<string> DefaultInterruptStates = ["idle", "walk", "sit", "sleep", "nap"];

    /// <summary>The clips a wall-bonked mate shows, one after another, the first it has.</summary>
    public static readonly IReadOnlyList<string> DefaultWallReaction = ["wall_bonk", "shiver", "sit", "stand"];

    /// <summary>The clips a shocked mate shows while recovering, one after another, the first it has.</summary>
    public static readonly IReadOnlyList<string> DefaultShockReaction = ["shocked", "dizzy", "wall_bonk", "shiver", "sit", "stand"];

    /// <summary>True for a gust of wind, which blows the target across the screen.</summary>
    public bool IsWindGust => Type.Equals(WindGust, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for an electric shock, which pops nearby mates radially and stuns them.</summary>
    public bool IsElectricShock => Type.Equals(ElectricShock, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a traveling surf wave.</summary>
    public bool IsSurfWave => Type.Equals(SurfWave, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a floor shockwave body slam.</summary>
    public bool IsSlamBounce => Type.Equals(SlamBounce, StringComparison.OrdinalIgnoreCase);

    /// <summary>The clips to look for, the pack's or the usual ones.</summary>
    public IReadOnlyList<string> FallbackChain => ClipFallbackChain is { Count: > 0 } chain ? chain : DefaultClipFallback;

    /// <summary>
    /// The states this may interrupt, or null when the pack named none and the default for
    /// the kind applies: the usual list for a force_clip, anything for a gust of wind.
    /// </summary>
    public IReadOnlyList<string>? Interrupts => InterruptStates;

    /// <summary>
    /// The moment in a clip this fires: <see cref="TriggerSeconds"/> if it is given,
    /// otherwise the start of frame <see cref="TriggerFrame"/>.
    /// </summary>
    public double TriggerTimeFor(OwnClip clip) =>
        TriggerSeconds is { } seconds ? Math.Clamp(seconds, 0, clip.Seconds) : TriggerTimeFor(clip.FrameEnds, clip.Seconds, TriggerFrame);

    /// <summary>
    /// The start of a frame, in seconds: frame 0 starts at 0, and frame k (k &gt; 0) starts
    /// where frame k - 1 ended, clamped to the clip's length.
    /// </summary>
    public static double TriggerTimeFor(double[]? frameEnds, double seconds, int triggerFrame)
    {
        if (triggerFrame <= 0 || frameEnds is not { Length: > 0 }) return 0;
        return Math.Clamp(frameEnds[Math.Min(triggerFrame - 1, frameEnds.Length - 1)], 0, Math.Max(0, seconds));
    }

    /// <summary>The start of a frame of a character's own clip, in seconds.</summary>
    public static double TriggerTimeFor(OwnClip clip, int triggerFrame) =>
        TriggerTimeFor(clip.FrameEnds, clip.Seconds, triggerFrame);

    /// <summary>
    /// Reads an "interaction" block, or returns null for one that is not there or says
    /// nothing this version knows how to do. What it does not know is left alone, and every
    /// number is kept to a range that cannot make a mate misbehave.
    /// </summary>
    public static ClipInteraction? Read(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        string type = (Text(element, "type") ?? "").Trim().ToLowerInvariant();
        if (type is not (ForceClip or WindGust or ElectricShock or SurfWave or SlamBounce)) return null;

        string target = (Text(element, "target") ?? "").Trim().ToLowerInvariant();
        if (target == "all_other_mates") target = "all_other_mates_same_monitor";
        if (target is not ("nearest_mate" or "all_other_mates_same_monitor" or "all_within_range_same_monitor"))
            target = type == ElectricShock ? "all_within_range_same_monitor"
                : type is SurfWave or SlamBounce ? "all_other_mates_same_monitor" : "nearest_mate";
        string direction = (Text(element, "direction") ?? "").Trim().ToLowerInvariant();
        if (direction is not ("caster_facing" or "left" or "right")) direction = "caster_facing";

        double? triggerSeconds = Number(element, "triggerSeconds") is { } seconds && double.IsFinite(seconds) && seconds >= 0
            ? Math.Min(seconds, 3600) : null;
        double defaultRange = type == ElectricShock ? 500 : 650;
        double range = Number(element, "maxRangeDip") ?? defaultRange;
        if (!double.IsFinite(range)) range = defaultRange;
        double defaultCooldown = type == SlamBounce ? 8000 : 10000;
        double triggerFrame = Number(element, "triggerFrame") ?? Number(element, "impactFrame") ?? 0;

        return new ClipInteraction(
            type,
            TriggerFrame: (int)Math.Clamp(triggerFrame, 0, 1_000_000),
            TriggerSeconds: triggerSeconds,
            Target: target,
            MaxRangeDip: Math.Clamp(range, -100_000, 100_000),
            ClipFallbackChain: Words(element, "clipFallbackChain"),
            InterruptStates: Words(element, "interruptStates"),
            CooldownMs: (int)Math.Clamp(Number(element, "cooldownMs") ?? defaultCooldown, 0, 3_600_000),
            DurationMs: (int)Math.Clamp(Number(element, "durationMs") ?? 1400, 0, 120_000),
            Direction: direction,
            GustAccelDipPerSec2: Math.Clamp(Number(element, "gustAccelDipPerSec2") ?? 3200, 0, 1_000_000),
            MaxWindSpeedDipPerSec: Math.Clamp(Number(element, "maxWindSpeedDipPerSec") ?? 1500, 0, 1_000_000),
            WallImpact: element.TryGetProperty("wallImpact", out var wall) ? WallImpactSpec.Read(wall) : null,
            Vfx: element.TryGetProperty("vfx", out var vfx) ? BreezeVfxSpec.Read(vfx) : null,
            GustPushMs: (int)Math.Clamp(Number(element, "gustPushMs") ?? 420, 50, 10_000),
            SkidDecelDipPerSec2: Math.Clamp(Number(element, "skidDecelDipPerSec2") ?? 1500, 50, 100_000),
            DistanceFalloffDip: Math.Clamp(Number(element, "distanceFalloffDip") ?? 950, 0, 100_000),
            MinDistanceScale: Math.Clamp(Number(element, "minDistanceScale") ?? 0.42, 0.1, 1.0),
            Shock: element.TryGetProperty("shock", out var shock) ? ShockSpec.Read(shock) : null,
            Wave: element.TryGetProperty("wave", out var wave) ? WaveSpec.Read(wave) : null,
            Slam: element.TryGetProperty("slam", out var slam) ? SlamSpec.Read(slam)
                : type == SlamBounce ? SlamSpec.Read(element) : null);
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static IReadOnlyList<string>? Words(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } word)
                list.Add(word.ToLowerInvariant());
        return list;
    }
}
