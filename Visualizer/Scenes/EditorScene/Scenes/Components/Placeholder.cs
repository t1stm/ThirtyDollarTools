using Sundex.Components.Abstractions;
using Sundex.Components.Panels;

namespace EditorScene.Scenes.Components;

/// <summary>
///     Puts a view built in C# where a markup document has a <c>&lt;region ref="…"/&gt;</c> for it.
///     A 2.0 document builds each tag with a UIContext alone, so a view that needs the editor's
///     state or the atlas store can't be a tag; the region marks its place instead.
/// </summary>
public static class Placeholder
{
    /// <summary>
    ///     Swaps <paramref name="view" /> in for <paramref name="region" />: same parent, same
    ///     position among its siblings, and the region's id and classes, so the tree is the one
    ///     the document spells out. The parent's sheet styles the view as it comes in.
    /// </summary>
    public static T Fill<T>(Region region, T view) where T : UIElement
    {
        var parent = (Panel)region.Parent!;
        if (region.ID.Length > 0) view.ID = region.ID;
        foreach (var name in region.Classes) view.Classes.Add(name);

        var children = parent.Children;
        children[children.IndexOf(region)] = view;
        // The setter parents and styles the newcomer, as AddChild would.
        parent.Children = children;
        region.Parent = null;
        return view;
    }
}
