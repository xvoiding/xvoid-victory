using System.Globalization;
using System.Text;

namespace Xvoid.Launcher.Core;

/// <summary>
/// Which of the game's two control layouts the keys are for (the game's Settings, Control Scheme). The Default one puts running on a
/// click of the left stick and crouching on B; the Classic one is the old Rockstar layout (running on A, crouching on the left stick).
/// </summary>
public enum ControlScheme { Default, Classic }

/// <summary>One thing a key can do: the engine's button or axis name in bindings.ini, and what it does in the chosen scheme.</summary>
public sealed record KeyAction(string Id, string Label);

public sealed record KeyGroup(string Title, IReadOnlyList<KeyAction> Actions, string? Hint = null);

/// <summary>
/// The keyboard and mouse keys the NVIDIA engine turns into a controller (bindings.ini). The engine reads the file; the launcher
/// edits it with the game closed and the engine's own F1 menu edits it in the game, so both write the same format: one line a
/// button, `Name = Key, Key`, comments after a `#`. The launcher owns what the buttons are called, because what a button does is
/// the game's: GTA VI's Default scheme and its Classic one put different things on them (control guides, November 2026).
/// </summary>
public static class Keybinds
{
    public const string Sensitivity = "Sensitivity";
    public const double DefaultSensitivity = 0.135;

    /// <summary>Every line of the file, in order: the button's name, and the keys of each scheme and of the file the launcher wrote until v0.1.14.</summary>
    static readonly (string Id, string Default, string Classic, string Old)[] Layout =
    {
        ("MoveUp", "W", "W", "W"),
        ("MoveDown", "S", "S", "S"),
        ("MoveLeft", "A", "A", "A"),
        ("MoveRight", "D", "D", "D"),
        ("RT", "Mouse1", "Mouse1", "Mouse1"),
        ("LT", "Mouse2", "Mouse2", "Mouse2"),
        ("A", "Space, Enter", "Shift, Enter", "Shift, Enter"),
        ("B", "C, Backspace", "R, Backspace", "R, Backspace"),
        ("X", "E", "Space", "Space"),
        ("Y", "F", "F", "F"),
        ("LB", "Tab", "Tab", "Tab"),
        ("RB", "Q", "Q", "Q"),
        ("LS", "Shift", "Ctrl, C", "Ctrl"),
        ("RS", "Mouse3", "Mouse3", "Mouse3"),
        ("Menu", "Esc", "Esc", "Esc"),
        ("View", "V", "V", "V"),
        ("DpadUp", "Up", "Up", "Up"),
        ("DpadDown", "Down", "Down", "Down"),
        ("DpadLeft", "Left", "Left", "Left"),
        ("DpadRight", "Right", "Right", "Right"),
        // While driving these take the place of the keys of the same button above. The engine knows it is driving when the mod menu's
        // trainer says so (xvoid_drive.hpp), or when DriveToggle (no key unless one is given) switched it by hand.
        ("Drive.RT", "W", "W", ""),
        ("Drive.LT", "S", "S", ""),
        ("DriveToggle", "", "", ""),
    };

    /// <summary>The lines of the driving layer (and its switch): they are not part of what makes a file "untouched".</summary>
    static bool IsDriving(string id) => id.StartsWith("Drive", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the buttons do, grouped the way the launcher lists them.</summary>
    public static IReadOnlyList<KeyGroup> Groups(ControlScheme scheme)
    {
        var def = scheme == ControlScheme.Default;
        return new KeyGroup[]
        {
            new("Move", new KeyAction[]
            {
                new("MoveUp", "Forward"), new("MoveDown", "Back"), new("MoveLeft", "Left"), new("MoveRight", "Right"),
            }),
            new("On foot", new KeyAction[]
            {
                def ? new("LS", "Run (tap again to sprint)") : new("A", "Run (tap to sprint)"),
                def ? new("A", "Jump / climb") : new("X", "Jump / climb"),
                def ? new("B", "Crouch") : new("LS", "Crouch"),
                def ? new("X", "Melee") : new("B", "Melee"),
                new("Y", "Interact, get in or out of a car"),
                new("RB", "Take cover"),
                new("LB", "Holster weapon"),
                new("RS", "Look behind"),
            }),
            new("Weapons", new KeyAction[]
            {
                new("RT", "Shoot (accelerate in a car)"), new("LT", "Aim (brake in a car)"),
            }),
            new("Shortcuts", new KeyAction[]
            {
                new("DpadUp", "Phone"), new("DpadLeft", "Radio"), new("DpadDown", "Objective and minimap"), new("DpadRight", "Detonate explosives"),
                new("Menu", "Pause"), new("View", "Map"),
            }),
            new("In a vehicle", new KeyAction[]
            {
                new("Drive.RT", "Accelerate"), new("Drive.LT", "Brake or reverse"), new("DriveToggle", "Switch these on or off by hand"),
            }, "While you drive, these take the place of the keys for the same button above, so the mouse can keep shooting and aiming on foot only. " +
               "The mod menu tells the engine when you are in a vehicle (build and install ScriptHook VI again to get that); without it, press the switch key. " +
               "A button with no key here keeps its on-foot keys."),
        };
    }

    const string DrivingComment =
        "# While driving (the mod menu tells the engine, or DriveToggle = <key> switches it by hand) these take the place of the keys above for the same button.\n";

    /// <summary>A whole bindings file for a scheme, with the mouse sensitivity kept if one is given.</summary>
    public static string Template(ControlScheme scheme, double? sensitivity = null)
    {
        var sb = new StringBuilder();
        sb.Append("# Mouse and keyboard keys for GTA VI's ").Append(scheme).Append(" control scheme (the game's Settings, Control Scheme must match).\n");
        sb.Append("# Change them in the launcher (Settings, Keys), in the game (F1, KEY BINDINGS) or here while the game is closed.\n");
        sb.Append("# Several keys for one button are separated by commas. Mouse1 = left, Mouse2 = right, Mouse3 = middle.\n");
        sb.Append("# A-Z, 0-9, Space, Enter, Shift, Ctrl, Alt, Tab, Esc, Backspace, the arrows, or a Windows virtual key code such as 0x70 (F1).\n");
        sb.Append("# Sensitivity is stick deflection per cursor pixel over an 8 ms polling interval.\n");
        sb.Append(Sensitivity).Append(" = ").Append((sensitivity ?? DefaultSensitivity).ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
        var commented = false;
        foreach (var l in Layout)
        {
            var keys = scheme == ControlScheme.Default ? l.Default : l.Classic;
            if (keys.Length == 0) continue;   // a button the engine needs no line for
            if (IsDriving(l.Id) && !commented) { sb.Append(DrivingComment); commented = true; }
            sb.Append(l.Id).Append(" = ").Append(keys).Append('\n');
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- reading and writing the file's text

    static string? ValueOf(string line, string id)
    {
        var code = line.Split('#')[0];
        var eq = code.IndexOf('=');
        if (eq < 0) return null;
        return code[..eq].Trim().Equals(id, StringComparison.OrdinalIgnoreCase) ? code[(eq + 1)..] : null;
    }

    /// <summary>The keys a button has in the file, in order, as written ("Shift", "0x70").</summary>
    public static List<string> Keys(string text, string id)
    {
        foreach (var line in text.Split('\n'))
            if (ValueOf(line, id) is { } v)
                return v.Split(',').Select(k => k.Trim()).Where(k => k.Length > 0).ToList();
        return new List<string>();
    }

    /// <summary>The text with a button's line replaced by <paramref name="keys"/> (added at the end if it had none; repeats of it dropped), as the engine's own editor does it.</summary>
    public static string SetKeys(string text, string id, IEnumerable<string> keys)
    {
        var end = text.Contains("\r\n") ? "\r\n" : "\n";
        // a button with no key has no line: the engine reads "RT =" as a mistake and turns mouse and keyboard off
        var list = keys.ToList();
        var value = $"{id} = {string.Join(", ", list)}";
        var lines = new List<string>();
        var done = false;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (ValueOf(raw, id) is not null)
            {
                if (!done && list.Count > 0) { lines.Add(value); done = true; }
                continue;
            }
            lines.Add(raw);
        }
        // the split leaves one empty piece after the last newline
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        if (!done && list.Count > 0) lines.Add(value);
        return string.Join(end, lines) + end;
    }

    public static double SensitivityOf(string text) =>
        double.TryParse(Keys(text, Sensitivity).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0
            ? v : DefaultSensitivity;

    public static string WithSensitivity(string text, double value) =>
        SetKeys(text, Sensitivity, new[] { Math.Clamp(value, 0.015, 1.5).ToString("0.###", CultureInfo.InvariantCulture) });

    /// <summary>The keys of a slot replaced, removed (<paramref name="key"/> null) or added; the key leaves any other slot of the button, and slots past the second are kept.</summary>
    public static List<string> WithSlot(IReadOnlyList<string> keys, int slot, string? key)
    {
        var list = keys.ToList();
        if (key is null)
        {
            if (slot < list.Count) list.RemoveAt(slot);
            return list;
        }
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (i == slot || !list[i].Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            list.RemoveAt(i);
            if (i < slot) slot--;
        }
        if (slot < list.Count) list[slot] = key; else list.Add(key);
        return list;
    }

    // ---------------------------------------------------------------- what the file is

    static bool Same(string text, Func<(string Id, string Default, string Classic, string Old), string> pick)
    {
        foreach (var l in Layout)
        {
            if (IsDriving(l.Id)) continue;
            var have = Keys(text, l.Id).Select(k => k.ToUpperInvariant()).ToList();
            var want = pick(l).Split(',').Select(k => k.Trim().ToUpperInvariant()).ToList();
            if (!have.SequenceEqual(want)) return false;
        }
        return true;
    }

    /// <summary>The file the launcher copied from the engine until v0.1.14 (its Classic layout), nothing of it changed: it can be replaced by the Default layout without losing anyone's keys. Sensitivity is not part of the test.</summary>
    public static bool IsOldDefault(string text) => Same(text, l => l.Old);

    public static bool MatchesScheme(string text, ControlScheme scheme) =>
        Same(text, l => scheme == ControlScheme.Default ? l.Default : l.Classic);

    /// <summary>Keys that two buttons share, as (key, button ids): both buttons fire when it is pressed.</summary>
    public static IReadOnlyList<(string Key, IReadOnlyList<string> Ids)> Clashes(string text)
    {
        // On foot and driving are two layers, so W as MoveUp and as Drive.RT is not a clash; the hand switch is in both.
        var result = new List<(string, IReadOnlyList<string>)>();
        foreach (var layer in new[] { false, true })
        {
            var used = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in Layout)
            {
                var inLayer = l.Id.Equals("DriveToggle", StringComparison.OrdinalIgnoreCase) || IsDriving(l.Id) == layer;
                if (!inLayer) continue;
                foreach (var k in Keys(text, l.Id))
                {
                    if (!used.TryGetValue(k, out var ids)) used[k] = ids = new List<string>();
                    if (!ids.Contains(l.Id)) ids.Add(l.Id);
                }
            }
            foreach (var p in used.Where(p => p.Value.Count > 1))
                if (!result.Any(r => r.Item1.Equals(p.Key, StringComparison.OrdinalIgnoreCase) && r.Item2.SequenceEqual(p.Value)))
                    result.Add((p.Key, p.Value));
        }
        return result;
    }

    // ---------------------------------------------------------------- the file on disk

    /// <summary>The file's text; the scheme's template when there is no file yet (nothing is written until a key is changed).</summary>
    public static string Load(AppPaths paths, ControlScheme scheme)
    {
        try { if (File.Exists(paths.Bindings)) return File.ReadAllText(paths.Bindings); }
        catch (IOException) { }
        return Template(scheme);
    }

    public static void Save(AppPaths paths, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Bindings)!);
        File.WriteAllText(paths.Bindings, text, new UTF8Encoding(false));
    }

    /// <summary>
    /// A file left by an older launcher with none of its keys changed is moved to the Default layout (the old one is kept as
    /// bindings.ini.old), with the person's sensitivity. A file whose keys were changed is left alone. True when it was replaced.
    /// </summary>
    public static bool MigrateOldDefault(AppPaths paths, ControlScheme scheme)
    {
        try
        {
            if (!File.Exists(paths.Bindings)) return false;
            var text = File.ReadAllText(paths.Bindings);
            if (!IsOldDefault(text) || scheme != ControlScheme.Default) return false;
            File.Copy(paths.Bindings, paths.Bindings + ".old", overwrite: true);
            Save(paths, Template(scheme, SensitivityOf(text)));
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Whether the file has any driving line yet (a file from before v0.1.16 has none).</summary>
    public static bool HasDrivingLines(string text) =>
        text.Split('\n').Any(l => l.Split('#')[0].Split('=')[0].Trim() is { Length: > 0 } name && IsDriving(name));

    /// <summary>The scheme's driving keys added to a file that has none, if its other keys are the scheme's own (a file someone changed is not touched).</summary>
    public static bool AddDrivingKeys(AppPaths paths, ControlScheme scheme)
    {
        try
        {
            if (!File.Exists(paths.Bindings)) return false;
            var text = File.ReadAllText(paths.Bindings);
            if (HasDrivingLines(text) || !MatchesScheme(text, scheme)) return false;
            var next = text.EndsWith('\n') ? text : text + (text.Contains("\r\n") ? "\r\n" : "\n");
            next += DrivingComment.Replace("\n", text.Contains("\r\n") ? "\r\n" : "\n");
            foreach (var l in Layout.Where(l => IsDriving(l.Id)))
            {
                var keys = (scheme == ControlScheme.Default ? l.Default : l.Classic).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (keys.Length > 0) next = SetKeys(next, l.Id, keys);
            }
            Save(paths, next);   // nothing is lost by adding lines, so no .old copy (the one of an older layout stays)
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Both migrations, in order: an old layout moves to the Default one, then a file with none gets the driving keys. True when the file changed.</summary>
    public static bool Migrate(AppPaths paths, ControlScheme scheme)
    {
        var moved = MigrateOldDefault(paths, scheme);
        var added = AddDrivingKeys(paths, scheme);
        return moved || added;
    }

    /// <summary>A scheme's template that keeps the driving lines of <paramref name="previous"/> (what someone set there is theirs, whichever scheme is chosen).</summary>
    public static string KeepDriving(string template, string previous)
    {
        if (!HasDrivingLines(previous)) return template;
        foreach (var l in Layout.Where(l => IsDriving(l.Id)))
            template = SetKeys(template, l.Id, Keys(previous, l.Id));
        return template;
    }

    // ---------------------------------------------------------------- key names

    /// <summary>The name the engine reads for a Windows virtual key, or null for a key it cannot poll.</summary>
    public static string? NameOfVirtualKey(int vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9') return ((char)vk).ToString();
        return vk switch
        {
            0x01 => "Mouse1", 0x02 => "Mouse2", 0x04 => "Mouse3", 0x05 => "Mouse4", 0x06 => "Mouse5",
            0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter",
            0x10 or 0xA0 or 0xA1 => "Shift",
            0x11 or 0xA2 or 0xA3 => "Ctrl",
            0x12 or 0xA4 or 0xA5 => "Alt",
            0x1B => "Esc", 0x20 => "Space",
            0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
            > 0 and < 255 => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    /// <summary>Whether the engine can read the name (what its bindings parser accepts).</summary>
    public static bool IsEngineKey(string name)
    {
        var n = name.Trim().ToUpperInvariant();
        if (n.Length == 1) return char.IsAsciiLetterOrDigit(n[0]);
        if (n.StartsWith("0X", StringComparison.Ordinal))
            return int.TryParse(n.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) && v is > 0 and < 255;
        return n is "MOUSE1" or "MOUSE2" or "MOUSE3" or "MOUSE4" or "MOUSE5" or "BACKSPACE" or "TAB" or "ENTER" or "SHIFT" or "CTRL" or "ALT"
            or "ESC" or "SPACE" or "LEFT" or "UP" or "RIGHT" or "DOWN";
    }

    static readonly Dictionary<int, string> VirtualKeyNames = new()
    {
        [0x13] = "Pause", [0x14] = "Caps Lock", [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End", [0x24] = "Home",
        [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete", [0x90] = "Num Lock", [0x91] = "Scroll Lock",
        [0x6A] = "Numpad *", [0x6B] = "Numpad +", [0x6D] = "Numpad -", [0x6E] = "Numpad .", [0x6F] = "Numpad /",
        [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
        [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
    };

    /// <summary>A key as the launcher shows it: "Left mouse", "Shift", "F5", "Numpad 4".</summary>
    public static string Display(string name)
    {
        var n = name.Trim();
        switch (n.ToUpperInvariant())
        {
            case "MOUSE1": return "Left mouse";
            case "MOUSE2": return "Right mouse";
            case "MOUSE3": return "Middle mouse";
            case "MOUSE4": return "Mouse 4";
            case "MOUSE5": return "Mouse 5";
            case "BACKSPACE": return "Backspace";
            case "TAB": return "Tab";
            case "ENTER": return "Enter";
            case "SHIFT": return "Shift";
            case "CTRL": return "Ctrl";
            case "ALT": return "Alt";
            case "ESC": return "Esc";
            case "SPACE": return "Space";
            case "LEFT": return "Left arrow";
            case "UP": return "Up arrow";
            case "RIGHT": return "Right arrow";
            case "DOWN": return "Down arrow";
        }
        if (n.Length == 1) return n.ToUpperInvariant();
        if (n.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(n.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vk))
        {
            if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
            if (vk is >= 0x60 and <= 0x69) return "Numpad " + (vk - 0x60);
            if (VirtualKeyNames.TryGetValue(vk, out var named)) return named;
            return "Key " + n.ToUpperInvariant().Replace("0X", "0x");
        }
        return n;
    }
}
