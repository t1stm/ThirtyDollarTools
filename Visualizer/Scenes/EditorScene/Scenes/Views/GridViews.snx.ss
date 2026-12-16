// Styling for the two canvas views - the arrangement and the note editor - kept next
// to ArrangementView.cs/TrackEditorView.cs because nothing else uses it.
//
// Most of a grid is painted from a LineBatch and pools of reassigned planes, not from
// styled components, so there is no element for a selector to hit. Those colors are
// [NamedSetting] properties on the view itself instead - the two canvas rules below -
// and the draw code reads them off `this`. Everything that IS an element (the gutter,
// the strip, a clip block) is styled by its own class like anything else.
import "Scenes/Styles/Theme.snx.ss" as theme;

// ---------------------------------------------------------------- the canvases

// The arrangement grid. Sits next to grid-view (the box) on <arrangement-view/>.
class arrangement-canvas {
    background = $theme.grid_background;

    // Lane dividers and bar lines, batched into one instanced draw call.
    line-color = $theme.surface;

    // The bar ruler's numbers, and the brighter shade the bar under the playhead takes.
    label-color = $theme.text_dim;
    playhead-color = $theme.playhead;

    // A clip's color, batched with the lines: its name strip, over a body sunk toward the
    // grid. There is no selected shade: a selected clip takes the ring and lifts its own color
    // a little toward white (see ArrangementView.SelectedLift), so a track keeps its identity
    // while it is picked. A faithful clip's beats take the note editor's sound colors.
    clip-color = $theme.accent;
    grid-color = $theme.grid_background;
    selection-ring-color = $theme.selection_ring;
    sound-palette = $theme.sound_palette;

    // The track name in a clip's strip. Dark, not `text`: every color a strip can take is
    // a mid-to-light palette entry - lighter still while selected - and `text` carries on
    // none of them (1.4:1 on a selected olive). See ArrangementViewTests's contrast guard,
    // which fails if a palette entry ever goes dark enough to want the light shade back.
    clip-label-color = $theme.text_dark;

    // The colors a track can be recolored to (ProjectTrack.ColorIndex indexes this).
    // The note editor's per-instrument tints below are the same set plus blue, so a
    // clip and the notes inside it come from one family of shades.
    clip-palette = $theme.clip_palette;
}

// The note editor's grid. Sits next to grid-view on <track-editor-view/>.
class note-canvas {
    background = $theme.grid_background;

    // Beat numbers on the ruler, and the beat the playhead is in.
    label-color = $theme.text_dim;
    playhead-color = $theme.playhead;

    // The line work, faintest first: every step, the row lines, the octave (every
    // 12th) emphasis, the beat emphasis, and the segment boundaries.
    step-line-color = $theme.step_line;
    row-line-color = $theme.row_line;
    octave-line-color = $theme.octave_line;
    beat-line-color = $theme.surface;
    boundary-color = $theme.text_muted;

    // The !cut row pinned under the grid, the band behind value 0, and the bands the
    // segment strip and beat ruler sit on.
    cut-row-color = $theme.cut_row;
    zero-row-color = $theme.zero_row;
    strip-color = $theme.panel;

    // Segment strips alternate between the first two so boundaries are visible without
    // a separating line; the selected segment takes the accent.
    strip-segment-a = $theme.strip_segment_a;
    strip-segment-b = $theme.strip_segment_b;
    strip-selected-color = $theme.accent;

    // A note's fill: its instrument's entry in the palette, sunk toward the canvas's own
    // background as its volume drops - by volume-depth at silence. A selected note lifts its
    // own color and takes the ring. The end cap sits on top of a note that gets cut where it
    // ends, so it takes the brightest shade on the canvas.
    grid-color = $theme.grid_background;
    volume-depth = 0.62;
    selection-ring-color = $theme.selection_ring;
    automation-end-color = $theme.playhead;
    sound-palette = $theme.sound_palette;
}

// ---------------------------------------------------------------- grid furniture

// The pooled ghost panels both views park and resize every layout. They are ordinary
// children, so a class is all they need - the view no longer passes a color in.

// The value gutter down the left of the note editor. The note editor's own strip/ruler
// bands are batch slots (see note-canvas above); this is the arrangement's ruler.
class grid-gutter {
    background = $theme.panel;
}

class grid-strip {
    background = $theme.panel;
}

// The rule separating the pinned !cut row from the grid.
class grid-cut-rule {
    background = $theme.text_muted;
}

// One playback position line. Pooled: a project can be playing several tracks at once.
class grid-playhead {
    background = $theme.playhead;
}

// The drag-select rectangle. Translucent (the trailing 40 is its alpha) so the notes
// and clips underneath stay readable while the marquee is over them.
class grid-marquee {
    background = $theme.marquee_fill;
}

// The arrangement's scroll bars (GridScrollBar): a track in the ruler's shade along the lanes'
// bottom and right, holding a thumb in the same blue as every other scroll bar in the editor.
class grid-scroll-track {
    background = $theme.panel;
}

class grid-scroll-thumb {
    background = $theme.header;
    border-radius = 3;
}

// ---------------------------------------------------------------- clips

// A clip on an arrangement lane has no rule of its own any more: its strip, body, ring and
// name all come from arrangement-canvas's settings above, written into the batches. The
// name's inset and size live next to that code (ClipPadding, ClipFontSize).
