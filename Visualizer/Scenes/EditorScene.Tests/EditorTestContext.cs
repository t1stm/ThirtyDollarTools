using EditorScene.State;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using EditorScene.Scenes;
using EditorScene.Scenes.Layout;
using OpenTK.Mathematics;
using Sundex.Markup;
using Serilog;
using Shared;
using Sundex.Components.Abstractions;
using Sundex.Testing;
using Sundex.Engine.AssetManagement;
using Sundex.Engine.AssetManagement.Types.Asset;
using Sundex.Engine.Renderer.Abstract;
using Sundex.Core;
using Sundex.Style.DSL;

namespace EditorScene.Tests;

/// <summary>
///     Headless UIContext over the EditorScene assembly's embedded assets, with the
///     shared mock font/text providers from Sundex.Components.Tests.
/// </summary>
public class EditorTestContext : TestUIContext
{

    [SetsRequiredMembers]
    public EditorTestContext()
        : base(new LoggerConfiguration().CreateLogger(),
            [typeof(EditorInterface).Assembly, SharedAssembly.Assembly, Assembly.GetExecutingAssembly()])
    {
        Camera = new DollarStoreCamera(Vector3.Zero, new Vector2i(1920, 1080));
    }

    /// <summary>An atlas store over these assets; it holds no sound images, so icons come out empty.</summary>
    public Shared.Atlases.AtlasStore NewAtlasStore()
    {
        return new Shared.Atlases.AtlasStore((AssetProvider)AssetProvider, new LoggerConfiguration().CreateLogger());
    }

    /// <summary>
    ///     The editor's real stylesheet, imports and all. Components under test are built
    ///     the way <see cref="EditorInterface" /> builds them - detached, then styled - so
    ///     anything asserting a size, a color or a corner has to apply this first, or it is
    ///     measuring an unstyled element. <see cref="Styled{T}" /> does both.
    /// </summary>
    public static StyleSheet Styles { get; } = LoadStyles();

    /// <summary>Applies <see cref="Styles" /> to a freshly built component and returns it.</summary>
    public static T Styled<T>(T element) where T : UIElement
    {
        element.ApplyStyleSheet(Styles);
        return element;
    }

    /// <summary>
    ///     What builds the editor's 2.0 documents (EditorInterface and the ones it nests) on
    ///     their own. They only assign the handles to <see cref="EditorInterface" />'s
    ///     properties, so they take an instance whose constructor never ran: a real one needs
    ///     a workflow, audio and a GL context. Read the handles off <c>Context</c>.
    /// </summary>
    public SundexContext<EditorInterface> EditorMarkup()
    {
        return new SundexContext<EditorInterface>(this,
            (EditorInterface)RuntimeHelpers.GetUninitializedObject(typeof(EditorInterface)));
    }

    /// <summary>
    ///     An <see cref="InspectorPanel" /> over a standalone InspectorShell build, as
    ///     EditorInterface makes it from the shell's handles. The shell's own &lt;style&gt;
    ///     styles it as it is built, so no <see cref="Styled{T}" /> call is needed on top.
    /// </summary>
    public InspectorPanel NewInspector(EditorState state)
    {
        var markup = EditorMarkup();
        new Markup.InspectorShell(markup).Create();
        var shell = markup.Context;
        return new InspectorPanel(this, state,
            shell.InspectorPanelElement, shell.InspectorRows, shell.InspectorStatusBar, shell.InspectorStatusLabel);
    }

    private static StyleSheet LoadStyles()
    {
        var provider = new AssetProvider(new LoggerConfiguration().CreateLogger(),
            [typeof(EditorInterface).Assembly, SharedAssembly.Assembly]);

        string Read(string path)
        {
            using var stream = provider.Load<AssetStream, AssetInfo>(new AssetInfo { Location = path }).Stream;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        return new StyleSheet(StyleParser.Parse(Read("Scenes/Layout/Editor Interface/EditorInterface.snx.ss"), Read));
    }

    /// <summary>
    ///     The render layer a renderable is actually queued at, or -1 if it isn't queued
    ///     anywhere - for asserting a hidden-then-shown element re-queued at its correct depth
    ///     instead of staying stuck at its stale construction-time layer.
    /// </summary>
    public int LayerOf(IRenderable renderable)
    {
        for (var i = 0; i < LayeredRenderQueue.Count; i++)
            if (LayeredRenderQueue[i].Any(r => ReferenceEquals(r, renderable)))
                return i;
        return -1;
    }

    /// <summary>
    ///     Every queued renderable that would actually issue a draw call this frame -
    ///     <see cref="UIContext.Render" />'s three culls (invisible, zero scale, empty clip
    ///     rect) applied without a GL context. One entry is one draw call: a batch counts
    ///     once no matter how many instances it holds.
    /// </summary>
    public List<IRenderable> DrawCalls()
    {
        var drawn = new List<IRenderable>();
        foreach (var queue in LayeredRenderQueue)
        foreach (var renderable in queue)
        {
            if (renderable is Renderable { IsVisible: false }) continue;
            if (renderable is Renderable { Scale: var scale } && (scale.X <= 0 || scale.Y <= 0)) continue;
            if ((renderable as IClippable)?.ClipRect is { } clip && (clip.Z <= clip.X || clip.W <= clip.Y)) continue;
            drawn.Add(renderable);
        }

        return drawn;
    }
}