using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class QuestUIPointingTests
{
    [TestCase(1.05f)]
    [TestCase(40f)]
    public void PanelRayHitsOnlyTheButtonUnderThePointer(float distance)
    {
        var root = new GameObject("Quest panel test");
        var target = new RenderTexture(512, 512, 24);
        root.transform.position = new Vector3(128f, 32f, 128f);
        try
        {
            var camera = root.AddComponent<Camera>();
            camera.targetTexture = target;
            var events = EventSystem.current ?? root.AddComponent<EventSystem>();
            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            panel.transform.SetParent(root.transform, false);
            panel.transform.localPosition = Vector3.forward * distance;
            panel.transform.localScale = Vector3.one * .001f;
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            ((RectTransform)panel.transform).sizeDelta = new Vector2(600, 300);
            var caster = panel.AddComponent<TrackedDeviceGraphicRaycaster>();
            var hand = new GameObject("Controller");
            hand.transform.SetParent(root.transform, false);
            var pointer = hand.AddComponent<QuestUIInteractionCaster>();
            pointer.castOrigin = hand.transform;
            pointer.castDistance = 10f;
            pointer.Panel = (RectTransform)panel.transform;
            // A world cast initializes XRI's sample points even in an EditMode fixture.
            pointer.raycastMask = 0;
            pointer.TryGetColliderTargets(null, new List<Collider>());
            pointer.raycastMask = Physics.AllLayers;
            var model = new TrackedDeviceModel(1);

            Button AddButton(string name, float x)
            {
                var button = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
                var rect = (RectTransform)button.transform;
                rect.SetParent(panel.transform, false);
                rect.sizeDelta = new Vector2(180, 100);
                rect.anchoredPosition = Vector2.right * x;
                return button.GetComponent<Button>();
            }
            var left = AddButton("Rotate", -100f);
            var right = AddButton("Confirm", 100f);
            var label = new GameObject("Child graphic", typeof(RectTransform), typeof(Image));
            label.transform.SetParent(right.transform, false);
            var labelRect = (RectTransform)label.transform;
            labelRect.sizeDelta = new Vector2(160, 80);
            void RenderPanel()
            {
                Canvas.ForceUpdateCanvases();
                // TrackedDeviceGraphicRaycaster rejects graphics never drawn by a camera.
                // In a synchronous EditMode/batch run there is no automatic Game view render.
                camera.Render();
            }
            RenderPanel();

            RaycastResult Cast(Vector3 point)
            {
                hand.transform.LookAt(point);
                Assert.IsTrue(((IUIModelUpdater)pointer).UpdateUIModel(ref model, false, Vector2.zero));
                Assert.That(Vector3.Distance(hand.transform.position, pointer.lastSamplePoint),
                    Is.EqualTo(10f).Within(.01f), "World interactions must keep their normal reach.");
                var ev = new TrackedDeviceEventData(events)
                {
                    layerMask = model.raycastLayerMask,
                    rayPoints = model.raycastPoints
                };
                var hits = new List<RaycastResult>();
                caster.Raycast(ev, hits);
                return hits.Count > 0 ? hits[0] : default;
            }

            var leftHit = Cast(left.transform.position);
            Assert.AreSame(left.gameObject, leftHit.gameObject,
                $"Draw depth {left.GetComponent<Image>().depth}; registered graphics {GraphicRegistry.GetGraphicsForCanvas(canvas).Count}; " +
                $"ray {model.raycastPoints[0]} to {model.raycastPoints[model.raycastPoints.Count - 1]}; button {left.transform.position}.");
            var rightHit = Cast(right.transform.position);
            Assert.AreSame(label, rightHit.gameObject);
            Assert.AreSame(right.gameObject, ExecuteEvents.GetEventHandler<IPointerClickHandler>(rightHit.gameObject));
            var overlay = new GameObject("Hover", typeof(RectTransform), typeof(QuestUIHover));
            overlay.transform.SetParent(panel.transform, false);
            var hover = overlay.GetComponent<QuestUIHover>();
            hover.Show(rightHit.gameObject);
            Assert.AreSame(right.transform, overlay.transform.parent);
            Assert.IsTrue(overlay.activeInHierarchy);
            Assert.IsFalse(hover.raycastTarget);
            RenderPanel();
            var click = new PointerEventData(events) { button = PointerEventData.InputButton.Left };
            bool clicked = false;
            right.onClick.AddListener(() => clicked = true);
            ExecuteEvents.ExecuteHierarchy(Cast(right.transform.position).gameObject, click, ExecuteEvents.pointerClickHandler);
            Assert.IsTrue(clicked, "The frame must leave the button clickable.");
            var gap = Cast(panel.transform.position);
            Assert.IsNull(gap.gameObject, "The gap between controls has no action.");
            hover.Show(gap.gameObject);
            Assert.IsFalse(overlay.activeSelf);
            right.interactable = false;
            hover.Show(Cast(right.transform.position).gameObject);
            Assert.IsFalse(overlay.activeSelf, "A disabled action must not receive the hover frame.");
            var blocker = new GameObject("Modal backdrop", typeof(RectTransform), typeof(Image));
            blocker.transform.SetParent(panel.transform, false);
            var backdrop = (RectTransform)blocker.transform;
            backdrop.anchorMin = Vector2.zero;
            backdrop.anchorMax = Vector2.one;
            backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;
            RenderPanel();
            var modalHit = Cast(left.transform.position);
            Assert.AreSame(blocker, modalHit.gameObject, "An open modal intercepts hits on the controls behind it.");
            hover.Show(modalHit.gameObject);
            Assert.IsFalse(overlay.activeSelf);
            panel.GetComponent<CanvasGroup>().blocksRaycasts = false;
            Assert.IsNull(Cast(right.transform.position).gameObject, "A stowed panel must not intercept the pointer.");
        }
        finally
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(target);
        }
    }
}
