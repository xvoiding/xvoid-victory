namespace Xvoid.Launcher.Core;

/// <summary>NVIDIA engine: how much of the card's memory textures may fill, against what DLSS and frame generation need.</summary>
public enum TextureMemory { Auto, MoreRoom, Engine }

/// <summary>
/// The engine fills the card with textures up to VICTORY_TEXTURE_ROOM_PERCENT of its memory budget; DLSS and frame
/// generation allocate their own buffers from what is left. The engine's own values (80 with frame generation on, 86 ready,
/// nothing without it, which means 90 on a card of 7.5 GB or less) suit a 16 GB card. On an RTX 4060 Laptop (8 GB, a
/// budget of about 6.9 GB) a 74-minute run with DLSS on logged "out of VRAM" for its upscaling every second; DLSS upscaled twice
/// and frame generation showed no frame. This leaves the card's memory for them. The figures are estimates, not measurements:
/// the engine's note says frame generation takes 1.5 to 2 GB; DLSS Performance at 1440p is put at about 0.9 GB.
/// </summary>
public static class TextureRoom
{
    /// <summary>
    /// The system's budget for a card, as a share of its memory when the real one is not known yet: an 8 GB laptop card showed
    /// 7.2 GB when nothing else used it and 6.7 GB with other programs on it, so the low end is taken.
    /// </summary>
    public const double BudgetShare = 0.82;
    public const int DlssMb = 900, FrameGenReadyMb = 1200, FrameGenOnMb = 1800, MarginMb = 400, MoreRoomMb = 600;

    /// <summary>What the engine's own launcher sets: 80 with frame generation on, 86 ready, nothing otherwise.</summary>
    public static int? EngineDefault(int? frameGenX) => frameGenX is null ? null : frameGenX > 0 ? 80 : 86;

    /// <summary>
    /// The percent to set, or null to leave the engine's own. <paramref name="frameGenX"/> is null with frame generation off,
    /// 0 ready, 2 on. A card with room to spare keeps the engine's value: this only ever lowers it.
    /// </summary>
    public static int? Percent(TextureMemory mode, double? vramGb, bool dlss, int? frameGenX, int knownBudgetMb = 0)
    {
        var engine = EngineDefault(frameGenX);
        // The engine's own figure for the card's budget, learned from its last run, beats a guess from the card's size.
        double? budgetMb = knownBudgetMb >= 1500 ? knownBudgetMb : vramGb is > 0 ? vramGb.Value * 1024 * BudgetShare : null;
        if (!dlss || mode == TextureMemory.Engine || budgetMb is not > 0) return engine;

        var reserve = DlssMb + MarginMb + (mode == TextureMemory.MoreRoom ? MoreRoomMb : 0)
            + (frameGenX is null ? 0 : frameGenX > 0 ? FrameGenOnMb : FrameGenReadyMb);
        var budget = budgetMb.Value;
        var auto = (int)Math.Floor(100 * (budget - reserve) / budget);
        auto = Math.Clamp(auto, 35, 97);
        // Without a value the engine uses 90 (or a line of its own on big cards): only lower what it would do.
        return auto >= (engine ?? 90) ? engine : auto;
    }
}
