using ThirtyDollarConverter.Objects;
using ThirtyDollarConverter.Parser;
using ThirtyDollarConverter.Parser.Custom_Events;

namespace ThirtyDollarConverter.Editor.Tests;

/// <summary>
///     A clip that plays part of its pattern: <see cref="TrackPlacement.PatternStart" /> cuts
///     the front off, <see cref="TrackPlacement.PatternEnd" /> the back. Times go through the
///     real <see cref="PlacementCalculator" />, so they are the encoder's.
/// </summary>
public class TrimmedClipTests
{
    private const uint SampleRate = 48000;

    /// <summary>One 4/4 bar of quarter-note steps at 60 BPM: a step, a quarter and a second are the same length.</summary>
    private static (ThirtyDollarProject Project, ProjectTrack Track) OneBar()
    {
        var project = new ThirtyDollarProject { RootTiming = { BPM = 60 } };
        var track = project.NewTrack();
        track.Segments[0].StepsPerBeat = 1;
        return (project, track);
    }

    private static Note Add(ProjectTrack track, int step, string sound, AudioKeyframeManager? held = null)
    {
        var note = new Note { Step = step, Instrument = Instrument.Single(sound), Automation = held };
        track.Segments[0].Notes.Add(note);
        return note;
    }

    /// <summary>When each sound and cut plays, in seconds of arrangement time.</summary>
    private static List<(string Sound, double Seconds)> Times(Sequence sequence)
    {
        return
        [
            .. new PlacementCalculator(new EncoderSettings { SampleRate = SampleRate }).CalculateOne(sequence)
                .Where(placement => placement.Event is IndividualCutEvent ||
                                    (placement.Audible && !placement.Event.SoundEvent!.StartsWith('!')))
                // The calculator starts one 300 BPM beat in.
                .Select(placement => (placement.Event is IndividualCutEvent ? "cut" : placement.Event.SoundEvent!,
                    Math.Round(placement.Index / (double)SampleRate - 0.2, 3)))
        ];
    }

    [Fact]
    public void ATrimmedClip_PlaysOnlyWhatIsInside_WhereItAlwaysWas()
    {
        var (project, track) = OneBar();
        foreach (var (step, sound) in new[] { (0, "a"), (1, "b"), (2, "c"), (3, "d") }) Add(track, step, sound);
        // One beat off the front and one off the back, the clip's start moved along with the cut.
        project.Place(track, 0, 5, 1, 3);

        Assert.Equal([("b", 5), ("c", 6)], Times(project.ToSequence()));
        Assert.Equal(2, project.Placements[0].LengthQuarterNotes(60));
    }

    [Fact]
    public void AClipTrimmedByMoreThanItsPosition_StillStartsWhereItSits()
    {
        var (project, track) = OneBar();
        Add(track, 0, "a");
        Add(track, 3, "d");
        project.Place(track, 0, 0, 2);

        Assert.Equal([("d", 1)], Times(project.ToSequence()));
    }

    [Fact]
    public void TwoHalvesSideBySide_SoundLikeTheWholeClip()
    {
        var (whole, _) = Pattern();
        whole.Place(whole.Tracks[0], 0, 0);
        var (halves, _) = Pattern();
        halves.Place(halves.Tracks[0], 0, 0, 0, 2);
        halves.Place(halves.Tracks[0], 1, 2, 2);

        Assert.Equal(Times(whole.ToSequence()), Times(halves.ToSequence()));
        return;

        static (ThirtyDollarProject, ProjectTrack) Pattern()
        {
            var (project, track) = OneBar();
            track.Segments[0].StepsPerBeat = 4;
            foreach (var step in new[] { 0, 3, 7, 8, 10, 15 }) Add(track, step, $"s{step}");
            return (project, track);
        }
    }

    [Fact]
    public void ANoteHeldOverTheCutEnd_StopsThere()
    {
        var (project, track) = OneBar();
        Add(track, 0, "pad", new AudioKeyframeManager { End = 4 });
        // Starts after the cut, so neither it nor its own end may reach back to it.
        Add(track, 3, "late", new AudioKeyframeManager { End = 1 });
        project.Place(track, 0, 0, 0, 2);

        Assert.Equal([("pad", 0), ("cut", 2)], Times(project.ToSequence()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANoteHeldOverTheCutStart_IsPickedUpThere(bool autoResume)
    {
        var (project, track) = OneBar();
        project.AutoResume = autoResume;
        Add(track, 0, "pad",
            new AudioKeyframeManager { Template = new AudioKeyframe { AutoOffset = true }, End = 4 });
        Add(track, 0, "hit"); // over long before the cut: nothing of it is left to play
        project.Place(track, 0, 1, 1);

        var sequence = project.ToSequence();
        Assert.Equal([("pad", 1), ("cut", 4)], Times(sequence));
        // A second of it had gone by, and auto offset asks for the sample to carry on from there.
        var pad = Assert.Single(sequence.Events.OfType<ExtendedEvent>());
        Assert.Equal(1, pad.OffsetInSeconds, 6);
    }

    [Fact]
    public void ARetriggerOnTheCutStart_IsNotDoubled()
    {
        var (project, track) = OneBar();
        Add(track, 0, "pad", new AudioKeyframeManager { Gap = 1, End = 3 });
        project.Place(track, 0, 1, 1);

        Assert.Equal([("cut", 1), ("pad", 1), ("cut", 2), ("pad", 2), ("cut", 3)], Times(project.ToSequence()));
    }

    [Fact]
    public void ATrimmedFaithfulClip_PlaysItsPart()
    {
        var project = new ThirtyDollarProject { RootTiming = { BPM = 60 } };
        var track = (FaithfulTrack)project.NewTrack(TrackKind.Faithful);
        track.Items.Add(FaithfulItem.Parse("!speed@60")!);
        foreach (var sound in new[] { "a", "b", "c", "d" })
            track.Items.Add(FaithfulItem.Sound(Instrument.Single(sound)));
        project.Place(track, 0, 1, 1, 3);

        Assert.Equal([("b", 1), ("c", 2)], Times(project.ToSequence()));
    }

    [Fact]
    public void AnUntrimmedEnd_FollowsThePattern_AndACutOneStays()
    {
        var (project, track) = OneBar();
        var open = project.Place(track, 0, 0, 1);
        var cut = project.Place(track, 1, 0, 0, 3);

        track.Segments[0].Bars = 2;
        Assert.Equal(7, open.LengthQuarterNotes(60));
        Assert.Equal(3, cut.LengthQuarterNotes(60));

        // A pattern shorter than what was cut off its front leaves a clip of nothing, not a negative one.
        track.Segments[0].Bars = 1;
        track.Segments[0].Numerator = 1;
        Assert.Equal(0, open.LengthQuarterNotes(60));
        Assert.Empty(Times(project.ToSequence()));
    }

    [Fact]
    public void PatternMinutes_AreThePatternsOwn_AndNullOutsideTheClip()
    {
        var (project, track) = OneBar();
        var clip = project.Place(track, 0, 10, 1, 3);

        Assert.Null(clip.PatternMinutesAt(9.9, 60));
        Assert.Equal(1 / 60d, clip.PatternMinutesAt(10, 60)!.Value, 9);
        Assert.Equal(2.5 / 60d, clip.PatternMinutesAt(11.5, 60)!.Value, 9);
        Assert.Null(clip.PatternMinutesAt(12, 60));
    }

    [Fact]
    public void TheCuts_SurviveASave_AndAnUntrimmedClipWritesNone()
    {
        var (project, track) = OneBar();
        project.Place(track, 0, 4);
        Assert.DoesNotContain("pattern", ProjectFile.Save(project));

        project.Place(track, 1, 5, 1, 3);
        var loaded = ProjectFile.Load(ProjectFile.Save(project)).Placements;
        Assert.Equal((0, null), (loaded[0].PatternStart, loaded[0].PatternEnd));
        Assert.Equal((1, 3d), (loaded[1].PatternStart, loaded[1].PatternEnd));
    }
}
