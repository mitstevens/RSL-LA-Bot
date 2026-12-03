namespace RaidLABotApp;

/// <summary>
/// The mod files bundled with the app, in a "mod" folder beside it and laid out exactly as they go in
/// Raid's folder: the BepInEx mod loader plus the bot itself (<see cref="PluginFile"/>).
/// Installing copies every file that is missing or different, so Raid always ends up with exactly the
/// files this version of the app was released with. Pure file logic: unit tested with temporary folders.
/// </summary>
public sealed class ModPayload
{
    public const string FolderName = "mod";
    public const string PluginFile = @"BepInEx\plugins\RaidLABot.dll";

    /// <summary>The user's own settings: installed once, then left alone (holds the bot's on/off switch).</summary>
    static readonly HashSet<string> KeepIfPresent = new(StringComparer.OrdinalIgnoreCase) { "doorstop_config.ini" };

    /// <summary>What BepInEx creates in Raid's folder when it runs. Removed with the mod.</summary>
    static readonly string[] GeneratedFolders =
        { @"BepInEx\cache", @"BepInEx\config", @"BepInEx\interop", @"BepInEx\unity-libs" };
    static readonly string[] GeneratedFiles = { @"BepInEx\LogOutput.log", @"BepInEx\ErrorLog.log" };

    public string Dir { get; }

    /// <summary>Paths of the payload's files, relative to its folder (and to Raid's folder).</summary>
    public IReadOnlyList<string> Files { get; }

    public ModPayload(string dir)
    {
        Dir = dir;
        Files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(dir, path))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The payload shipped with this app, or null if it is missing (e.g. run straight from a build folder).</summary>
    public static ModPayload? Bundled()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, FolderName);
        return File.Exists(Path.Combine(dir, PluginFile)) ? new ModPayload(dir) : null;
    }

    /// <summary>True if the bot's plugin is in <paramref name="gameDir"/>, whatever its version.</summary>
    public static bool IsInstalledIn(string gameDir) => File.Exists(Path.Combine(gameDir, PluginFile));

    /// <summary>Payload files that are missing from <paramref name="gameDir"/> or differ from the bundled copy.</summary>
    public List<string> OutdatedFiles(string gameDir) =>
        Files.Where(rel =>
        {
            string target = Path.Combine(gameDir, rel);
            if (!File.Exists(target)) return true;
            return !KeepIfPresent.Contains(rel) && !SameContent(Path.Combine(Dir, rel), target);
        }).ToList();

    /// <summary>
    /// Copies every outdated file into <paramref name="gameDir"/>; returns how many were copied.
    /// Each file is written beside its target and then swapped in, so none is ever left half-written.
    /// </summary>
    public int InstallTo(string gameDir)
    {
        var outdated = OutdatedFiles(gameDir);
        // The plugin goes in last, so an interrupted install never leaves the bot without its loader.
        foreach (string rel in outdated.OrderBy(rel => rel.Equals(PluginFile, StringComparison.OrdinalIgnoreCase)))
        {
            string target = Path.Combine(gameDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string tmp = target + ".new";
            try
            {
                File.Copy(Path.Combine(Dir, rel), tmp, overwrite: true);
                File.Move(tmp, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
        return outdated.Count;
    }

    /// <summary>
    /// Removes the payload's files and what BepInEx generated from <paramref name="gameDir"/>, then the
    /// payload's folders if that left them empty. Anything else (Raid's own files, other people's plugins)
    /// is never touched.
    /// </summary>
    public void UninstallFrom(string gameDir)
    {
        foreach (string rel in Files.Concat(GeneratedFiles))
        {
            string path = Path.Combine(gameDir, rel);
            if (File.Exists(path)) File.Delete(path);
        }
        foreach (string rel in GeneratedFolders)
        {
            string path = Path.Combine(gameDir, rel);
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        foreach (string top in Files.Select(TopFolder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            DeleteEmptyFolders(Path.Combine(gameDir, top));
    }

    /// <summary>"BepInEx\core\x.dll" -> "BepInEx"; null for a file directly in the folder.</summary>
    static string? TopFolder(string relativePath)
    {
        int slash = relativePath.IndexOf(Path.DirectorySeparatorChar);
        return slash > 0 ? relativePath[..slash] : null;
    }

    /// <summary>Deletes <paramref name="dir"/> and its subfolders, but only those that hold no files.</summary>
    static void DeleteEmptyFolders(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string sub in Directory.GetDirectories(dir)) DeleteEmptyFolders(sub);
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    static bool SameContent(string a, string b)
    {
        var infoA = new FileInfo(a);
        if (infoA.Length != new FileInfo(b).Length) return false;
        using var streamA = infoA.OpenRead();
        using var streamB = File.OpenRead(b);
        byte[] bufferA = new byte[81920], bufferB = new byte[81920];
        while (true)
        {
            int read = streamA.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            if (read == 0) return true;
            streamB.ReadExactly(bufferB, 0, read);
            if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) return false;
        }
    }
}
