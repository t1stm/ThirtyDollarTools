using ThirtyDollarConverter.Parser;

namespace ThirtyDollarConverter.Editor;

/// <summary>Which editing workflow a track offers. See <see cref="FaithfulTrack" />.</summary>
public enum TrackKind
{
    /// <summary>The bar/beat grid: segments of <see cref="Note" />s. <see cref="ProjectTrack" />.</summary>
    PianoRoll,

    /// <summary>thirtydollar.website's linear list of sounds and actions. <see cref="FaithfulTrack" />.</summary>
    Faithful,

    /// <summary>A WAVE file played for reference, with nothing to edit. <see cref="WaveTrack" />.</summary>
    Wave
}

public class ProjectTrack(TimingInfo timing, int id)
{
    private readonly List<TrackSegment> _segments = [new()];
    private readonly List<TrackAutomation> _trackAutomations = [];
    public int Id { get; set; } = id;

    /// <summary>Which of the two editing workflows this track uses.</summary>
    public virtual TrackKind Kind => TrackKind.PianoRoll;

    public string Name { get; set; } = DefaultName(id);

    /// <summary>The name a track with this id starts with.</summary>
    public static string DefaultName(int id) => $"Track {id}";
    public TimingInfo Timing { get; set; } = timing;

    /// <summary>
    ///     Track-wide pitch shift in semitones, applied to every note (and its generated
    ///     automation) at playback/export time without mutating the notes themselves.
    ///     Null (the default) inherits <see cref="ThirtyDollarProject.Transpose" /> instead
    ///     of overriding it.
    /// </summary>
    public float? Transpose { get; set; }

    /// <summary>
    ///     Index into the arrangement's clip palette (GridViews.snx.ss's <c>clip-palette</c>),
    ///     wrapped modulo its length so a retuned palette can never leave a track unpaintable.
    ///     Null (the default) paints the shared clip color instead.
    /// </summary>
    public int? ColorIndex { get; set; }

    /// <summary>
    ///     The consecutive timing regions of this track, laid out back to back.
    ///     A track always holds at least one segment.
    /// </summary>
    public IReadOnlyList<TrackSegment> Segments => _segments;

    /// <summary>
    ///     Automations that apply to every matching note in the track (filtered by sound,
    ///     or every sound), rather than one note's own <see cref="Note.Automation" />.
    /// </summary>
    public IReadOnlyList<TrackAutomation> TrackAutomations => _trackAutomations;

    public TrackSegment NewSegment()
    {
        var segment = new TrackSegment();
        _segments.Add(segment);
        return segment;
    }

    /// <summary>
    ///     Removes a segment. Refuses when it is the track's last one.
    /// </summary>
    public bool RemoveSegment(TrackSegment segment)
    {
        return _segments.Count > 1 && _segments.Remove(segment);
    }

    /// <summary>Re-inserts a segment removed earlier (e.g. by undo), preserving its identity and position.</summary>
    public void AddSegment(TrackSegment segment, int index)
    {
        _segments.Insert(Math.Clamp(index, 0, _segments.Count), segment);
    }

    /// <summary>
    ///     Deep copy for track duplication: fresh segments/notes/automations, so editing the
    ///     copy can never reach the source. Placements aren't copied - a duplicated pattern
    ///     starts unplaced, like any newly added track.
    /// </summary>
    internal virtual ProjectTrack Duplicate(int id, string name)
    {
        var copy = new ProjectTrack(Timing, id) { Name = name, Transpose = Transpose, ColorIndex = ColorIndex };
        copy._segments.Clear();
        foreach (var segment in _segments)
            copy._segments.Add(segment.Duplicate());
        foreach (var automation in _trackAutomations)
            copy._trackAutomations.Add(new TrackAutomation
            {
                Keyframes = automation.Keyframes.Clone(),
                Sounds = automation.Sounds?.ToList()
            });
        return copy;
    }

    /// <summary>
    ///     Whether anything in this track still plays the instrument - what
    ///     <see cref="ThirtyDollarProject.RemoveInstrument" /> refuses on. Virtual because a
    ///     <see cref="FaithfulTrack" /> holds its notes in items, not segments.
    /// </summary>
    internal virtual bool ReferencesInstrument(Instrument instrument)
    {
        return _segments.Any(segment => segment.Notes.Any(note => note.Instrument == instrument));
    }

    public TrackAutomation AddTrackAutomation(AudioKeyframeManager keyframes, List<string>? sounds = null)
    {
        var automation = new TrackAutomation { Keyframes = keyframes, Sounds = sounds };
        _trackAutomations.Add(automation);
        return automation;
    }

    public void RemoveTrackAutomation(TrackAutomation automation)
    {
        _trackAutomations.Remove(automation);
    }

    /// <summary>
    ///     Converts only this track to a TDW sequence. Used for editor playback,
    ///     where each track gets its own AudioMixer channel.
    /// </summary>
    public virtual Sequence ToSequence(SequenceStyle? style = null, bool autoResume = true)
    {
        return SequenceBuilder.Build(TempoRegions(), [.. Flatten(autoResume)], style, BarTimes(style));
    }

    /// <summary>
    ///     This track's events, with the long notes repaired: a cut is by sound name, so one
    ///     note's retrigger guard silences every other note playing the same sounds. The cuts
    ///     have to be known before the notes expand, so the timeline is flattened once to
    ///     harvest them and once more to use them - see docs/handover/editor-auto-resume-plan.md.
    ///     A single track sees only its own cuts; the project's own build merges every
    ///     placement's first, so nothing an export hears is missing from the list there.
    /// </summary>
    // ponytail: two full passes. A note flattens in microseconds next to encoding, and the
    // playback loop already re-expands the project on every edit - measure before caching.
    private IEnumerable<(double Minutes, BaseEvent Event)> Flatten(bool autoResume)
    {
        var timed = TimedNotes();
        if (!autoResume) return timed;

        var cuts = SequenceBuilder.CutPoints(timed);
        return cuts.Exists(cut => cut.Generated) ? TimedNotes(cuts: cuts) : timed;
    }

    /// <summary>
    ///     Every cut this track puts on its own timeline, in time order - what the note
    ///     editor needs to show which of a long note's instances were repaired. The project's
    ///     own build harvests the merged list instead, so a resume caused by another track is
    ///     heard but not drawn here; the note editor shows one track at a time.
    /// </summary>
    public IReadOnlyList<CutPoint> CutPoints()
    {
        return SequenceBuilder.CutPoints(TimedNotes());
    }

    /// <summary>
    ///     Total pattern length in minutes - the clip width on the arrangement grid.
    /// </summary>
    public virtual double DurationMinutes()
    {
        return _segments.Sum(segment => segment.DurationMinutes(Timing.BPM));
    }

    /// <summary>
    ///     Continuous grid-step position at the given time since the track's start, in the
    ///     note editor's coordinate space where segments pack back to back by step count
    ///     rather than real time. Negative before the track starts (proportional, from the
    ///     first segment's step rate); past the last segment's total step count once the
    ///     track has finished. Used to place the playback playhead in the note editor.
    /// </summary>
    public double StepPositionAt(double minutes)
    {
        var elapsed = 0d;
        var steps = 0d;
        foreach (var segment in _segments)
        {
            var duration = segment.DurationMinutes(Timing.BPM);
            if (duration <= 0) continue;
            if (minutes < elapsed + duration)
                return steps + (minutes - elapsed) / segment.StepMinutes(Timing.BPM);

            elapsed += duration;
            steps += segment.StepCount;
        }

        return steps;
    }

    /// <summary>
    ///     Inverse of <see cref="StepPositionAt" />: the elapsed time at a given continuous
    ///     grid-step position. Used to convert a note editor ruler click back into a time.
    /// </summary>
    public double MinutesAtStepPosition(double steps)
    {
        var elapsed = 0d;
        var stepsAccum = 0d;
        foreach (var segment in _segments)
        {
            if (segment.StepCount <= 0) continue;
            if (steps < stepsAccum + segment.StepCount)
                return elapsed + (steps - stepsAccum) * segment.StepMinutes(Timing.BPM);

            elapsed += segment.DurationMinutes(Timing.BPM);
            stepsAccum += segment.StepCount;
        }

        return elapsed;
    }

    /// <summary>
    ///     Maps a track-absolute step (summed across preceding segments' <see cref="TrackSegment.StepCount" />)
    ///     back to (segment, local step); null past the track's total step count. Used by
    ///     clipboard paste to remap notes copied from a track with a different segment layout.
    /// </summary>
    public (TrackSegment Segment, int LocalStep)? SegmentAtGlobalStep(int globalStep)
    {
        var offset = 0;
        foreach (var segment in _segments)
        {
            if (globalStep < offset + segment.StepCount) return (segment, globalStep - offset);
            offset += segment.StepCount;
        }

        return null;
    }

    /// <summary>
    ///     Inverse of <see cref="SegmentAtGlobalStep" />: the track-absolute step of a
    ///     local step in a known segment of this track.
    /// </summary>
    public int GlobalStepOf(TrackSegment segment, int localStep)
    {
        var offset = 0;
        foreach (var s in _segments)
        {
            if (s == segment) return offset + localStep;
            offset += s.StepCount;
        }

        return localStep;
    }

    /// <summary>Convenience overload: the track-absolute step of a note in a known segment.</summary>
    public int GlobalStepOf(TrackSegment segment, Note note)
    {
        return GlobalStepOf(segment, note.Step);
    }

    /// <summary>
    ///     The absolute time of every bar line of this track, counted across segments.
    ///     Null when the style doesn't ask for bar dividers.
    /// </summary>
    internal virtual double[]? BarTimes(SequenceStyle? style)
    {
        if (style?.DividerEveryBars is not { } every || every < 1) return null;

        var times = new List<double>();
        var offset = 0d;
        foreach (var segment in _segments)
        {
            var bar_minutes = segment.Numerator * segment.StepsPerBeat * segment.StepMinutes(Timing.BPM);
            if (bar_minutes <= 0) continue; // zero-length placeholder segments have no bar lines
            for (var b = 0; b < segment.Bars; b++)
            {
                offset += bar_minutes;
                times.Add(offset);
            }
        }

        return [.. times];
    }

    /// <summary>
    ///     Every sound event of this track (notes and their generated automation, flattened
    ///     to instrument sounds) with its absolute time. Segments inherit the track's BPM;
    ///     their own time signature and resolution set the local step length.
    ///     <paramref name="cuts" /> is the timeline's cuts, for auto-resume. Exactly one
    ///     automation per note reads them - its own, or else the first track automation that
    ///     applies to it - since every automation on a note expands against it in parallel, and
    ///     two reading the cuts would repair the same cut twice.
    ///     <paramref name="window" /> is the part of it a trimmed clip plays; null is all of it.
    ///     A note held over either edge sounds for the stretch of it that is inside.
    /// </summary>
    internal virtual IEnumerable<(double Minutes, BaseEvent Event)> TimedNotes(double startMinutes = 0,
        float projectTranspose = 0, IReadOnlyList<CutPoint>? cuts = null, ClipWindow? window = null)
    {
        var transpose = Transpose ?? projectTranspose;
        var clip = window ?? ClipWindow.Whole;
        if (double.IsFinite(clip.Start))
            cuts = clip.Cuts(cuts, _segments.SelectMany(segment => segment.Notes)
                .SelectMany(note => note.Instrument.SoundNames).ToHashSet());

        var offset = startMinutes;
        foreach (var segment in _segments)
        {
            var step_minutes = segment.StepMinutes(Timing.BPM);
            foreach (var note in segment.Notes)
            {
                var minutes = offset + note.Step * step_minutes;
                if (clip.IsPast(minutes)) continue;

                var transposed = transpose == 0
                    ? note
                    : new Note
                    {
                        Step = note.Step,
                        Instrument = note.Instrument,
                        Value = note.Value + transpose,
                        Volume = note.Volume,
                        Pan = note.Pan,
                        Offset = note.Offset,
                        Automation = note.Automation,
                        IsCut = note.IsCut
                    };

                if (clip.Contains(minutes))
                    foreach (var ev in transposed.ToEvents())
                        yield return (minutes, ev);

                if (note.IsCut) continue; // a cut has no value/sound for automation to expand against

                var resume_cuts = cuts;
                if (transposed.Automation is not null)
                {
                    foreach (var generated in clip.Trim(
                                 transposed.Automation.Expand(transposed, minutes, step_minutes, cuts)))
                        yield return generated;
                    resume_cuts = null;
                }

                foreach (var automation in _trackAutomations)
                {
                    if (automation.Sounds is { } sounds &&
                        !note.Instrument.Sounds.Any(sound => sounds.Contains(sound.Sound))) continue;
                    foreach (var generated in clip.Trim(
                                 automation.Keyframes.Expand(transposed, minutes, step_minutes, resume_cuts)))
                        yield return generated;
                    resume_cuts = null;
                }
            }

            offset += segment.DurationMinutes(Timing.BPM);
        }
    }

    /// <summary>
    ///     The track's timeline as tempo regions: consecutive segments with equal grid
    ///     rates merged into one. "!speed" changes exactly at region boundaries.
    /// </summary>
    internal virtual List<TempoRegion> TempoRegions(double startMinutes = 0)
    {
        var regions = new List<TempoRegion>();
        var offset = startMinutes;
        foreach (var segment in _segments)
        {
            var duration = segment.DurationMinutes(Timing.BPM);
            if (duration > 0)
            {
                var rate = 1d / segment.StepMinutes(Timing.BPM);
                if (regions.Count > 0 && SequenceBuilder.SameSpeed(regions[^1].Speed, rate))
                    regions[^1] = regions[^1] with { DurationMinutes = regions[^1].DurationMinutes + duration };
                else
                    regions.Add(new TempoRegion(offset, duration, rate, segment.BPM ?? Timing.BPM));
            }

            offset += duration;
        }

        if (regions.Count == 0) // only zero-length segments: no timeline, just a grid rate
            regions.Add(new TempoRegion(startMinutes, 0, 1d / _segments[0].StepMinutes(Timing.BPM),
                _segments[0].BPM ?? Timing.BPM));

        return regions;
    }
}