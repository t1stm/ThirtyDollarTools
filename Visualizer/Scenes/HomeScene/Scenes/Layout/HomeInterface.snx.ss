// The home screen: one lane of the editor's arrangement, with a clip for each tool. Colours come
// from the editor's palette, so going from here into the Editor changes the content, not the look.

import "Scenes/Styles/Theme.snx.ss" as theme;
import "Scenes/Styles/Controls.snx.ss";
// Whatever mounts on the root takes the root's sheet (Panel.AddChild), so the update dialog's rules
// have to be in it, hover states and all.
import "Scenes/Layout/UpdateDialog.snx.ss";

// ---------------------------------------------------------------- palette
//
// A clip's shades, by the arrangement's own rule (ArrangementView.DrawClip): the strip is the
// track's colour, the body the same colour sunk halfway into the grid, with a lip along its bottom
// 30% darker. The `lifted` ones are a selected clip's, 16% toward white, worn while hovered.

var blue = "#4c6bcc";
var blue_body = "#2e3e73";
var blue_lip = "#202b51";
var blue_lifted = "#6983d4";
var blue_lifted_body = "#3d4a77";
var blue_lifted_lip = "#2b3453";

var green = "#3d9975";
var green_body = "#275648";
var green_lip = "#1b3c32";
var green_lifted = "#5ca98b";
var green_lifted_body = "#365e52";
var green_lifted_lip = "#264239";

// A note in the green clip: the colour 45% toward white, and its lip.
var green_note = "#94c7b3";
var green_note_lip = "#688b7d";

// ---------------------------------------------------------------- chrome

// The editor's column fill, so the lane reads as its canvas let into it.
id stage {
    width = 100%;
    height = 100%;
    background = $theme.panel;
}

// Holds the masthead and the lane as one vertically centred group. No padding: the lane runs to
// both edges of the window, and everything else keeps the 64 page margin itself.
id page {
    width = 100%;
    height = 100%;
    direction = "vertical";
    vertical-align = "center";
    spacing = 32;
}

// ---------------------------------------------------------------- masthead

id masthead {
    width = 100%;
    height = auto;
    padding-left = 64;
    direction = "horizontal";
    vertical-align = "center";
    spacing = 22;
}

// A fixed box the head bounces inside rather than a flex child: a flex parent rewrites
// its children's y on every layout pass, which is every frame here. The extra height over
// the image is the headroom the hop needs - the bounce travels height/4.27 upwards, so 88
// of image wants 21 above it.
id moai-slot {
    width = 88;
    height = 112;
}

// y is the rest line the bounce is measured from, and the head sits on it: the hop only
// ever goes up, so all the slack in the slot belongs above.
id moai {
    x = 0;
    y = 12;
    width = 88;
    height = 88;
}

id wordmark {
    font-size = 52;
    font-color = $theme.text;
}

// ---------------------------------------------------------------- the lane

id lane {
    width = 100%;
    height = auto;
    direction = "vertical";
    background = $theme.grid_background;
}

id lane-inset {
    width = 100%;
    height = auto;
    padding-left = 64;
    padding-right = 64;
}

// A plain panel, not a flex: the clips are placed by percentage so the playhead can be a
// sibling that moves across them without the flex reserving space for it.
id band {
    width = 100%;
    height = 324;
}

// Two layers down: the lines are nested a level deeper than the clips and would paint over their rings.
id beat-lines {
    width = 100%;
    height = 100%;
    z-index = -2;
}

// Seen above and below the clips, as they are between clips in the arrangement.
class beat-line {
    width = 1;
    height = 100%;
    background = $theme.surface;
}

// ---------------------------------------------------------------- the clips
//
// The cell is the hit box, half the band, and its border is the 2 px margin the clip keeps inside
// it - which is where the arrangement draws a selected clip's ring, and where this one shows on
// hover.

class cell {
    y = 28;
    width = 50%;
    height = 268;
    border-width = 2;
    border-radius = 10;
    border-color = "#00000000";
    cursor = "pointer";

    state[hovered] = {
        border-color = $theme.selection_ring;
    }

    state[pressed] = {
        border-color = $theme.selection_ring;
    }
}

id cell-visualizer { x = 0%; }
id cell-editor { x = 50%; }

// The light along the strip's top, which HomeInterface stretches over it: the sheet can't write
// where a glow sits, and a gradient only runs sideways.
class clip {
    width = 100%;
    height = 264;
    border-radius = 8;
    glow-color = "#ffffff24";
}

class clip-blue {
    fill = $blue;

    state[group-hovered] = {
        fill = $blue_lifted;
    }
}

class clip-green {
    fill = $green;

    state[group-hovered] = {
        fill = $green_lifted;
    }
}

// The 1 px highlight along the top edge, clear of the rounded corners.
class clip-light {
    x = 1%;
    width = 98%;
    height = 1;
    background = "#ffffff4d";
}

class clip-strip {
    width = 100%;
    height = 44;
    padding-left = 16;
    direction = "horizontal";
    vertical-align = "center";
    spacing = 10;
}

class clip-name {
    font-size = 20;
    font-color = $theme.text_dark;
}

// The 3 px lip is a border, so it follows the rounded corners.
class clip-body {
    y = 44;
    width = 100%;
    height = 220;
    border-radius = 8;
    border-bottom = 3;
}

class clip-body-blue {
    fill = $blue_body;
    border-color = $blue_lip;

    state[group-hovered] = {
        fill = $blue_lifted_body;
        border-color = $blue_lifted_lip;
    }
}

class clip-body-green {
    fill = $green_body;
    border-color = $green_lip;

    state[group-hovered] = {
        fill = $green_lifted_body;
        border-color = $green_lifted_lip;
    }
}

// Squares off the body's top corners, where it meets the strip.
class clip-body-top {
    width = 100%;
    height = 10;
}

class clip-steps {
    y = 28;
    width = 100%;
    height = 116;
}

class clip-desc {
    x = 18;
    y = 178;
    font-size = 15;
    font-color = $theme.text;
}

// ---------------------------------------------------------------- the eight steps

// HomeInterface.Resize sizes these: as large as the step is wide, up to the size the Visualizer
// draws at by default.
class sound {
    y = 50%;
    anchor-x = "center";
    anchor-y = "center";
}

// A sound the site no longer has, or that never downloaded, is a plain tile.
class sound-icon {
    width = 100%;
    height = 100%;
    texture-fit = "fit";

    state[errored] = {
        background = $theme.accent_hover;
    }
}

// Where the Visualizer writes a sound's value: across its bottom edge.
class sound-value {
    x = 50%;
    y = 107%;
    anchor-x = "center";
    anchor-y = "center";
    font-size = 17;
    font-color = "#ffffff";
}

class note {
    width = 11.7%;
    height = 16;
    border-radius = 4;
    border-bottom = 2;
    border-color = $green_note_lip;
    fill = $green_note;
}

// Set on a note while the playhead is over it or just past it. Appended by SetClass, so it wins
// over the resting colour above. Two of them because the lane is read twice at different volumes:
// `lit` is the arrival, `lit-idle` is the loop that never stops after it.
class lit {
    fill = $theme.selection_ring;
    border-color = $theme.text_dim;
}

class lit-idle {
    fill = $theme.playhead;
    border-color = $theme.text_subtle;
}

// ---------------------------------------------------------------- playhead
//
// Hidden until HomeInterface sweeps it across the band once, on entry. The outer panel is
// the glow and carries the x the sweep sets; the line is its child so it paints on top. The
// z-index lifts both over what the clips hold, which is nested deeper.

id playhead {
    width = 48;
    height = 100%;
    visible = false;
    z-index = 10;
    pointer-events = "none";
    background = !gradient {
        type = "linear";
        direction = 90deg;
        stops = !stops [
            0% = "#c0caf500",
            50% = "#c0caf526",
            100% = "#c0caf500"
        ];
    };
}

id playhead-line {
    x = 23;
    width = 2;
    height = 100%;
    background = $theme.playhead;
}

// ---------------------------------------------------------------- footer

id footer {
    x = 32;
    y = 100%;
    anchor-y = "end";
    width = auto;
    height = auto;
    padding = 32;
    direction = "horizontal";
    vertical-align = "center";
    spacing = 16;
}

id version-label {
    font-size = 13;
    font-color = $theme.text_subtle;
}

// A class rather than an id, or it would outrank note-attention below: ids apply last.
class update-note {
    font-size = 13;
    font-color = $theme.text_subtle;
}

// The update note only when there's something to act on.
class note-attention { font-color = $theme.accent_yellow; }

// ---------------------------------------------------------------- settings

id topbar {
    width = 100%;
    height = auto;
    padding = 32;
    direction = "horizontal";
    horizontal-align = "end";
}

component label {
    font-size = 14;
    font-color = $theme.text;
}
