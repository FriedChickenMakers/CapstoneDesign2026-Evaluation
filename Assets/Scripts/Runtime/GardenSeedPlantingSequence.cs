using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Prototype;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // Presentation only: the caller has committed the recommended seed before
    // entering here. Neither playback nor interruption writes garden state.
    [DefaultExecutionOrder(1100), DisallowMultipleComponent]
    public sealed class GardenSeedPlantingSequence : MonoBehaviour
    {
        public const float Duration = 3f;
        public bool IsPlaying { get; private set; }
        public bool HasRevealed { get; private set; }
        public float Progress { get; private set; }
        public string Phase { get; private set; } = "idle";
        public GameObject OverlayRoot => overlay;
        public bool OrdinaryUiHidden => IsPlaying && hiddenUi.All(group => group == null || group.alpha <= .001f);
        readonly List<CanvasGroup> hiddenUi = new List<CanvasGroup>();
        readonly List<KeyValuePair<Behaviour, bool>> suspended = new List<KeyValuePair<Behaviour, bool>>();
        readonly List<KeyValuePair<GameObject, bool>> visiblePages = new List<KeyValuePair<GameObject, bool>>();
        readonly List<OrbitGuard> orbitGuards = new List<OrbitGuard>();
        sealed class OrbitGuard
        {
            public PrototypeIslandDrag Orbit;
            public Func<bool> Previous, Blocked;
        }
        GardenHomePresenter home;
        Camera gardenCamera;
        RenderTexture gardenTarget;
        GameObject overlay;
        RectTransform viewport, seedRect;
        RawImage backdrop;
        Image shade;
        CanvasGroup overlayFade;
        PrototypeUiIcon seed;
        GardenSeedPlantingArtwork artwork;
        Action reveal, finished;
        float started;
        bool restoring;

        public static bool TryPlay(GardenHomePresenter home, Action reveal, Action finished)
        {
            if (!Application.isPlaying || home == null || !home.gameObject.activeInHierarchy || home.homeCanvas == null
                || home.gardenCamera == null || home.gardenCamera.targetTexture == null || home.gardenVisuals == null
                || !home.gardenVisuals.activeInHierarchy
                || home.GetComponent<GardenMissionGrowthSequence>()?.IsPlaying == true) return false;
            var owner = home.GetComponent<GardenSeedPlantingSequence>();
            if (owner == null) owner = home.gameObject.AddComponent<GardenSeedPlantingSequence>();
            if (owner.IsPlaying) return false;
            try { owner.Begin(home, reveal, finished); return true; }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                // A failed TryPlay returns ownership to the caller. It will
                // reveal/finish directly, so do not invoke either callback here.
                owner.Restore(false);
                return false;
            }
        }

        void Begin(GardenHomePresenter presenter, Action onReveal, Action onFinished)
        {
            home = presenter; gardenCamera = home.gardenCamera; gardenTarget = gardenCamera.targetTexture;
            reveal = onReveal; finished = onFinished; HasRevealed = false; restoring = false;
            IsPlaying = true; Progress = 0; Phase = "fall";
            var root = home.transform.root;
            var source = home.homeCanvas.GetComponentsInChildren<RawImage>(true)
                .FirstOrDefault(image => image.texture == gardenTarget);
            RememberPage(home.homeCanvas.gameObject);
            if (home.navigation != null)
            {
                RememberPage(home.navigation.islandPanel);
                RememberPage(home.navigation.activitiesPanel);
                RememberPage(home.navigation.settingsPanel);
            }
            // Owned groups compose with existing groups. Removing only these
            // components cannot re-enable a page that navigation has since hidden.
            foreach (var canvas in root.GetComponentsInChildren<Canvas>(true)
                .Concat(home.homeCanvas.GetComponentsInChildren<Canvas>(true)).Distinct())
            {
                var group = canvas.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0; group.interactable = false; group.blocksRaycasts = false;
                hiddenUi.Add(group);
            }
            Suspend(home); Suspend(home.navigation); Suspend(home.activity);
            foreach (var layout in root.GetComponentsInChildren<PrototypeGardenPreviewLayout>(true)
                .Concat(home.homeCanvas.GetComponentsInChildren<PrototypeGardenPreviewLayout>(true)).Distinct())
                if (layout.orbit != null && layout.orbit.previewCamera == gardenCamera)
                {
                    // Orbit.OnDisable resets the camera angle. Block gestures
                    // through its existing input contract instead of disabling it.
                    var guard = new OrbitGuard { Orbit = layout.orbit, Previous = layout.orbit.InputBlocked, Blocked = () => true };
                    guard.Orbit.InputBlocked = guard.Blocked; orbitGuards.Add(guard);
                    Suspend(layout);
                }
            EventSystem.current?.SetSelectedGameObject(null);

            overlay = new GameObject("Seed planting presentation (temporary)", typeof(RectTransform), typeof(Canvas),
                typeof(GraphicRaycaster), typeof(CanvasGroup));
            overlay.transform.SetParent(null, false);
            // Match the owner's scene, including an isolated editor preview scene.
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(overlay, home.gameObject.scene);
            var canvasOverlay = overlay.GetComponent<Canvas>();
            canvasOverlay.renderMode = RenderMode.ScreenSpaceOverlay; canvasOverlay.sortingOrder = 32766;
            overlayFade = overlay.GetComponent<CanvasGroup>();
            overlayFade.interactable = true; overlayFade.blocksRaycasts = true;
            viewport = (RectTransform)overlay.transform;
            backdrop = Node<RawImage>("Seed planting existing garden", viewport);
            backdrop.texture = gardenTarget; backdrop.raycastTarget = false;
            backdrop.uvRect = source != null ? source.uvRect : new Rect(0, 0, 1, 1);
            if (source != null) MatchGardenViewport(source, backdrop.rectTransform);
            shade = Node<Image>("Seed planting input shield", viewport);
            shade.raycastTarget = true; shade.color = new Color(.035f, .065f, .07f, 0);
            artwork = Node<GardenSeedPlantingArtwork>("Seed planting starlight", viewport);
            artwork.raycastTarget = false;
            seed = Node<PrototypeUiIcon>("Seed planting falling seed", viewport);
            seed.symbol = PrototypeUiIcon.Symbol.Seed; seed.raycastTarget = false;
            seedRect = seed.rectTransform;
            seedRect.anchorMin = seedRect.anchorMax = seedRect.pivot = Vector2.one * .5f;
            Canvas.ForceUpdateCanvases();
            started = Time.unscaledTime;
            SampleForValidation(0);
        }

        static T Node<T>(string name, Transform parent) where T : Graphic
        {
            var node = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            node.transform.SetParent(parent, false);
            var rect = (RectTransform)node.transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            return node.AddComponent<T>();
        }

        static void MatchGardenViewport(RawImage source, RectTransform target)
        {
            var corners = new Vector3[4]; source.rectTransform.GetWorldCorners(corners);
            var canvas = source.canvas.rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var bottom = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
            var top = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
            var size = new Vector2(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            target.anchorMin = new Vector2(bottom.x / size.x, bottom.y / size.y);
            target.anchorMax = new Vector2(top.x / size.x, top.y / size.y);
            target.offsetMin = target.offsetMax = Vector2.zero;
        }

        void RememberPage(GameObject page)
        {
            if (page != null && !visiblePages.Any(item => item.Key == page))
                visiblePages.Add(new KeyValuePair<GameObject, bool>(page, page.activeSelf));
        }
        void Suspend(Behaviour behaviour)
        {
            if (behaviour == null || suspended.Any(item => item.Key == behaviour)) return;
            suspended.Add(new KeyValuePair<Behaviour, bool>(behaviour, behaviour.enabled));
            behaviour.enabled = false;
        }
        bool SamePage() => home != null && home.gameObject.activeInHierarchy
            && visiblePages.All(item => item.Key != null && item.Key.activeSelf == item.Value)
            && gardenCamera != null && gardenCamera.targetTexture == gardenTarget;

        void LateUpdate()
        {
            if (!IsPlaying || restoring) return;
            try
            {
                if (!SamePage()) { Interrupt(); return; }
                SampleForValidation(Mathf.Clamp01((Time.unscaledTime - started) / Duration));
                if (Progress >= 1) Restore(true);
            }
            catch (Exception exception) { Debug.LogException(exception); Restore(true); }
        }

        // Deterministic presentation sampling also supports isolated editor
        // captures. It never advances the timer or commits domain state.
        public void SampleForValidation(float progress)
        {
            if (!IsPlaying || viewport == null) return;
            Progress = Mathf.Clamp01(progress);
            Phase = Progress < .65f ? "fall" : Progress < .83f ? "flash" : "fade";
            Rect area = viewport.rect;
            Rect safe = Screen.safeArea;
            float screenWidth = Mathf.Max(1, Screen.width), screenHeight = Mathf.Max(1, Screen.height);
            var safeArea = Rect.MinMaxRect(area.xMin + area.width * safe.xMin / screenWidth,
                area.yMin + area.height * safe.yMin / screenHeight,
                area.xMin + area.width * safe.xMax / screenWidth, area.yMin + area.height * safe.yMax / screenHeight);
            if (safeArea.width <= 0 || safeArea.height <= 0) safeArea = area;
            float scale = Mathf.Max(.1f, Mathf.Min(safeArea.width / 390f, safeArea.height / 844f));
            var position = GardenSeedPlantingArtwork.SeedPosition(Progress, safeArea, scale);
            seedRect.anchoredPosition = position;
            seedRect.sizeDelta = Vector2.one * 140 * scale;
            float fall = Mathf.InverseLerp(.03f, .65f, Progress);
            // Positive UI Z rotates counterclockwise; interpolate the full turn, not the shortest arc.
            seedRect.localRotation = Quaternion.Euler(0, 0, 60f + 270f * fall);
            seedRect.localScale = Vector3.one * Mathf.Lerp(.92f, 1.18f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.56f, .76f, Progress)));
            seed.color = new Color(1, 1, 1, 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.67f, .78f, Progress)));
            float dim = Mathf.SmoothStep(0, 1, Progress / .08f) * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.76f, 1, Progress)));
            shade.color = new Color(.035f, .065f, .07f, dim * .64f);
            artwork.Show(Progress, safeArea, scale);
            // Restore ordinary UI behind an opaque copy of the same garden,
            // then fade that copy away. Its input shield stays live until cleanup.
            foreach (var group in hiddenUi) if (group != null) group.alpha = Progress >= .82f ? 1 : 0;
            overlayFade.alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.83f, 1, Progress));
            if (Progress >= .70f) RevealOnce();
            if (gardenCamera != null && gardenTarget != null && gardenCamera.targetTexture == gardenTarget
                && GardenSkyEnvironment.CanRenderGarden)
            {
                var active = RenderTexture.active;
                try { gardenCamera.Render(); }
                finally { RenderTexture.active = active; }
            }
        }

        void RevealOnce()
        {
            if (HasRevealed) return;
            HasRevealed = true;
            var action = reveal; reveal = null;
            try { action?.Invoke(); } catch (Exception exception) { Debug.LogException(exception); }
        }
        public void Interrupt() { if (IsPlaying) Restore(true); }
        void OnApplicationPause(bool paused) { if (paused) Interrupt(); }
        void OnApplicationFocus(bool focused) { if (!focused) Interrupt(); }
        void OnDisable() => Interrupt();
        void OnDestroy() => Interrupt();

        void Restore(bool invokeCallbacks)
        {
            if (restoring || !IsPlaying) return;
            restoring = true;
            var continuation = finished; finished = null;
            if (invokeCallbacks) RevealOnce(); else reveal = null;
            if (overlay != null) { overlay.SetActive(false); Release(overlay); }
            foreach (var group in hiddenUi)
                if (group != null)
                {
                    // Destroy is deferred in Play mode, so neutralize this
                    // owned multiplier before returning control this frame.
                    group.alpha = 1; group.interactable = true; group.blocksRaycasts = true;
                    Release(group);
                }
            hiddenUi.Clear(); visiblePages.Clear();
            foreach (var guard in orbitGuards)
                if (guard.Orbit != null && guard.Orbit.InputBlocked == guard.Blocked) guard.Orbit.InputBlocked = guard.Previous;
            orbitGuards.Clear();
            for (int i = suspended.Count - 1; i >= 0; i--)
            {
                var item = suspended[i];
                if (item.Key != null) item.Key.enabled = item.Value;
            }
            suspended.Clear();
            overlay = null; viewport = seedRect = null; backdrop = null; shade = null; seed = null; artwork = null; overlayFade = null;
            IsPlaying = false; Phase = "idle"; restoring = false;
            if (invokeCallbacks)
                try { continuation?.Invoke(); } catch (Exception exception) { Debug.LogException(exception); }
        }

        static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }
    }

    // One batched UI mesh supplies soft vertex gradients and deterministic
    // sparkles. It owns no textures, materials, 3D meshes or particle systems.
    [RequireComponent(typeof(CanvasRenderer))]
    sealed class GardenSeedPlantingArtwork : MaskableGraphic
    {
        float progress, unit;
        Rect safe;
        static readonly Color Gold = new Color(1, .79f, .38f, 1);
        static readonly Color Cream = new Color(1, .96f, .79f, 1);

        public void Show(float value, Rect safeArea, float scale)
        { progress = value; safe = safeArea; unit = scale; SetVerticesDirty(); }
        internal static Vector2 SeedPosition(float progress, Rect safe, float scale)
        {
            float t = Mathf.InverseLerp(.03f, .65f, progress);
            float x = Mathf.Sin(t * Mathf.PI * 2.5f) * Mathf.Sin(t * Mathf.PI) * 26 * scale;
            return new Vector2(safe.center.x + x,
                Mathf.Lerp(safe.yMax + 100 * scale, safe.center.y, Mathf.SmoothStep(0, 1, t)));
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (unit <= 0) return;
            var center = safe.center;
            var seed = SeedPosition(progress, safe, unit);
            float seedGlow = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.66f, .79f, progress));
            SoftDisc(mesh, seed, 78 * unit, Tint(Gold, .18f * seedGlow));
            for (int i = 0; i < 46; i++)
            {
                float birth = .045f + i * .013f, age = (progress - birth) / .24f;
                if (age < 0 || age > 1) continue;
                float noise = Mathf.Repeat(i * .618034f, 1);
                var point = SeedPosition(birth, safe, unit) + new Vector2(
                    (noise - .5f) * (28 + age * 20) * unit, (10 + age * 20) * unit);
                float radius = (3 + noise * 4) * Mathf.Sin(age * Mathf.PI) * unit;
                Star(mesh, point, radius, i % 3 == 0 ? Tint(Gold, (1 - age) * .9f) : Tint(Cream, (1 - age) * .85f));
            }
            float flash = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.64f, .70f, progress))
                * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.72f, .87f, progress)));
            float spread = Mathf.InverseLerp(.65f, .91f, progress);
            SoftDisc(mesh, center, Mathf.Lerp(42, 178, spread) * unit, Tint(Gold, flash * .40f));
            SoftDisc(mesh, center, Mathf.Lerp(22, 94, spread) * unit, Tint(Cream, flash * .74f));
            Star(mesh, center, 42 * unit, Tint(Cream, flash * .95f));
            if (spread > 0 && spread < 1)
            {
                Ring(mesh, center, Mathf.Lerp(24, 146, spread) * unit, 1.5f * unit, Tint(Gold, Mathf.Sin(spread * Mathf.PI) * .28f));
                for (int i = 0; i < 12; i++)
                {
                    float angle = i * Mathf.PI / 6 + .18f;
                    var position = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * Mathf.Lerp(25, 132, spread) * unit;
                    Star(mesh, position, (i % 3 + 3) * unit * (1 - spread), Tint(i % 2 == 0 ? Gold : Cream, (1 - spread) * .8f));
                }
            }
        }
        static Color Tint(Color color, float alpha) { color.a = alpha; return color; }
        static void SoftDisc(VertexHelper mesh, Vector2 center, float radius, Color color)
        {
            if (radius <= 0 || color.a <= 0) return;
            const int sides = 48;
            int first = mesh.currentVertCount;
            mesh.AddVert(center, color, Vector2.zero);
            for (int i = 0; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides;
                mesh.AddVert(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, Tint(color, 0), Vector2.zero);
                if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
            }
        }
        static void Star(VertexHelper mesh, Vector2 center, float radius, Color color)
        {
            if (radius <= 0 || color.a <= 0) return;
            int first = mesh.currentVertCount;
            mesh.AddVert(center, color, Vector2.zero);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4;
                float r = radius * (i % 2 == 0 ? 1 : .27f);
                mesh.AddVert(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r, color, Vector2.zero);
            }
            for (int i = 0; i < 8; i++) mesh.AddTriangle(first, first + i + 1, first + (i + 1) % 8 + 1);
        }
        static void Ring(VertexHelper mesh, Vector2 center, float radius, float width, Color color)
        {
            const int sides = 64;
            int first = mesh.currentVertCount;
            for (int i = 0; i <= sides; i++)
            {
                float angle = i * Mathf.PI * 2 / sides;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                mesh.AddVert(center + direction * (radius - width), color, Vector2.zero);
                mesh.AddVert(center + direction * (radius + width), color, Vector2.zero);
                if (i == 0) continue;
                int p = first + i * 2;
                mesh.AddTriangle(p - 2, p - 1, p); mesh.AddTriangle(p, p - 1, p + 1);
            }
        }
    }
}
