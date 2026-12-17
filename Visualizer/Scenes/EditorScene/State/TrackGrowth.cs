using ThirtyDollarConverter.Editor;

namespace EditorScene.State;

/// <summary>
///     The bars one edit gives a track's last segment so that the notes it put past the end fit.
///     Every frame of a drag shares one, so undoing the drag takes back all it gave. Bars set by
///     anything else in between - the inspector's field has no undo of its own - are left alone.
/// </summary>
internal sealed class TrackGrowth(TrackSegment segment)
{
    private readonly int _before = segment.Bars;
    private int _after = segment.Bars;

    /// <summary>Whether this is still what the segment's bars came from.</summary>
    public bool Holds(TrackSegment? other)
    {
        return other == segment && segment.Bars == _after;
    }

    /// <summary>
    ///     Makes the track reach <paramref name="end" />, a track-absolute step, or puts back the
    ///     bars the edit found when they are enough. True when that changed anything.
    /// </summary>
    public bool Reach(TrackLayout layout, double end)
    {
        _after = Math.Max(_before, segment.BarsFor(end - layout.GlobalStepOf(segment, 0)));
        if (segment.Bars == _after) return false;
        segment.Bars = _after;
        return true;
    }

    public void Undo()
    {
        if (segment.Bars == _after) segment.Bars = _before;
    }

    public void Redo()
    {
        segment.Bars = Math.Max(segment.Bars, _after);
    }
}
