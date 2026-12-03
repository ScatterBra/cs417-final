using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

public static class InteriorSampleOutlineValidation
{
    // Graphics Play Mode check against the same tray, camera and two kinds of models used by players.
    public static void Run()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            throw new InvalidOperationException("Sample outline check requires a graphics device.");
        var root = new GameObject("Sample outline render check");
        try
        {
            var display = new GameObject("Display", typeof(RectTransform), typeof(RawImage));
            display.transform.SetParent(root.transform, false);
            var bench = root.AddComponent<InteriorSampleBench>();
            bench.Initialize(display.GetComponent<RawImage>());
            root.transform.position += Vector3.right * 100f; // isolate a second tray in the same scene
            var contents = new InteriorSampleCase();
            contents.samples.Add(new InteriorSampleCase.Sample { kind = 0, bench = 1 });
            contents.samples.Add(new InteriorSampleCase.Sample { kind = InteriorSampleCase.Supplies, bench = 3 });
            bench.Sync(contents);
            var camera = root.GetComponentInChildren<Camera>();
            InteriorSampleOutline.SetIntensity(false, 0);
            InteriorSampleOutline.SetIntensity(true, 0);
            var initial = Render(camera);
            InteriorSampleOutline.SetIntensity(false, 1);
            var supplyChanged = Render(camera);
            InteriorSampleOutline.SetIntensity(true, 1);
            var bothChanged = Render(camera);
            var supplies = Changed(initial, supplyChanged, camera.targetTexture.width);
            var swatches = Changed(supplyChanged, bothChanged, camera.targetTexture.width);
            if (supplies.x < 60 || supplies.y > 5 || swatches.x > 5 || swatches.y < 60)
                throw new InvalidOperationException($"Sample outline pixel differences (left/right): supply {supplies}, finish {swatches}.");
            Debug.Log($"Sample outline pixel differences (left/right): supply {supplies}, finish {swatches}.");
        }
        finally
        {
            InteriorSampleOutline.Reset();
            root.SetActive(false);
            UnityEngine.Object.Destroy(root);
        }
    }

    static Color32[] Render(Camera camera)
    {
        var destination = camera.targetTexture;
        RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = destination });
        var previous = RenderTexture.active;
        var pixels = new Texture2D(destination.width, destination.height, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = destination;
            pixels.ReadPixels(new Rect(0, 0, pixels.width, pixels.height), 0, 0);
            return pixels.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            UnityEngine.Object.Destroy(pixels);
        }
    }

    static Vector2Int Changed(Color32[] before, Color32[] after, int width)
    {
        var counts = Vector2Int.zero;
        for (int i = 0; i < before.Length; i++)
        {
            var a = before[i];
            var b = after[i];
            if (Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) < 40) continue;
            if (i % width < width / 2) counts.x++;
            else counts.y++;
        }
        return counts;
    }
}
