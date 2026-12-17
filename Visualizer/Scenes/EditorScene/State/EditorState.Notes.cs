using ThirtyDollarConverter.Editor;

namespace EditorScene.State;

/// <summary>
///     The piano-roll side: a track's segments, the notes inside them, and moving or nudging
///     a whole note selection at once.
/// </summary>
public partial class EditorState
{
    /// <summary>What the running drag, or the last edit, has grown the track by.</summary>
    private TrackGrowth? _growth;

    public TrackSegment? SelectedSegment { get; private set; }

    public void SelectSegment(TrackSegment? segment)
    {
        if (SelectedSegment == segment) return;
        SelectedSegment = segment;
        OnSegmentSelectionChanged?.Invoke(segment);
    }

    public TrackSegment AddSegment(ProjectTrack track)
    {
        var segment = track.NewSegment();
        Touch();
        return segment;
    }

    /// <summary>Removes a segment; refuses on the track's last one (library invariant).</summary>
    public bool RemoveSegment(ProjectTrack track, TrackSegment segment)
    {
        var index = IndexOf(track.Segments, segment);
        if (!track.RemoveSegment(segment)) return false;
        _notes.Remove(segment.Notes);
        if (SelectedSegment == segment) SelectSegment(track.Segments[0]);

        _undoHistory.Push(
            () => track.AddSegment(segment, index),
            () => track.RemoveSegment(segment));
        Touch();
        return true;
    }

    /// <summary>
    ///     Adds a note. One reaching past the end of the opened track - by where it starts, or by
    ///     a length copied from another note - gives the track the bars to hold it, in the same
    ///     undo entry.
    /// </summary>
    public Note AddNote(TrackSegment segment, int step, Instrument instrument, double value, bool isCut = false)
    {
        // A cut note always has default Volume/Pan/Offset/Automation (see Note.IsCut) -
        // copied modifiers from a previous pick never apply to it.
        var modifiers = isCut ? null : CopiedModifiers;
        var note = new Note
        {
            Step = step,
            Instrument = instrument,
            Value = value,
            Volume = modifiers?.Volume,
            Pan = modifiers?.Pan ?? 0,
            Offset = modifiers?.Offset ?? 0,
            Automation = modifiers?.Automation?.Clone(),
            IsCut = isCut
        };
        segment.Notes.Add(note);
        var growth = OpenedTrack is { } track && track.Segments.Contains(segment)
            ? GrowToHold(track, [(segment, note)])
            : null;
        _undoHistory.Push(
            () =>
            {
                segment.Notes.Remove(note);
                growth?.Undo();
            },
            () =>
            {
                segment.Notes.Add(note);
                growth?.Redo();
            });
        Touch();
        Logger.NoteAdded(step, instrument.Name, value, isCut);
        return note;
    }

    public bool RemoveNote(TrackSegment segment, Note note)
    {
        var index = segment.Notes.IndexOf(note);
        if (index < 0) return false;

        segment.Notes.RemoveAt(index);
        _notes.Remove([note]);
        _undoHistory.PushRemove(segment.Notes, note, index);
        Touch();
        return true;
    }

    public void MoveNote(TrackSegment from, TrackSegment to, Note note, int step, double value)
    {
        if (from == to && note.Step == step && note.Value == value) return;
        var (prevSegment, prevStep, prevValue) = (from, note.Step, note.Value);

        if (from != to)
        {
            from.Notes.Remove(note);
            to.Notes.Add(note);
        }

        note.Step = step;
        note.Value = value;

        _undoHistory.PushOrMergeMove(note,
            () =>
            {
                if (to != prevSegment)
                {
                    to.Notes.Remove(note);
                    prevSegment.Notes.Add(note);
                }

                note.Step = prevStep;
                note.Value = prevValue;
            },
            () =>
            {
                if (prevSegment != to)
                {
                    prevSegment.Notes.Remove(note);
                    to.Notes.Add(note);
                }

                note.Step = step;
                note.Value = value;
            });
        Touch();
    }

    /// <summary>
    ///     Gives the track's last segment the bars to hold notes just put in the track to their
    ///     ends. Null when no segment of it has any steps.
    /// </summary>
    private static TrackGrowth? GrowToHold(ProjectTrack track,
        IReadOnlyList<(TrackSegment Segment, Note Note)> placed)
    {
        var layout = new TrackLayout(track);
        if (layout.Last is not { } last) return null;

        var growth = new TrackGrowth(last);
        growth.Reach(layout, placed.Max(pair => layout.GlobalStepOf(pair.Segment, pair.Note.Step) +
                                                pair.Note.LengthSteps(pair.Segment.StepMinutes(track.Timing.BPM))));
        return growth;
    }

    /// <summary>
    ///     Moves every given note to its target (segment, step, value) together, as one shared
    ///     drag gesture - dragging any note of a selection moves the whole group. Every drag
    ///     frame calls this again with the group's latest targets;
    ///     <see cref="BeginGesture" /> + <see cref="UndoHistory.PushOrMergeMove" />, keyed on
    ///     the first note in the list, collapse the run into one undo entry.
    ///     <paramref name="reach" /> is the track-absolute step the track has to hold them to:
    ///     its last segment gains bars as a drag leaves the track, and gives them back as the
    ///     same drag returns. Zero asks for no more than the gesture found.
    /// </summary>
    public void MoveSelectedNotes(ProjectTrack track,
        IReadOnlyList<(Note Note, TrackSegment Segment, int Step, double Value, float? End)> targets, double reach = 0)
    {
        if (targets.Count == 0) return;

        var layout = new TrackLayout(track);
        var before = targets
            .Select(t => (t.Note, Segment: FindSegment(layout, t.Note), t.Note.Step, t.Note.Value,
                End: t.Note.Automation?.End))
            .ToArray();
        if (_growth?.Holds(layout.Last) != true) _growth = layout.Last is { } last ? new TrackGrowth(last) : null;
        var growth = _growth;
        var changed = growth?.Reach(layout, reach) ?? false;
        for (var i = 0; i < targets.Count; i++)
        {
            var (note, segment, step, value, end) = targets[i];
            if (before[i].Segment != segment || note.Step != step || note.Value != value ||
                before[i].End != end) changed = true;
        }

        if (!changed) return;

        Apply(track, targets);

        _undoHistory.PushOrMergeMove(targets[0].Note,
            () =>
            {
                Apply(track, before);
                growth?.Undo();
            },
            () =>
            {
                Apply(track, targets);
                growth?.Redo();
            });
        Touch();
    }

    /// <summary>
    ///     One frame of an automation gesture - a keyframe marker drag. The whole automation
    ///     is snapshotted around the edit rather than each field plumbed through: a drag
    ///     touches a keyframe's value, its position and sometimes the template, and
    ///     <see cref="BeginGesture" /> + <see cref="UndoHistory.PushOrMergeMove" /> keyed on
    ///     the manager collapse the run of frames into one entry either way.
    /// </summary>
    public void EditAutomation(AudioKeyframeManager automation, Action edit)
    {
        var before = automation.Clone();
        edit();
        if (automation.ValueEquals(before)) return;

        var after = automation.Clone();
        _undoHistory.PushOrMergeMove(automation,
            () => automation.CopyFrom(before),
            () => automation.CopyFrom(after));
        Touch();
    }

    /// <summary>
    ///     An inspector edit to the automation of one or more notes: a field across all of them,
    ///     or adding/removing it. Which manager each note holds and what is in it are snapshotted
    ///     around the edit, so one undo puts every note back - restored in place, since the
    ///     inspector's rows hold the managers. Keystrokes into one field (the same
    ///     <paramref name="field" />, no gesture in between) merge into a single entry.
    /// </summary>
    public void EditNoteAutomations(IReadOnlyList<Note> notes, object field, Action edit)
    {
        var before = AutomationSnapshot(notes);
        edit();
        var after = AutomationSnapshot(notes);
        if (before.Zip(after).All(pair => pair.First.Held == pair.Second.Held &&
                                          (pair.First.State?.ValueEquals(pair.Second.State!) ?? true)))
            return;

        _undoHistory.PushOrMergeMove(field, () => PutBack(before), () => PutBack(after));
        Touch();
        return;

        static (Note Note, AudioKeyframeManager? Held, AudioKeyframeManager? State)[] AutomationSnapshot(
            IReadOnlyList<Note> notes)
        {
            return [.. notes.Select(note => (note, note.Automation, note.Automation?.Clone()))];
        }

        static void PutBack((Note Note, AudioKeyframeManager? Held, AudioKeyframeManager? State)[] snapshot)
        {
            foreach (var (note, held, state) in snapshot)
            {
                note.Automation = held;
                if (state != null) held!.CopyFrom(state);
            }
        }
    }

    /// <summary>
    ///     Arrow-key nudge of the selected notes: whole steps along the track and values
    ///     up/down, clamped the same way a drag is (<paramref name="maxValue" /> is the
    ///     view's value range) and growing the track the same way past its end. One
    ///     <see cref="BeginGesture" /> per call, so a keystroke is its own undo entry rather
    ///     than merging into the drag before it.
    /// </summary>
    public void NudgeNotes(int stepDelta, double valueDelta, double maxValue)
    {
        if (OpenedTrack is not { } track || _notes.Count == 0) return;

        var layout = new TrackLayout(track);
        var reach = 0d;
        var targets = new List<(Note Note, TrackSegment Segment, int Step, double Value, float? End)>(_notes.Count);
        foreach (var note in _notes.Items)
        {
            var segment = FindSegment(layout, note);
            var globalStep = Math.Max(0, layout.GlobalStepOf(segment, note.Step) + stepDelta);
            if (layout.SegmentAtOrPast(globalStep) is not { } mapped) continue;
            // Only a note moved further along asks for room: one that already hung over the end
            // is left hanging when it is nudged up, down or back.
            if (stepDelta > 0)
                reach = Math.Max(reach, globalStep + note.LengthSteps(segment.StepMinutes(track.Timing.BPM)));

            targets.Add((note, mapped.Segment, mapped.LocalStep,
                Math.Clamp(note.Value + valueDelta, -maxValue, maxValue), note.Automation?.End));
        }

        BeginGesture();
        MoveSelectedNotes(track, targets, reach);
    }

    /// <summary>
    ///     Places every note at its target (segment, step, value, length), first removing it
    ///     from whichever segment currently holds it - it never assumes where a note is, so
    ///     the same call serves both the undo and the redo closure. A plain move carries the
    ///     note's own length along unchanged; a border drag is the same call with a new one.
    ///     A null length is a note with no automation at all, so undoing the drag that
    ///     created one takes it back off the note.
    ///     The group leaves its segments in one sweep rather than one per note: a select-all
    ///     drag moves every note of a track that can hold thousands of segments. Unmoved notes
    ///     keep their order and the moved ones follow in target order - exactly what removing
    ///     and re-adding them one at a time left behind.
    /// </summary>
    private static void Apply(ProjectTrack track,
        IReadOnlyList<(Note Note, TrackSegment Segment, int Step, double Value, float? End)> targets)
    {
        var moving = new HashSet<Note>(targets.Count);
        foreach (var target in targets) moving.Add(target.Note);
        foreach (var segment in track.Segments) segment.Notes.RemoveAll(moving.Contains);

        foreach (var (note, segment, step, value, end) in targets)
        {
            // A note listed twice is already back in a segment by now; its later target wins.
            if (!moving.Remove(note))
                foreach (var s in track.Segments) s.Notes.Remove(note);
            segment.Notes.Add(note);
            note.Step = step;
            note.Value = value;

            if (end is not { } length) note.Automation = null;
            else (note.Automation ??= new AudioKeyframeManager()).End = length;
        }
    }

    private static TrackSegment FindSegment(TrackLayout layout, Note note)
    {
        return layout.SegmentOf(note) ??
               throw new InvalidOperationException("The note is not in any of the track's segments.");
    }

    private static int GlobalStepOf(TrackLayout layout, Note note)
    {
        return layout.SegmentOf(note) is { } segment ? layout.GlobalStepOf(segment, note.Step) : note.Step;
    }
}
