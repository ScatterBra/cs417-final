using UnityEngine;
using UnityEngine.UI;

public partial class GameUI
{
    RectTransform recoveryPrompt;

    void BuildRecoveryControls(Transform root, RectTransform filePanel)
    {
        var restart = MakeButton(filePanel, "Restart", new Vector2(-201f, -62f),
            new Vector2(132f, 48f), () =>
            {
                if (bm != null && bm.SessionStarted)
                    recoveryPrompt.gameObject.SetActive(!recoveryPrompt.gameObject.activeSelf);
            });
        restart.name = "RestartLayout";

        recoveryPrompt = MakePanel(root, new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(14f, -195f), new Vector2(390f, 174f));
        recoveryPrompt.name = "RestartLayoutPrompt";
        recoveryPrompt.GetComponent<Image>().color = new Color(0.10f, 0.12f, 0.14f, 0.98f);
        MakeLabel(recoveryPrompt, "Restore the layout from the start of this session?",
            23, new Vector2(0f, 32f), new Vector2(358f, 84f));
        MakeButton(recoveryPrompt, "Cancel", new Vector2(-88f, -46f), new Vector2(150f, 50f),
            CloseRecoveryPrompt);
        MakeButton(recoveryPrompt, "Restore", new Vector2(88f, -46f), new Vector2(150f, 50f), () =>
        {
            CloseRecoveryPrompt();
            bm.RestartLayout();
        });
        CloseRecoveryPrompt();
    }

    void CloseRecoveryPrompt()
    {
        if (recoveryPrompt != null) recoveryPrompt.gameObject.SetActive(false);
    }
}
