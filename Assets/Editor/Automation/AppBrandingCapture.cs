using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace CapstoneDesign.EditorTools
{
    /// <summary>Rebuild the launcher artwork from the same planter and young plant used in the garden.</summary>
    public static class AppBrandingCapture
    {
        const string AssetDirectory = "Assets/Art/AppIcon";
        static readonly Color Background = new Color32(241, 236, 218, 255);

        [MenuItem("Capstone/Branding/Rebuild sprout icon")]
        public static void Capture()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var previousScenes = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(.72f, .75f, .67f);
                var model = new GameObject("Icon sprout and planter");
                GardenPlantPlanter.Create(model.transform);
                var plant = new GameObject("Sprout");
                plant.transform.SetParent(model.transform, false);
                plant.transform.localPosition = new Vector3(0, GardenPlantPlanter.SoilHeight + .002f, 0);
                plant.transform.localScale = Vector3.one * 1.9f;
                var recipe = PlantGenerator.Advance(PlantGenerator.Create("app-icon", "sprout"));
                recipe.MeshVersion = PlantGeometry.CurrentMeshVersion;
                plant.AddComponent<ProceduralPlantView>().Render(recipe);
                GardenSceneModels.ConfigureRenderers(model);

                var key = new GameObject("Icon key light").AddComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.5f;
                key.color = new Color(1, .97f, .91f);
                key.transform.rotation = Quaternion.Euler(42, -40, 0);
                key.shadows = LightShadows.Soft;
                var camera = new GameObject("Icon camera").AddComponent<Camera>();
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.allowHDR = false;
                camera.nearClipPlane = .01f;
                camera.farClipPlane = 10;
                camera.cullingMask = 1 << 30;
                camera.transform.rotation = Quaternion.Euler(30, -30, 0);

                // Fit actual mesh vertices inside a circle, preserving every leaf under launcher masks.
                var vertices = model.GetComponentsInChildren<MeshFilter>()
                    .SelectMany(filter => filter.sharedMesh.vertices.Select(filter.transform.TransformPoint))
                    .Select(vertex => Quaternion.Inverse(camera.transform.rotation) * vertex).ToArray();
                float x = (vertices.Min(v => v.x) + vertices.Max(v => v.x)) * .5f;
                float y = (vertices.Min(v => v.y) + vertices.Max(v => v.y)) * .5f;
                float radius = vertices.Max(v => new Vector2(v.x - x, v.y - y).magnitude);
                camera.transform.position = camera.transform.rotation * new Vector3(x, y, -3);
                Directory.CreateDirectory(AssetDirectory);
                camera.orthographicSize = radius / .82f;
                camera.backgroundColor = Background;
                Render(camera, AssetDirectory + "/SproutIcon.png");
                // Android adaptive foreground: artwork inside the central 66/108 safe circle.
                camera.orthographicSize = radius / .60f;
                camera.backgroundColor = Color.clear;
                Render(camera, AssetDirectory + "/SproutForeground.png");
                camera.cullingMask = 0;
                camera.backgroundColor = Background;
                Render(camera, AssetDirectory + "/SproutBackground.png");
                AssetDatabase.Refresh();
                foreach (var file in Directory.GetFiles(AssetDirectory, "*.png"))
                {
                    var importer = (TextureImporter)AssetImporter.GetAtPath(file);
                    importer.textureType = TextureImporterType.Default;
                    importer.alphaIsTransparency = true;
                    importer.mipmapEnabled = false;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.maxTextureSize = 1024;
                    importer.SaveAndReimport();
                }
                var full = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDirectory + "/SproutIcon.png");
                var foreground = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDirectory + "/SproutForeground.png");
                var background = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDirectory + "/SproutBackground.png");
                var target = NamedBuildTarget.Android;
                foreach (var kind in new[] { AndroidPlatformIconKind.Adaptive, AndroidPlatformIconKind.Round, AndroidPlatformIconKind.Legacy })
                {
                    var icons = PlayerSettings.GetPlatformIcons(target, kind);
                    foreach (var icon in icons)
                    {
                        if (kind == AndroidPlatformIconKind.Adaptive) icon.SetTextures(new[] { background, foreground });
                        else icon.SetTexture(full);
                    }
                    PlayerSettings.SetPlatformIcons(target, kind, icons);
                }
                PlayerSettings.productName = "마음의 정원 (beta)";
                AssetDatabase.SaveAssets();
                Debug.Log("APP_BRANDING_CAPTURE_PASS: product name, adaptive, round and legacy icons saved.");
            }
            finally
            {
                if (previousScenes.Any(scene => scene.isLoaded && scene.isActive))
                    EditorSceneManager.RestoreSceneManagerSetup(previousScenes);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        static void Render(Camera camera, string path)
        {
            var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var image = new Texture2D(1024, 1024, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                camera.aspect = 1;
                camera.targetTexture = target;
                camera.Render();
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(image);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
