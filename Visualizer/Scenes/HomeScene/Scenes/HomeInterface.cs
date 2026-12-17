using System.Diagnostics;
using JetBrains.Annotations;
using OpenTK.Mathematics;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Sundex.Components.Abstractions;
using Sundex.Components.Abstractions.Values;
using Sundex.Components.Labels;
using Sundex.Components.Panels;
using Sundex.Markup;
using Shared.Animations;
using Sundex.Engine.AssetManagement.Types.Asset;
using Sundex.Engine.Input;
using Image = Sundex.Components.Panels.Image;

namespace HomeScene.Scenes;

public class HomeInterface
{
    /// <summary>
    ///     The eight steps both clips hold: the sounds the Visualizer's shows, whose values are the
    ///     pitches of the notes in the Editor's.
    /// </summary>
    private static readonly (string Sound, int Value)[] Bar =
    [
        ("kick", 0), ("stylophone", 5), ("clap", 3), ("zunpet", 7),
        ("hoenn", 10), ("noteblock_bit", 3), ("mariopaint_car", 5), ("gd_coin", 12)
    ];

    /// <summary>Steps in each tool's clip.</summary>
    public const int StepsPerCell = 8;

    /// <summary>A sound's size: the Visualizer's default, or what a narrow window leaves with this gap.</summary>
    private const float MaxSoundSize = 64f;

    private const float SoundGap = 14f;

    /// <summary>
    ///     Where a clip's light sits: so wide around the middle of its top edge that it is level, and
    ///     gone 24 px down. The box's shader ends a glow at 0.62 of its radius.
    /// </summary>
    private static readonly Vector4 StripLight = new(0.5f, 0, 1000, 24 / 264f / 0.62f);

    /// <summary>
    ///     How long the playhead takes to cross the band once, on entry. This is the last
    ///     beat of the boot transition, timed against Loader.ExitFadeStart and
    ///     Loader.ExitSeconds so the playhead lands after the loading screen has cleared.
    /// </summary>
    private const float SweepSeconds = 2.0f;

    /// <summary>
    ///     How long one idle crossing takes. Eight times <see cref="SweepSeconds" />, slow
    ///     enough that the looping band reads as ambient.
    /// </summary>
    private const float IdleSweepSeconds = 16.0f;

    /// <summary>
    ///     How far past a note the playhead travels before that note goes dark again,
    ///     in steps. Wide enough that the row reads as a trail rather than a single blink.
    /// </summary>
    private const float LitTrailSteps = 2.5f;

    /// <summary>
    ///     What fraction of its own height a bounced element travels. Matches how
    ///     SoundRenderable sets its BounceAnimation's FinalY, so the motion is the same.
    /// </summary>
    private const float BounceHeightDivisor = 4.26666667f;

    /// <summary>
    ///     How long the tool's colour takes to drain back out of the head. Longer than the
    ///     bounce, so the colour is still readable after the movement has settled.
    /// </summary>
    private const float TintSeconds = 0.9f;

    private const float TintStrength = 0.75f;

    /// <summary>Owns the entrance fade - see <see cref="Alpha" />.</summary>
    private readonly ElementAlpha _alpha = new();

    private readonly Stopwatch _sweep = new();

    /// <summary>Time since the head was last hit - see <see cref="UpdateMoai" />.</summary>
    private readonly Stopwatch _hit = new();

    /// <summary>
    ///     The head's hop, on the visualizer's bounce curve: up fast, eased back down, 400ms.
    ///     Read per frame rather than added to the element's animation list, matching how
    ///     SoundRenderable drives the same animation.
    /// </summary>
    private readonly BounceAnimation _bounce = new();

    /// <summary>A hop of the same kind for each sound, as the Visualizer gives one it plays.</summary>
    private readonly BounceAnimation[] _soundBounces = [.. Bar.Select(_ => new BounceAnimation())];

    /// <summary>
    ///     Each clip's colour, scaled so its brightest channel is 1. Read off the clips,
    ///     since the stylesheet owns a tool's colour; the scaling keeps the tint from darkening
    ///     the head instead of colouring it.
    /// </summary>
    private readonly Vector3[] _cellTints;

    /// <summary>True once the arrival sweep has landed and the quiet loop has taken over.</summary>
    private bool _idle;

    /// <summary>The cell the head has already reacted to, so it reacts once per entry.</summary>
    private int _lastCell = -1;

    /// <summary>The last step the playhead entered, so each sound hops once per crossing.</summary>
    private int _lastStep = -1;

    /// <summary>The colour the current hit is draining from.</summary>
    private Vector3 _hitTint = Vector3.One;

    /// <summary>The moai's styled y, which the nod is measured from.</summary>
    private readonly float _moaiRestY;

    public HomeInterface(UIContext context, Action visualizer, Action editor, Action settings)
    {
        UI = context;
        OnVisualizer = visualizer;
        OnEditor = editor;
        OnSettings = settings;

        new Markup.HomeInterface(new SundexContext<HomeInterface>(context, this)).Create();
        KeyChip.Add(SettingsButton, "S");
        VisualizerClip.Glow = EditorClip.Glow = StripLight;

        for (var line = 0; line <= 2 * StepsPerCell; line++)
            BeatLines.AddChild(new Panel(context)
            {
                Classes = ["beat-line"], X = LiteralOrComputable.Percent(line * 50f / StepsPerCell)
            });

        var highest = Bar.Max(step => step.Value);
        for (var index = 0; index < StepsPerCell; index++)
        {
            var (_, value) = Bar[index];
            var sound = new Panel(context)
            {
                Classes = ["sound"], X = LiteralOrComputable.Percent((index + 0.5f) * 100 / StepsPerCell)
            };
            sound.AddChild(new Image(context) { Classes = ["sound-icon"] });
            if (value != 0) sound.AddChild(new Label(context, $"+{value}") { Classes = ["sound-value"] });
            SoundRow.AddChild(sound);
            Sounds.Add(sound);

            // Higher pitches higher, from the top of the row to its bottom less the note's height.
            var note = new Panel(context)
            {
                Classes = ["note"],
                X = LiteralOrComputable.Percent((index + 0.03f) * 100 / StepsPerCell),
                Y = LiteralOrComputable.Percent((highest - value) * 86f / highest)
            };
            NoteRow.AddChild(note);
            Notes.Add(note);
        }

        RootPanel.DrawTo(context);

        _moaiRestY = Moai.Y.Value;
        _bounce.FinalY = Moai.Height.Value / BounceHeightDivisor;
        _cellTints = [Brighten(VisualizerClip.Fill.Xyz), Brighten(EditorClip.Fill.Xyz)];
        Resize();
    }

    /// <summary>Scales a colour so its brightest channel is 1, leaving its hue alone.</summary>
    private static Vector3 Brighten(Vector3 color)
    {
        var peak = Math.Max(color.X, Math.Max(color.Y, color.Z));
        return peak > 0f ? color / peak : Vector3.One;
    }

    /// <summary>The context the step panels are built against.</summary>
    public UIContext UI { get; }

    [UsedImplicitly] public Action OnVisualizer { get; }
    [UsedImplicitly] public Action OnEditor { get; }
    [UsedImplicitly] public Action OnSettings { get; }

    public Panel RootPanel { get; set; } = null!;
    public Panel Band { get; set; } = null!;
    public Image Moai { get; set; } = null!;
    public Panel Playhead { get; set; } = null!;
    public Label VersionLabel { get; set; } = null!;
    public Link UpdateLabel { get; set; } = null!;
    public Button SettingsButton { get; set; } = null!;
    public Panel BeatLines { get; set; } = null!;
    public Panel VisualizerClip { get; set; } = null!;
    public Panel EditorClip { get; set; } = null!;
    public Panel SoundRow { get; set; } = null!;
    public Panel NoteRow { get; set; } = null!;

    /// <summary>The Visualizer clip's steps, left to right: an icon and its value.</summary>
    public List<Panel> Sounds { get; } = [];

    /// <summary>The Editor clip's steps, left to right. The sweep reads them after the sounds.</summary>
    public List<Panel> Notes { get; } = [];

    /// <summary>
    ///     Scene-wide opacity. The loading screen drives this from 0 to 1 as it fades itself
    ///     off over this one; on every later entry it is already 1.
    /// </summary>
    public float Alpha { get; set; } = 1f;

    /// <summary>
    ///     The last value <see cref="Update" /> pushed into the tree. Kept so the frame the
    ///     fade lands on 1 is still applied and the helper then releases the tree's colours,
    ///     leaving hover states to own their own alpha.
    /// </summary>
    private float _appliedAlpha = 1f;

    public void Resize()
    {
        RootPanel.InvalidateCoordinates();
        RootPanel.Layout();

        var size = Math.Min(MaxSoundSize, MathF.Floor(SoundRow.Computed.Width / StepsPerCell - SoundGap));
        foreach (var sound in Sounds) sound.Width = sound.Height = size;
        RootPanel.Layout();
    }

    /// <summary>
    ///     Puts the sounds' icons in, from the folder the loading screen downloads them to. Not done
    ///     while building: this screen is built before the download. Calling it again loads nothing.
    /// </summary>
    public void ShowSounds(string imagesFolder)
    {
        for (var index = 0; index < Sounds.Count; index++)
        {
            var icon = (Image)Sounds[index].Children[0];
            icon.Storage = StorageLocation.Disk;
            icon.Src = $"{imagesFolder}/{Bar[index].Sound}.*";
        }
    }

    /// <summary>The keys on the clips' and the button's chips.</summary>
    public bool HandleKey(Keys key)
    {
        Action? action = key switch
        {
            Keys.D1 or Keys.KeyPad1 => OnVisualizer,
            Keys.D2 or Keys.KeyPad2 => OnEditor,
            Keys.S => OnSettings,
            _ => null
        };

        action?.Invoke();
        return action != null;
    }

    /// <summary>
    ///     Runs the bright playhead across the band once, then hands over to the idle loop.
    ///     Called on every entry to the scene. An arrival already in progress is left running,
    ///     since the boot transitions to this scene twice and restarting would break the
    ///     motion; an idle loop is replaced.
    /// </summary>
    public void PlayIntro()
    {
        if (_sweep.IsRunning && !_idle) return;
        _idle = false;
        _lastCell = _lastStep = -1;
        _sweep.Restart();
    }

    public void Update(UIContext context)
    {
        UpdateSweep();
        RootPanel.Update(context);
        RootPanel.Layout();

        // Applied last and on every frame while fading: UpdateSweep's SetClass and the
        // hovered-state overrides re-run the stylesheet, restoring the styled alpha.
        if (Alpha >= 1f && _appliedAlpha >= 1f) return;
        _alpha.Apply(RootPanel, Alpha);
        // The helper fades a box's fill only. Its light and lip go by opacity, set after the helper
        // has read the styled alphas.
        Band.Opacity = Alpha;
        _appliedAlpha = Alpha;
    }

    public void MouseEvent(PointerInput mouseState, Vector2 scale)
    {
        RootPanel.Test(mouseState, scale);
    }

    /// <summary>
    ///     Advances the playhead: a sound hops as it is reached, and the notes it has just passed
    ///     are lit.
    ///     <br /><br />
    ///     The sweep never ends. The arrival crosses the band once with the playhead lit, then
    ///     the same pass loops at <see cref="IdleSweepSeconds" /> with the playhead hidden and
    ///     only the hops and the trail left.
    /// </summary>
    private void UpdateSweep()
    {
        if (!_sweep.IsRunning) return;

        var progress = (float)_sweep.Elapsed.TotalSeconds / (_idle ? IdleSweepSeconds : SweepSeconds);
        if (progress >= 1f)
        {
            _idle = true;
            _lastCell = _lastStep = -1;
            _sweep.Restart();
            progress = 0f;
        }

        // The playhead line is shown only during the arrival; the idle loop keeps just the
        // lit trail.
        Playhead.Visible = !_idle;
        if (!_idle) Playhead.X = Band.Computed.Width * progress - Playhead.Computed.Width / 2f;

        var reached = progress * (Sounds.Count + Notes.Count);
        UpdateSounds((int)reached);

        for (var index = 0; index < Notes.Count; index++)
        {
            var distance = reached - Sounds.Count - index;
            var lit = distance is >= 0 and < LitTrailSteps;

            // Both set every frame, so the pass that switches to idle also clears the bright
            // class off notes the arrival left lit.
            Notes[index].SetClass("lit", lit && !_idle);
            Notes[index].SetClass("lit-idle", lit && _idle);
        }

        UpdateMoai(progress);
    }

    /// <summary>Starts the hop of each sound the playhead has entered since the last frame, and moves them all.</summary>
    private void UpdateSounds(int step)
    {
        while (_lastStep < step)
            if (++_lastStep < Sounds.Count)
            {
                // Half as high in the idle loop: movement in the corner of the eye.
                _soundBounces[_lastStep].FinalY =
                    Sounds[_lastStep].Height.Value / BounceHeightDivisor * (_idle ? 0.5f : 1f);
                _soundBounces[_lastStep].Start();
            }

        for (var index = 0; index < Sounds.Count; index++)
            Sounds[index].TranslateY = _soundBounces[index].GetTransform_Add(Moai.Background!).Y;
    }

    /// <summary>
    ///     Hits the head each time the playhead enters a new cell: a bounce, plus that tool's
    ///     colour washing through the stone and draining out again. Driven off the sweep
    ///     progress rather than a clock of its own, so the two stay in step.
    /// </summary>
    private void UpdateMoai(float progress)
    {
        if (Moai.Background is not { } stone) return;

        var cell = Math.Clamp((int)(progress * _cellTints.Length), 0, _cellTints.Length - 1);
        if (cell != _lastCell)
        {
            _lastCell = cell;
            _hitTint = _cellTints[cell];
            _hit.Restart();
            _bounce.Start();
        }

        // Negative y is up, and the animation returns zero once it has landed, so this also
        // puts the head back on its rest line.
        Moai.Y = _moaiRestY + _bounce.GetTransform_Add(stone).Y;

        var drain = (float)_hit.Elapsed.TotalSeconds / TintSeconds;
        var strength = drain < 1f ? (1f - drain) * TintStrength : 0f;
        var tint = Vector3.Lerp(Vector3.One, _hitTint, strength);

        // RGB only: the entrance fade owns w, and writing it here would fight the helper
        // that remembers the stone's styled colour.
        stone.Color = new Vector4(tint, stone.Color.W);
    }
}
