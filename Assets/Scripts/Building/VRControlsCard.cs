using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// In-headset controls reference: a small card that floats just above the left
/// controller. Bring the left hand up in front of your face to read it, lower it and
/// the card fades away, so it never needs a button of its own. It is also shown for
/// the first few seconds of a VR session so players learn it exists.
/// The text follows the current phase (tabletop build vs walking inside).
/// Created by <see cref="VRModeManager"/>; all sizes are in player metres, so the
/// card reads the same whatever the rig scale is.
/// </summary>
public class VRControlsCard : MonoBehaviour
{
    const float CardWidth = 0.24f;          // metres
    const float CanvasWidth = 480f;         // canvas units across the card
    const float AboveHand = 0.13f;          // metres above the controller
    const float ReadDistance = 0.55f;       // hand closer than this to the head...
    const float ReadAngle = 28f;            // ...and this close to the centre of view
    const float IntroSeconds = 10f;

    Transform hand, head, rig;
    Func<bool> isTabletop;
    CanvasGroup group;
    TMP_Text body;
    bool? shownTabletop;

    /// <summary>True while the player holds the card up to read it (controller lessons).</summary>
    public static bool BeingRead { get; private set; }
    float introUntil;

    public static VRControlsCard Create(Transform leftHand, Camera headCam, Transform rig, Func<bool> isTabletop)
    {
        if (leftHand == null || headCam == null) return null;
        var go = new GameObject("VR Controls Card", typeof(RectTransform));
        var card = go.AddComponent<VRControlsCard>();
        card.hand = leftHand;
        card.head = headCam.transform;
        card.rig = rig;
        card.isTabletop = isTabletop;
        card.Build(headCam);
        return card;
    }

    void Build(Camera headCam)
    {
        var rt = (RectTransform)transform;
        rt.SetParent(rig, false);
        rt.sizeDelta = new Vector2(CanvasWidth, 330f);
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = headCam;
        canvas.sortingOrder = 200;
        group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = group.blocksRaycasts = false; // read-only, never eats the ray

        var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
        var bgRt = (RectTransform)bg.transform;
        bgRt.SetParent(rt, false);
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
        var image = bg.GetComponent<Image>();
        image.color = new Color(0.06f, 0.08f, 0.10f, 0.92f);
        image.raycastTarget = false;

        var text = new GameObject("Controls", typeof(RectTransform), typeof(TextMeshProUGUI));
        var textRt = (RectTransform)text.transform;
        textRt.SetParent(rt, false);
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = new Vector2(20f, 14f);
        textRt.offsetMax = new Vector2(-20f, -14f);
        body = text.GetComponent<TextMeshProUGUI>();
        // same monospace face as the game's HUD, so the columns line up
        var mono = Resources.Load<TMP_FontAsset>("Fonts/JetBrainsMono SDF");
        if (mono != null) body.font = mono;
        body.fontSize = 17f;
        body.lineSpacing = -6f;
        body.color = Color.white;
        body.alignment = TextAlignmentOptions.TopLeft;
        body.textWrappingMode = TextWrappingModes.NoWrap;
        body.raycastTarget = false;

        introUntil = Time.unscaledTime + IntroSeconds;
    }

    void LateUpdate()
    {
        if (hand == null || head == null) return;
        float s = rig != null ? rig.lossyScale.x : 1f;

        // follow the hand, always face the eyes
        transform.position = hand.position + Vector3.up * (AboveHand * s);
        Vector3 toCard = transform.position - head.position;
        if (toCard.sqrMagnitude > 1e-8f)
            transform.rotation = Quaternion.LookRotation(toCard, Vector3.up);
        transform.localScale = Vector3.one * (CardWidth / CanvasWidth); // local to the rig, so already scaled by s

        bool tabletop = isTabletop == null || isTabletop();
        if (shownTabletop != tabletop)
        {
            shownTabletop = tabletop;
            body.text = tabletop ? TabletopText : WalkText;
        }

        bool reading = toCard.magnitude / Mathf.Max(s, 1e-4f) < ReadDistance
                       && Vector3.Angle(head.forward, toCard) < ReadAngle;
        bool intro = Time.unscaledTime < introUntil;
        float target = reading || intro ? 1f : 0f;
        group.alpha = Mathf.MoveTowards(group.alpha, target, Time.unscaledDeltaTime * 5f);
        BeingRead = reading;
        if (reading) introUntil = 0f; // they found it: no need to keep the intro up
    }

    const string Accent = "<color=#F2B84B>";

    static readonly string TabletopText =
        Accent + "<b>CONTROLS  -  BUILDING</b></color>\n" +
        "<size=80%><color=#9FB3BF>Raise your left hand to see this card.</color></size>\n" +
        Accent + "Right</color>  Trigger  build / press buttons\n" +
        "        Grip  cancel     A  rotate     B  confirm\n" +
        "        Stick  left/right orbit   up/down zoom\n" +
        "        Stick click  recenter\n" +
        Accent + "Left</color>   Stick  pan     click  furniture catalog\n" +
        "        X / Y  floor down / up\n" +
        "        Menu  walk inside the house";

    static readonly string WalkText =
        Accent + "<b>CONTROLS  -  WALKING</b></color>\n" +
        "<size=80%><color=#9FB3BF>Raise your left hand to see this card.</color></size>\n" +
        Accent + "Left</color>   Stick  move\n" +
        "        Menu  back to the model\n" +
        Accent + "Right</color>  Stick  turn   (push up to teleport)\n" +
        "        Trigger  build / press buttons\n" +
        "        Grip  cancel     A  rotate     B  confirm";
}
