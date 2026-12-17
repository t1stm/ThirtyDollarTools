using ThirtyDollarConverter.Parser;

namespace ThirtyDollarConverter.Editor;

/// <summary>
///     The stretch of the timeline a clip lets its pattern sound over, in absolute minutes. An
///     edge the clip doesn't cut is infinite, so a note hanging over the pattern's own end still
///     plays there.
/// </summary>
internal readonly record struct ClipWindow(double Start, double End)
{
    public static readonly ClipWindow Whole = new(double.NegativeInfinity, double.PositiveInfinity);

    public bool IsPast(double minutes)
    {
        return minutes >= End - AudioKeyframeManager.CoincidentMinutes;
    }

    public bool Contains(double minutes)
    {
        return minutes >= Start - AudioKeyframeManager.CoincidentMinutes && !IsPast(minutes);
    }

    /// <summary>
    ///     What of a note's generated events sounds inside the window. A note still held at the
    ///     end stops there: the cut that would have ended it later is pulled back to the edge.
    /// </summary>
    public IEnumerable<(double Minutes, BaseEvent Event)> Trim(IEnumerable<(double Minutes, BaseEvent Event)> generated)
    {
        var stopped = false;
        foreach (var (minutes, played) in generated)
            if (Contains(minutes))
            {
                yield return (minutes, played);
            }
            else if (!stopped && IsPast(minutes) && played is GeneratedCutEvent)
            {
                stopped = true;
                yield return (End, played);
            }
    }

    /// <summary>
    ///     The cuts a note has to survive in a window that cuts the start off. One at that edge
    ///     stands for the silence before the clip, so a note held over it is resumed there exactly
    ///     as auto-resume puts back a note another one silenced; whatever the timeline cut before
    ///     the clip never reached it.
    /// </summary>
    public IReadOnlyList<CutPoint> Cuts(IReadOnlyList<CutPoint>? cuts, IReadOnlySet<string> sounds)
    {
        var start = Start;
        return
        [
            new CutPoint(start, sounds, true),
            .. (cuts ?? []).Where(cut => cut.Minutes >= start - AudioKeyframeManager.CoincidentMinutes)
        ];
    }
}
