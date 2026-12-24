using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeskDancer.Characters;
using DeskDancer.Engine;

namespace DeskDancer;

/// <summary>
/// A one-click preset describing which mates to spawn (characters and scales) and which
/// dance moves and character actions should be enabled.
/// Shipped presets live in <c>presets/*.json</c> (embedded as resources so no character ids
/// are hardcoded in C#); custom user presets are saved in <see cref="Settings.Presets"/>.
/// </summary>
public sealed class MatePreset
{
    public const string MovesAll = "all";
    public const string MovesEnabled = "enabled";
    public const string MovesDisabled = "disabled";
    public const string MovesKeep = "keep";

    /// <summary>Stable identifier, e.g. "munchlax", "all-pokemon", or a user-created slug.</summary>
    public string Id { get; set; } = "";

    /// <summary>Display name shown on preset buttons and menus.</summary>
    public string Name { get; set; } = "";

    /// <summary>Optional short summary shown as tooltip/notes.</summary>
    public string? Description { get; set; }

    /// <summary>Display sort order for shipped presets (lower first).</summary>
    public int Order { get; set; }

    /// <summary>Mates to spawn when this preset is applied.</summary>
    public List<MateSettings> Mates { get; set; } = [];

    /// <summary>
    /// How this preset configures enabled moves:
    /// <list type="bullet">
    /// <item><see cref="MovesAll"/>: enable every built-in move and every character dance/action.</item>
    /// <item><see cref="MovesEnabled"/>: enable only the keys listed in <see cref="EnabledMoves"/>.</item>
    /// <item><see cref="MovesDisabled"/>: disable the keys listed in <see cref="DisabledMoves"/> and enable all others.</item>
    /// <item><see cref="MovesKeep"/>: leave the current move switches unchanged.</item>
    /// </list>
    /// </summary>
    public string MovesMode { get; set; } = MovesAll;

    /// <summary>Move/action keys to keep enabled when <see cref="MovesMode"/> is <see cref="MovesEnabled"/>.</summary>
    public List<string>? EnabledMoves { get; set; }

    /// <summary>Move/action keys to disable when <see cref="MovesMode"/> is <see cref="MovesDisabled"/>.</summary>
    public List<string>? DisabledMoves { get; set; }

    /// <summary>True for shipped built-in presets loaded from embedded JSON; false for user-saved presets.</summary>
    [JsonIgnore] public bool BuiltIn { get; set; }

    public MatePreset Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        Order = Order,
        Mates = Mates.Select(m => new MateSettings { Character = m.Character, Scale = Math.Clamp(m.Scale, 0.25, 4) }).ToList(),
        MovesMode = MovesMode,
        EnabledMoves = EnabledMoves == null ? null : [.. EnabledMoves],
        DisabledMoves = DisabledMoves == null ? null : [.. DisabledMoves],
        BuiltIn = BuiltIn,
    };
}

/// <summary>Outcome of applying a preset to the live desktop.</summary>
public sealed record PresetApplyResult(bool Success, int SpawnedCount, int SkippedCount, string Message);

/// <summary>
/// Loads shipped presets from embedded JSON resources (<c>presets/*.json</c>), merges them
/// with user-saved presets in <see cref="Settings.Presets"/>, captures custom presets from
/// the active setup, and applies move-selection rules cleanly.
/// </summary>
public static class PresetLibrary
{
    const string ResourcePrefix = "DeskDancer.Presets.";

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly Lazy<IReadOnlyList<MatePreset>> BuiltInCache = new(LoadBuiltIn);

    /// <summary>Every shipped preset defined in <c>presets/*.json</c>, sorted by Order then Name.</summary>
    public static IReadOnlyList<MatePreset> BuiltIn => BuiltInCache.Value;

    /// <summary>All presets in display order: shipped built-in presets first, followed by user-saved custom presets.</summary>
    public static IReadOnlyList<MatePreset> All(Settings settings)
    {
        var result = new List<MatePreset>(BuiltIn.Count + settings.Presets.Count);
        foreach (var preset in BuiltIn) result.Add(preset.Clone());
        foreach (var custom in settings.Presets)
        {
            var copy = custom.Clone();
            copy.BuiltIn = false;
            Normalize(copy);
            if (!string.IsNullOrWhiteSpace(copy.Name) && copy.Mates.Count > 0)
                result.Add(copy);
        }
        return result;
    }

    /// <summary>Looks up a preset by its id or display name (case-insensitive) without cloning non-matching entries.</summary>
    public static MatePreset? Find(Settings settings, string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        string needle = idOrName.Trim();

        MatePreset? Match(Func<MatePreset, string> field)
        {
            foreach (var preset in BuiltIn)
                if (field(preset).Equals(needle, StringComparison.OrdinalIgnoreCase))
                    return preset.Clone();
            foreach (var custom in settings.Presets)
            {
                if (string.IsNullOrWhiteSpace(custom.Name) || custom.Mates.Count == 0) continue;
                if (field(custom).Equals(needle, StringComparison.OrdinalIgnoreCase))
                {
                    var copy = custom.Clone();
                    copy.BuiltIn = false;
                    Normalize(copy);
                    return copy;
                }
            }
            return null;
        }

        return Match(static p => p.Id) ?? Match(static p => p.Name);
    }

    /// <summary>Creates a custom preset snapshot of the active mates and move switches.</summary>
    public static MatePreset CaptureFrom(Settings settings, string name, string? description = null)
    {
        string trimmed = name.Trim();
        var existingIds = new HashSet<string>(BuiltIn.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var p in settings.Presets) existingIds.Add(p.Id);
        string baseId = Slugify(trimmed);
        string id = baseId;
        int suffix = 2;
        while (existingIds.Contains(id)) id = $"{baseId}-{suffix++}";

        bool allOn = settings.DisabledMoves.Count == 0;
        return new MatePreset
        {
            Id = id,
            Name = trimmed,
            Description = description,
            Mates = settings.Mates.Select(m => new MateSettings
            {
                Character = m.Character,
                Scale = Math.Clamp(m.Scale, 0.25, 4),
            }).ToList(),
            MovesMode = allOn ? MatePreset.MovesAll : MatePreset.MovesDisabled,
            DisabledMoves = allOn ? null : [.. settings.DisabledMoves],
            BuiltIn = false,
        };
    }

    /// <summary>
    /// Applies a preset's move settings to <paramref name="settings"/> using the spawned
    /// characters so character-specific dances and actions are handled accurately.
    /// Always preserves the invariant that at least one built-in move stays enabled.
    /// </summary>
    public static void ApplyMoves(Settings settings, MatePreset preset, IEnumerable<ICharacter> spawnedCharacters)
    {
        string mode = (preset.MovesMode ?? MatePreset.MovesAll).Trim().ToLowerInvariant();
        if (mode == MatePreset.MovesKeep) return;

        if (mode == MatePreset.MovesAll)
        {
            settings.DisabledMoves.Clear();
            return;
        }

        if (mode == MatePreset.MovesDisabled)
        {
            settings.DisabledMoves = (preset.DisabledMoves ?? [])
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            EnsureAtLeastOneBuiltInMove(settings);
            return;
        }

        if (mode is MatePreset.MovesEnabled or "list")
        {
            var allow = new HashSet<string>(
                (preset.EnabledMoves ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()),
                StringComparer.OrdinalIgnoreCase);

            var disabled = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var move in Moves.All)
                if (!allow.Contains(move.Id) && seen.Add(move.Id))
                    disabled.Add(move.Id);

            foreach (var character in spawnedCharacters)
            {
                foreach (var dance in character.DanceClips)
                {
                    string key = $"{character.Id}/{dance.Id}";
                    if (!allow.Contains(key) && seen.Add(key)) disabled.Add(key);
                }
                foreach (var action in character.ActionClips)
                {
                    string key = $"{character.Id}/{action.Id}";
                    if (!allow.Contains(key) && seen.Add(key)) disabled.Add(key);
                }
            }

            settings.DisabledMoves = disabled;
            EnsureAtLeastOneBuiltInMove(settings);
            return;
        }

        // Unknown mode falls back cleanly to enabling all moves.
        settings.DisabledMoves.Clear();
    }

    /// <summary>Short human-readable summary of what a preset's move policy does.</summary>
    public static string DescribeMoves(MatePreset preset) => (preset.MovesMode ?? MatePreset.MovesAll).Trim().ToLowerInvariant() switch
    {
        MatePreset.MovesAll => "all moves enabled",
        MatePreset.MovesKeep => "current moves kept",
        MatePreset.MovesEnabled or "list" => $"{preset.EnabledMoves?.Count ?? 0} enabled move(s)",
        MatePreset.MovesDisabled => (preset.DisabledMoves?.Count ?? 0) == 0 ? "all moves enabled" : $"{preset.DisabledMoves!.Count} move(s) off",
        _ => "all moves enabled",
    };

    /// <summary>Cleans up fields on a deserialized preset so it is safe to use and save.</summary>
    public static void Normalize(MatePreset preset)
    {
        preset.Id = (preset.Id ?? "").Trim();
        preset.Name = (preset.Name ?? "").Trim();
        if (string.IsNullOrEmpty(preset.Name) && !string.IsNullOrEmpty(preset.Id))
            preset.Name = preset.Id;
        if (string.IsNullOrEmpty(preset.Id) && !string.IsNullOrEmpty(preset.Name))
            preset.Id = Slugify(preset.Name);
        preset.Mates ??= [];
        foreach (var mate in preset.Mates)
        {
            if (string.IsNullOrWhiteSpace(mate.Character)) mate.Character = CharacterIds.Default;
            mate.Scale = Math.Clamp(mate.Scale, 0.25, 4);
        }
        preset.MovesMode = string.IsNullOrWhiteSpace(preset.MovesMode) ? MatePreset.MovesAll : preset.MovesMode.Trim().ToLowerInvariant();
    }

    static void EnsureAtLeastOneBuiltInMove(Settings settings)
    {
        if (Moves.All.All(m => !settings.MoveEnabled(m.Id)))
            settings.DisabledMoves.RemoveAll(k => Moves.All.Any(m => m.Id.Equals(k, StringComparison.OrdinalIgnoreCase)));
    }

    static IReadOnlyList<MatePreset> LoadBuiltIn()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var loaded = new List<MatePreset>();
        foreach (string resource in assembly.GetManifestResourceNames()
                     .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var stream = assembly.GetManifestResourceStream(resource);
                if (stream == null) continue;
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var preset = JsonSerializer.Deserialize<MatePreset>(reader.ReadToEnd(), Json);
                if (preset == null) continue;
                if (string.IsNullOrWhiteSpace(preset.Id))
                    preset.Id = Path.GetFileNameWithoutExtension(resource[ResourcePrefix.Length..]);
                Normalize(preset);
                preset.BuiltIn = true;
                if (preset.Mates.Count > 0) loaded.Add(preset);
            }
            catch (Exception ex)
            {
                Log.Error($"Could not read built-in preset resource '{resource}'", ex);
            }
        }
        return loaded
            .OrderBy(p => p.Order)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static string Slugify(string name)
    {
        var sb = new StringBuilder(name.Length);
        bool dash = false;
        foreach (char c in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                dash = false;
            }
            else if (!dash && sb.Length > 0)
            {
                sb.Append('-');
                dash = true;
            }
        }
        string result = sb.ToString().Trim('-');
        return result.Length > 0 ? result : "preset";
    }
}
