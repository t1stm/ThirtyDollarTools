using Sundex.Components.Inputs;

namespace EditorScene.Scenes;

public partial class EditorInterface
{
    /// <summary>Wires the clicks and edits of the handles the markup assigned.</summary>
    private void BindLayout()
    {
        HeaderMenuButton.OnClick = _ => ShowProjectMenu(HeaderMenuButton);
        HeaderSave.OnClick = _ => SaveProject();
        HeaderNew.OnClick = _ => NewProject();
        HeaderOpen.OnClick = _ => ShowLoadDialog();

        TransportPlay.OnClick = _ => Playback.PlayPause();
        TransportStop.OnClick = _ => Playback.Stop();
        TransportBack.OnClick = _ => RequestBack();

        InstrumentButton.OnClick = _ => OpenInstrumentSelector();
        OpenedTrackName.OnValueChanged = RenameOpenedTrack;
        TrackEditorBack.OnClick = _ => State.CloseTrack();

        FaithfulTrackName.OnValueChanged = RenameOpenedTrack;
        FaithfulBack.OnClick = _ => State.CloseTrack();
        AdoptFollowButton(FaithfulFollow);

        // Done, Enter, Escape, the close button, and the backdrop all commit the picks.
        SoundFilterModal.OnDismissRequested = _ => CommitAndCloseSoundFilter();
        SoundFilterModal.OnConfirmRequested = _ => CommitAndCloseSoundFilter();
        SoundFilterClose.OnClick = _ => CommitAndCloseSoundFilter();
        SoundFilterDone.OnClick = _ => CommitAndCloseSoundFilter();
    }

    private void RenameOpenedTrack(TextInput input)
    {
        if (State.OpenedTrack is { } track) State.RenameTrack(track, input.Value);
    }
}
