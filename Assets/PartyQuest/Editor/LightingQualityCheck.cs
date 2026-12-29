using System;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class LightingQualityCheck
    {
        // Render in the loaded house so the same light selection and occlusion
        // used by pickups and the avatar are exercised.
        public static void Run()
        {
            var root = new GameObject("Lighting quality check");
            var cameraObject = new GameObject("Lighting check camera");
            var sample = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(64, 64, TextureFormat.RGBA32, false, true);
            var material = SurfaceMaterials.Create(Color.white);
            var previous = RenderTexture.active;
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Could not load the house.");
                Physics.SyncTransforms();
                sample.layer = 30;
                UnityEngine.Object.DestroyImmediate(sample.GetComponent<Collider>());
                sample.transform.localScale = Vector3.one * 0.5f;
                var renderer = sample.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                var camera = cameraObject.AddComponent<Camera>();
                camera.cullingMask = 1 << 30;
                camera.orthographic = true;
                camera.orthographicSize = 0.4f;
                camera.targetTexture = target;
                Color ReadAt(Vector3 point, bool faceLight = false)
                {
                    sample.transform.position = point;
                    SceneLighting.Apply(new[] { renderer }, point);
                    var properties = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(properties);
                    var lightColors = properties.GetVectorArray("_LocalLightColors");
                    if (lightColors == null || lightColors.Length != 4)
                        throw new InvalidOperationException("Local light data was not assigned.");
                    Vector3 direction = Vector3.forward;
                    if (faceLight && lightColors[0].x > 0)
                    {
                        var light = properties.GetVectorArray("_LocalLightPositions")[0];
                        direction = (new Vector3(light.x, light.y, light.z) - point).normalized;
                    }
                    camera.transform.SetPositionAndRotation(point + direction * 2,
                        Quaternion.LookRotation(-direction, Mathf.Abs(direction.y) > 0.95f ? Vector3.forward : Vector3.up));
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                    pixels.Apply();
                    return pixels.GetPixel(32, 32);
                }
                Color outside = ReadAt(new Vector3(3, 1.6f, -9));
                Color farOutside = ReadAt(new Vector3(12, 1.6f, -15));
                if ((outside - farOutside).maxColorComponent > 0.015f ||
                    (farOutside - outside).maxColorComponent > 0.015f)
                    throw new InvalidOperationException("Outdoor lighting varies by location.");
                foreach (var point in new[] { new Vector3(1.5f, 1.7f, -2.2f),
                    new Vector3(5.4f, 1.6f, -0.7f), new Vector3(-6, 4.8f, 2.5f) })
                {
                    Color color = ReadAt(point, true);
                    if (float.IsNaN(color.maxColorComponent) || color.maxColorComponent > 0.98f)
                        throw new InvalidOperationException("Indoor white surface is overexposed at " + point);
                    if (point.x == 1.5f && color.maxColorComponent < 0.22f)
                        throw new InvalidOperationException("Indoor fixture lighting did not reach the surface.");
                    Debug.Log("PartyQuest lighting sample " + point + " " + color);
                }
                Debug.Log("PartyQuest lighting checks passed.");
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(sample);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
