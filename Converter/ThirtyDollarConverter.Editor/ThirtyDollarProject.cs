using System.Text.RegularExpressions;
using ThirtyDollarConverter.Parser;
using ThirtyDollarConverter.Parser.Custom_Events;

namespace ThirtyDollarConverter.Editor;

public class ThirtyDollarProject
{
    private readonly List<Instrument> _instruments = [];
    private readonly List<TrackPlacement> _placements = [];
    private readonly List<ProjectTrack> _projectTracks = [];
    private int _instrumentIds;
    private int _tracks;

    public ProjectInfo Info { get; set; } = new()
    {
        Name = "Untitled Project"
    };

    public TimingInfo RootTiming { get; set; } = new();

    /// <summary>
    ///     Project-wide pitch shift in semitones. Falls back for any track whose own
    ///     <see cref="ProjectTrack.Transpose" /> is null.
    /// </summary>
    public float Transpose { get; set; }

    /// <summary>
    ///     Put a long note back when another note's automation cuts it. TDW cuts by sound
    ///     name, so one note's retrigger guard silences every other note playing the same
    ///     sounds; with this on, the sounds it silenced are re-placed at that instant, and
    ///     where the automation's auto offset asks for it they continue instead of restarting.
    ///     Off leaves the timeline exactly as the notes' own automations wrote it. A cut the
    ///     user placed is never repaired either way. See docs/handover/editor-auto-resume-plan.md.
    /// </summary>
    public bool AutoResume { get; set; } = true;

    public IReadOnlyList<ProjectTrack> Tracks => _projectTracks;
    public IReadOnlyList<Instrument> Instruments => _instruments;

    /// <summary>
    ///     The arrangement: clips of patterns on channels. Only placed patterns sound -
    ///     a track without placements is silent, FL-style.
    /// </summary>
    public IReadOnlyList<TrackPlacement> Placements => _placements;

    /// <summary>The name <see cref="NewTrack" /> would give the next track.</summary>
    public string NextTrackName => ProjectTrack.DefaultName(_tracks + 1);

    public ProjectTrack NewTrack(TrackKind kind = TrackKind.PianoRoll)
    {
        var track = NewTrack(kind, RootTiming, ++_tracks);
        _projectTracks.Add(track);
        return track;
    }

    /// <summary>
    ///     Reconstructs a track from a saved project, keeping the id counter ahead
    ///     of loaded ids. Null timing means the track follows the root timing.
    /// </summary>
    internal ProjectTrack AddTrack(int id, TimingInfo? timing, TrackKind kind = TrackKind.PianoRoll)
    {
        var track = NewTrack(kind, timing ?? RootTiming, id);
        _projectTracks.Add(track);
        _tracks = Math.Max(_tracks, id);
        return track;
    }

    private static ProjectTrack NewTrack(TrackKind kind, TimingInfo timing, int id)
    {
        return kind switch
        {
            TrackKind.Faithful => new FaithfulTrack(timing, id),
            TrackKind.Wave => new WaveTrack(timing, id),
            _ => new ProjectTrack(timing, id)
        };
    }

    /// <summary>
    ///     The name a copy of <paramref name="name" /> gets: "Drums copy", then "Drums copy 2" and
    ///     up past whatever <paramref name="taken" /> holds. Copying a copy counts on from its
    ///     original rather than stacking ("Drums copy copy").
    /// </summary>
    public static string CopyName(string name, IEnumerable<string> taken)
    {
        var original = Regex.Replace(name, @" copy( \d+)?$", "");
        var used = taken.ToHashSet(StringComparer.Ordinal);
        var copy = $"{original} copy";
        for (var n = 2; used.Contains(copy); n++) copy = $"{original} copy {n}";
        return copy;
    }

    /// <summary>Duplicates a track under a fresh id, with all its segments/notes/automations deep-copied.</summary>
    public ProjectTrack DuplicateTrack(ProjectTrack track, string name)
    {
        var copy = track.Duplicate(++_tracks, name);
        _projectTracks.Add(copy);
        return copy;
    }

    public bool RemoveTrack(ProjectTrack track)
    {
        if (!_projectTracks.Remove(track)) return false;
        _placements.RemoveAll(placement => placement.Track == track);
        return true;
    }

    /// <summary>Re-inserts a track removed earlier (e.g. by undo), preserving its identity and position.</summary>
    public void AddTrack(ProjectTrack track, int index)
    {
        _projectTracks.Insert(Math.Clamp(index, 0, _projectTracks.Count), track);
    }

    /// <summary>
    ///     Reorders the track list. The list order is the saved order (see
    ///     <see cref="ProjectFile" />), so a reorder survives save/load; placements are
    ///     untouched. Ignores anything that isn't a permutation of the current tracks.
    /// </summary>
    public void SetTrackOrder(IReadOnlyList<ProjectTrack> order)
    {
        if (order.Count != _projectTracks.Count || !order.All(_projectTracks.Contains)) return;
        _projectTracks.Clear();
        _projectTracks.AddRange(order);
    }

    public Instrument NewInstrument(string name)
    {
        var instrument = new Instrument { Id = ++_instrumentIds, Name = name };
        _instruments.Add(instrument);
        return instrument;
    }

    /// <summary>
    ///     Reconstructs an instrument from a saved project, keeping the id counter ahead
    ///     of loaded ids.
    /// </summary>
    internal Instrument AddInstrument(int id, string name)
    {
        var instrument = new Instrument { Id = id, Name = name };
        _instruments.Add(instrument);
        _instrumentIds = Math.Max(_instrumentIds, id);
        return instrument;
    }

    /// <summary>Refuses while any note still references the instrument.</summary>
    public bool RemoveInstrument(Instrument instrument)
    {
        var referenced = _projectTracks.Any(track => track.ReferencesInstrument(instrument));
        return !referenced && _instruments.Remove(instrument);
    }

    /// <summary>Re-inserts an instrument removed earlier (e.g. by undo), preserving its identity and position.</summary>
    public void AddInstrument(Instrument instrument, int index)
    {
        _instruments.Insert(Math.Clamp(index, 0, _instruments.Count), instrument);
    }

    /// <summary>
    ///     Migration helper: the single-sound instrument named after <paramref name="sound" />,
    ///     creating and registering one if none exists yet. Dedups pre-instrument files where
    ///     every note held a bare sound name, so repeated uses of one sound share an instrument.
    /// </summary>
    internal Instrument GetOrCreateInstrument(string sound)
    {
        var existing =
            _instruments.FirstOrDefault(instrument => instrument.Sounds is [{ Sound: var only }] && only == sound);
        if (existing is not null) return existing;

        var instrument = NewInstrument(sound);
        instrument.AddSound(sound);
        return instrument;
    }

    /// <param name="track">The pattern the clip plays; it has to be one of this project's.</param>
    /// <param name="channel">Its arrangement lane.</param>
    /// <param name="startQuarterNotes">Where it starts on the timeline.</param>
    /// <param name="patternStart">As <see cref="TrackPlacement.PatternStart" />.</param>
    /// <param name="patternEnd">As <see cref="TrackPlacement.PatternEnd" />.</param>
    public TrackPlacement Place(ProjectTrack track, int channel, double startQuarterNotes, double patternStart = 0,
        double? patternEnd = null)
    {
        if (!_projectTracks.Contains(track))
            throw new ArgumentException("The track does not belong to this project.", nameof(track));

        var placement = new TrackPlacement(track, channel, startQuarterNotes)
        {
            PatternStart = patternStart,
            PatternEnd = patternEnd
        };
        _placements.Add(placement);
        return placement;
    }

    public bool RemovePlacement(TrackPlacement placement)
    {
        return _placements.Remove(placement);
    }

    /// <summary>Re-adds a placement removed earlier (e.g. by undo), preserving its identity.</summary>
    public void AddPlacement(TrackPlacement placement)
    {
        _placements.Add(placement);
    }

    /// <summary>Where a clip starts in absolute time: quarter notes at the root BPM.</summary>
    internal double StartMinutes(TrackPlacement placement)
    {
        return placement.StartQuarterNotes / RootTiming.BPM;
    }

    /// <summary>Where a clip ends in absolute time - at its cut, or with its pattern.</summary>
    private double EndMinutes(TrackPlacement placement)
    {
        return StartMinutes(placement) + placement.LengthQuarterNotes(RootTiming.BPM) / RootTiming.BPM;
    }

    /// <summary>
    ///     Where a clip's pattern would start if none of it were cut off the front. Negative for
    ///     one trimmed by more than it sits into the timeline.
    /// </summary>
    private double OriginMinutes(TrackPlacement placement)
    {
        return (placement.StartQuarterNotes - placement.PatternStart) / RootTiming.BPM;
    }

    private ClipWindow WindowOf(TrackPlacement placement)
    {
        return new ClipWindow(
            placement.PatternStart > 0 ? StartMinutes(placement) : double.NegativeInfinity,
            placement.PatternEnd is { } end
                ? OriginMinutes(placement) + end / RootTiming.BPM
                : double.PositiveInfinity);
    }

    private IEnumerable<(double Minutes, BaseEvent Event)> TimedNotes(TrackPlacement placement,
        IReadOnlyList<CutPoint>? cuts = null)
    {
        return placement.Track.TimedNotes(OriginMinutes(placement), Transpose, cuts, WindowOf(placement));
    }

    private List<TempoRegion> TempoRegions(TrackPlacement placement)
    {
        var regions = placement.Track.TempoRegions(OriginMinutes(placement));
        if (!placement.IsTrimmed) return regions;

        var window = WindowOf(placement);
        return
        [
            .. regions.Select(region =>
            {
                var start = Math.Max(region.StartMinutes, window.Start);
                return region with
                {
                    StartMinutes = start, DurationMinutes = Math.Min(region.EndMinutes, window.End) - start
                };
            }).Where(region => region.DurationMinutes > 0)
        ];
    }

    /// <summary>
    ///     Merges all tracks into a single TDW sequence for export, by absolute note time.
    ///     The timeline splits into tempo regions wherever any track changes grid rate and
    ///     each region exports at its own "!speed", so tempo changes never turn into stop
    ///     arithmetic. Timing is identical to per-track playback by construction.
    ///     Bar-based styling follows the root timing's bar grid.
    /// </summary>
    public Sequence ToSequence(SequenceStyle? style = null)
    {
        return BuildSequence(_placements, style);
    }

    /// <summary>
    ///     The merged sequence restricted to placements on audible channels - editor
    ///     playback's render unit. A muted channel's cuts still apply, via the same
    ///     cross-channel injection <see cref="BuildSequence" /> uses for
    ///     <see cref="ChannelSequence" />.
    /// </summary>
    public Sequence ToSequence(Func<int, bool> isChannelAudible, SequenceStyle? style = null)
    {
        return BuildSequence([.. _placements.Where(p => isChannelAudible(p.Channel))], style, WavePadMinutes());
    }

    /// <summary>
    ///     The sequence of a single arrangement channel - the unit of editor playback,
    ///     where every lane renders separately and the enabled lanes are mixed. Anchored
    ///     on the same timeline origin as <see cref="ToSequence" /> so the per-channel
    ///     renders stay sample-aligned with each other and with the merged export.
    /// </summary>
    public Sequence ChannelSequence(int channel, SequenceStyle? style = null)
    {
        return BuildSequence([.. _placements.Where(p => p.Channel == channel)], style, WavePadMinutes());
    }

    /// <summary>
    ///     Where the last wave reference clip ends; 0 when there are none. Playback runs the
    ///     timeline out to here (see <see cref="SequenceBuilder.Build" />'s pad), because a
    ///     reference is heard through its own buffer while the transport's clock is the
    ///     rendered one - a project holding nothing but a reference would otherwise render to
    ///     nothing and never start. Counted over every placement, audible or not, so muting or
    ///     soloing a channel can't change how long the song is.
    /// </summary>
    // ponytail: a project holding only a reference renders a silent buffer as long as the
    // file - the same allocation any song of that length makes. Render the clock separately
    // if that ever costs more than the transport is worth.
    private double WavePadMinutes()
    {
        return _placements
            .Where(placement => placement.Track is WaveTrack)
            .Select(EndMinutes)
            .DefaultIfEmpty(0)
            .Max();
    }

    private Sequence BuildSequence(List<TrackPlacement> placements, SequenceStyle? style, double padToMinutes = 0)
    {
        var timed = Flatten(placements, null);

        // The cuts have to be known before the notes expand, so the timeline is flattened
        // once to harvest them and once more to repair the notes they silenced. Harvesting
        // after the injection below is what keeps an isolated channel's resumes the same as
        // the export's: both see every cut in the project.
        if (AutoResume)
        {
            var cuts = SequenceBuilder.CutPoints(timed.Select(t => (t.Minutes, t.Event)));
            if (cuts.Exists(cut => cut.Generated)) timed = Flatten(placements, cuts);
        }

        var regions = MergedRegions(placements);
        // A faithful clip nothing else sounds beside is handed to the site as written. In time
        // order, so a clip right after a verbatim one isn't put off by the actions that one
        // ends on - those go out inside its own block. Something a hair before the start is
        // simultaneous with it; something a hair before the end lands in the next region.
        var verbatim = new HashSet<TrackPlacement>();
        var taken_until = double.NegativeInfinity;
        foreach (var placement in placements.OrderBy(StartMinutes))
        {
            // A trimmed clip is not the sequence as written, so it goes out unrolled.
            if (placement.IsTrimmed || placement.Track is not FaithfulTrack faithful ||
                faithful.Verbatim(Transpose) is not { } block)
                continue;

            var start = StartMinutes(placement);
            var end = start + block.DurationMinutes;
            if (start < taken_until - 1e-9 ||
                timed.Exists(t => t.Placement != placement && !verbatim.Contains(t.Placement) &&
                                  t.Minutes >= start - 1e-9 && t.Minutes < end - 1e-12))
                continue;

            verbatim.Add(placement);
            taken_until = end;
            regions = Splice(regions, new TempoRegion(start, block.DurationMinutes, block.EndSpeed, Block: block));
        }

        timed.RemoveAll(t => verbatim.Contains(t.Placement));
        return SequenceBuilder.Build(regions, [.. timed.Select(t => (t.Minutes, t.Event))], style,
            BarTimes(placements, style), padToMinutes, Transpose);
    }

    /// <summary>
    ///     Puts a block's region in place of whatever the timeline held over its span, cutting
    ///     the regions it overlaps back to its edges.
    /// </summary>
    private static List<TempoRegion> Splice(List<TempoRegion> regions, TempoRegion block)
    {
        var spliced = new List<TempoRegion> { block };
        foreach (var region in regions)
        {
            if (region.StartMinutes < block.StartMinutes - 1e-10)
                spliced.Add(region with
                {
                    DurationMinutes = Math.Min(region.EndMinutes, block.StartMinutes) - region.StartMinutes
                });

            if (region.EndMinutes > block.EndMinutes + 1e-10)
            {
                var from = Math.Max(region.StartMinutes, block.EndMinutes);
                spliced.Add(region with { StartMinutes = from, DurationMinutes = region.EndMinutes - from });
            }
        }

        return [.. spliced.OrderBy(region => region.StartMinutes)];
    }

    // ponytail: two full passes over the notes per build. Flattening is microseconds next to
    // encoding - measure before caching the cut list against an edit counter.
    private List<(double Minutes, BaseEvent Event, TrackPlacement Placement)> Flatten(
        List<TrackPlacement> placements, IReadOnlyList<CutPoint>? cuts)
    {
        var timed = placements
            .SelectMany(placement => TimedNotes(placement, cuts)
                .Select(t => (t.Minutes, t.Event, placement)))
            .ToList();

        // Cross-channel cut parity: real (merged) playback has a cut silence everything
        // currently playing project-wide, but editor playback renders each channel in
        // isolation. Inject every OTHER placement's cuts (harmless no-op when building
        // the full merged export, where there is no "outside") so an isolated channel's
        // preview matches the export instead of missing cuts from other channels' tracks.
        // Their own resumes belong to their own channel and place no cuts, so this pass
        // never needs the list.
        foreach (var placement in _placements.Except(placements))
            timed.AddRange(TimedNotes(placement)
                .Where(t => t.Event is IndividualCutEvent)
                .Select(t => (t.Minutes, t.Event, placement)));

        return timed;
    }

    /// <summary>
    ///     Project-wide bar lines for the merged sequence: the arrangement grid runs on the
    ///     root timing, so bars tile the whole exported timeline from its origin rather than
    ///     stopping at the end of any one clip.
    /// </summary>
    private List<double>? BarTimes(List<TrackPlacement> placements, SequenceStyle? style)
    {
        if (style?.DividerEveryBars is not { } every || every < 1 || placements.Count == 0) return null;

        var bar = RootTiming.Numerator * (4d / RootTiming.Denominator) / RootTiming.BPM;
        if (bar <= 0 || double.IsNaN(bar)) return null;

        var end = placements.Max(EndMinutes);
        var times = new List<double>();
        for (var i = 1; i * bar <= end + 1e-12; i++) times.Add(i * bar);
        return times;
    }

    /// <summary>
    ///     Splits the timeline at every track's region boundaries. Concurrent differing
    ///     rates merge onto the smallest common grid up to
    ///     <see cref="SequenceBuilder.MaxSpeedMultiplier" /> x the fastest one; past that
    ///     the fastest grid wins and the other tracks ride exact fractional stops.
    /// </summary>
    private List<TempoRegion> MergedRegions(List<TrackPlacement> placements)
    {
        var tracks = placements
            .Select(TempoRegions)
            .ToList();

        var bounds = tracks.SelectMany(regions => regions)
            .SelectMany(region => (double[])[region.StartMinutes, region.EndMinutes])
            .Order().ToArray();

        var merged = new List<TempoRegion>();
        var cursors = new int[tracks.Count];
        var rates = new List<double>();
        var bpms = new List<double>();
        for (var i = 0; i + 1 < bounds.Length; i++)
        {
            var (start, end) = (bounds[i], bounds[i + 1]);
            if (end - start < 1e-10) continue;

            var mid = (start + end) / 2;
            rates.Clear();
            bpms.Clear();
            for (var t = 0; t < tracks.Count; t++)
            {
                var regions = tracks[t];
                while (cursors[t] < regions.Count && regions[cursors[t]].EndMinutes <= mid) cursors[t]++;
                if (cursors[t] >= regions.Count || regions[cursors[t]].StartMinutes > mid) continue;

                var rate = regions[cursors[t]].Speed;
                if (!rates.Any(r => SequenceBuilder.SameSpeed(r, rate))) rates.Add(rate);

                var tempo = regions[cursors[t]].Bpm;
                if (!bpms.Any(b => SequenceBuilder.SameSpeed(b, tempo))) bpms.Add(tempo);
            }

            if (rates.Count == 0)
            {
                // Silence between placements is real time: extend the previous region
                // so the timeline stays continuous (Build emits its gap as a stop tail).
                // Silence before the first placement is dropped, like trailing silence.
                if (merged.Count > 0)
                    merged[^1] = merged[^1] with { DurationMinutes = end - merged[^1].StartMinutes };
                continue;
            }

            var speed = CommonSpeed(rates);
            // The "!speed@bpm|!speed@n@x" split only means anything while the tracks playing
            // together agree on a tempo; when they don't, the merged rate is stated outright.
            var bpm = bpms.Count == 1 ? bpms[0] : 0;
            if (merged.Count > 0 && SequenceBuilder.SameSpeed(merged[^1].Speed, speed) &&
                merged[^1].EndMinutes >= start - 1e-10)
                merged[^1] = merged[^1] with { DurationMinutes = end - merged[^1].StartMinutes };
            else
                merged.Add(new TempoRegion(start, end - start, speed, bpm));
        }

        if (merged.Count == 0)
            // First track with regions, not the first track: a wave track has none at all,
            // and placed first it would otherwise index into an empty list.
            merged.Add(tracks.FirstOrDefault(regions => regions.Count > 0) is { } first
                ? first[0] with { StartMinutes = 0, DurationMinutes = 0 }
                : new TempoRegion(0, 0, RootTiming.BPM, RootTiming.BPM));

        return merged;
    }

    private static double CommonSpeed(List<double> rates)
    {
        var fastest = rates.Max();
        for (var k = 1; k <= SequenceBuilder.MaxSpeedMultiplier; k++)
        {
            var candidate = k * fastest;
            var exact = rates.All(rate =>
            {
                var multiple = candidate / rate;
                return Math.Abs(multiple - Math.Round(multiple)) < 1e-7;
            });

            if (exact) return candidate;
        }

        return fastest;
    }
}