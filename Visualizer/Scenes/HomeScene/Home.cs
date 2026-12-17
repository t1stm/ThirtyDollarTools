using System.Diagnostics;
using HomeScene.Scenes;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Common.Input;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Shared;
using Shared.Updates;
using Sundex.Components.Abstractions;
using Sundex.Components.Panels;
using Sundex.Engine;
using Sundex.Engine.Renderer.Attributes;
using Sundex.Engine.Scenes;
using Sundex.Engine.Scenes.Arguments;
using Sundex.Engine.Input;

namespace HomeScene;

[PreloadGraphicsContext]
public class Home : Scene, IFadeInScene
{
    private const string DownloadPage = "https://t1stm.github.io/ThirtyDollarTools/#download";

    private readonly DollarStoreCamera _camera;
    private readonly Func<bool> _checkingForUpdates;
    private readonly string _soundImages;
    private readonly string _version;

    private UIContext _context;
    private HomeInterface _homeInterface;

    private CursorType _cursorType = CursorType.Default;
    private Vector2 _lastScale = Vector2.One;
    private bool _updateNoteShown;

    /// <summary>Built on the first click and kept, so reopening fetches nothing and keeps the scroll.</summary>
    private UpdateDialog? _updateDialog;

    /// <param name="checkingForUpdates">
    ///     Whether the update check runs. When it does, the "check regularly" line is dropped
    ///     and replaced by whatever the check finds. Must stay a callback: this scene is built
    ///     during the boot, before the setting has been answered or the settings screen can
    ///     change it, so a copy taken here would be stale.
    /// </param>
    /// <param name="soundImages">The folder the sounds' icons are in once the loading screen is done.</param>
    public Home(GameRuntime runtime, string version, Func<bool> checkingForUpdates, string soundImages) : base(runtime)
    {
        _soundImages = soundImages;
        _checkingForUpdates = checkingForUpdates;
        _version = version;
        var clientSize = runtime.ClientSize;
        if (runtime.TryGetScreenScale(out var scaleX, out var scaleY))
            _lastScale = new Vector2(scaleX, scaleY);

        _camera = new DollarStoreCamera(Vector3.Zero, clientSize);
        _context = NewContext();
        _homeInterface = BuildInterface(_context);
    }

    private UIContext NewContext()
    {
        return new UIContext
        {
            Camera = _camera,
            PixelScale = _lastScale,
            RequestCursor = type => _cursorType = type
        };
    }

    private HomeInterface BuildInterface(UIContext context)
    {
        var ui = new HomeInterface(context,
            () => { Runtime.SceneManager.TransitionTo("visualizer"); },
            () => { Runtime.SceneManager.TransitionTo("editor"); },
            () => { Runtime.SceneManager.TransitionTo("settings"); });

        ui.VersionLabel.SetTextContents(_version);

        // Nothing to say while the check is still out: the markup's line tells a build that
        // isn't checking where to look, and would be wrong here.
        ui.UpdateLabel.Visible = !_checkingForUpdates();
        return ui;
    }

    public override void ReloadUI()
    {
        var context = NewContext();
        var ui = BuildInterface(context);

        // Update() writes the note only on the edge, so a rebuilt tree has to be flagged as
        // not yet carrying it.
        ui.Alpha = _homeInterface.Alpha;
        ui.ShowSounds(_soundImages);
        _updateNoteShown = false;
        _updateDialog = null;

        _context = context;
        _homeInterface = ui;
        Resize(Runtime.ClientSize.X, Runtime.ClientSize.Y);
    }

    /// <summary>
    ///     Scene-wide opacity, driven from 0 to 1 by the loading screen as it fades itself
    ///     off over this one. 1 on every later entry.
    /// </summary>
    public float InterfaceAlpha
    {
        get => _homeInterface.Alpha;
        set => _homeInterface.Alpha = value;
    }

    public override void Initialize(InitArguments initArguments)
    {
    }

    public override void Start()
    {
    }

    public override void Render(RenderArguments renderArgs)
    {
        _context.Render(renderArgs.Commands);
    }

    public override void TransitionedTo()
    {
        _homeInterface.ShowSounds(_soundImages);
        _homeInterface.PlayIntro();
        Runtime.OnWindowActionUnavailable = (title, message) =>
            MessageDialog.Show(_context, _homeInterface.RootPanel, title, message);
    }

    public override void Update(UpdateArguments updateArgs)
    {
        _cursorType = CursorType.Default;
        _homeInterface.Update(_context);

        // The check starts on the loading screen but can land after this scene is built, so
        // the note is written when it does. Nothing is written while it is still running, or
        // when it found nothing newer. Nor during the entrance fade, which sets the label's colour:
        // a colour set from code beats a class, so the note would never turn amber.
        if (!_updateNoteShown)
            _homeInterface.UpdateLabel.Visible = !_checkingForUpdates();

        if (!_updateNoteShown && _homeInterface.Alpha >= 1f &&
            (UpdateChecker.Available is not null || UpdateChecker.Failed))
        {
            _updateNoteShown = true;
            var available = UpdateChecker.Available;

            _homeInterface.UpdateLabel.SetTextContents(available != null
                ? $"{available.TagName} is out - see what's new"
                : "Update check failed. See the log for details.");
            // The site's downloads, for the pointer and underline; a failed check names nothing to
            // open. The click goes to the dialog, whose primary button opens the same page.
            _homeInterface.UpdateLabel.Url = available != null ? DownloadPage : string.Empty;
            if (available != null) _homeInterface.UpdateLabel.OnClick = _ => OpenUpdateDialog();
            _homeInterface.UpdateLabel.SetClass("note-attention", available is not null);
            _homeInterface.UpdateLabel.Visible = true;
        }

        var cursor = _cursorType switch
        {
            CursorType.Default => MouseCursor.Default,
            CursorType.Pointer => MouseCursor.PointingHand,
            CursorType.Text => MouseCursor.IBeam,
            CursorType.ResizeX => MouseCursor.ResizeEW,
            CursorType.ResizeY => MouseCursor.ResizeNS,
            _ => MouseCursor.Default
        };

        if (Runtime.Host.Cursor != cursor)
            Runtime.Host.Cursor = cursor;
    }

    private void OpenUpdateDialog()
    {
        if (UpdateChecker.Build is not { } build) return;

        var stopwatch = Stopwatch.StartNew();
        _updateDialog ??= new UpdateDialog(_context, UpdateChecker.Releases, build, DownloadPage);
        if (_updateDialog.IsOpen) return;

        _homeInterface.RootPanel.AddChild(_updateDialog.Modal);
        Logger.Debug("[Home] Update dialog opened in {Elapsed} ms", stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    ///     With the update dialog open, the order of the editor's dialogs: Esc, then the dialog's own
    ///     keys, then Enter. Otherwise the keys on the screen's own chips, once it is fully up.
    /// </summary>
    public override void KeyDown(KeyboardKeyEventArgs e)
    {
        if (_context.DispatchKeyDown(e)) return;
        if (_updateDialog is not { IsOpen: true, Modal: var modal })
        {
            if (_homeInterface.Alpha >= 1f && e is { IsRepeat: false, Modifiers: 0 } &&
                !_homeInterface.RootPanel.Children.Any(child => child is ModalLayer))
                _homeInterface.HandleKey(e.Key);
            return;
        }

        if (e.Key == Keys.Escape)
        {
            modal.OnDismissRequested?.Invoke(modal);
            return;
        }

        if (modal.HandleKeyDown(e)) return;

        // Once per press: a held key would open the browser again and again.
        if (e.Key is Keys.Enter or Keys.KeyPadEnter && !e.IsRepeat) modal.OnConfirmRequested?.Invoke(modal);
    }

    public override void Resize(int w, int h)
    {
        float width = w;
        float height = h;
        if (Runtime.TryGetScreenScale(out var scaleX, out var scaleY))
        {
            width /= scaleX;
            height /= scaleY;
            _lastScale = new Vector2(scaleX, scaleY);
        }

        _camera.Viewport = new Vector2i((int)width, (int)height);
        _camera.UpdateMatrix();
        _context.PixelScale = _lastScale;

        _homeInterface.Resize();
    }

    public override void Shutdown()
    {
    }

    public override void FileDrop(string[] locations)
    {
    }

    public override void Keyboard(KeyboardInput state)
    {
    }

    public override void Mouse(PointerInput mouseState, KeyboardInput keyboardState)
    {
        // Nothing is clickable until the screen is fully up: this scene renders under the
        // loading screen for the length of the entrance fade.
        if (_homeInterface.Alpha < 1f) return;
        _homeInterface.MouseEvent(mouseState, _lastScale);
    }
}
