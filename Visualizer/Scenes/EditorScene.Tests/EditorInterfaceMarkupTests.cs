using EditorScene.Scenes;
using EditorScene.Scenes.Components;
using EditorScene.State;
using EditorScene.Scenes.Views;
using Sundex.Components.Abstractions;
using Sundex.Components.Panels;

// UIContext stores its providers in static fields (see Sundex.Components.Tests),
// so this suite must also run sequentially.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace EditorScene.Tests;

/// <summary>
///     Headless smoke test of the editor's root document. Its classes, tags and handles are
///     checked when it compiles; what's left is that the build fills every handle the editor
///     reads and that the C# views take their regions' places.
/// </summary>
public class EditorInterfaceMarkupTests
{
    private readonly EditorTestContext _context = new();

    [Fact]
    public void Root_AssignsEveryHandle()
    {
        var markup = _context.EditorMarkup();
        new Markup.EditorInterface(markup).Create();

        var unset = typeof(EditorInterface)
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                           System.Reflection.BindingFlags.NonPublic)
            .Where(property => property.PropertyType.IsAssignableTo(typeof(UIElement)))
            .Where(property => property.GetValue(markup.Context) == null)
            .Select(property => property.Name);

        Assert.Empty(unset);
    }

    /// <summary>
    ///     A view swapped in for a region keeps the class it set on itself, takes the region's
    ///     after it, and is styled through both by the document's sheet. Both halves are
    ///     load-bearing and neither is visible from the markup: the grid's line and block colors
    ///     are settings on the view (class note-canvas, set in its constructor).
    /// </summary>
    [Fact]
    public void AViewFillingARegion_KeepsItsOwnClass_AndIsStyledThroughIt()
    {
        var markup = _context.EditorMarkup();
        var panel = (FlexPanel)new Markup.TrackEditorPanel(markup).Create();
        var slot = markup.Context.TrackEditorSlot;
        var index = panel.Children.IndexOf(slot);

        var view = Placeholder.Fill(slot, new TrackEditorView(_context, new EditorState()));

        Assert.Same(view, panel.Children[index]);
        Assert.Same(panel, view.Parent);
        // grid-view from the markup, note-canvas from the constructor - in that order.
        Assert.Equal(["note-canvas", "grid-view"], view.Classes);
        Assert.NotEqual(default, view.StepLineColor);
        Assert.NotEmpty(view.SoundPalette);
    }
}
