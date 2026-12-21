using System.IO;
using System.Text.Json;
using MacroMaster.Core.Models;

namespace MacroMaster.Core.Parsers;

public static class MacroJsonSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Where profiles and settings live. Set the MACROMASTER_DATA_DIR environment variable to use
    /// another folder (a portable copy, or a throw-away one for trying things out).
    /// </summary>
    public static string GetAppDataDirectory()
    {
        string? custom = Environment.GetEnvironmentVariable("MACROMASTER_DATA_DIR");
        string path = !string.IsNullOrWhiteSpace(custom)
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacroMaster");
        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
        }
        return path;
    }

    /// <summary>
    /// Writes to a temp file first and then swaps it in, so a crash or power cut mid-save
    /// can never leave a half-written (unreadable) profiles file behind. A file another program has
    /// open for a moment (virus scanner, OneDrive, a backup tool) is tried again a few times; after
    /// that the IOException / UnauthorizedAccessException goes to the caller.
    /// </summary>
    private static void WriteAtomic(string filePath, string contents)
    {
        string tmp = filePath + ".tmp";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.WriteAllText(tmp, contents);
                if (File.Exists(filePath))
                    File.Replace(tmp, filePath, filePath + ".bak", ignoreMetadataErrors: true);
                else
                    File.Move(tmp, filePath);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < SaveAttempts)
            {
                Thread.Sleep(100);
            }
        }
    }

    private const int SaveAttempts = 4;

    public static void SaveProfiles(List<MacroProfile> profiles, string filePath)
        => WriteAtomic(filePath, JsonSerializer.Serialize(profiles, Options));

    public static void SaveSettings(AppSettings settings, string filePath)
        => WriteAtomic(filePath, JsonSerializer.Serialize(settings, Options));

    /// <summary>What was wrong with profiles.json, if anything.</summary>
    public enum ProfileProblem
    {
        None,
        /// <summary>Not readable as profiles: moved aside, see <see cref="ProfileLoadResult.BrokenFileBackup"/>.</summary>
        Broken,
        /// <summary>It is gone, but its backup is still there.</summary>
        Missing,
        /// <summary>Another program kept it open the whole time. It is still there and newer than what was
        /// loaded: call <see cref="KeepCopy"/> before saving over it.</summary>
        Locked
    }

    /// <summary>Result of loading profiles: <see cref="Profiles"/> is null when there is no usable file.</summary>
    public sealed record ProfileLoadResult(List<MacroProfile>? Profiles, string? BrokenFileBackup, ProfileProblem Problem = ProfileProblem.None);

    /// <summary>
    /// Loads profiles. If that isn't possible the previous good copy (.bak) is used instead when there
    /// is one, and the file itself is never lost: a broken one is moved aside, and one that another
    /// program has open (virus scanner, OneDrive) is waited for. Such a file used to count as broken,
    /// so the older backup was loaded and the next save replaced the newer file with it.
    /// </summary>
    public static ProfileLoadResult LoadProfiles(string filePath) => LoadProfiles(filePath, waitForLockMs: 5000);

    internal static ProfileLoadResult LoadProfiles(string filePath, int waitForLockMs)
    {
        if (!File.Exists(filePath))
        {
            var kept = LoadBackup(filePath);
            return new(kept, null, kept == null ? ProfileProblem.None : ProfileProblem.Missing); // nothing at all: a new user
        }

        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new(ReadProfiles(filePath), null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (waited.ElapsedMilliseconds >= waitForLockMs) return new(LoadBackup(filePath), null, ProfileProblem.Locked);
                Thread.Sleep(100);
            }
            catch (Exception)
            {
                string broken = Aside(filePath, "broken");
                try { File.Move(filePath, broken); } catch { broken = filePath; }
                return new(LoadBackup(filePath), broken, ProfileProblem.Broken);
            }
        }
    }

    private static List<MacroProfile>? ReadProfiles(string path)
    {
        var profiles = JsonSerializer.Deserialize<List<MacroProfile>>(File.ReadAllText(path), Options);
        if (profiles != null) FillGaps(profiles);
        return profiles;
    }

    private static List<MacroProfile>? LoadBackup(string filePath)
    {
        try { return File.Exists(filePath + ".bak") ? ReadProfiles(filePath + ".bak") : null; }
        catch { return null; }
    }

    private static string Aside(string filePath, string why) => Path.Combine(Path.GetDirectoryName(filePath)!,
        $"{Path.GetFileNameWithoutExtension(filePath)}.{why}-{DateTime.Now:yyyyMMdd-HHmmss}.json");

    /// <summary>
    /// Copies a profiles file that couldn't be read at start-up next to itself, before the first save
    /// replaces it. Throws like a save does while the file is still locked, so nothing is overwritten then.
    /// </summary>
    public static void KeepCopy(string filePath)
    {
        if (File.Exists(filePath)) File.Copy(filePath, Aside(filePath, "not-loaded"), overwrite: true);
    }

    /// <summary>
    /// Replaces what a hand-edited or damaged file leaves out ("ChordKeys": null). The engine goes
    /// through these lists on every key press and relies on them being there.
    /// </summary>
    private static void FillGaps(List<MacroProfile> profiles)
    {
        profiles.RemoveAll(p => p == null);
        foreach (var p in profiles)
        {
            if (string.IsNullOrEmpty(p.Id)) p.Id = Guid.NewGuid().ToString("N");
            p.Name ??= "Profile";
            p.IconKey ??= "layers";
            p.TargetProcesses ??= new();
            p.TargetProcesses.RemoveAll(string.IsNullOrWhiteSpace);
            p.Macros ??= new();
            for (int i = p.Macros.Count - 1; i >= 0; i--)
            {
                if (p.Macros[i] == null) p.Macros.RemoveAt(i);
                else FillGaps(p.Macros[i]);
            }
        }
    }

    private static void FillGaps(MacroDefinition m)
    {
        if (string.IsNullOrEmpty(m.Id)) m.Id = Guid.NewGuid().ToString("N");
        m.Name ??= "Macro";
        m.Description ??= string.Empty;
        m.Category ??= "General";
        m.ArmingKey ??= string.Empty;
        m.ArmingGroupName ??= string.Empty;
        m.ArmingDisplayName ??= string.Empty;
        m.ProcessFilter ??= "*";
        m.OriginalAhkScript ??= string.Empty;
        m.Trigger ??= new MacroTrigger();
        m.Trigger.PrimaryKey ??= string.Empty;
        m.Trigger.ChordKeys ??= new();
        m.Trigger.ChordKeys.RemoveAll(string.IsNullOrWhiteSpace);
        m.Actions ??= new();
        for (int i = m.Actions.Count - 1; i >= 0; i--)
        {
            var a = m.Actions[i];
            if (a == null) { m.Actions.RemoveAt(i); continue; }
            a.Key ??= string.Empty;
            a.TextContent ??= string.Empty;
            a.MediaCommand ??= string.Empty;
        }
    }

    /// <summary>
    /// Writes profiles to a file the user picked (backup / sharing). Same format as the app's own
    /// profiles.json, so that file or one of its backups can be imported as well.
    /// </summary>
    public static void ExportProfiles(IEnumerable<MacroProfile> profiles, string filePath)
        => File.WriteAllText(filePath, JsonSerializer.Serialize(profiles.ToList(), Options));

    /// <summary>
    /// Reads profiles from an exported file (a list, or a single profile object). Every profile and
    /// macro gets a fresh id so importing the same file twice, or a copy of a profile that still
    /// exists, can't collide. Throws <see cref="InvalidDataException"/> if the file isn't a profile file.
    /// </summary>
    public static List<MacroProfile> ImportProfiles(string filePath)
    {
        string json = File.ReadAllText(filePath);
        List<MacroProfile?>? list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var elements = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };

            // Any JSON object would deserialize into an (empty) profile, so insist on the one
            // property every profile file has before accepting it
            bool looksLikeProfiles = elements.Count > 0 && elements.All(el =>
                el.ValueKind == JsonValueKind.Object &&
                el.EnumerateObject().Any(p => p.Name.Equals(nameof(MacroProfile.Macros), StringComparison.OrdinalIgnoreCase)));
            if (!looksLikeProfiles) throw new InvalidDataException("This isn't a MacroMaster profile file.");

            list = elements.Select(el => el.Deserialize<MacroProfile>(Options)).ToList();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("This isn't a MacroMaster profile file.", ex);
        }

        var profiles = (list ?? new()).Where(p => p != null && p.Macros != null).Select(p => p!).ToList();
        if (profiles.Count == 0) throw new InvalidDataException("This file contains no profiles.");

        FillGaps(profiles);
        foreach (var p in profiles)
        {
            p.Id = Guid.NewGuid().ToString("N");
            p.IsActive = false;
            foreach (var m in p.Macros) m.Id = Guid.NewGuid().ToString("N");
        }
        return profiles;
    }

    #region Single macros

    /// <summary>What an importable .json file holds.</summary>
    public enum ImportKind { Unknown, Profiles, Macros }

    /// <summary>
    /// Tells a profile file from a macro file by the one property each always has
    /// (a profile has "Macros", a macro has "Actions"). Unknown for anything else, unreadable files included.
    /// </summary>
    public static ImportKind DetectImportKind(string filePath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
            var elements = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };
            if (elements.Count == 0 || elements.Any(el => el.ValueKind != JsonValueKind.Object)) return ImportKind.Unknown;

            bool Has(JsonElement el, string name) => el.EnumerateObject().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (elements.All(el => Has(el, nameof(MacroProfile.Macros)))) return ImportKind.Profiles;
            if (elements.All(el => Has(el, nameof(MacroDefinition.Actions)))) return ImportKind.Macros;
            return ImportKind.Unknown;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return ImportKind.Unknown;
        }
    }

    /// <summary>Writes one or more macros to a file the user picked, to share or back up on their own.</summary>
    public static void ExportMacros(IEnumerable<MacroDefinition> macros, string filePath)
        => File.WriteAllText(filePath, JsonSerializer.Serialize(macros.ToList(), Options));

    /// <summary>
    /// Reads macros from an exported macro file (a list, or a single macro object). Each gets a new
    /// id and comes in switched off and not as the active mode: its hotkey may already be in use
    /// here, and a file from someone else shouldn't go live the moment it's opened.
    /// Throws <see cref="InvalidDataException"/> if the file isn't a macro file.
    /// </summary>
    public static List<MacroDefinition> ImportMacros(string filePath)
    {
        if (DetectImportKind(filePath) != ImportKind.Macros) throw new InvalidDataException("This isn't a MacroMaster macro file.");

        using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
        var elements = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : new List<JsonElement> { doc.RootElement };

        var macros = new List<MacroDefinition>();
        foreach (var el in elements)
        {
            MacroDefinition? m;
            try { m = el.Deserialize<MacroDefinition>(Options); }
            catch (JsonException ex) { throw new InvalidDataException("This isn't a MacroMaster macro file.", ex); }
            if (m == null) continue;

            m.Id = Guid.NewGuid().ToString("N");
            FillGaps(m);
            m.IsEnabled = false;
            m.IsCurrentlyArmed = false;
            macros.Add(m);
        }
        if (macros.Count == 0) throw new InvalidDataException("This file contains no macros.");
        return macros;
    }

    #endregion

    /// <summary>An independent copy of a macro with a new id (used by "Duplicate").</summary>
    public static MacroDefinition CloneMacro(MacroDefinition macro)
    {
        var copy = JsonSerializer.Deserialize<MacroDefinition>(JsonSerializer.Serialize(macro, Options), Options)!;
        copy.Id = Guid.NewGuid().ToString("N");
        return copy;
    }

    public static AppSettings LoadSettings(string filePath) => LoadSettings(filePath, out _, out _);

    public static AppSettings LoadSettings(string filePath, out bool fromFile) => LoadSettings(filePath, out fromFile, out _);

    /// <summary>
    /// Loads the settings; an unreadable file falls back to the last good copy (.bak).
    /// <paramref name="fromFile"/> is false when neither could be read and these are the defaults.
    /// Defaults must never be acted on as if the user chose them: "Start with Windows" defaults to
    /// off, and syncing that removed the user's start entry. <paramref name="fromBackup"/>: the .bak
    /// was used. It is one save behind (right after switching "Start with Windows" on it still says
    /// off), so it is good for restoring the user's settings but must not change Windows either.
    /// </summary>
    public static AppSettings LoadSettings(string filePath, out bool fromFile, out bool fromBackup)
    {
        foreach (string path in new[] { filePath, filePath + ".bak" })
        {
            if (!File.Exists(path)) continue;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
                    if (settings == null) break;
                    fromFile = true;
                    fromBackup = path != filePath;
                    return settings;
                }
                catch (IOException) { Thread.Sleep(150); } // being written right now (e.g. the previous copy quitting)
                catch { break; }                            // broken: try the backup
            }
        }
        fromFile = false;
        fromBackup = false;
        return new AppSettings();
    }
}
