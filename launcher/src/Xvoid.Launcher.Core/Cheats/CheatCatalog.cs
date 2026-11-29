namespace Xvoid.Launcher.Core.Cheats;

/// <summary>How a found number is used: set and added to, held where it is, or held at a fixed value.</summary>
public enum CheatMode { Number, Hold, HoldAt }

/// <summary>
/// One cheat that is only a number in the game's memory. The game's own addresses are not known, so each is found once a
/// session by a scan the menu guides, the way Cheat Engine finds any value.
/// </summary>
public sealed record CheatDef(string Id, string Group, ValueKind Kind, CheatMode Mode, string Starts, string Change, string? Fixed = null)
{
    /// <summary>What the first scan looks for: the number the game shows.</summary>
    public string Starts { get; init; } = Starts;
    /// <summary>What to do in the game between scans so the number changes.</summary>
    public string Change { get; init; } = Change;
}

public static class CheatCatalog
{
    public const string Player = "PLAYER", Money = "MONEY", Weapons = "WEAPONS", Vehicle = "VEHICLE", World = "WORLD";
    public static readonly string[] Groups = { Player, Money, Weapons, Vehicle, World };

    public static readonly IReadOnlyList<CheatDef> All = new CheatDef[]
    {
        new("MONEY", Money, ValueKind.Int32, CheatMode.Number,
            "TYPE THE CASH THE GAME SHOWS NOW", "SPEND OR EARN SOME, THEN TYPE THE NEW CASH"),
        new("BANK", Money, ValueKind.Int32, CheatMode.Number,
            "TYPE YOUR BANK BALANCE", "DEPOSIT OR WITHDRAW, THEN TYPE THE NEW BALANCE"),

        new("HEALTH", Player, ValueKind.Float, CheatMode.Hold,
            "TYPE 100 (OR 200, OR 1) IF YOU ARE AT FULL HEALTH", "TAKE DAMAGE, THEN USE SCAN CHANGED; HEAL, THEN SCAN CHANGED"),
        new("ARMOR", Player, ValueKind.Float, CheatMode.Hold,
            "TYPE 100 (OR 1) IF YOU HAVE FULL ARMOR", "GET HIT, THEN USE SCAN DECREASED"),
        new("STAMINA", Player, ValueKind.Float, CheatMode.Hold,
            "TYPE 100 (OR 1) WITH A FULL STAMINA BAR", "SPRINT UNTIL IT DROPS, THEN SCAN DECREASED; REST, THEN SCAN INCREASED"),
        new("SPECIAL ABILITY", Player, ValueKind.Float, CheatMode.Hold,
            "TYPE 100 (OR 1) WHEN THE BAR IS FULL", "USE THE ABILITY, THEN SCAN DECREASED"),
        new("WANTED LEVEL", Player, ValueKind.Int32, CheatMode.HoldAt,
            "TYPE YOUR WANTED STARS NOW (0 TO 5)", "GET OR LOSE A STAR, THEN TYPE THE NEW NUMBER", Fixed: "0"),

        new("AMMO IN CLIP", Weapons, ValueKind.Int32, CheatMode.Hold,
            "TYPE THE AMMO IN YOUR CLIP", "FIRE A SHOT, THEN TYPE THE NEW CLIP AMMO"),
        new("AMMO TOTAL", Weapons, ValueKind.Int32, CheatMode.Hold,
            "TYPE THE TOTAL AMMO FOR THE WEAPON", "FIRE OR RELOAD, THEN TYPE THE NEW TOTAL"),

        new("VEHICLE HEALTH", Vehicle, ValueKind.Float, CheatMode.Hold,
            "TYPE 1000 (OR 100, OR 1) IN A VEHICLE WITHOUT DAMAGE", "CRASH IT, THEN USE SCAN DECREASED"),
        new("VEHICLE BOOST", Vehicle, ValueKind.Float, CheatMode.Hold,
            "TYPE 100 (OR 1) IF A BOOST BAR IS FULL", "USE THE BOOST, THEN SCAN DECREASED"),

        new("HOUR OF DAY", World, ValueKind.Int32, CheatMode.Number,
            "TYPE THE HOUR ON THE GAME CLOCK (0 TO 23)", "WAIT ONE IN-GAME HOUR, THEN TYPE THE NEW HOUR"),
        new("DAY OF MONTH", World, ValueKind.Int32, CheatMode.Number,
            "TYPE THE DAY OF THE MONTH THE GAME SHOWS", "SLEEP OR WAIT A DAY, THEN TYPE THE NEW DAY"),
    };

    public static CheatDef? Find(string id) => All.FirstOrDefault(d => d.Id == id);

    public static IEnumerable<CheatDef> In(string group) => All.Where(d => d.Group == group);

    /// <summary>Things the menu cannot do yet and why, so nobody hunts for them.</summary>
    public static readonly IReadOnlyList<(string Name, string Why)> NotYet = new[]
    {
        ("SPAWN VEHICLES", "NEEDS THE GAME'S OWN SPAWN CALLS"),
        ("SPAWN PEDS (LUCIA AND OTHERS)", "NEEDS THE GAME'S OWN SPAWN CALLS"),
        ("UNLOCK ALL WEAPONS", "NEEDS THE GAME'S WEAPON LIST"),
        ("CHANGE MODEL", "NEEDS THE GAME'S ARCHIVE FORMAT (RPF9)"),
    };
}
