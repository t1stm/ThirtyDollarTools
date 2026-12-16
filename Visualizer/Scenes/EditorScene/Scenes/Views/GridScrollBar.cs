using Sundex.Components.Abstractions;
using Sundex.Components.Panels;

namespace EditorScene.Scenes.Views;

/// <summary>
///     A scroll bar along one edge of a grid view: a thumb on a track, both styled by class
///     (<c>grid-scroll-track</c>, <c>grid-scroll-thumb</c> in GridViews.snx.ss). It only shows
///     and reports a position - the view owns the scroll and maps <see cref="OnScrolled" />'s
///     fraction onto it. Dragging the thumb keeps hold of the point it was grabbed by; a press
///     on the track centres the thumb there first, then drags it the same way.
///     Sundex's own ScrollBar is vertical only and pins itself to its parent's right edge,
///     which is why the grids have this one.
/// </summary>
public sealed class GridScrollBar : Panel
{
    /// <summary>The bar's depth across its axis - the gutter the view gives up for it.</summary>
    public const float Thickness = 10f;

    // The thumb sits this far inside the track on every side, and never gets shorter than
    // MinThumb, so a long project keeps something to grab.
    private const float Inset = 2f;
    private const float MinThumb = 24f;

    private readonly bool _horizontal;
    private readonly Panel _thumb;
    private float _grab;
    private float _position;
    private float _visible = 1;

    public GridScrollBar(UIContext context, bool horizontal) : base(context)
    {
        _horizontal = horizontal;
        Classes = ["grid-scroll-track"];
        // Above the clips beside it: a clip scrolled under the gutter must not out-hit the bar
        // (a hit goes to the highest Index, and the clips are re-added after it).
        ZIndex = 1;
        // A ghost, so a press on the thumb is the bar's.
        _thumb = new GhostPanel(context) { Classes = ["grid-scroll-thumb"] };
        AddChild(_thumb);
        // Swallow the click so a release on the bar never bubbles into the view's
        // place-at-pointer handler.
        OnClick = _ => { };
    }

    /// <summary>Fired while the thumb is dragged, with its new start as a fraction (0..1) of its travel.</summary>
    public Action<float>? OnScrolled { get; init; }

    /// <summary>Whether a drag of this bar is running - the view freezes its scroll range meanwhile.</summary>
    public bool Dragging => Context.CapturedElement == this;

    /// <summary>Test seam: the thumb's start and length along the bar, measured from the track's inset end.</summary>
    internal (float Start, float Length) Thumb => (_position * (Length - ThumbLength), ThumbLength);

    /// <summary>The thumb's room along the bar: the track less its inset at both ends.</summary>
    private float Length => Math.Max(0, (_horizontal ? Computed.Width : Computed.Height) - 2 * Inset);

    private float ThumbLength => Math.Max(Math.Min(MinThumb, Length), Length * _visible);

    /// <summary>
    ///     Where the view is: <paramref name="position" /> is the scroll as a fraction of its
    ///     range, <paramref name="visible" /> how much of the content the view shows (0..1).
    /// </summary>
    public void Set(float position, float visible)
    {
        position = Math.Clamp(position, 0, 1);
        visible = Math.Clamp(visible, 0, 1);
        if (position == _position && visible == _visible) return;
        _position = position;
        _visible = visible;
        InvalidateLayout();
    }

    public override bool HandlePress(float x, float y)
    {
        var (start, length) = Thumb;
        var along = Along(x, y);
        _grab = along >= start && along < start + length ? along - start : length / 2;
        HandlePointerDrag(x, y);
        return true;
    }

    public override void HandlePointerDrag(float x, float y)
    {
        var travel = Length - ThumbLength;
        if (travel <= 0) return;
        OnScrolled?.Invoke(Math.Clamp((Along(x, y) - _grab) / travel, 0, 1));
    }

    private float Along(float x, float y)
    {
        return (_horizontal ? x - Computed.AbsoluteX : y - Computed.AbsoluteY) - Inset;
    }

    protected override void DoLayout()
    {
        var (start, length) = Thumb;
        // Nothing to scroll leaves the track empty, the way a ScrollView hides its bar.
        if (_visible >= 1) length = 0;
        var across = (_horizontal ? Computed.Height : Computed.Width) - 2 * Inset;
        _thumb.X = Inset + (_horizontal ? start : 0);
        _thumb.Y = Inset + (_horizontal ? 0 : start);
        _thumb.Width = _horizontal ? length : across;
        _thumb.Height = _horizontal ? across : length;
        base.DoLayout();
    }
}
