using System.Text.Json;
using System.Text.Json.Serialization;
using ThirtyDollarConverter.Parser;
using ThirtyDollarConverter.Parser.Custom_Events;

namespace ThirtyDollarConverter.Editor;

/// <summary>
///     Saves and loads projects. The DTO records below define the file layout,
///     independent of the domain classes - swap the serializer here when the
///     hand-editable custom format replaces JSON.
/// </summary>
public static class ProjectFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new InstrumentSoundDtoConverter() }
    };

    public static string Save(ThirtyDollarProject project)
    {
        return JsonSerializer.Serialize(ToDto(project), Options);
    }

    /// <summary>
    ///     Streams the file instead of building it as one string: a tau-sized project is
    ///     gigabytes of JSON, past the ~1G-character ceiling of a .NET string.
    /// </summary>
    public static void Save(ThirtyDollarProject project, Stream stream)
    {
        JsonSerializer.Serialize(stream, ToDto(project), Options);
    }

    /// <summary>
    ///     Writes the project next to <paramref name="path" /> and moves it into place, so a save
    ///     that fails part way (a full disk, say) leaves the previous file as it was.
    /// </summary>
    public static void SaveToFile(ThirtyDollarProject project, string path)
    {
        // ponytail: the move replaces a symlink and the old file's permissions instead of keeping
        // them; resolve the link and copy the mode first if projects ever need that.
        var temporary = path + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            {
                Save(project, stream);
                // On disk before the rename, or a power cut could leave the new name with no data.
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            throw;
        }
    }

    public static ThirtyDollarProject Load(string json)
    {
        return FromDto(JsonSerializer.Deserialize<ProjectDto>(json, Options));
    }

    /// <summary>Reads the file as it streams in - see <see cref="Save(ThirtyDollarProject, Stream)" />.</summary>
    public static ThirtyDollarProject Load(Stream stream)
    {
        return FromDto(JsonSerializer.Deserialize<ProjectDto>(stream, Options));
    }

    private static ProjectDto ToDto(ThirtyDollarProject project)
    {
        return new ProjectDto(
            project.Info,
            project.RootTiming,
            [
                .. project.Tracks.Select(track => new TrackDto(
                    track.Id,
                    track.Name,
                    // Shared root timing is omitted and rewired on load; JSON references would
                    // otherwise litter the file with $id/$ref noise.
                    ReferenceEquals(track.Timing, project.RootTiming) ? null : track.Timing,
                    [
                        .. track.Segments.Select(segment => new SegmentDto(
                            segment.Numerator,
                            segment.Denominator,
                            segment.BPM,
                            segment.Bars,
                            segment.StepsPerBeat,
                            [.. segment.Notes.Select(SaveNote)]
                        ))
                    ],
                    track.TrackAutomations.Count == 0
                        ? null
                        :
                        [
                            .. track.TrackAutomations.Select(automation => new TrackAutomationDto(
                                SaveAutomation(automation.Keyframes)!,
                                automation.Sounds))
                        ],
                    track.Transpose,
                    track.ColorIndex,
                    // Omitted for the default kind so piano-roll files stay byte-identical.
                    track.Kind == TrackKind.PianoRoll ? null : track.Kind,
                    track is FaithfulTrack faithful ? [.. faithful.Items.Select(SaveItem)] : null,
                    (track as WaveTrack)?.Path,
                    (track as WaveTrack)?.DurationSeconds,
                    track is WaveTrack { Volume: var volume } && volume != 100 ? volume : null
                ))
            ],
            [
                .. project.Instruments.Select(instrument => new InstrumentDto(
                    instrument.Id,
                    instrument.Name,
                    [
                        .. instrument.Sounds.Select(sound => new InstrumentSoundDto(
                            sound.Sound, sound.Value, sound.Volume == 100 ? null : sound.Volume, sound.Pan,
                            sound.Offset))
                    ],
                    Offset: instrument.Offset == 0 ? null : instrument.Offset,
                    Value: instrument.Value == 0 ? null : instrument.Value,
                    Volume: instrument.Volume == 100 ? null : instrument.Volume,
                    Pan: instrument.Pan == 0 ? null : instrument.Pan))
            ],
            [
                .. project.Placements.Select(placement => new PlacementDto(
                    placement.Track.Id,
                    placement.Channel,
                    placement.StartQuarterNotes,
                    placement.PatternStart == 0 ? null : placement.PatternStart,
                    placement.PatternEnd))
            ],
            project.Transpose == 0 ? null : project.Transpose,
            project.AutoResume ? null : false);
    }

    private static ThirtyDollarProject FromDto(ProjectDto? parsed)
    {
        var dto = parsed ?? throw new InvalidDataException("Not a Thirty Dollar project file.");

        var project = new ThirtyDollarProject
        {
            Info = dto.Info,
            RootTiming = dto.RootTiming,
            Transpose = dto.Transpose ?? 0,
            AutoResume = dto.AutoResume ?? true
        };

        var instruments_by_id = new Dictionary<int, Instrument>();
        foreach (var instrument_dto in dto.Instruments ?? [])
        {
            var instrument = project.AddInstrument(instrument_dto.Id, instrument_dto.Name);
            // A negative offset (an older editor allowed one) would start a sound before itself.
            instrument.Offset = Math.Max(0, instrument_dto.Offset ?? 0);
            instrument.Value = instrument_dto.Value ?? 0;
            // Files from before volume was a plain number wrote null for "follows the note",
            // which is what 100 does now.
            instrument.Volume = instrument_dto.Volume ?? 100;
            instrument.Pan = instrument_dto.Pan ?? 0;
            foreach (var sound_dto in instrument_dto.Sounds)
            {
                // Legacy files wrote sounds as bare names plus an adjustment map keyed by
                // name (one adjustment per sound, no duplicates); merge that in here.
                var legacy = instrument_dto.Adjustments?.GetValueOrDefault(sound_dto.Sound);
                instrument.Sounds.Add(new InstrumentSound
                {
                    Sound = sound_dto.Sound,
                    Value = legacy?.Value ?? sound_dto.Value,
                    Volume = legacy?.Volume ?? sound_dto.Volume ?? 100,
                    Pan = legacy?.Pan ?? sound_dto.Pan,
                    Offset = Math.Max(0, sound_dto.Offset)
                });
            }

            instruments_by_id[instrument.Id] = instrument;
        }

        foreach (var track_dto in dto.Tracks ?? [])
        {
            var track = project.AddTrack(track_dto.Id, track_dto.Timing, track_dto.Kind ?? TrackKind.PianoRoll);
            track.Name = track_dto.Name;
            track.Transpose = track_dto.Transpose;
            track.ColorIndex = track_dto.ColorIndex;

            var segments = track_dto.Segments ?? [];
            for (var i = 0; i < segments.Count; i++)
            {
                var segment_dto = segments[i];
                var segment = i == 0 ? track.Segments[0] : track.NewSegment();
                segment.Numerator = segment_dto.Numerator;
                segment.Denominator = segment_dto.Denominator;
                segment.BPM = segment_dto.BPM;
                segment.Bars = segment_dto.Bars;
                segment.StepsPerBeat = segment_dto.StepsPerBeat;

                foreach (var note in segment_dto.Notes ?? [])
                    segment.Notes.Add(LoadNote(note, project, instruments_by_id));
            }

            foreach (var automation_dto in track_dto.TrackAutomations ?? [])
                track.AddTrackAutomation(LoadAutomation(automation_dto.Automation)!, automation_dto.Sounds);

            if (track is WaveTrack wave)
            {
                wave.Path = track_dto.Path ?? "";
                wave.DurationSeconds = track_dto.DurationSeconds ?? 0;
                wave.Volume = track_dto.Volume ?? 100;
            }

            if (track is not FaithfulTrack faithful) continue;
            foreach (var item_dto in track_dto.Items ?? [])
                if (LoadItem(item_dto, project, instruments_by_id) is { } item)
                    faithful.Items.Add(item);
        }

        if (dto.Placements is null)
        {
            // Pre-arrangement files played every track from time 0; materialize that
            // as real placements. An explicitly empty list stays empty.
            var channel = 0;
            foreach (var track in project.Tracks) project.Place(track, channel++, 0);
        }
        else
        {
            var tracks_by_id = project.Tracks.ToDictionary(track => track.Id);
            foreach (var placement in dto.Placements)
                if (tracks_by_id.TryGetValue(placement.TrackId, out var track))
                    project.Place(track, placement.Channel, placement.Start,
                        Math.Max(0, placement.PatternStart ?? 0), placement.PatternEnd);
        }

        return project;
    }

    private static NoteDto SaveNote(Note note)
    {
        return new NoteDto(
            note.Step,
            note.Instrument.Id,
            note.Value,
            note.Volume,
            note.Pan,
            SaveAutomation(note.Automation),
            note.Offset == 0 ? null : note.Offset,
            IsCut: note.IsCut ? true : null);
    }

    private static Note LoadNote(NoteDto note, ThirtyDollarProject project, Dictionary<int, Instrument> instruments)
    {
        // Migration: pre-instrument files carried a bare sound name per note;
        // dedup those into one instrument per sound (see GetOrCreateInstrument).
        var instrument = note.InstrumentId is { } instrument_id
            ? instruments[instrument_id]
            : project.GetOrCreateInstrument(note.Sound!);

        return new Note
        {
            Step = note.Step,
            Instrument = instrument,
            Value = note.Value,
            Volume = note.Volume,
            Pan = note.Pan,
            Offset = note.Offset ?? 0,
            Automation = LoadAutomation(note.Automation),
            IsCut = note.IsCut ?? false
        };
    }

    /// <summary>
    ///     An action is stored as the TDW text it stringifies to ("!speed@2@x", "!bg@#ff0000,0.5")
    ///     and read back with the sequence parser, so ValueScale and the packed color/pulse
    ///     payloads need no serialization of their own.
    ///     A cut of several sounds is the exception: it stringifies to one "!cut@sound" per sound,
    ///     and only the first event of the text is read back, so it is written in the parser's
    ///     "!cut@a,b" form instead.
    /// </summary>
    private static FaithfulItemDto SaveItem(FaithfulItem item)
    {
        return item.Action switch
        {
            IndividualCutEvent { CutSounds.Count: > 1 } cut =>
                new FaithfulItemDto(Action: $"!cut@{string.Join(',', cut.CutSounds)}"),
            { } action => new FaithfulItemDto(Action: action.Stringify()),
            _ => new FaithfulItemDto(SaveNote(item.Note!))
        };
    }

    private static FaithfulItem? LoadItem(FaithfulItemDto dto, ThirtyDollarProject project,
        Dictionary<int, Instrument> instruments)
    {
        if (dto.Note is { } note) return new FaithfulItem { Note = LoadNote(note, project, instruments) };
        return dto.Action is null ? null : FaithfulItem.Parse(dto.Action);
    }

    private static AutomationDto? SaveAutomation(AudioKeyframeManager? manager)
    {
        if (manager is null) return null;

        // Only the keyframes that differ from the template or sit off the derived grid are
        // written, by index: a 256-keyframe note with one edited keyframe is a few lines.
        List<KeyframeDto>? overrides = null;
        for (var i = 0; i < manager.Keyframes.Count; i++)
        {
            var keyframe = manager.Keyframes[i];
            if (keyframe.ValueEquals(manager.Template) && keyframe.Position is null) continue;
            overrides ??= [];
            overrides.Add(new KeyframeDto(
                i,
                keyframe.Position,
                NullIfNoOp(keyframe.Value),
                NullIfNoOp(keyframe.Volume),
                NullIfNoOp(keyframe.Pan),
                NullIfNoOp(keyframe.Offset),
                keyframe.AutoOffset ? true : null));
        }

        return new AutomationDto(
            manager.Timing,
            manager.Gap,
            manager.End,
            AutomationOffset: manager.AutomationOffset == 0 ? null : manager.AutomationOffset,
            Cut: manager.Cut ? null : false,
            CutAtEnd: manager.CutAtEnd ? null : false,
            Template: SaveTemplate(manager.Template),
            Keyframes: overrides);
    }

    private static KeyframeDto? SaveTemplate(AudioKeyframe template)
    {
        return template.ValueEquals(new AudioKeyframe())
            ? null
            : new KeyframeDto(null, null, NullIfNoOp(template.Value), NullIfNoOp(template.Volume),
                NullIfNoOp(template.Pan), NullIfNoOp(template.Offset), template.AutoOffset ? true : null);
    }

    private static AudioKeyframeManager? LoadAutomation(AutomationDto? dto)
    {
        if (dto is null) return null;
        if (IsLegacy(dto)) return LoadLegacyAutomation(dto);

        var manager = new AudioKeyframeManager
        {
            Timing = dto.Timing,
            Cut = dto.Cut ?? true,
            CutAtEnd = dto.CutAtEnd ?? true
        };
        if (dto.Template is { } template) Apply(manager.Template, template);

        // Order matters: the keyframe list is sized from these, and the overrides address
        // it by index.
        manager.Gap = dto.Gap;
        manager.AutomationOffset = dto.AutomationOffset ?? 0;
        manager.End = dto.End;

        foreach (var keyframe in dto.Keyframes ?? [])
        {
            if (keyframe.Index is not { } index || index < 0 || index >= manager.Keyframes.Count) continue;
            Apply(manager.Keyframes[index], keyframe);
        }

        return manager;
    }

    // Hand-built sustains used to be a keyframe list with its own gaps, repeated by
    // "repeats"; the length and the grid were not in the file at all.
    private static bool IsLegacy(AutomationDto dto)
    {
        return dto.Repeats is not null || (dto.Keyframes ?? []).Any(keyframe => keyframe.Gap is not null);
    }

    /// <summary>
    ///     Converts an old automation to the length/grid shape, keeping its timing exactly:
    ///     every generated position of the old list (the keyframe gaps, run "repeats" times)
    ///     becomes one keyframe, carrying its own position wherever that is not where the new
    ///     grid would put it. The note ends one gap past the last of them, which is where the
    ///     next repeat would have cut it.
    /// </summary>
    private static AudioKeyframeManager LoadLegacyAutomation(AutomationDto dto)
    {
        var manager = new AudioKeyframeManager { Timing = dto.Timing };
        var legacy = dto.Keyframes ?? [];
        if (legacy.Count == 0) return manager;

        var positions = new List<float>();
        var sources = new List<KeyframeDto>();
        var position = 0f;
        for (var pass = 0; pass < Math.Max(dto.Repeats ?? 1, 1); pass++)
            foreach (var keyframe in legacy)
            {
                position += keyframe.Gap ?? 0;
                positions.Add(position);
                sources.Add(keyframe);
            }

        var gap = legacy[0].Gap is > 0 ? legacy[0].Gap!.Value : 1;
        manager.Cut = legacy.Any(keyframe => keyframe.Cut ?? false);
        manager.CutAtEnd = legacy[^1] is { Cut: true, CutLast: true };
        manager.End = positions[^1] + gap;
        // An even old sustain keeps its gap; an uneven one gets a grid that only has to hold
        // the right number of slots, because every position is written out as an override.
        var even = !positions.Where((p, i) => Math.Abs(p - (i + 1) * gap) > 1e-4).Any();
        manager.Gap = even ? gap : manager.End / (positions.Count + 1);

        for (var i = 0; i < positions.Count && i < manager.Keyframes.Count; i++)
        {
            var keyframe = manager.Keyframes[i];
            Apply(keyframe, sources[i]);
            if (Math.Abs(manager.PositionOf(i) - positions[i]) > 1e-4) keyframe.Position = positions[i];
            // "Cut only" placed nothing; a silent note keeps both the cut and the timing.
            if (sources[i].CutOnly ?? false) keyframe.Volume = new Modifier(0, ModifierKind.Multiply);
        }

        return manager;
    }

    private static void Apply(AudioKeyframe keyframe, KeyframeDto dto)
    {
        keyframe.Position = dto.Position;
        keyframe.Value = dto.Value ?? default;
        keyframe.Volume = dto.Volume ?? default;
        keyframe.Pan = dto.Pan ?? default;
        keyframe.Offset = dto.Offset ?? default;
        keyframe.AutoOffset = dto.AutoOffset ?? false;
    }

    private static Modifier? NullIfNoOp(Modifier modifier)
    {
        return modifier == default ? null : modifier;
    }

    private record ProjectDto(
        ProjectInfo Info,
        TimingInfo RootTiming,
        List<TrackDto> Tracks,
        // Null (missing key) marks a pre-instrument file - its notes carry a bare Sound
        // instead of an InstrumentId, and Load migrates them (see Load).
        List<InstrumentDto>? Instruments = null,
        // Null (missing key) marks a pre-arrangement file - see Load.
        List<PlacementDto>? Placements = null,
        // Null (missing key) = 0 - files from before the feature stay valid.
        float? Transpose = null,
        // Null (missing key) = on. A file written before auto-resume existed gets it too:
        // the notes it was cutting are meant to sustain, and the flag is the way back.
        bool? AutoResume = null);

    private record InstrumentDto(
        int Id,
        string Name,
        List<InstrumentSoundDto> Sounds,
        // Legacy (pre-duplicate-sounds) adjustment map keyed by sound name, kept only for
        // reading old files; never written. See Load.
        Dictionary<string, SoundAdjustmentDto>? Adjustments = null,
        // Sound-start offset in seconds; null (missing key) = 0.
        double? Offset = null,
        // Instrument-wide value and pan, null (missing key) = 0; volume null (missing) = 100.
        double? Value = null,
        double? Volume = null,
        float? Pan = null);

    /// <summary>
    ///     One entry of an instrument's "sounds". Older files wrote a bare sound name
    ///     here instead of an object - <see cref="InstrumentSoundDtoConverter" /> reads both.
    /// </summary>
    private record InstrumentSoundDto(
        string Sound,
        double Value = 0,
        double? Volume = null,
        float Pan = 0,
        double Offset = 0);

    private record SoundAdjustmentDto(double Value, double? Volume, float Pan);

    /// <summary>
    ///     Reads a bare JSON string as a plain, unadjusted sound, so instrument lists
    ///     written before sounds became objects still load. Always writes the object form.
    /// </summary>
    private sealed class InstrumentSoundDtoConverter : JsonConverter<InstrumentSoundDto>
    {
        public override InstrumentSoundDto Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
                return new InstrumentSoundDto(reader.GetString()!);

            // Without the converter stripped from the options, this recurses into itself.
            var plain = new JsonSerializerOptions(options);
            plain.Converters.Remove(plain.Converters.First(c => c is InstrumentSoundDtoConverter));
            return JsonSerializer.Deserialize<InstrumentSoundDto>(ref reader, plain)!;
        }

        public override void Write(Utf8JsonWriter writer, InstrumentSoundDto value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("sound", value.Sound);
            if (value.Value != 0) writer.WriteNumber("value", value.Value);
            if (value.Volume is { } volume) writer.WriteNumber("volume", volume);
            if (value.Pan != 0) writer.WriteNumber("pan", value.Pan);
            if (value.Offset != 0) writer.WriteNumber("offset", value.Offset);
            writer.WriteEndObject();
        }
    }

    private record PlacementDto(
        int TrackId,
        int Channel,
        double Start,
        // The part of the pattern a trimmed clip plays. Null (missing key) = from the pattern's
        // start / to its end - files from before the feature stay valid.
        double? PatternStart = null,
        double? PatternEnd = null);

    private record TrackDto(
        int Id,
        string Name,
        TimingInfo? Timing,
        List<SegmentDto> Segments,
        // Null (missing key) = no track-wide automation.
        List<TrackAutomationDto>? TrackAutomations = null,
        // Null (missing key or explicit) = inherits the project-wide transpose.
        float? Transpose = null,
        // Null (missing key) = the arrangement's default clip color.
        int? ColorIndex = null,
        // Null (missing key) = a piano-roll track - every file written before faithful tracks existed.
        TrackKind? Kind = null,
        // Only a faithful track has these; its Segments list is the unused default one.
        List<FaithfulItemDto>? Items = null,
        // The next three belong to a wave track only. The length is stored beside the path so
        // a project whose file has moved still draws its clip at the right width.
        string? Path = null,
        double? DurationSeconds = null,
        // Null (missing key) = full volume.
        double? Volume = null);

    /// <summary>One faithful slot: exactly one of the two is set. See <see cref="FaithfulItem" />.</summary>
    private record FaithfulItemDto(NoteDto? Note = null, string? Action = null);

    private record TrackAutomationDto(AutomationDto Automation, List<string>? Sounds);

    private record SegmentDto(
        int Numerator,
        int Denominator,
        float? BPM,
        int Bars,
        int StepsPerBeat,
        List<NoteDto> Notes);

    private record NoteDto(
        int Step,
        // Null (missing key) marks a pre-instrument note - Load resolves via Sound instead.
        int? InstrumentId,
        double Value,
        double? Volume,
        float Pan,
        AutomationDto? Automation,
        // Sound-start offset in seconds; null (missing key) = 0.
        double? Offset = null,
        // Pre-instrument sound name, kept only for reading old files; never written.
        string? Sound = null,
        // Null (missing key) = false - files from before the feature stay valid.
        bool? IsCut = null);

    // The keyframe list is derived from Gap/End/AutomationOffset; Keyframes holds only the
    // entries that differ from Template, by index. Null Cut/CutAtEnd (missing key) = true.
    private record AutomationDto(
        KeyframeTiming Timing,
        float Gap,
        float End,
        // Old files only: the keyframe list ran this many times, its own gaps apart.
        int? Repeats = null,
        float? AutomationOffset = null,
        bool? Cut = null,
        bool? CutAtEnd = null,
        KeyframeDto? Template = null,
        List<KeyframeDto>? Keyframes = null);

    private record KeyframeDto(
        // Null on the template, which addresses no slot.
        int? Index,
        float? Position,
        Modifier? Value,
        Modifier? Volume,
        Modifier? Pan,
        Modifier? Offset = null,
        // Null (missing key) = false - files from before the feature stay valid.
        bool? AutoOffset = null,
        // Old files only: the keyframe's own gap and cut flags, before both moved up to the
        // automation. Their presence is what marks a file as needing conversion.
        float? Gap = null,
        bool? Cut = null,
        bool? CutOnly = null,
        bool? CutLast = null);
}