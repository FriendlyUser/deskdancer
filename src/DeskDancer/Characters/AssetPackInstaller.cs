using System.IO.Compression;

namespace DeskDancer.Characters;

/// <summary>
/// How installing an asset pack went. <paramref name="InstalledPath"/> is the folder it went
/// into, <paramref name="Characters"/> what was found there, and <paramref name="Error"/> in
/// plain English why it did not work, if it did not.
/// </summary>
public sealed record AssetPackInstallResult(bool Success, string? InstalledPath, IReadOnlyList<CharacterInfo> Characters, string? Error)
{
    public static AssetPackInstallResult Failed(string error) => new(false, null, [], error);
}

/// <summary>
/// Installs an asset pack from a .zip file or a folder the user downloaded: the characters in
/// it are copied into their characters folder, where the library finds them.
///
/// The layout is made sense of rather than insisted on. A zip holding one character (its
/// pictures at the top, or in one folder) installs that character; one holding an asset pack
/// installs the pack as it is; several characters loose at the top are kept together in a pack
/// named after the zip. Entries that are never characters (__MACOSX, .DS_Store, _source, ...)
/// are left out, and nothing is ever written outside the destination folder.
///
/// This is shared with the Android app: no window or desktop-only type is used here.
/// </summary>
public static class AssetPackInstaller
{
    /// <summary>The most a pack may unpack to, and the most entries a zip may have: far more than any real pack.</summary>
    const long MaxUncompressedBytes = 2L << 30;
    const int MaxEntries = 20000;

    static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Installs the asset pack in <paramref name="zipPath"/> into <paramref name="destinationRoot"/>
    /// (the user's characters folder). Nothing in the destination is touched until the zip has
    /// been read in full and found to hold at least one character.
    /// </summary>
    public static AssetPackInstallResult InstallFromZip(string zipPath, string destinationRoot, bool overwrite = true)
    {
        string? staging = null;
        try
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                return AssetPackInstallResult.Failed($"There is no .zip file at {zipPath}.");
            if (string.IsNullOrWhiteSpace(destinationRoot))
                return AssetPackInstallResult.Failed("No folder to install the asset pack into was given.");
            string destination = Path.GetFullPath(destinationRoot);
            Directory.CreateDirectory(destination);

            // Unpack beside the destination (on the same disk) under a name the library ignores.
            staging = Path.Combine(destination, ".installing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            string stagingFull = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;

            if (Extract(zipPath, staging, stagingFull) is { Length: > 0 } problem)
                return AssetPackInstallResult.Failed(problem);

            string stem = Path.GetFileNameWithoutExtension(zipPath);
            if (MakePlan(staging, stem) is not { } plan)
                return AssetPackInstallResult.Failed(NoCharacterMessage);

            string target = Path.Combine(destination, plan.TargetName);
            if (plan.Merge)
            {
                CopyInto(plan.Items[0], target, overwrite);
            }
            else
            {
                foreach (string item in plan.Items)
                    CopyInto(item, Path.Combine(target, Path.GetFileName(item)), overwrite);
            }
            return Done(destination, target);
        }
        catch (InvalidDataException ex)
        {
            return AssetPackInstallResult.Failed($"{Path.GetFileName(zipPath)} is not a .zip file this program can read: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return AssetPackInstallResult.Failed($"The asset pack could not be installed: {ex.Message}");
        }
        finally
        {
            if (staging != null) TryDelete(staging);
        }
    }

    /// <summary>
    /// Installs the asset pack in <paramref name="sourceFolder"/> into
    /// <paramref name="destinationRoot"/>: one character goes in as itself, and a pack folder
    /// with all its characters. The folder and the one it goes into must not be the same, nor
    /// one inside the other.
    /// </summary>
    public static AssetPackInstallResult InstallFromFolder(string sourceFolder, string destinationRoot, bool overwrite = true)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
                return AssetPackInstallResult.Failed($"There is no folder at {sourceFolder}.");
            if (string.IsNullOrWhiteSpace(destinationRoot))
                return AssetPackInstallResult.Failed("No folder to install the asset pack into was given.");
            string source = Path.GetFullPath(sourceFolder);
            string destination = Path.GetFullPath(destinationRoot);
            if (SamePath(source, destination) || IsUnder(source, destination) || IsUnder(destination, source))
                return AssetPackInstallResult.Failed("The folder to install from and the folder to install into must not be the same, nor one inside the other.");

            string name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (name.Length == 0)
                return AssetPackInstallResult.Failed("That folder cannot be installed: it has no name of its own.");

            // What is in it is looked at before anything is copied.
            bool oneCharacter = SpritePackLoader.Classify(source) == SpritePackLoader.PackKind.Character;
            int found = oneCharacter ? 1 : CharacterLibrary.ScanFolder(source).Count;
            if (found == 0) return AssetPackInstallResult.Failed(NoCharacterMessage);

            Directory.CreateDirectory(destination);
            string target = Path.Combine(destination, Sanitise(name));
            CopyInto(source, target, overwrite);
            return Done(destination, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return AssetPackInstallResult.Failed($"The asset pack could not be installed: {ex.Message}");
        }
    }

    const string NoCharacterMessage =
        "No character pack was found in it. A character is a folder of pictures with an idle.png (or an idle folder of frames), or a character.json.";

    // ---- Reading the zip ----

    /// <summary>Unpacks the zip into the staging folder, leaving out junk. Returns what is wrong, or "".</summary>
    static string Extract(string zipPath, string staging, string stagingFull)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > MaxEntries)
            return $"The .zip file has {archive.Entries.Count} entries, more than the {MaxEntries} an asset pack may have.";
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            total += entry.Length;
            if (total > MaxUncompressedBytes)
                return "The .zip file unpacks to more than 2 GB, which is more than an asset pack may be.";

            string? relative = CleanEntry(entry.FullName, out bool outside);
            if (outside)
                return $"The .zip file has an entry that would be put outside the folder it is installed in: {entry.FullName}";
            if (relative == null) continue;

            string target = Path.GetFullPath(Path.Combine(staging, relative));
            if (!target.StartsWith(stagingFull, PathComparison) && !target.Equals(staging, PathComparison))
                return $"The .zip file has an entry that would be put outside the folder it is installed in: {entry.FullName}";
            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
        return "";
    }

    /// <summary>
    /// A zip entry's path with forward slashes, or null for one to leave out (junk, or a
    /// folder entry with nothing left of it). <paramref name="outside"/> is set for a path that
    /// is absolute or climbs out with "..".
    /// </summary>
    static string? CleanEntry(string name, out bool outside)
    {
        outside = false;
        string normal = name.Replace('\\', '/');
        if (normal.StartsWith('/') || (normal.Length >= 2 && normal[1] == ':'))
        {
            outside = true;
            return null;
        }
        var parts = new List<string>();
        bool junk = false;
        foreach (string part in normal.Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
            {
                outside = true;
                return null;
            }
            if (IsJunk(part)) junk = true;
            parts.Add(part);
        }
        return junk || parts.Count == 0 ? null : string.Join('/', parts);
    }

    static bool IsJunk(string part) =>
        part.StartsWith('.') || part.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)
        || part.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || part.Equals("_source", StringComparison.OrdinalIgnoreCase)
        || part.Equals("_backup", StringComparison.OrdinalIgnoreCase);

    // ---- Where it goes ----

    /// <summary>Where the unpacked pack goes: the name of the folder to install it as, and what to copy there.</summary>
    sealed record Plan(string TargetName, IReadOnlyList<string> Items, bool Merge);

    /// <summary>
    /// Works out where the unpacked zip belongs, or null if it holds no character.
    /// <list type="bullet">
    /// <item>Character files at the top: into a pack named after the zip.</item>
    /// <item>One folder only: that folder's own name, whether it is one character or a pack.</item>
    /// <item>Several folders: into a pack named after the zip, so the mates stay together.</item>
    /// </list>
    /// </summary>
    static Plan? MakePlan(string staging, string stem)
    {
        string fallback = Sanitise(stem);
        var folders = Directory.EnumerateDirectories(staging).ToList();
        bool characterFilesAtTop = Directory.EnumerateFiles(staging)
            .Any(f => SpritePackLoader.IsImage(f) || Path.GetFileName(f).Equals(SpritePackLoader.ManifestName, StringComparison.OrdinalIgnoreCase));

        if (characterFilesAtTop)
            return SpritePackLoader.Classify(staging) == SpritePackLoader.PackKind.Character ? new Plan(fallback, [staging], Merge: true) : null;

        if (folders.Count == 1)
        {
            string only = folders[0];
            bool hasCharacters = SpritePackLoader.Classify(only) == SpritePackLoader.PackKind.Character
                || CharacterLibrary.ScanFolder(only).Count > 0;
            return hasCharacters ? new Plan(Sanitise(Path.GetFileName(only)), [only], Merge: true) : null;
        }

        if (folders.Count > 1 && CharacterLibrary.ScanFolder(staging).Count > 0)
            return new Plan(fallback, [staging], Merge: true);

        return null;
    }

    /// <summary>A folder name that can be made on every system, and that the library will look in.</summary>
    static string Sanitise(string name)
    {
        name = name.Trim();
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '-');
        name = name.Trim('.', ' ', '-', '_');
        if (name.Length == 0 || name == "." || name == "..") name = "asset-pack";
        return name;
    }

    /// <summary>Copies a folder's contents over into another folder, making it if need be.</summary>
    static void CopyInto(string sourceDir, string targetDir, bool overwrite)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string dir in Directory.EnumerateDirectories(sourceDir))
        {
            string name = Path.GetFileName(dir);
            if (name.StartsWith('.') || name.StartsWith('_')) continue;
            CopyInto(dir, Path.Combine(targetDir, name), overwrite);
        }
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            if (IsJunk(Path.GetFileName(file))) continue;
            string to = Path.Combine(targetDir, Path.GetFileName(file));
            if (overwrite || !File.Exists(to)) File.Copy(file, to, overwrite: true);
        }
    }

    /// <summary>The result of a good install: the characters now found under the folder it went into.</summary>
    static AssetPackInstallResult Done(string destination, string target)
    {
        var installed = CharacterLibrary.ScanFolder(destination)
            .Where(c => c.Folder != null && IsUnder(c.Folder, Path.GetFullPath(target)))
            .ToList();
        return new AssetPackInstallResult(true, target, installed, null);
    }

    // ---- Paths ----

    static bool SamePath(string a, string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b), PathComparison);

    /// <summary>True if <paramref name="path"/> is <paramref name="root"/> or inside it.</summary>
    static bool IsUnder(string path, string root)
    {
        string p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return p.Equals(r, PathComparison) || p.StartsWith(r + Path.DirectorySeparatorChar, PathComparison);
    }

    static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not clean up {folder}", ex);
        }
    }
}
