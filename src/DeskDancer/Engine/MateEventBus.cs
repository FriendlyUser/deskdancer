using System.Collections.Concurrent;
using Avalonia;

namespace DeskDancer.Engine;

/// <summary>
/// Where one mate is and what it is doing, as the others see it: its place on the desktop
/// in device-independent pixels, which screen it is on, which way it faces, and whether it
/// is in the hand or busy. Value type so per-frame snapshot updates do not allocate on the heap.
/// </summary>
public readonly record struct MateSnapshot(
    string MateId,
    string CharacterSlug,
    Rect BoundsDip,
    int MonitorIndex,
    int FacingSign,
    bool IsDragging,
    bool IsBusy);

/// <summary>
/// One dance or action's effect on the other mates, sent over the bus: who did it, with
/// which clip, what it does, where the caster was, and whether the user asked for it or the
/// mate did it by itself. <see cref="TargetMateIds"/> is filled in by the bus (null means
/// anyone may react).
/// </summary>
public sealed record MateEffectMessage(
    string SourceMateId,
    string SourceCharacterSlug,
    string SourceClipId,
    Characters.ClipInteraction Interaction,
    int MonitorIndex,
    int FacingSign,
    Rect SourceBoundsDip,
    bool ManualTrigger,
    double SentAtSeconds,
    IReadOnlyList<string>? TargetMateIds = null,
    string? Sound = null);

/// <summary>
/// How the mates tell each other what they are doing. Nothing here knows about windows or
/// the UI, so it works the same on the desktop and on the phone: an implementation keeps
/// track of where the mates are, works out who an effect reaches, and passes it on.
/// </summary>
public interface IMateEventBus
{
    void Register(MateSnapshot self);
    void Unregister(string mateId);
    void UpdateSnapshot(MateSnapshot self);
    IReadOnlyList<MateSnapshot> GetOtherMates(string selfId);
    bool Broadcast(MateEffectMessage message);
    event Action<MateEffectMessage>? EffectReceived;
}

/// <summary>
/// Every mate in this program on one bus, in one process. Effects are passed on
/// synchronously, on the thread that sent them (the UI thread), so the order is the order
/// they were sent in, and a test with a clock of its own needs no waiting.
/// <para>
/// Two kinds of cooldown keep the mates from setting each other off over and over: one for
/// all interactions a mate starts by itself, and one for each clip. A message the user
/// asked for (a dance or action from the menu) skips both, but still counts, so the next
/// thing a mate does by itself waits.
/// </para>
/// </summary>
public sealed class InProcessMateBus : IMateEventBus
{
    readonly ConcurrentDictionary<string, MateSnapshot> _mates = new();
    readonly object _gate = new();
    readonly Dictionary<string, double> _lastByClip = [];
    double _lastAutonomousAt = double.NegativeInfinity;
    double _lastScreenWidePushAt = double.NegativeInfinity;

    /// <summary>
    /// Seconds between interactions that a mate starts by itself, whatever it is doing.
    /// Set it lower (or to 0) in a test to try out several in a row.
    /// </summary>
    public double GlobalAutonomousCooldownSeconds { get; set; } = 12.0;

    /// <summary>
    /// Shared seconds between autonomous screen-wide pushes (wind gusts and surf waves) so
    /// different characters do not chain them back-to-back.
    /// </summary>
    public double ScreenWidePushCooldownSeconds { get; set; } = 45.0;

    public event Action<MateEffectMessage>? EffectReceived;

    public void Register(MateSnapshot self) => _mates[self.MateId] = self;

    public void Unregister(string mateId)
    {
        _mates.TryRemove(mateId, out _);
        string prefix = mateId + "|";
        lock (_gate)
        {
            List<string>? stale = null;
            foreach (string key in _lastByClip.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    (stale ??= []).Add(key);
            }
            if (stale != null)
                foreach (string key in stale) _lastByClip.Remove(key);
        }
    }

    public void UpdateSnapshot(MateSnapshot self) => _mates[self.MateId] = self;

    /// <summary>The other mates on the bus, in a settled order.</summary>
    public IReadOnlyList<MateSnapshot> GetOtherMates(string selfId) => _mates.Values
        .Where(m => !m.MateId.Equals(selfId, StringComparison.Ordinal))
        .OrderBy(m => m.MateId, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Works out who the effect reaches, and passes it on to everyone on the bus (each mate
    /// decides for itself whether it is meant). False when it reaches nobody, or when a
    /// cooldown holds it back. The caster is never one of the targets.
    /// </summary>
    public bool Broadcast(MateEffectMessage message)
    {
        var targets = ResolveTargets(message);
        if (targets.Count == 0) return false;

        bool isScreenWidePush = message.Interaction.IsWindGust || message.Interaction.IsSurfWave;
        lock (_gate)
        {
            if (!message.ManualTrigger)
            {
                if (message.SentAtSeconds - _lastAutonomousAt < GlobalAutonomousCooldownSeconds) return false;
                if (isScreenWidePush && GlobalAutonomousCooldownSeconds > 0 && ScreenWidePushCooldownSeconds > 0
                    && message.SentAtSeconds - _lastScreenWidePushAt < ScreenWidePushCooldownSeconds)
                    return false;
                string key = message.SourceMateId + "|" + message.SourceClipId;
                if (_lastByClip.TryGetValue(key, out double last)
                    && message.SentAtSeconds - last < message.Interaction.CooldownMs / 1000.0)
                    return false;
            }
            _lastAutonomousAt = message.SentAtSeconds;
            if (isScreenWidePush) _lastScreenWidePushAt = message.SentAtSeconds;
            _lastByClip[message.SourceMateId + "|" + message.SourceClipId] = message.SentAtSeconds;
        }

        EffectReceived?.Invoke(message with { TargetMateIds = targets });
        return true;
    }

    static Point Centre(Rect rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

    static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Which way a gust blows: the interaction's own way, or the way the caster faces.</summary>
    static int DirectionOf(MateEffectMessage message)
    {
        if (message.Interaction.Direction.Equals("left", StringComparison.OrdinalIgnoreCase)) return -1;
        if (message.Interaction.Direction.Equals("right", StringComparison.OrdinalIgnoreCase)) return 1;
        return message.FacingSign >= 0 ? 1 : -1;
    }

    /// <summary>
    /// Who an effect reaches: for "nearest_mate", the closest other mate on the same screen
    /// that is not in the hand, if it is within range; for "all_other_mates_same_monitor",
    /// every one of them, nearest to the wall they will hit first, so they land in a row
    /// rather than on top of each other; for "all_within_range_same_monitor", every other
    /// mate within range, nearest first.
    /// </summary>
    public IReadOnlyList<string> ResolveTargets(MateEffectMessage message)
    {
        var from = Centre(message.SourceBoundsDip);
        var others = _mates.Values
            .Where(m => !m.MateId.Equals(message.SourceMateId, StringComparison.Ordinal))
            .Where(m => !m.IsDragging)
            .Where(m => m.MonitorIndex == message.MonitorIndex)
            .ToList();
        if (others.Count == 0) return [];

        if (message.Interaction.Target.Equals("all_other_mates_same_monitor", StringComparison.OrdinalIgnoreCase))
        {
            int direction = DirectionOf(message);
            return others
                .OrderBy(m => direction > 0 ? -Centre(m.BoundsDip).X : Centre(m.BoundsDip).X)
                .ThenBy(m => m.MateId, StringComparer.Ordinal)
                .Select(m => m.MateId)
                .ToList();
        }

        double max = message.Interaction.MaxRangeDip;
        if (message.Interaction.Target.Equals("all_within_range_same_monitor", StringComparison.OrdinalIgnoreCase))
        {
            return others
                .Select(m => (Mate: m, Distance: Distance(from, Centre(m.BoundsDip))))
                .Where(p => max <= 0 || p.Distance <= max)
                .OrderBy(p => p.Distance)
                .ThenBy(p => p.Mate.MateId, StringComparer.Ordinal)
                .Select(p => p.Mate.MateId)
                .ToList();
        }

        MateSnapshot? nearest = null;
        double bestDist = double.PositiveInfinity;
        foreach (var candidate in others)
        {
            double dist = Distance(from, Centre(candidate.BoundsDip));
            if (max > 0 && dist > max) continue;
            if (nearest is not { } best || dist < bestDist
                || (dist == bestDist && string.CompareOrdinal(candidate.MateId, best.MateId) < 0))
            {
                nearest = candidate;
                bestDist = dist;
            }
        }
        return nearest is { } match ? [match.MateId] : [];
    }
}
