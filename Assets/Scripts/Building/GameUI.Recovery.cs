using UnityEngine;

public partial class GameUI
{
    void BuildRecoveryControl(RectTransform resetPanel)
    {
        var restore = MakeButton(resetPanel, "Restore start", new Vector2(0f, -88f), new Vector2(190f, 56f), () =>
        {
            SetResetDialogVisible(false);
            bm.RestartLayout();
        });
        restore.name = "RestoreSessionStart";
    }
}
