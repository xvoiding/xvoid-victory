namespace Xvoid.Launcher.Core;

/// <summary>What the engine's once-a-second DLSS lines say about the run so far.</summary>
public sealed record DlssReport(bool Problem, string Text);

/// <summary>
/// Whether DLSS and frame generation are really doing anything, from the engine's own counts. The title bar shows
/// "(frame gen N fps)" only when frame generation presents frames, but nothing said when DLSS fell back: on an 8 GB card
/// a 74-minute run counted 2 upscalings by DLSS and a failed one per second, "out of VRAM", while the settings said DLSS on.
/// </summary>
public static class DlssHealth
{
    /// <summary>No verdict before this: DLSS starts only once the game is drawing.</summary>
    public const int MinSeconds = 30;
    public const int FrameGenSeconds = 90;
    /// <summary>Upscalings by DLSS counted over the run, from which DLSS is called working.</summary>
    public const long WorkingUpscales = 100;

    /// <summary>Seconds with the card's memory past its budget before the report says so.</summary>
    public const int OverBudgetSeconds = 10;

    public static DlssReport? Describe(bool dlssAsked, int? frameGenX, TimeSpan run, long upscalesTotal, int failedSeconds, int outOfVramWarnings, long frameGenShown, int overBudgetSeconds = 0)
    {
        if (!dlssAsked || run.TotalSeconds < MinSeconds) return null;

        // The engine since #788 counts an upscaling recorded past the card's memory budget as done, so the "out of VRAM"
        // warning alone no longer means DLSS is off: it is a problem only while the upscalings really are not happening.
        var vram = outOfVramWarnings >= 5 && upscalesTotal < WorkingUpscales;
        if (vram || (failedSeconds >= 10 && upscalesTotal < WorkingUpscales))
            return new DlssReport(true,
                (vram
                    ? "DLSS is not working: the card ran out of VRAM, so DLSS cannot upscale and frame generation shows nothing."
                    : "DLSS is not working: the engine counts its upscalings as failed.")
                + " In Settings, try Texture memory: More room for DLSS, a lower resolution, or turn frame generation off.");

        if (upscalesTotal < WorkingUpscales) return null; // too early to say, or DLSS is not being asked by the game yet

        if (frameGenX is > 0 && run.TotalSeconds >= FrameGenSeconds && frameGenShown == 0)
            return new DlssReport(true, "DLSS is working, but frame generation is on and the engine counts no frames shown by it. Open the log on the Logs page.");

        var tight = overBudgetSeconds >= OverBudgetSeconds
            ? " The card's memory is past its budget, so frames may come unevenly: Settings > Texture memory > More room for DLSS leaves it room."
            : "";
        return new DlssReport(false, (frameGenX is > 0 && frameGenShown > 0
            ? "DLSS is working, and frame generation is adding frames."
            : "DLSS is working.") + tight);
    }
}
