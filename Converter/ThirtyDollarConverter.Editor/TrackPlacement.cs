namespace ThirtyDollarConverter.Editor;

/// <summary>
///     One clip on the arrangement grid: a pattern (<see cref="ProjectTrack" />) placed
///     on a channel at a position on the project timeline. The same pattern can be
///     placed any number of times; every clip references the same track instance, so
///     editing the pattern updates all of its clips. A clip plays the whole pattern unless
///     <see cref="PatternStart" /> and <see cref="PatternEnd" /> cut it down to a part of it.
/// </summary>
public class TrackPlacement(ProjectTrack track, int channel, double startQuarterNotes)
{
    public ProjectTrack Track { get; } = track;

    /// <summary>The arrangement lane. Purely visual - channels carry no audio meaning.</summary>
    public int Channel { get; set; } = channel;

    /// <summary>
    ///     Position on the project timeline in quarter notes at the root BPM - the
    ///     library's tempo anchor unit, so the value is exact for grid-snapped drags.
    /// </summary>
    public double StartQuarterNotes { get; set; } = startQuarterNotes;

    /// <summary>
    ///     How much of the pattern's start the clip leaves out, in the same quarter notes.
    ///     What the clip plays at <see cref="StartQuarterNotes" /> is this far into the pattern.
    /// </summary>
    public double PatternStart { get; set; }

    /// <summary>
    ///     Where in the pattern the clip stops, counted from the pattern's own start in the same
    ///     quarter notes. Null (the default) plays to the pattern's end, wherever that moves to;
    ///     a cut clip stays cut where it is when the pattern grows.
    /// </summary>
    public double? PatternEnd { get; set; }

    /// <summary>Whether the clip plays less than its whole pattern.</summary>
    internal bool IsTrimmed => PatternStart > 0 || PatternEnd is not null;

    /// <summary>How much of the timeline the clip covers, in quarter notes at <paramref name="rootBpm" />.</summary>
    public double LengthQuarterNotes(double rootBpm)
    {
        var end = Track.DurationMinutes() * rootBpm;
        return Math.Max(0, Math.Min(PatternEnd ?? end, end) - PatternStart);
    }

    /// <summary>
    ///     How far into the pattern the clip is at a timeline position, in minutes from the
    ///     pattern's start. Null while the position is outside the clip.
    /// </summary>
    public double? PatternMinutesAt(double quarterNotes, double rootBpm)
    {
        var into = quarterNotes - StartQuarterNotes;
        return into < 0 || into >= LengthQuarterNotes(rootBpm) ? null : (PatternStart + into) / rootBpm;
    }
}
