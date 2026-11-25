using OpenTK.Windowing.Common;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Sundex.Components.Abstractions;
using Sundex.Components.Inputs;
using Sundex.Components.Labels;
using Sundex.Components.Panels;
using Sundex.Markup;
using ThirtyDollarConverter.Editor;

namespace EditorScene.Scenes.Dialogs;

/// <summary>The two things the export dialog can write.</summary>
public enum ExportFormat
{
    Tdw,
    Wav
}

/// <summary>
///     The export form (ModalLayer content): pick a format (a click, or 1 and 2), then its
///     options - the <see cref="SequenceStyle" /> cosmetics for a .tdw, what goes into the file for
///     a .wav - and one export action named after the format. Pure form - the owner handles file
///     dialogs and the actual writing. The tree is ExportDialog.snx.xml; the input bounds and the
///     format swap are here.
/// </summary>
public sealed class ExportDialog
{
    public ExportDialog(UIContext context)
    {
        new Markup.ExportDialog(new SundexContext<ExportDialog>(context, this)).Create();

        DividerEveryBars.Min = 0;
        DividerEveryBars.Max = 1024;
        DividerEveryBars.Unit = "bars";

        MigrateToStop.Value = new SequenceStyle().MigrateToStop;
        MigrateToStop.Min = 1;
        MigrateToStop.Max = 4096;
        MigrateToStop.AllowNull = true;
        MigrateToStop.Unit = "pauses";

        // A checkbox builds its own label, so markup cannot put a class on it; the class goes on
        // here, and restyles the label from the sheet the tree's own style pass gave it.
        DividerOnSpeedChanges.Label.SetClass("muted-check-label", true);

        KeyChip.Add(CancelButton, "Esc");
        KeyChip.Add(ExportButton, "Enter");

        TdwCard.UpdateCursorOnHover = true;
        WavCard.UpdateCursorOnHover = true;
        TdwCard.OnClick = _ => Format = ExportFormat.Tdw;
        WavCard.OnClick = _ => Format = ExportFormat.Wav;
        Options.RemoveChild(WavOptions);
    }

    /// <summary>The dialog's root - what the owner mounts into a ModalLayer.</summary>
    public FlexPanel Element { get; internal set; } = null!;

    /// <summary>Beside the title: the project being exported.</summary>
    public Label ProjectLabel { get; internal set; } = null!;

    public NumericInput DividerEveryBars { get; internal set; } = null!;
    public Checkbox DividerOnSpeedChanges { get; internal set; } = null!;
    public NumericInput MigrateToStop { get; internal set; } = null!;

    /// <summary>Exports in <see cref="Format" />; its label names it.</summary>
    public Button ExportButton { get; internal set; } = null!;

    public Button CancelButton { get; internal set; } = null!;
    public Button CloseButton { get; internal set; } = null!;

    /// <summary>
    ///     The "not exported" note for wave reference tracks. The owner removes it when the
    ///     project holds none, so it is never a line of text about something that isn't there.
    /// </summary>
    public FlexPanel WaveNote { get; internal set; } = null!;

    internal FlexPanel Options { get; set; } = null!;
    internal FlexPanel TdwCard { get; set; } = null!;
    internal FlexPanel TdwOptions { get; set; } = null!;
    internal FlexPanel WavCard { get; set; } = null!;
    internal FlexPanel WavOptions { get; set; } = null!;
    internal Label WavLength { get; set; } = null!;
    internal Label WavTracks { get; set; } = null!;

    /// <summary>The chosen format: picks its card, shows its options and names the export action.</summary>
    public ExportFormat Format
    {
        get;
        set
        {
            if (field == value) return;
            field = value;

            var tdw = value == ExportFormat.Tdw;
            TdwCard.SetClass("export-card-idle", !tdw);
            TdwCard.SetClass("export-card-selected", tdw);
            WavCard.SetClass("export-card-idle", tdw);
            WavCard.SetClass("export-card-selected", !tdw);

            Options.RemoveChild(tdw ? WavOptions : TdwOptions);
            Options.AddChild(tdw ? TdwOptions : WavOptions);
            ExportButton.Value = tdw ? "Export .tdw…" : "Export .wav…";
        }
    } = ExportFormat.Tdw;

    /// <summary>The audio's track count, for the .wav options.</summary>
    public void SetTracks(int count)
    {
        WavTracks.SetTextContents(count == 1 ? "1, alone in the file" : $"{count}, mixed into one file");
    }

    /// <summary>
    ///     The audio's length once measured (<see cref="EditorPlayback.ExportLengthMs" />), or null
    ///     when the measuring failed; "Measuring…" until then.
    /// </summary>
    public void SetLength(long? ms)
    {
        WavLength.SetTextContents(ms is { } t ? $"{t / 60000}:{t / 1000 % 60:00}.{t % 1000 / 100}" : "Couldn't be measured");
    }

    /// <summary>1 and 2 pick a format. Only reaches the dialog while no field has focus.</summary>
    /// <returns>True for a key the dialog used.</returns>
    public bool HandleKey(KeyboardKeyEventArgs e)
    {
        if (e.Control || e.Alt || e.Command) return false;
        ExportFormat? format = e.Key switch
        {
            Keys.D1 or Keys.KeyPad1 => ExportFormat.Tdw,
            Keys.D2 or Keys.KeyPad2 => ExportFormat.Wav,
            _ => null
        };
        if (format is not { } picked) return false;
        Format = picked;
        return true;
    }

    /// <summary>The style the form currently describes.</summary>
    public SequenceStyle Style => new()
    {
        DividerEveryBars = (int?)DividerEveryBars.Value,
        DividerOnSpeedChanges = DividerOnSpeedChanges.Checked,
        MigrateToStop = (int?)MigrateToStop.Value
    };
}
