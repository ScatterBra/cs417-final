using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.OpenXR;

public class QuestWallViewTests
{
    [TestCase(BuildTargetGroup.Android)]
    [TestCase(BuildTargetGroup.Standalone)]
    public void QuestWallViewUsesIndependentEyePasses(BuildTargetGroup target)
    {
        var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(target);
        Assert.IsNotNull(settings);
        Assert.AreEqual(OpenXRSettings.RenderMode.MultiPass, settings.renderMode);
    }

    [Test]
    public void TranslucencyPreservesWallStateAndAllowsPickingInteriorPieces()
    {
        var root = new GameObject("Quest wall view test");
        try
        {
            // Keep the test ray away from any currently open scene.
            root.transform.position = new Vector3(5000f, 0f, 5000f);
            var grid = root.AddComponent<GridSystem>();
            var wall = grid.PlaceWall(2, 2, 0);
            var body = wall.GetComponentInChildren<MeshRenderer>();
            var original = new[] { body.sharedMaterial, grid.frameMaterial };
            body.sharedMaterials = original;
            var chair = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chair.transform.SetParent(root.transform, false);
            chair.transform.position = wall.transform.position + Vector3.forward;
            var furniture = chair.AddComponent<FurniturePiece>();
            var chairRenderer = chair.GetComponent<Renderer>();
            var chairMaterial = chairRenderer.sharedMaterial;
            var highlight = new MaterialPropertyBlock();
            highlight.SetColor("_OutlineTint", Color.yellow);
            chairRenderer.SetPropertyBlock(highlight);
            Physics.SyncTransforms();
            var ray = new Ray(wall.transform.position - Vector3.forward, Vector3.forward);
            var pick = typeof(BuildManager).GetMethod("PickPiece", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsFalse(grid.WallSeeThrough);
            Assert.AreSame(wall, pick.Invoke(null, new object[] { ray, false }));

            grid.SetWallSeeThrough(true);
            var preview = body.sharedMaterial;
            Assert.AreEqual(1f, preview.GetFloat("_Surface"));
            Assert.AreEqual(0f, preview.GetFloat("_ZWrite"));
            Assert.IsTrue(body.sharedMaterials.All(material => material == preview));
            Assert.IsTrue(wall.GetComponentsInChildren<Collider>().All(c => c.enabled));
            Assert.AreSame(wall, pick.Invoke(null, new object[] { ray, false }));
            Assert.AreSame(furniture, pick.Invoke(null, new object[] { ray, true }));

            var newWall = grid.PlaceWall(4, 2, 0);
            grid.SetWallStyle(4, 2, 0, 0, "Brick");
            Assert.IsTrue(newWall.GetComponentsInChildren<MeshRenderer>()
                .SelectMany(renderer => renderer.sharedMaterials).All(material => material == preview));
            grid.SetVisibleUpToLevel(-1);
            grid.SetWallSeeThrough(false);
            Assert.IsFalse(newWall.gameObject.activeSelf);
            CollectionAssert.AreEqual(original, body.sharedMaterials);
            grid.SetVisibleUpToLevel(0);
            Assert.AreNotSame(preview, newWall.GetComponentInChildren<MeshRenderer>().sharedMaterial);
            Assert.AreEqual("Brick", newWall.styleName);
            Assert.AreSame(chairMaterial, chairRenderer.sharedMaterial);
            chairRenderer.GetPropertyBlock(highlight);
            Assert.AreEqual(Color.yellow, highlight.GetColor("_OutlineTint"));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
