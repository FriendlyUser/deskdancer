using System.Reflection;

namespace DeskDancer.Sounds;

/// <summary>
/// THE SOUNDS A REMINDER CAN PLAY: the four that come with the program, and the user's own.
/// <para>
/// The ones that come with it (<see cref="BuiltIn"/>) are inside the program itself: a chime
/// (what a reminder plays unless told otherwise), an alarm clock, something being eaten, and a
/// lullaby. The user's own are the .wav files in the "sounds" folder beside the settings
/// (<see cref="Folder"/>): put there by hand, or with "Add a sound file..." on the Reminders
/// window (<see cref="Add"/>).
/// </para>
/// <para>
/// A choice of sound is kept as a short text: "" for the usual sound (the one chosen on the
/// Reminders window's Sounds card, <see cref="Settings.ReminderSound"/>), <see cref="None"/>
/// for no sound, the id of one that comes with the program ("alarm"), or
/// <see cref="FilePrefix"/> and the name of one of the user's files ("file:gong.wav").
/// <see cref="Resolve"/> turns a choice into what is really played: a file that has gone is
/// the usual sound, and a usual sound that has gone is the chime.
/// </para>
/// </summary>
public sealed class SoundLibrary
{
    /// <summary>The choice that means "whatever the usual sound is", and the one that means none at all.</summary>
    public const string Usual = "", None = "none";
    /// <summary>What a choice of one of the user's own files starts with.</summary>
    public const string FilePrefix = "file:";
    /// <summary>The sound a reminder plays in a new copy of the program.</summary>
    public const string Default = "chime";
    /// <summary>The biggest file taken as a sound (in bytes), the most of them listed, and the longest name of one.</summary>
    public const long MostFileBytes = 10 * 1024 * 1024;
    public const int MostFiles = 50, MostName = 100;

    /// <summary>The sounds that come with the program: what each is kept as, and its name.</summary>
    public static readonly (string Id, string Name)[] BuiltIn =
        [("chime", "Chime"), ("alarm", "Alarm"), ("eating", "Eating"), ("sleeping", "Sleeping")];

    /// <summary>Where the user's own sounds are kept. (The smoke test points it somewhere of its own.)</summary>
    public string Folder = Path.Combine(Settings.ConfigDir, "sounds");

    // ---- What a choice can be ----

    static bool IsBuiltIn(string id) => BuiltIn.Any(sound => sound.Id == id);

    /// <summary>
    /// True for what one of the user's files can be called: a plain file name that ends in
    /// .wav, with nothing in it that leads out of the sounds folder.
    /// </summary>
    public static bool IsFileName(string? name) =>
        name is { Length: > 4 and <= MostName } && name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && name[0] != '.'
        && name == name.Trim() && !name.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|');

    /// <summary>
    /// A choice as it is kept: itself if it is one (see the top of this file; the file need not
    /// be there), and "" (the usual sound) for anything else.
    /// </summary>
    public static string Clean(string? choice)
    {
        if (choice == null) return Usual;
        if (choice == None || IsBuiltIn(choice)) return choice;
        return choice.StartsWith(FilePrefix, StringComparison.Ordinal) && IsFileName(choice[FilePrefix.Length..]) ? choice : Usual;
    }

    /// <summary>The usual sound as it is kept: a choice that is not "the usual sound" itself; the chime for anything else.</summary>
    public static string CleanUsual(string? choice) => Clean(choice) is { Length: > 0 } clean ? clean : Default;

    // ---- The user's own ----

    /// <summary>The user's own sounds: the names of the .wav files in <see cref="Folder"/>, in order, at most <see cref="MostFiles"/>.</summary>
    public List<string> OwnFiles()
    {
        try
        {
            if (!Directory.Exists(Folder)) return [];
            return Directory.EnumerateFiles(Folder).Select(Path.GetFileName).Where(IsFileName).Select(name => name!)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).Take(MostFiles).ToList();
        }
        catch (Exception ex)
        {
            Log.Error("Could not look in the sounds folder", ex);
            return [];
        }
    }

    /// <summary>
    /// Copies the .wav file at <paramref name="path"/> into the sounds folder, where a file of
    /// the same name is replaced. Returns the problem ("" or one of "no_file", "not_wav",
    /// "too_big", "too_many", "not_saved") and the choice the new sound is kept as.
    /// </summary>
    public (string Problem, string Choice) Add(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return ("no_file", "");
            string name = file.Name;
            if (!name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return ("not_wav", "");
            if (file.Length > MostFileBytes) return ("too_big", "");
            byte[] bytes = File.ReadAllBytes(path);
            if (!WavSound.LooksLikeWav(bytes)) return ("not_wav", "");
            // (A name the folder could not keep safely is made into one it can.)
            if (!IsFileName(name))
            {
                string stem = new string(Path.GetFileNameWithoutExtension(name).Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
                if (stem.Length > MostName - 4) stem = stem[..(MostName - 4)].Trim();
                name = (stem == "" ? "sound" : stem) + ".wav";
            }
            var own = OwnFiles();
            if (own.Count >= MostFiles && !own.Contains(name, StringComparer.OrdinalIgnoreCase)) return ("too_many", "");
            try
            {
                Directory.CreateDirectory(Folder);
                string target = Path.Combine(Folder, name);
                if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.Ordinal)) File.WriteAllBytes(target, bytes);
            }
            catch (Exception ex)
            {
                Log.Error("Could not keep a sound", ex);
                return ("not_saved", "");
            }
            return ("", FilePrefix + name);
        }
        catch (Exception ex)
        {
            Log.Error("Could not read a sound file", ex);
            return ("no_file", "");
        }
    }

    /// <summary>Deletes one of the user's own sounds (by its file's name). Returns false if it could not be.</summary>
    public bool Remove(string name)
    {
        if (!IsFileName(name)) return false;
        try
        {
            string path = Path.Combine(Folder, name);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not delete a sound", ex);
            return false;
        }
    }

    /// <summary>What went wrong with <see cref="Add"/>, in words.</summary>
    public static string Problem(string problem) => problem switch
    {
        "no_file" => "The file could not be read: it may have been moved or deleted.",
        "not_wav" => "That is not a WAV file (.wav). Other kinds of sound have to be saved as WAV first.",
        "too_big" => "That file is too big: a sound can be 10 MB at most.",
        "too_many" => "There is no room for more sounds: remove one first.",
        "not_saved" => "The sound could not be saved on this computer.",
        _ => "That did not work.",
    };

    // ---- What there is to choose from, and what is played ----

    /// <summary>True if there is a sound to play for a choice: one that comes with the program, or a file that is there.</summary>
    public bool Has(string choice)
    {
        if (IsBuiltIn(choice)) return true;
        if (!choice.StartsWith(FilePrefix, StringComparison.Ordinal) || !IsFileName(choice[FilePrefix.Length..])) return false;
        try
        {
            return File.Exists(Path.Combine(Folder, choice[FilePrefix.Length..]));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// What is really played for <paramref name="choice"/> while the usual sound is
    /// <paramref name="usual"/>: <see cref="None"/>, or a sound there is (see <see cref="Has"/>).
    /// The usual sound stands in for "" and for a file that has gone, and the chime for a usual
    /// sound that has gone.
    /// </summary>
    public string Resolve(string? choice, string? usual)
    {
        string wanted = Clean(choice);
        if (wanted == None || Has(wanted)) return wanted;
        string fallback = CleanUsual(usual);
        return fallback == None || Has(fallback) ? fallback : Default;
    }

    /// <summary>The bytes of the .wav file of a sound there is (one of <see cref="Resolve"/>'s answers), or null.</summary>
    public byte[]? Bytes(string sound)
    {
        try
        {
            if (IsBuiltIn(sound))
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"DeskDancer.Sounds.{sound}.wav");
                if (stream == null) return null;
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                return copy.ToArray();
            }
            if (!Has(sound)) return null;
            var file = new FileInfo(Path.Combine(Folder, sound[FilePrefix.Length..]));
            return file.Length <= MostFileBytes ? File.ReadAllBytes(file.FullName) : null;
        }
        catch (Exception ex)
        {
            Log.Error("Could not read a sound", ex);
            return null;
        }
    }

    /// <summary>What a choice is called: "Chime", the name of a file without its ".wav", "The usual sound", "No sound".</summary>
    public static string NameOf(string choice)
    {
        if (choice == Usual) return "The usual sound";
        if (choice == None) return "No sound";
        foreach (var (id, name) in BuiltIn)
            if (id == choice) return name;
        return choice.StartsWith(FilePrefix, StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(choice[FilePrefix.Length..]) : choice;
    }

    /// <summary>
    /// The sounds to choose from, each with what it is kept as: "The usual sound" (when
    /// <paramref name="withUsual"/>), "No sound", the ones that come with the program, and the
    /// user's own. What is chosen now (<paramref name="chosen"/>) is always among them: a file
    /// that has gone is listed as gone.
    /// </summary>
    public List<(string Key, string Name)> Choices(bool withUsual, string chosen = Usual)
    {
        var choices = new List<(string Key, string Name)>();
        if (withUsual) choices.Add((Usual, NameOf(Usual)));
        choices.Add((None, NameOf(None)));
        foreach (var (id, name) in BuiltIn) choices.Add((id, name));
        foreach (string file in OwnFiles()) choices.Add((FilePrefix + file, NameOf(FilePrefix + file)));
        if (!choices.Any(choice => choice.Key == chosen) && Clean(chosen) == chosen && chosen != Usual)
            choices.Add((chosen, $"{NameOf(chosen)} (gone: {(withUsual ? "the usual sound" : "the chime")} instead)"));
        return choices;
    }
}
