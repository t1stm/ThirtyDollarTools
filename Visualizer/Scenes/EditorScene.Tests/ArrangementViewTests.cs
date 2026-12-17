using EditorScene.State;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Sundex.Components.Labels;
using Sundex.Components.Abstractions;
using Sundex.Components.Panels;
using ThirtyDollarConverter.Editor;
using EditorScene.Scenes.Views;

namespace EditorScene.Tests;

// Drives UIContext.UpdatePointer directly with primitives, like Sundex's InputRoutingTests.
public class ArrangementViewTests
{
    private static void Press(UIContext ctx, UIElement root, float x, float y)
    {
        ctx.UpdatePointer(root, x, y, true, true, false, Vector2.Zero);
    }

    private static void Drag(UIContext ctx, UIElement root, float x, float y)
    {
        ctx.UpdatePointer(root, x, y, true, false, false, Vector2.Zero);
    }

    private static void Release(UIContext ctx, UIElement root, float x, float y)
    {
        ctx.UpdatePointer(root, x, y, false, false, true, Vector2.Zero);
    }

    private static void Click(UIContext ctx, UIElement root, float x, float y)
    {
        Press(ctx, root, x, y);
        Release(ctx, root, x, y);
    }

    private static (EditorTestContext ctx, EditorState state, ArrangementView view) NewView()
    {
        var ctx = new EditorTestContext();
        var state = new EditorState();
        // Styled like the editor styles it: the grid's colors are settings on the view
        // (class arrangement-canvas), so an unstyled one paints everything transparent.
        var view = EditorTestContext.Styled(new ArrangementView(ctx, state) { Width = 800, Height = 400 });
        state.OnProjectChanged += view.Refresh; // the EditorInterface wiring
        state.OnPlacementSelectionChanged += _ => view.RefreshSelection();
        view.Layout();
        return (ctx, state, view);
    }

    [Fact]
    public void PressOnAClip_SelectsIt_AndDragMovesItWithSnap()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack(); // default pattern: one 4/4 bar = 4 quarter notes
        var placement = state.PlaceTrack(track, 1, 4);
        view.Layout();

        // ppq 24, lane height 44, ruler 18: the clip spans x 96..192 on lane 1 (y 62..106).
        Press(ctx, view, 110, 78);
        Assert.Same(placement, state.SelectedPlacement);
        Assert.Same(track, state.SelectedTrack);

        // One beat right, one lane down; the grab offset must not shift the snap.
        Drag(ctx, view, 134, 122);
        Assert.Equal(5, placement.StartQuarterNotes);
        Assert.Equal(2, placement.Channel);

        Release(ctx, view, 134, 122);
        view.Update(ctx); // drag-end housekeeping (deferred rebuild)

        // The clip is still draggable after the rebuild: its block was recreated.
        Press(ctx, view, 110 + 24, 78 + 44);
        Assert.Same(placement, state.SelectedPlacement);
    }

    [Fact]
    public void DraggingOneOfSeveralSelectedClips_MovesTheWholeSelection()
    {
        var (ctx, state, view) = NewView();
        var a = state.PlaceTrack(state.AddTrack(), 1, 4);
        var b = state.PlaceTrack(state.AddTrack(), 3, 8);
        state.SetPlacementSelection([a, b]);
        view.Layout();

        // The press lands on a (see PressOnAClip_..); b moves by the same delta, keeping
        // the two lanes and the four quarter notes between them.
        Press(ctx, view, 110, 78);
        Drag(ctx, view, 134, 122); // one beat right, one lane down

        Assert.Equal([a, b], state.SelectedPlacements); // the press kept the selection
        Assert.Equal((2, 5d), (a.Channel, a.StartQuarterNotes));
        Assert.Equal((4, 9d), (b.Channel, b.StartQuarterNotes));

        Release(ctx, view, 134, 122);
        view.Update(ctx);

        state.Undo(); // one gesture, one entry - both clips go back
        Assert.Equal((1, 4d), (a.Channel, a.StartQuarterNotes));
        Assert.Equal((3, 8d), (b.Channel, b.StartQuarterNotes));
    }

    [Fact]
    public void DraggingAClipOutsideTheSelection_MovesOnlyIt()
    {
        var (ctx, state, view) = NewView();
        var selected = state.PlaceTrack(state.AddTrack(), 3, 8);
        var pressed = state.PlaceTrack(state.AddTrack(), 1, 4);
        state.SetPlacementSelection([selected]);
        view.Layout();

        Press(ctx, view, 110, 78); // onto `pressed`, which is not in the selection
        Assert.Equal([pressed], state.SelectedPlacements);

        Drag(ctx, view, 134, 122);
        Assert.Equal((2, 5d), (pressed.Channel, pressed.StartQuarterNotes));
        Assert.Equal((3, 8d), (selected.Channel, selected.StartQuarterNotes)); // left alone
    }

    [Fact]
    public void DraggingAClipsEdges_CutsItsPattern_KeepingWhatIsLeftInPlace()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack(); // 4 quarter notes
        var placement = state.PlaceTrack(track, 1, 4);
        view.Layout();

        // The clip spans x 96..192. Its left edge two beats in: the start follows the cut.
        Press(ctx, view, 98, 78);
        Drag(ctx, view, 98 + 24, 78);
        Drag(ctx, view, 98 + 2 * 24 + 5, 78); // the drag snaps to the beat
        Release(ctx, view, 98 + 2 * 24 + 5, 78);
        view.Update(ctx);
        view.Layout();
        Assert.Equal((6, 2, null), (placement.StartQuarterNotes, placement.PatternStart, placement.PatternEnd));
        Assert.Equal((1, placement), (placement.Channel, state.SelectedPlacement));

        // The right one a beat back: the start stays.
        Press(ctx, view, 190, 78);
        Drag(ctx, view, 190 - 24, 78);
        Release(ctx, view, 190 - 24, 78);
        view.Update(ctx);
        view.Layout();
        Assert.Equal((6, 2, 3d), (placement.StartQuarterNotes, placement.PatternStart, placement.PatternEnd));
        Assert.Equal(1, placement.LengthQuarterNotes(state.Project.RootTiming.BPM));
        Assert.Equal(24 - 3, view.TileOf(view.Blocks[0]).Z);

        // Each drag is one undo entry.
        state.Undo();
        Assert.Null(placement.PatternEnd);
        state.Undo();
        Assert.Equal((4, 0), (placement.StartQuarterNotes, placement.PatternStart));
    }

    [Fact]
    public void AClipsEdges_StopAtThePattern_AndLeaveABeatOfIt()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 1, 4);
        state.TrimPlacements([(placement, 5, 1, 3)]); // x 120..168
        view.Layout();

        Press(ctx, view, 121, 78);
        Drag(ctx, view, 400, 78); // past the other edge
        Assert.Equal((6, 2, 3d), (placement.StartQuarterNotes, placement.PatternStart, placement.PatternEnd));
        Drag(ctx, view, 0, 78); // and out past the pattern's start
        Assert.Equal((4, 0, 3d), (placement.StartQuarterNotes, placement.PatternStart, placement.PatternEnd));
        Release(ctx, view, 0, 78);
        view.Update(ctx);
        view.Layout();

        Press(ctx, view, 167, 78);
        Drag(ctx, view, 0, 78);
        Assert.Equal(1, placement.PatternEnd);
        Drag(ctx, view, 700, 78);
        Assert.Null(placement.PatternEnd); // the pattern's own end again, so it follows the pattern
        Release(ctx, view, 700, 78);
        track.Segments[0].Bars = 2;
        Assert.Equal(8, placement.LengthQuarterNotes(state.Project.RootTiming.BPM));
    }

    [Fact]
    public void ClickingAnEdgeThatIsOffTheGrid_LeavesItThere()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        (track.Segments[0].Numerator, track.Segments[0].Denominator) = (7, 8); // 3.5 quarter notes
        var placement = state.PlaceTrack(track, 1, 4); // x 96..180
        state.TrimPlacements([(placement, 4, 0, 3.25)]); // ..174
        view.Layout();
        state.SaveProject();

        Click(ctx, view, 172, 78);
        Assert.Equal(3.25, placement.PatternEnd);
        Assert.False(state.Dirty);

        Press(ctx, view, 172, 78);
        Drag(ctx, view, 172 - 8, 78);
        Assert.Equal(3, placement.PatternEnd); // a drag does take it to the beat
    }

    [Fact]
    public void TrimmingOneOfSeveralSelectedClips_TrimsTheWholeSelection()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var a = state.PlaceTrack(track, 1, 4);
        var b = state.PlaceTrack(track, 3, 8);
        state.SetPlacementSelection([a, b]);
        view.Layout();
        state.ActiveTool = EditorTool.Select; // an edge trims under either tool

        Press(ctx, view, 190, 78);
        Drag(ctx, view, 190 - 24, 78);
        Release(ctx, view, 190 - 24, 78);

        Assert.Equal((3d, 3d), (a.PatternEnd, b.PatternEnd));
        state.Undo();
        Assert.Equal((null, null), (a.PatternEnd, b.PatternEnd));
    }

    [Fact]
    public void ATrimmedClipsMiniature_ShowsThePartItPlays()
    {
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        var boom = state.AddInstrument("boom");
        state.AddNote(track.Segments[0], 0, boom, 0); // cut off whole
        state.AddNote(track.Segments[0], 2, boom, 5).Automation = new AudioKeyframeManager { End = 4 }; // steps 2..6
        state.AddNote(track.Segments[0], 8, boom, 9); // beat 2
        var placement = state.PlaceTrack(track, 0, 1);
        state.TrimPlacements([(placement, 1, 1, null)]);
        view.Layout();

        var tile = view.TileOf(view.Blocks[0]);
        var marks = view.MiniatureMarks.Select(mark => mark.Rect).ToArray();
        Assert.Equal([tile.X, tile.X + 24], marks.Select(mark => mark.X));
        Assert.Equal(2 * 6 - 1, marks[0].Z); // the two steps of the held note left inside
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClipAddedNextToOnesWithNotes_IsWhole_OnItsFirstLayout(bool trimmed)
    {
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        var boom = state.AddInstrument("boom");
        for (var step = 0; step < 16; step++) state.AddNote(track.Segments[0], step, boom, step);
        var first = state.PlaceTrack(track, 0, 0);
        if (trimmed) state.TrimPlacements([(first, 1, 1, null)]);
        view.Layout(); // its notes now sit in the slots the next clip is about to take

        state.SelectPlacement(first);
        state.CopySelection();
        state.Paste();
        view.Layout(); // once: nothing lays the view out again until the pointer moves

        var added = view.Blocks[1];
        Assert.Equal(1, view.FillOf(added).W);
        Assert.Equal(1, view.BodyOf(added).W);
        Assert.Equal(1, view.RingOf(added).Color.W);
        Assert.NotEqual(0, view.BatchColorAt(added.BatchSlot - 1).W); // the shadow
    }

    [Fact]
    public void AClipsEdges_AskForTheHorizontalResizeCursor()
    {
        var (ctx, state, view) = NewView();
        state.PlaceTrack(state.AddTrack(), 1, 4);
        view.Layout();

        Assert.Equal(CursorType.ResizeX, CursorAt(98));
        Assert.Equal(CursorType.Pointer, CursorAt(140));
        Assert.Equal(CursorType.ResizeX, CursorAt(190));
        return;

        CursorType? CursorAt(float x)
        {
            CursorType? cursor = null;
            ctx.RequestCursor = type => cursor = type;
            ctx.UpdatePointer(view, x, 78, false, false, false, Vector2.Zero);
            view.Update(ctx);
            return cursor;
        }
    }

    [Fact]
    public void DraggingASelectionPastTheTimelineStart_KeepsItsShape()
    {
        var (ctx, state, view) = NewView();
        var a = state.PlaceTrack(state.AddTrack(), 1, 4);
        var b = state.PlaceTrack(state.AddTrack(), 3, 8);
        state.SetPlacementSelection([a, b]);
        view.Layout();

        Press(ctx, view, 110, 78);
        Drag(ctx, view, 110 - 8 * 24, 78); // eight beats left: a would land at -4

        // The anchor stops at the timeline start (GridPosition floors it there), so the
        // whole group shifts by what the anchor could actually travel and keeps its shape
        // rather than piling every clip onto quarter 0.
        Assert.Equal(0, a.StartQuarterNotes);
        Assert.Equal(4, b.StartQuarterNotes);
    }

    [Fact]
    public void ClickOnAnEmptyLane_PlacesTheSelectedPattern()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.SelectTrack(track);
        view.Layout();

        Press(ctx, view, 98, ArrangementView.RulerHeight + 3 * ArrangementView.DefaultLaneHeight + 5);
        Release(ctx, view, 98, ArrangementView.RulerHeight + 3 * ArrangementView.DefaultLaneHeight + 5);

        var placement = Assert.Single(state.Project.Placements);
        Assert.Same(track, placement.Track);
        Assert.Equal(3, placement.Channel);
        Assert.Equal(4, placement.StartQuarterNotes); // 98 px / 24 ppq, snapped to the beat
        Assert.Same(placement, state.SelectedPlacement);
    }

    [Fact]
    public void ClickingEmptySpace_WithNothingToPlace_JustDeselects()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 0, 0);
        state.SelectPlacement(placement);
        view.Layout();

        Press(ctx, view, 700, 300);
        Release(ctx, view, 700, 300);

        Assert.Null(state.SelectedPlacement);
        Assert.Equal([placement], state.Project.Placements); // nothing new was placed
    }

    [Fact]
    public void DeleteKey_RemovesTheSelectedClip()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 1, 0);
        view.Layout();

        Press(ctx, view, 10, 68); // selects the clip and focuses the view
        Release(ctx, view, 10, 68);
        Assert.Same(view, ctx.FocusedElement);

        ctx.DispatchKeyDown(new KeyboardKeyEventArgs(Keys.Delete, 0, 0, false));

        Assert.Empty(state.Project.Placements);
        Assert.Null(state.SelectedPlacement);
        Assert.Equal([track], state.Project.Tracks); // the pattern itself survives
    }

    [Fact]
    public void CtrlWheel_ZoomsInAnchoredAtThePointer()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.SelectTrack(track);
        view.Layout();
        view.WheelZooms = true;

        // Wheel up at x=200 - beat 8.33 at the default 24 px per quarter.
        ctx.UpdatePointer(view, 200, 100, false, false, false, new Vector2(0, 1));
        Assert.True(view.PixelsPerQuarter > 24f);

        // The beat under the cursor didn't move: clicking there still places at
        // beat 8. (Unanchored zoom would leave beat ~7.25 under the pointer.)
        Press(ctx, view, 200, 100);
        Release(ctx, view, 200, 100);
        var placement = Assert.Single(state.Project.Placements);
        Assert.Equal(8, placement.StartQuarterNotes);
    }

    [Fact]
    public void CtrlMiddleDrag_ScalesTheLanes_KeepingTheLaneUnderThePointer()
    {
        var (_, _, view) = NewView();
        view.WheelZooms = true; // Ctrl held

        // Drag up by 50 px: lanes grow, the pan is suppressed, and the lane position under
        // the pointer's end point is where it was before the drag.
        float LaneUnder(float y) => (y - ArrangementView.RulerHeight + view.ScrollY) / view.LaneHeight;
        var before = LaneUnder(150);
        view.MiddlePan(true, 200, 200);
        view.MiddlePan(true, 200, 150);
        view.MiddlePan(false, 200, 150);
        view.Layout();
        Assert.True(view.LaneHeight > ArrangementView.DefaultLaneHeight);
        Assert.Equal(before, LaneUnder(150), 4);
    }

    [Fact]
    public void ScaledLanes_KeepAClipsMiniatureInsideIt_AtBothLimits()
    {
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        var instrument = state.AddInstrument("boom");
        state.AddNote(track.Segments[0], 0, instrument, 12);
        state.AddNote(track.Segments[0], 4, instrument, 0);
        state.PlaceTrack(track, 0, 0);
        view.Layout();
        view.WheelZooms = true; // Ctrl held

        // Anchored just under the ruler, so lane 0 stays in view as it grows.
        var y = ArrangementView.RulerHeight + 1;
        foreach (var (dy, limit) in new[] { (-2000f, ArrangementView.MaxLaneHeight), (2000f, ArrangementView.MinLaneHeight) })
        {
            view.MiddlePan(true, 200, y);
            view.MiddlePan(true, 200, y + dy);
            view.MiddlePan(false, 200, y + dy);
            view.Layout();
            Assert.Equal(limit, view.LaneHeight);

            var tile = view.TileOf(view.Blocks[0]);
            Assert.Equal(limit - 3, tile.W);
            Assert.Equal(2, view.MiniatureMarks.Count);
            foreach (var (rect, _) in view.MiniatureMarks)
            {
                Assert.InRange(rect.Y + rect.W, tile.Y, tile.Y + tile.W);
                // A dash scales with the lane - 2 px at the default height, 8 at four times
                // it - and keeps the default's 2 px in a shorter one.
                Assert.Equal(limit == ArrangementView.MaxLaneHeight ? 8 : 2, rect.W);
            }
        }
    }

    [Fact]
    public void TheScrollBars_ScrollLanesAndTime_AndAPressOnOneNeverPlacesAClip()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.SelectTrack(track); // the Draw tool would place it on any click that reached the lanes
        var placement = state.PlaceTrack(track, 20, 200);
        view.Layout();

        // Grab the vertical thumb and drag it past the bottom: the last lane lands on the
        // grid's foot, clear of the horizontal bar's gutter.
        var vertical = view.VerticalBar.Computed;
        Press(ctx, view, vertical.AbsoluteX + 5, vertical.AbsoluteY + 5);
        Drag(ctx, view, vertical.AbsoluteX + 5, vertical.AbsoluteY + 2000);
        Release(ctx, view, vertical.AbsoluteX + 5, vertical.AbsoluteY + 2000);
        view.Layout();
        var lanesBottom = ArrangementView.RulerHeight + view.Channels * view.LaneHeight - view.ScrollY;
        Assert.Equal(view.Computed.Height - GridScrollBar.Thickness, lanesBottom, 3);

        // A press at the horizontal bar's far end brings the last clip into view.
        var horizontal = view.HorizontalBar.Computed;
        Click(ctx, view, horizontal.AbsoluteX + horizontal.Width - 3, horizontal.AbsoluteY + 5);
        view.Layout();
        var tile = view.TileOf(view.Blocks[0]);
        Assert.InRange(tile.X, 0, view.Computed.Width - GridScrollBar.Thickness - tile.Z);

        Assert.Same(placement, Assert.Single(state.Project.Placements));
    }

    [Fact]
    public void ShiftWheel_PansTimeInstead()
    {
        // Same binding as the note editor: Shift+wheel pans time (FineSnap = Shift held).
        var (ctx, state, view) = NewView();
        state.SelectTrack(state.AddTrack());
        view.Layout();
        view.FineSnap = true;

        // Wheel down pans right by 48 px = 2 beats; a click at x=0 now places at beat 2.
        ctx.UpdatePointer(view, 400, 100, false, false, false, new Vector2(0, -1));
        Assert.Equal(24f, view.PixelsPerQuarter);
        Assert.Equal(0f, view.ScrollY); // time only - the lanes never moved

        view.FineSnap = false;
        Press(ctx, view, 0, 100);
        Release(ctx, view, 0, 100);
        var placement = Assert.Single(state.Project.Placements);
        Assert.Equal(2, placement.StartQuarterNotes);
    }

    [Fact]
    public void PlainWheel_ScrollsLanesVertically_NeverTime()
    {
        var (ctx, state, view) = NewView(); // 800x400: gridHeight 372 (less the scroll bar's gutter), ~8 lanes fit
        var track = state.AddTrack();
        state.PlaceTrack(track, 10, 0); // forces 12 lanes (10 + 2 spare) - taller than the grid
        view.Layout();

        ctx.UpdatePointer(view, 400, 100, false, false, false, new Vector2(0, -1));
        Assert.True(view.ScrollY > 0);
        Assert.Equal(24f, view.PixelsPerQuarter); // time untouched

        Press(ctx, view, 0, 100);
        Release(ctx, view, 0, 100);
        Assert.Equal(0, state.Project.Placements[^1].StartQuarterNotes); // time untouched
    }

    [Fact]
    public void VerticalScroll_ClampsToTheContentRange()
    {
        var (ctx, state, view) = NewView(); // 800x400: gridHeight 372, less the scroll bar's gutter
        var track = state.AddTrack();
        state.PlaceTrack(track, 10, 0); // 12 lanes: max scroll = 12*44 - 372 = 156
        view.Layout();

        for (var i = 0; i < 8; i++)
            ctx.UpdatePointer(view, 400, 100, false, false, false, new Vector2(0, -1));

        Assert.Equal(156f, view.ScrollY, 3);
    }

    [Fact]
    public void RemovingATrack_ThatShrinksTheLaneCount_DoesNotAutoScroll()
    {
        // Layout must not re-clamp ScrollY to a shrunk MaxScrollY: the view moving under a
        // still-held pointer would slide the next lane under the cursor, and right-press is
        // level-triggered, so that one gets deleted too.
        var (ctx, state, view) = NewView(); // 800x400: gridHeight 372, less the scroll bar's gutter
        var track = state.AddTrack();
        var deep = state.PlaceTrack(track, 10, 0); // 12 lanes: max scroll = 12*44 - 372 = 156
        view.Layout();

        for (var i = 0; i < 8; i++)
            ctx.UpdatePointer(view, 400, 100, false, false, false, new Vector2(0, -1));
        Assert.Equal(156f, view.ScrollY, 3);

        state.RemovePlacement(deep); // channel count shrinks back down to MinChannels (8)
        view.Layout();

        Assert.Equal(156f, view.ScrollY, 3); // stayed put - not auto-scrolled back up
    }

    [Fact]
    public void ScrollingPastTheRuler_ClipsKeepMovingSmoothly_NeverPinnedAtTheTop()
    {
        // A clip's block.Y is not clamped to RulerHeight: clips scrolled above the ruler keep
        // moving with the scroll and are hidden by the ruler's paint order (see Refresh),
        // rather than being pinned at the band's edge.
        var (ctx, state, view) = NewView(); // 800x400
        var track = state.AddTrack();
        var top = state.PlaceTrack(track, 0, 0); // the clip under test
        state.PlaceTrack(track, 10, 0); // forces enough lanes to actually need scrolling
        view.Layout();

        for (var i = 0; i < 8; i++)
            ctx.UpdatePointer(view, 400, 100, false, false, false, new Vector2(0, -1));
        view.Layout();

        var block = view.Blocks.Single(b => b.Placement == top);
        Assert.True(block.Computed.Y < 0); // scrolled fully past the ruler, not pinned at 18 (or 0)
    }

    [Fact]
    public void DoubleClickOnAClip_FiresOnOpenTrack()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        ProjectTrack? opened = null;
        view.OnOpenTrack = t => opened = t;

        Press(ctx, view, 10, 28);
        Release(ctx, view, 10, 28);
        Press(ctx, view, 10, 28); // within the double-click window
        Release(ctx, view, 10, 28);

        Assert.Same(track, opened);
    }

    [Fact]
    public void DoubleClick_SwappingTheViewMidDispatch_DoesNotStrandThePointerCapture()
    {
        // The EditorInterface flow: double-press on a clip opens the track, which
        // removes the arrangement from the grid area mid-dispatch. The capture on
        // the (now detached) clip block must be released, or every later pointer
        // update early-returns and the whole UI stops responding to the mouse.
        var ctx = new EditorTestContext();
        var state = new EditorState();
        var gridArea = new Panel(ctx) { Width = 800, Height = 400 };
        var view = new ArrangementView(ctx, state) { Width = 800, Height = 400 };
        var editor = new TrackEditorView(ctx, state) { Width = 800, Height = 400 };
        gridArea.AddChild(view);
        state.OnProjectChanged += view.Refresh;
        view.OnOpenTrack = t =>
        {
            state.OpenTrack(t);
            gridArea.RemoveChild(view);
            gridArea.AddChild(editor);
        };
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        gridArea.Layout();

        Press(ctx, gridArea, 10, 28);
        Release(ctx, gridArea, 10, 28);
        Press(ctx, gridArea, 10, 28); // opens the track, swapping views mid-dispatch
        Release(ctx, gridArea, 10, 28);

        Assert.Same(track, state.OpenedTrack);
        Assert.Null(ctx.CapturedElement);

        // The pointer reaches the note editor that replaced the arrangement.
        gridArea.Layout(); // the app lays out every frame
        Press(ctx, gridArea, 400, 200);
        Release(ctx, gridArea, 400, 200);
        var hit = ctx.HoverTarget;
        while (hit != null && hit != editor) hit = hit.Parent;
        Assert.Same(editor, hit);
    }

    [Fact]
    public void DoubleClick_StillFires_WhenAFrameUpdateRunsBetweenTheClicks()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        ProjectTrack? opened = null;
        view.OnOpenTrack = t => opened = t;

        // The app runs Update every frame. A plain click must not rebuild the clip
        // block, or the second press lands on a fresh element and UIContext's
        // same-element double-press check never fires.
        Press(ctx, view, 10, 28);
        Release(ctx, view, 10, 28);
        view.Update(ctx);
        Press(ctx, view, 10, 28);
        Release(ctx, view, 10, 28);

        Assert.Same(track, opened);
    }

    [Fact]
    public void SelectTool_MarqueeDrag_SelectsIntersectingClips_AndNeverPlaces()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack(); // default pattern: one 4/4 bar = 4 quarter notes
        var inside = state.PlaceTrack(track, 1, 4); // spans quarters 4..8, lane 1 (y 62..106)
        var outside = state.PlaceTrack(track, 5, 40);
        state.SelectTrack(track);
        view.Layout();
        state.ActiveTool = EditorTool.Select;

        // Box from (quarter 3, lane 0.5) to (quarter 9, lane 2): intersects `inside`'s span/lane.
        Press(ctx, view, 3 * 24, 18 + 22);
        Drag(ctx, view, 9 * 24, 18 + 88);
        Release(ctx, view, 9 * 24, 18 + 88);
        view.Update(ctx); // marquee commit runs on capture loss

        Assert.Equal([inside], state.SelectedPlacements);
        Assert.DoesNotContain(outside, state.SelectedPlacements);
        Assert.Equal(2, state.Project.Placements.Count); // the Select tool never places
    }

    [Fact]
    public void SelectTool_Marquee_SelectsAClip_EvenWhenTheBoxNeverReachesItsTopEdge()
    {
        // A lane is a whole rendered row (Channel .. Channel+1), not a point, so the channel
        // axis intersects by span like the time axis: a box that never reaches the row's top
        // edge still selects a clip it overlaps.
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 1, 4); // spans quarters 4..8, lane 1 (y 62..106)
        view.Layout();
        state.ActiveTool = EditorTool.Select;

        // Anchor at (quarter 6, lane 3) - an empty lane, off the clip's own block
        // entirely, so the press starts a marquee instead of grabbing the clip
        // directly. Cursor at (quarter 6, lane 1.5) - inside the clip's row, short of
        // its top edge (minChannel=1.5 > 1).
        Press(ctx, view, 6 * 24, 18 + 3 * 44);
        Drag(ctx, view, 6 * 24, 18 + 1.5f * 44);
        Release(ctx, view, 6 * 24, 18 + 1.5f * 44);
        view.Update(ctx);

        Assert.Equal([placement], state.SelectedPlacements);
    }

    [Fact]
    public void SelectTool_CtrlMarquee_AppendsWithoutTouchingTheExistingSelection()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var already = state.PlaceTrack(track, 0, 0);
        var toAdd = state.PlaceTrack(track, 1, 4);
        view.Layout();
        state.ActiveTool = EditorTool.Select;
        state.SetPlacementSelection([already]);
        view.WheelZooms = true; // Ctrl held

        // Anchor past `already`'s own clip (quarters 0..4) on its row, so the press
        // lands on empty canvas instead of hitting that ClipBlock directly.
        Press(ctx, view, 100, 18 + 22);
        Drag(ctx, view, 9 * 24, 18 + 88);
        Release(ctx, view, 9 * 24, 18 + 88);
        view.Update(ctx);

        Assert.Equal([already, toAdd], state.SelectedPlacements);
    }

    [Fact]
    public void SelectTool_ShiftMarquee_RemovesIntersectingClips()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var a = state.PlaceTrack(track, 1, 4);
        var b = state.PlaceTrack(track, 5, 40);
        view.Layout();
        state.ActiveTool = EditorTool.Select;
        state.SetPlacementSelection([a, b]);
        view.FineSnap = true; // Shift held

        Press(ctx, view, 3 * 24, 18 + 22);
        Drag(ctx, view, 9 * 24, 18 + 88);
        Release(ctx, view, 9 * 24, 18 + 88);
        view.Update(ctx);

        Assert.Equal([b], state.SelectedPlacements);
    }

    [Fact]
    public void SelectTool_EmptyMarquee_ClearsTheSelection()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 1, 4);
        view.Layout();
        state.ActiveTool = EditorTool.Select;
        state.SetPlacementSelection([placement]);

        // A box far from any clip.
        Press(ctx, view, 700, 300);
        Drag(ctx, view, 750, 320);
        Release(ctx, view, 750, 320);
        view.Update(ctx);

        Assert.Empty(state.SelectedPlacements);
    }

    [Fact]
    public void SelectTool_ClickOnAClip_ReplacesSelection_WithoutStartingADrag()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 1, 4);
        view.Layout();
        state.ActiveTool = EditorTool.Select;

        Press(ctx, view, 110, 78); // the clip's cell (see PressOnAClip_..)
        Drag(ctx, view, 134, 122); // would move it under the Draw tool
        Release(ctx, view, 134, 122);

        Assert.Equal([placement], state.SelectedPlacements);
        Assert.Equal(4, placement.StartQuarterNotes); // never moved
        Assert.Equal(1, placement.Channel);
    }

    [Fact]
    public void SelectTool_CtrlClickOnAClip_AppendsWithoutToggling()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var a = state.PlaceTrack(track, 1, 4);
        var b = state.PlaceTrack(track, 2, 20);
        view.Layout();
        state.ActiveTool = EditorTool.Select;
        state.SetPlacementSelection([a]);
        view.WheelZooms = true; // Ctrl held

        Click(ctx, view, 110, 78); // `a` again: already selected, append is a no-op, not a toggle
        Assert.Equal([a], state.SelectedPlacements);

        Click(ctx, view, (float)(20 * 24) + 14, 18 + 2 * 44 + 5); // `b`'s cell
        Assert.Equal([a, b], state.SelectedPlacements);
    }

    [Fact]
    public void DeleteKey_RemovesTheWholeMultiSelection_AsOneUndoEntry()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var a = state.PlaceTrack(track, 1, 4);
        var b = state.PlaceTrack(track, 2, 20);
        view.Layout();
        Press(ctx, view, 700, 300); // focuses the view without hitting either clip
        Release(ctx, view, 700, 300);
        state.SetPlacementSelection([a, b]);

        ctx.DispatchKeyDown(new KeyboardKeyEventArgs(Keys.Delete, 0, 0, false));

        Assert.Empty(state.Project.Placements);
        state.Undo(); // one Ctrl+Z restores both
        Assert.Equal([a, b], state.Project.Placements);
    }

    [Fact]
    public void CtrlA_SelectsEveryPlacement()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var a = state.PlaceTrack(track, 0, 0);
        var b = state.PlaceTrack(track, 1, 4);
        view.Layout();
        Press(ctx, view, 700, 300); // focuses the view
        Release(ctx, view, 700, 300);

        ctx.DispatchKeyDown(new KeyboardKeyEventArgs(Keys.A, 0, KeyModifiers.Control, false));

        Assert.Equal([a, b], state.SelectedPlacements);
    }

    [Fact]
    public void CtrlCV_CopiesAndPastesTheSelection_ThroughTheFocusedView()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        var placement = state.PlaceTrack(track, 1, 4);
        view.Layout();
        Press(ctx, view, 700, 300); // focuses the view
        Release(ctx, view, 700, 300);
        state.SetPlacementSelection([placement]);

        ctx.DispatchKeyDown(new KeyboardKeyEventArgs(Keys.C, 0, KeyModifiers.Control, false));
        ctx.DispatchKeyDown(new KeyboardKeyEventArgs(Keys.V, 0, KeyModifiers.Control, false));

        Assert.Equal(2, state.Project.Placements.Count);
        Assert.Equal([placement, state.SelectedPlacement!], state.Project.Placements);
    }

    [Fact]
    public void AClipBlock_IsClippedToTheLanesBelowTheRuler()
    {
        // Refresh re-adds the ruler after the clip blocks so it paints over them, but that
        // only orders siblings inside one Index layer. A ClipBlock's track name Label sits a
        // layer deeper, and deeper layers render last, so the names need a clip rect of their
        // own to stay out of the ruler band.
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        // Only the name needs it: the clip's own fill is batched with the grid lines, under
        // the ruler by layer. The names are a batch of their own, queued past every child.
        var clip = view.ClipLabels.ClipRect;
        Assert.NotNull(clip);
        Assert.Equal((int)ArrangementView.RulerHeight, clip.Value.Y); // ruler band excluded
        Assert.Equal(390, clip.Value.W); // and never into the horizontal scroll bar's gutter
    }

    [Fact]
    public void AClipName_IsClippedToItsOwnClipsBox_AndReclipsAsTheZoomMovesIt()
    {
        // The batch's scissor bounds the whole pool at once, so it cannot stop one name
        // running over the clip beside it - that needs the per-slot box, which has to
        // follow its clip every time the zoom or the scroll moves one.
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        AssertBoxedInItsClip();

        view.PixelsPerQuarter *= 4;
        view.Layout();

        AssertBoxedInItsClip();
        return;

        void AssertBoxedInItsClip()
        {
            // The name lives in the tile's 18 px strip, inset from its sides.
            var slot = view.ClipLabels.Slots[0];
            var tile = view.TileOf(view.Blocks[0]) + new Vector4(view.Computed.AbsoluteX, view.Computed.AbsoluteY, 0, 0);
            var padding = slot.X - tile.X; // ClipPadding, the view's own private business

            Assert.NotEqual(Vector4.Zero, slot.Clip); // all-zero reads as "unclipped" in the shader
            Assert.Equal(new Vector4(tile.X + padding, tile.Y, tile.X + tile.Z - padding, tile.Y + 18), slot.Clip);
        }
    }

    [Fact]
    public void RecoloringATrack_RepaintsItsClips_FromThePalette()
    {
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        Assert.Equal(view.ClipColor, view.FillOf(view.Blocks[0]));

        // The state change refreshes the view through the wiring NewView set up.
        state.SetTrackColor(track, 2);
        view.Layout();

        Assert.NotEmpty(view.ClipPalette);
        Assert.Equal(view.ClipPalette[2], view.FillOf(view.Blocks[0]));

        // Past the palette's end wraps rather than throwing - a retuned palette must not
        // break a project colored against a longer one.
        state.SetTrackColor(track, view.ClipPalette.Length + 1);
        view.Layout();
        Assert.Equal(view.ClipPalette[1], view.FillOf(view.Blocks[0]));

        state.SetTrackColor(track, null);
        view.Layout();
        Assert.Equal(view.ClipColor, view.FillOf(view.Blocks[0]));
    }

    [Fact]
    public void SelectingAClip_LiftsItsOwnColor_RatherThanReplacingIt()
    {
        var (ctx, state, view) = NewView();
        var track = state.AddTrack();
        state.SetTrackColor(track, 3);
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        var resting = view.FillOf(view.Blocks[0]);
        Assert.Equal(view.ClipPalette[3], resting);

        Press(ctx, view, 10, 30); // the clip starts at x 0 on lane 0
        Release(ctx, view, 10, 30);
        view.Layout();

        var selected = view.FillOf(view.Blocks[0]);
        Assert.True(state.SelectedPlacements.Count == 1, "the press did not select the clip");

        // Brighter on every channel.
        Assert.True(selected.X > resting.X && selected.Y > resting.Y && selected.Z > resting.Z,
            $"{selected} is not brighter than {resting}");
        Assert.Equal(resting.W, selected.W);

        // Still recognizably the same color: the channels keep their order against each
        // other, which a fixed selection shade would flatten away.
        Assert.Equal(resting.X.CompareTo(resting.Y), selected.X.CompareTo(selected.Y));
        Assert.Equal(resting.Y.CompareTo(resting.Z), selected.Y.CompareTo(selected.Z));

        // A differently colored track lifts to a different shade - the whole point of
        // deriving it instead of painting one fixed selection color.
        var other = state.AddTrack();
        state.SetTrackColor(other, 0);
        state.PlaceTrack(other, 1, 0);
        view.Layout();
        Assert.NotEqual(selected, view.ColorOf(other, true));
    }

    [Fact]
    public void EveryClipFill_CarriesItsLabel_AtRestAndSelected()
    {
        var (_, _, view) = NewView();

        // 3:1 is WCAG AA for large text and UI components - the bar a 13px semibold name
        // over a colored block has to clear. The guard on the sheet's one label color: if
        // a palette entry is ever retuned dark enough to fail here, the arrangement needs
        // the light shade back (per fill, or for the lot), not a quietly unreadable clip.
        foreach (var fill in view.ClipPalette.Append(view.ClipColor))
        foreach (var shade in new[] { fill, Lift(fill) })
            Assert.True(Contrast(view.ClipLabelColor, shade) >= 3f,
                $"{shade} carries its label at only {Contrast(view.ClipLabelColor, shade):0.00}:1");
        return;

        // Mirrors ArrangementView's own selected lift - deliberately a second
        // implementation, so a change to either one has to be meant.
        static Vector4 Lift(Vector4 color)
        {
            return new Vector4(Vector3.Lerp(color.Xyz, Vector3.One, 0.16f), color.W);
        }

        static float Contrast(Vector4 text, Vector4 background)
        {
            var (a, b) = (Luminance(text), Luminance(background));
            return (Math.Max(a, b) + 0.05f) / (Math.Min(a, b) + 0.05f);
        }

        static float Luminance(Vector4 color)
        {
            static float Linear(float c)
            {
                return c <= 0.03928f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
            }

            return 0.2126f * Linear(color.X) + 0.7152f * Linear(color.Y) + 0.0722f * Linear(color.Z);
        }
    }

    [Fact]
    public void AClip_IsATileCentredInItsLane_HitAcrossTheWholeLane()
    {
        var (_, state, view) = NewView();
        var track = state.AddTrack();
        state.PlaceTrack(track, 1, 4);
        view.Layout();

        // Lane 1's line is its first pixel; the clip starts on quarter 4's pixel.
        var block = view.Blocks[0];
        var start = 4 * view.PixelsPerQuarter;
        var laneTop = ArrangementView.RulerHeight + ArrangementView.DefaultLaneHeight;
        var width = (float)(track.DurationMinutes() * state.Project.RootTiming.BPM * view.PixelsPerQuarter);
        Assert.Equal(new Vector4(start + 2, laneTop + 2, width - 3, 41), view.TileOf(block));
        Assert.Equal(new Vector4(start + 1, laneTop + 1, width - 1, 43),
            new Vector4(block.Computed.X, block.Computed.Y, block.Computed.Width, block.Computed.Height));

        // Selected, the ring outlines that whole lane span.
        state.SelectPlacement(state.Project.Placements[0]);
        view.Layout();
        var (rect, color) = view.RingOf(block);
        Assert.Equal(view.SelectionRingColor, color);
        Assert.Equal(new Vector4(block.Computed.AbsoluteX, block.Computed.AbsoluteY, block.Computed.Width,
            block.Computed.Height), rect);
        // And the body under the strip is the strip's color sunk halfway toward the grid.
        var strip = view.FillOf(block);
        Assert.Equal(new Vector4(Vector3.Lerp(strip.Xyz, view.GridColor.Xyz, 0.5f), strip.W), view.BodyOf(block));
    }

    [Fact]
    public void PressingAClip_AndReleasingWithoutMoving_LeavesItWhereItWas()
    {
        var (ctx, state, view) = NewView();
        var placement = state.PlaceTrack(state.AddTrack(), 0, 4);
        view.Layout();

        var block = view.Blocks[0];
        var (x, y) = (block.Computed.AbsoluteX + 1, block.Computed.AbsoluteY + 10);
        Press(ctx, view, x, y);
        Drag(ctx, view, x, y);
        Release(ctx, view, x, y);

        Assert.Equal(4, placement.StartQuarterNotes);
        Assert.Equal(0, placement.Channel);
    }

    [Fact]
    public void APianoRollClip_ShowsItsNotesInMiniature_AndAnEmptyOneShowsNone()
    {
        var (_, state, view) = NewView();
        var empty = state.AddTrack();
        state.PlaceTrack(empty, 0, 0);
        view.Layout();
        Assert.Empty(view.MiniatureMarks);

        var track = state.AddTrack();
        var instrument = state.AddInstrument("boom");
        state.AddNote(track.Segments[0], 0, instrument, 12);
        state.AddNote(track.Segments[0], 4, instrument, 0).Volume = 0;
        state.PlaceTrack(track, 1, 0);
        view.Layout();

        // One dash per note, the highest value on the body's top row and the lowest on its
        // last, a silent one still faintly there.
        var tile = view.TileOf(view.Blocks[1]);
        var marks = view.MiniatureMarks;
        Assert.Equal(2, marks.Count);
        Assert.Equal(tile.Y + 22, marks[0].Rect.Y);
        Assert.Equal(tile.Y + 34, marks[1].Rect.Y);
        Assert.Equal(tile.X + view.PixelsPerQuarter, marks[1].Rect.X); // step 4 is a quarter in
        Assert.Equal(1f, marks[0].Color.W);
        Assert.Equal(0.35f, marks[1].Color.W, 3);

        // A playhead-only layout reuses them, but a selection relights them and a zoom moves them.
        var resting = marks[0].Color;
        view.PlayheadQuarters = 1;
        view.Layout();
        Assert.Equal(resting, view.MiniatureMarks[0].Color);
        state.SelectPlacement(state.Project.Placements[1]);
        view.Layout();
        Assert.True(view.MiniatureMarks[0].Color.X > resting.X, "the selected clip's miniature did not lift");
        view.PixelsPerQuarter *= 2;
        view.InvalidateLayout();
        view.Layout();
        Assert.Equal(tile.X + view.PixelsPerQuarter, view.MiniatureMarks[1].Rect.X);
    }

    [Fact]
    public void AFaithfulClip_ShowsOneMarkPerBeat_InItsFirstSoundsColor()
    {
        var (_, state, view) = NewView();
        var track = (FaithfulTrack)state.AddTrack(TrackKind.Faithful);
        Instrument Sound(string name)
        {
            var instrument = state.AddInstrument(name);
            state.SetInstrumentSounds(instrument, [new InstrumentSound { Sound = name }]);
            return instrument;
        }

        var (boom, bong, harp) = (Sound("boom"), Sound("bong"), Sound("noteblock_harp"));
        foreach (var tdw in new[] { "!speed@240", "!bg@#ff0000,0", "!divider" })
            state.AppendItem(track, FaithfulItem.Parse(tdw)!);
        // A three-sound "!combine" stack is one beat; the next sound is another.
        state.AppendItem(track, FaithfulItem.Sound(boom));
        state.AppendItem(track, FaithfulItem.Parse("!combine")!);
        state.AppendItem(track, FaithfulItem.Sound(bong));
        state.AppendItem(track, FaithfulItem.Parse("!combine")!);
        state.AppendItem(track, FaithfulItem.Sound(harp));
        state.AppendItem(track, FaithfulItem.Sound(bong));
        state.PlaceTrack(track, 0, 0);
        view.Layout();

        // The actions write nothing; each beat is the first sound played on it.
        var marks = view.MiniatureMarks;
        Assert.Equal(2, marks.Count);
        Assert.Equal(TrackEditorView.PaletteColor("boom", view.SoundPalette), marks[0].Color);
        Assert.Equal(TrackEditorView.PaletteColor("bong", view.SoundPalette), marks[1].Color);
        Assert.True(marks[1].Rect.X > marks[0].Rect.X);
        Assert.Equal(6, marks[0].Rect.W);
    }
}
