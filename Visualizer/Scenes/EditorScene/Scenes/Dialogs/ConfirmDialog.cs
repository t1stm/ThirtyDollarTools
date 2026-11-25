using Sundex.Components.Abstractions;
using Sundex.Components.Labels;
using Sundex.Components.Panels;
using Sundex.Markup;

namespace EditorScene.Scenes.Dialogs;

/// <summary>
///     A generic yes/no confirmation form (ModalLayer content) for destructive actions.
///     Pure view - the owner decides what "confirm" does and closes the modal itself.
///     The tree is ConfirmDialog.snx.xml; the caller-supplied text and class are applied here.
/// </summary>
public sealed class ConfirmDialog
{
    /// <param name="title">The question: "Delete “Drums”?".</param>
    /// <param name="message">What saying yes does: "This removes it from every note that uses it."</param>
    /// <param name="confirmClass">
    ///     The confirm button's fill, as one of Controls.snx.ss's dialog-button classes;
    ///     destructive red by default.
    /// </param>
    public ConfirmDialog(UIContext context, string title, string message, string confirmLabel = "Delete",
        string confirmClass = "dialog-button-danger")
    {
        new Markup.ConfirmDialog(new SundexContext<ConfirmDialog>(context, this)).Create();

        TitleLabel.SetTextContents(title);
        MessageLabel.SetTextContents(message);
        ConfirmButton.Label.SetTextContents(confirmLabel);
        ConfirmButton.SetClass(confirmClass, true);

        // After the fill class: the chip's shade is picked from it.
        KeyChip.Add(CancelButton, "Esc");
        KeyChip.Add(ConfirmButton, "Enter");
    }

    /// <summary>The dialog's root - what the owner mounts into a ModalLayer.</summary>
    public FlexPanel Element { get; internal set; } = null!;

    public Button ConfirmButton { get; internal set; } = null!;
    public Button CancelButton { get; internal set; } = null!;

    internal Label TitleLabel { get; set; } = null!;
    internal Label MessageLabel { get; set; } = null!;
}
