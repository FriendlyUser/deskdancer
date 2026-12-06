using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskDancer.Sounds;

/// <summary>
/// PLAYS A SOUND, through whatever the system has for it. One sound at a time: a new one
/// takes the place of one still playing, and <see cref="Stop"/> ends it.
/// <para>
/// A sound is given as the bytes of a .wav file. <see cref="Play"/> makes of it the file that
/// is really played (at the volume asked for, and no longer than
/// <see cref="WavSound.MostSeconds"/>; a file <see cref="WavSound"/> cannot read is played as
/// it is), writes that into a folder of its own among the temporary files, and hands it over:
/// </para>
/// <list type="bullet">
/// <item>on Windows to the system's own PlaySound, which plays it and comes straight back;</item>
/// <item>on a Mac to afplay, which every Mac has;</item>
/// <item>on Linux to the first of paplay (PulseAudio and PipeWire), pw-play (PipeWire) and
/// aplay (ALSA) that is installed; if that one says at once that it cannot, to the next.</item>
/// </list>
/// <para>
/// None of this is waited for where the windows are drawn: the file is made and the player
/// started on another thread. Nothing here throws: a computer with no sound, or none of those
/// players, is silent, and the log says so once.
/// </para>
/// </summary>
public sealed class SoundPlayer
{
    /// <summary>
    /// For the checks: called with the file that would be played, instead of playing it, and
    /// there and then. Its answer is whether it "played". With this set nothing is ever heard,
    /// and no player is started.
    /// </summary>
    public Func<string, bool>? Hand;

    /// <summary>How many sounds were handed over to be played, and how many times one that might be playing was stopped.</summary>
    public int Played { get; private set; }
    public int Stopped { get; private set; }
    /// <summary>True from when a sound is asked for until it is stopped (it may have ended by itself meanwhile).</summary>
    public bool Started { get; private set; }
    /// <summary>What played the last sound: "PlaySound", "afplay", "paplay", "pw-play", "aplay", "the checks", or "" for nothing yet.</summary>
    public string LastBackend { get; private set; } = "";

    /// <summary>Where the files that are played are written.</summary>
    public string Folder = Path.Combine(Path.GetTempPath(), "DeskDancer-" + Environment.UserName, "sounds");

    /// <summary>The players tried on Linux, in order, each with what it is given before the file.</summary>
    static readonly (string Name, string[] Before)[] LinuxPlayers = [("paplay", []), ("pw-play", []), ("aplay", ["-q"])];

    readonly object _gate = new();
    int _turn;                  // goes up with every Play and Stop: a sound whose turn has passed is not started
    Process? _process;
    string? _file;
    int _files;
    bool _tidied, _complained;

    /// <summary>
    /// Plays the sound in <paramref name="wav"/> (the bytes of a .wav file) at
    /// <paramref name="volume"/> (0 to 100), in place of any that is playing. Returns false
    /// when there is nothing to play: no bytes, or no volume.
    /// </summary>
    public bool Play(byte[]? wav, int volume)
    {
        if (wav == null || wav.Length == 0 || volume <= 0)
        {
            Stop();
            return false;
        }
        int turn;
        lock (_gate)
        {
            turn = ++_turn;
            Started = true;
        }
        if (Hand != null) Start(wav, volume, turn);
        else Task.Run(() => Start(wav, volume, turn));
        return true;
    }

    /// <summary>Stops the sound that is playing, if one is.</summary>
    public void Stop()
    {
        bool was;
        lock (_gate)
        {
            _turn++;
            was = Started;
            Started = false;
            if (was) Stopped++;
        }
        if (!was) return;
        if (Hand != null) Silence();
        else Task.Run(Silence);
    }

    /// <summary>Makes the file to play and hands it over. (On a thread of its own, but for the checks.)</summary>
    void Start(byte[] wav, int volume, int turn)
    {
        try
        {
            byte[] ready = WavSound.Read(wav) is { } sound ? sound.Write(volume) : wav;
            lock (_gate)
            {
                if (turn != _turn) return;      // (stopped, or another sound asked for, meanwhile)
                Silence();
                Directory.CreateDirectory(Folder);
                Tidy();
                string file = Path.Combine(Folder, $"sound-{Environment.ProcessId}-{++_files}.wav");
                File.WriteAllBytes(file, ready);
                _file = file;
                Played++;
                if (Hand != null)
                {
                    LastBackend = "the checks";
                    Hand(file);
                }
                else HandOver(file, 0);
            }
        }
        catch (Exception ex)
        {
            Complain("A sound could not be played", ex);
        }
    }

    /// <summary>Ends what is playing, and deletes the file it was played from.</summary>
    void Silence()
    {
        lock (_gate)
        {
            try
            {
                if (Hand == null && OperatingSystem.IsWindows()) PlaySound(null, IntPtr.Zero, 0);
                if (_process is { } process)
                {
                    _process = null;
                    if (!process.HasExited) process.Kill();
                    process.Dispose();
                }
            }
            catch (Exception ex)
            {
                Complain("A sound could not be stopped", ex);
            }
            Forget();
        }
    }

    /// <summary>Deletes the file the last sound was played from.</summary>
    void Forget()
    {
        if (_file is not { } file) return;
        _file = null;
        try
        {
            File.Delete(file);
        }
        catch (Exception)
        {
            // (Still being read: Tidy takes it away another day.)
        }
    }

    /// <summary>Once a run: takes away the files earlier runs left behind (a day old or more).</summary>
    void Tidy()
    {
        if (_tidied) return;
        _tidied = true;
        try
        {
            foreach (string old in Directory.EnumerateFiles(Folder, "sound-*.wav"))
                if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old);
        }
        catch (Exception)
        {
            // (They are small, and another run will try again.)
        }
    }

    /// <summary>Hands a file to the system's player; on Linux, to the players from <paramref name="from"/> on.</summary>
    void HandOver(string file, int from)
    {
        if (OperatingSystem.IsWindows())
        {
            LastBackend = "PlaySound";
            if (!PlaySound(file, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT)) Complain("Windows could not play a sound", null);
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            if (!Run("afplay", [], file, -1)) Complain("afplay could not be started, so no sound is played", null);
            return;
        }
        for (int i = from; i < LinuxPlayers.Length; i++)
            if (OnPath(LinuxPlayers[i].Name) && Run(LinuxPlayers[i].Name, LinuxPlayers[i].Before, file, i)) return;
        Complain("No sound is played: none of paplay, pw-play and aplay is installed, or none of them can play", null);
    }

    /// <summary>
    /// Starts a player on a file. On Linux (<paramref name="index"/> is which of
    /// <see cref="LinuxPlayers"/> it is) one that gives up within a moment hands the file on
    /// to the next. Returns false if it could not be started.
    /// </summary>
    bool Run(string player, string[] before, string file, int index)
    {
        try
        {
            // (What it prints, if anything, goes where this program's own goes: with a pipe of
            // its own that nobody reads, a player that has something to say could be held up or stopped.)
            var start = new ProcessStartInfo { FileName = player, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in before) start.ArgumentList.Add(argument);
            start.ArgumentList.Add(file);
            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            int turn = _turn;
            var began = Stopwatch.StartNew();
            process.Exited += (_, _) =>
            {
                lock (_gate)
                {
                    bool failed;
                    try
                    {
                        failed = process.ExitCode != 0;
                    }
                    catch (Exception)
                    {
                        failed = false;
                    }
                    if (!ReferenceEquals(_process, process)) return;       // (stopped: nothing more to do)
                    _process = null;
                    process.Dispose();
                    if (!failed)
                    {
                        Forget();       // (played to the end: its file is not needed any more)
                        return;
                    }
                    if (index >= 0 && turn == _turn && began.Elapsed.TotalSeconds < 2) HandOver(file, index + 1);
                    else Complain($"{player} could not play a sound", null);
                }
            };
            if (!process.Start()) return false;
            _process = process;
            LastBackend = player;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True if a program of this name is somewhere on the PATH.</summary>
    static bool OnPath(string program)
    {
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(folder, program))) return true;
            }
            catch (Exception)
            {
                // (Not a folder that can be looked in.)
            }
        }
        return false;
    }

    /// <summary>Says once in the log why no sound is heard.</summary>
    void Complain(string what, Exception? ex)
    {
        if (_complained) return;
        _complained = true;
        Log.Error(what, ex);
    }

    /// <summary>
    /// Waits until the sound that is playing is over (up to <paramref name="seconds"/>), for
    /// the tool that tries a sound out. True if the player that was started ended by itself
    /// saying all was well; on Windows, where nothing says when a sound is over, true after
    /// waiting its length.
    /// </summary>
    public bool WaitUntilPlayed(double seconds, double length)
    {
        var watch = Stopwatch.StartNew();
        bool Begun()
        {
            lock (_gate) return LastBackend != "" || _complained;
        }
        // (The player is started on another thread: give it a moment to be there.)
        while (watch.Elapsed.TotalSeconds < 5 && !Begun()) Thread.Sleep(20);
        if (OperatingSystem.IsWindows())
        {
            Thread.Sleep(TimeSpan.FromSeconds(Math.Min(seconds, length + 0.3)));
            lock (_gate) return LastBackend == "PlaySound" && !_complained;
        }
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            lock (_gate)
            {
                if (_process == null) return LastBackend != "" && !_complained;
            }
            Thread.Sleep(20);
        }
        return false;
    }

    const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_FILENAME = 0x00020000;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PlaySound(string? sound, IntPtr module, uint flags);
}
