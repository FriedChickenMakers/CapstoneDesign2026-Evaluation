using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime.LocalState;
using CapstoneDesign.Plants;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // A saved practice or emotion result enters here. This presenter never awards growth or
    // writes a save; replacing its effect cannot change the domain transaction.
    [DefaultExecutionOrder(1100), DisallowMultipleComponent]
    public sealed class GardenMissionGrowthSequence : MonoBehaviour
    {
        [SerializeField] GardenGrowthEffect effectPrefab;
        public const float Duration = 4.6f;
        public const float ReducedMotionDuration = 1.2f;
        public const float CompletionDuration = 6f;
        const float CompletionHoldStart = 3.5f, QuietCompletionHold = 1.6f, CompletionOnlyDuration = 2f;
        public bool UsesReducedMotion { get; private set; }
        float GrowthDuration => UsesReducedMotion ? ReducedMotionDuration : Duration;
        public float PlaybackDuration => !IsPlantCompletion ? GrowthDuration : completionOnly ? CompletionOnlyDuration
            : UsesReducedMotion ? ReducedMotionDuration + QuietCompletionHold : CompletionDuration;
        public bool IsPlaying { get; private set; }
        public bool IsMemoryReveal { get; private set; }
        public bool IsPlantCompletion { get; private set; }
        public string MemoryOrganId { get; private set; }
        public string Phase { get; private set; } = "idle";
        public float Progress { get; private set; }
        public int PeakParticleCount { get; private set; }
        public bool OrdinaryUiHidden => IsPlaying && canvases.All(item => item.Value == null || !item.Value.enabled);
        public RenderTexture RenderTarget => camera == null ? null : camera.targetTexture;
        readonly List<KeyValuePair<bool, Canvas>> canvases = new List<KeyValuePair<bool, Canvas>>();
        readonly List<KeyValuePair<bool, Behaviour>> suspended = new List<KeyValuePair<bool, Behaviour>>();
        GardenHomePresenter home;
        GardenState after;
        Action completed;
        Camera camera;
        CameraState oldCamera;
        GameObject screen, effects;
        RawImage presentation;
        CanvasGroup completionTitle;
        Text completionSpecies;
        GardenGrowthEffect effect;
        IReadOnlyList<PlantRecipe> growthFrames = Array.Empty<PlantRecipe>();
        int nextGrowthFrame;
        float beforeScale, afterScale;
        bool compactFraming;
        bool visualsWereActive, revealed, restoring, completionOnly;
        float started, yaw, initialSize, completionSize;
        Vector3 focus, initialFocus;
        RenderTexture oldActive;

        public static bool TryPlay(GardenHomePresenter home, GardenState before, GardenState after, Action finished)
        {
            if (!CanPresent(home, before, after)) return false;
            bool sameIndividual=before.PlantAppearance.Recipe.InstanceId==after.PlantAppearance.Recipe.InstanceId;
            if(sameIndividual && before.PlantAppearance.Recipe.GrowthStep>=after.PlantAppearance.Recipe.GrowthStep
                && !IsNewPlantCompletion(before, after))return false;
            if(!sameIndividual && !after.PracticeGrowthRecords.Any(record=>record.PlantInstanceId==after.PlantAppearance.Recipe.InstanceId
                && record.AfterStep>record.BeforeStep && !before.PracticeGrowthRecords.Any(prior=>prior.SessionId==record.SessionId)))return false;
            var owner = home.gameObject.GetComponent<GardenMissionGrowthSequence>();
            if (owner == null) owner = home.gameObject.AddComponent<GardenMissionGrowthSequence>();
            if (owner.IsPlaying) return false;
            try { owner.Begin(home, before, after, finished); return true; }
            catch (Exception exception)
            {
                Debug.LogException(exception); owner.Restore(false); return false;
            }
        }

        internal static bool IsNewPlantCompletion(GardenState before, GardenState after)
        {
            if (before == null || after == null || before.InstallationId != after.InstallationId
                || !GardenPlantVisuals.HasCurrentPlant(after) || !GardenPlantVisuals.IsCompleted(after)) return false;
            string id = after.PlantAppearance.Recipe.InstanceId;
            return before.PlantAppearance?.Recipe?.InstanceId == id
                ? !GardenPlantVisuals.IsCompleted(before)
                : CombinedPlants.Find(before, id)?.Completed != true;
        }

        static bool CanPresent(GardenHomePresenter home, GardenState before, GardenState after) =>
            Application.isPlaying && home != null && home.gameObject.activeInHierarchy
            && home.gardenCamera != null && home.gardenVisuals != null && home.gardenCamera.targetTexture != null
            && before != null && after != null && GardenPlantVisuals.HasCurrentPlant(before)
            && GardenPlantVisuals.HasCurrentPlant(after)
            && home.GetComponent<GardenSeedPlantingSequence>()?.IsPlaying != true;

        // Only the newly committed daily record enters this path. The same
        // camera/UI lifetime serves both effects; no growth recipe is generated.
        public static bool TryPlayMemory(GardenHomePresenter home, GardenState before, GardenState after,
            string memoryOrganId, Action finished)
        {
            if (!CanPresent(home, before, after) || string.IsNullOrEmpty(memoryOrganId)
                || before.InstallationId != after.InstallationId
                || PlantCodec.Encode(before.PlantAppearance.Recipe) != PlantCodec.Encode(after.PlantAppearance.Recipe)) return false;
            var prior = WeeklyPlants.Active(before); var current = WeeklyPlants.Active(after);
            var memory = current?.Memories.FirstOrDefault(m => m.OrganId == memoryOrganId && m.Kind == MemoryRecordKind.DailyEmotion);
            if (prior == null || current == null || prior.Id != current.Id || memory == null
                || prior.Memories.Any(m => m.OrganId == memoryOrganId)) return false;
            var record = after.DailyEmotionRecords.FirstOrDefault(r => r.IsCompleted && r.MemoId == memory.RecordId);
            if (record == null || before.DailyEmotionRecords.Any(r => r.Id == record.Id && r.IsCompleted)
                || !PlantMemoryGeometry.Build(after.PlantAppearance.Recipe, PlantAlbumHistory.Leaves(after, current.Id))
                    .Organs.Any(o => o.Selectable && o.MemoryIds.Contains(memoryOrganId))) return false;
            var owner = home.GetComponent<GardenMissionGrowthSequence>();
            if (owner == null) owner = home.gameObject.AddComponent<GardenMissionGrowthSequence>();
            if (owner.IsPlaying) return false;
            try { owner.BeginMemory(home, before, after, memoryOrganId, finished); return true; }
            catch (Exception exception)
            {
                Debug.LogException(exception); owner.Restore(false); return false;
            }
        }

        void Suspend(Behaviour behaviour)
        {
            if (behaviour == null || suspended.Any(item => item.Value == behaviour)) return;
            suspended.Add(new KeyValuePair<bool, Behaviour>(behaviour.enabled, behaviour));
            behaviour.enabled = false;
        }
        void Begin(GardenHomePresenter presenter, GardenState before, GardenState savedAfter, Action finished)
            => BeginPresentation(presenter, before, savedAfter, finished, null);
        void BeginMemory(GardenHomePresenter presenter, GardenState before, GardenState savedAfter, string memoryOrganId, Action finished)
            => BeginPresentation(presenter, before, savedAfter, finished, memoryOrganId);
        void BeginPresentation(GardenHomePresenter presenter, GardenState before, GardenState savedAfter, Action finished, string memoryOrganId)
        {
            home = presenter; after = savedAfter; completed = finished; camera = home.gardenCamera;
            MemoryOrganId = memoryOrganId; IsMemoryReveal = !string.IsNullOrEmpty(memoryOrganId);
            IsPlantCompletion = !IsMemoryReveal && IsNewPlantCompletion(before, after);
            bool newIndividual=before.PlantAppearance.Recipe.InstanceId!=after.PlantAppearance.Recipe.InstanceId;
            completionOnly = IsPlantCompletion && !newIndividual
                && before.PlantAppearance.Recipe.GrowthStep == after.PlantAppearance.Recipe.GrowthStep;
            // Freeze the user's presentation preference for this one playback.
            // A later custom effect prefab must not bypass the quiet path.
            UsesReducedMotion = FigmaMissionUi.ReducedMotion;
            oldCamera = new CameraState(camera); oldActive = RenderTexture.active;
            visualsWereActive = home.gardenVisuals.activeSelf;
            IsPlaying = true; Phase = "swirl"; Progress = 0; PeakParticleCount = 0; revealed = false;
            // Keep all controllers mounted, but stop navigation and raycasts while
            // their canvases are hidden. No OnDisable-driven draft is discarded.
            Suspend(home.navigation); Suspend(home); Suspend(home.activity);
            foreach (var layout in FindObjectsByType<PrototypeGardenPreviewLayout>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (layout.orbit != null && layout.orbit.previewCamera == camera) { Suspend(layout); Suspend(layout.orbit); }
            foreach (var raycaster in FindObjectsByType<GraphicRaycaster>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Suspend(raycaster);
            home.gardenVisuals.SetActive(true);
            var firstRecipe = newIndividual ? NextPlantBeforeGrowth(after) : before.PlantAppearance.Recipe;
            growthFrames = IsMemoryReveal || completionOnly ? Array.Empty<PlantRecipe>() : UsesReducedMotion ? new[] { after.PlantAppearance.Recipe }
                : AnimationFrames(before, after);
            nextGrowthFrame = 0;
            home.RefreshFromState(IsMemoryReveal || newIndividual || completionOnly ? after : before);
            if(newIndividual)home.RenderGrowthAppearance(firstRecipe,1.9f);
            beforeScale = home.ProceduralPlant.transform.localScale.x;
            afterScale = WeeklyPlants.Active(after)?.RenderScale ?? GardenPlantVisuals.ScaleForGrowth(GardenPlantVisuals.TotalGrowth(after));
            Suspend(home.gardenVisuals.GetComponent<GardenSkyEnvironment>());
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                canvases.Add(new KeyValuePair<bool, Canvas>(canvas.enabled, canvas)); canvas.enabled = false;
            }
            EventSystem.current?.SetSelectedGameObject(null);
            screen = new GameObject("Mission growth full-screen garden", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var overlay = screen.GetComponent<Canvas>(); overlay.renderMode = RenderMode.ScreenSpaceOverlay; overlay.sortingOrder = 32760;
            var imageNode = new GameObject("Unobstructed garden", typeof(RectTransform), typeof(RawImage)); imageNode.transform.SetParent(screen.transform, false);
            var image = imageNode.GetComponent<RawImage>(); image.texture = oldCamera.Target; image.color = Color.white; image.raycastTarget = true;
            presentation = image;
            var rect = (RectTransform)imageNode.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (IsPlantCompletion) CreateCompletionTitle();
            camera.enabled = false; camera.aspect = Mathf.Max(1, Screen.width) / (float)Mathf.Max(1, Screen.height);
            camera.targetTexture = oldCamera.Target;
            compactFraming = !IsMemoryReveal && !UsesReducedMotion && savedAfter.PlantAppearance.Recipe.GrowthScheduleVersion != 0;
            var bounds = compactFraming ? AnimationBounds() : PlantBounds();
            focus = initialFocus = bounds.center;
            initialSize = Mathf.Max(.72f, bounds.extents.magnitude * 1.45f / Mathf.Min(1, camera.aspect));
            completionSize = initialSize;
            yaw = oldCamera.Rotation.eulerAngles.y;
            if (!UsesReducedMotion && !completionOnly)
            {
                effects = new GameObject("Mission growth effects (temporary)");
                effects.transform.SetParent(home.gardenVisuals.transform, false);
                if (IsMemoryReveal)
                {
                    var memoryEffect = effects.AddComponent<GardenMemoryLeafRevealEffect>();
                    memoryEffect.Configure(memoryOrganId); effect = memoryEffect;
                }
                else effect = effectPrefab != null ? Instantiate(effectPrefab, effects.transform) : effects.AddComponent<GardenPlantEvolutionEffect>();
                if (IsPlantCompletion && effect is GardenPlantEvolutionEffect evolution) evolution.ConfigureCompletion();
                effect.Begin(home.ProceduralPlant.transform);
            }
            started = Time.unscaledTime;
            RenderPlayback(0);
            if(!UsesReducedMotion && !IsMemoryReveal)
                GardenSfxPlayer.Play(completionOnly ? GardenSfxCue.PlantCompletion : GardenSfxCue.GrowthSwirl);
        }

        void CreateCompletionTitle()
        {
            var scaler = screen.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844);
            var gold = new Color32(255, 228, 162, 255);
            var title = FigmaMissionUi.Box(screen.transform, "Plant completion title", 24, 28, 342, 120,
                new Color32(213, 183, 120, 230), 20);
            var safe = Screen.safeArea;
            float screenWidth = Mathf.Max(1, Screen.width), screenHeight = Mathf.Max(1, Screen.height);
            title.anchorMin = new Vector2(safe.xMin / screenWidth, safe.yMax / screenHeight);
            title.anchorMax = new Vector2(safe.xMax / screenWidth, safe.yMax / screenHeight);
            title.offsetMin = new Vector2(24, -148); title.offsetMax = new Vector2(-24, -28);

            var panel = FigmaMissionUi.Box(title, "Plant completion panel", 1, 1, 340, 118,
                new Color32(17, 34, 28, 248), 19);
            panel.anchorMin = Vector2.zero; panel.anchorMax = Vector2.one;
            panel.offsetMin = Vector2.one; panel.offsetMax = -Vector2.one;
            var caption = FigmaMissionUi.Label(panel, "함께 키운 식물이 완성됐어요", 16, 15, 308, 29,
                17, new Color32(237, 243, 232, 255), true, TextAnchor.MiddleCenter);
            caption.name = "Plant completion caption";
            caption.rectTransform.anchorMax = Vector2.one;
            caption.rectTransform.offsetMax = new Vector2(-16, -15);
            caption.rectTransform.offsetMin = new Vector2(16, -44);

            completionSpecies = FigmaMissionUi.Label(panel, "", 16, 48, 308, 56, 40, gold, true, TextAnchor.MiddleCenter);
            completionSpecies.name = "Plant completion species";
            completionSpecies.rectTransform.anchorMax = Vector2.one;
            completionSpecies.rectTransform.offsetMax = new Vector2(-16, -48);
            completionSpecies.rectTransform.offsetMin = new Vector2(16, -104);
            completionSpecies.resizeTextForBestFit = true;
            completionSpecies.resizeTextMinSize = 25; completionSpecies.resizeTextMaxSize = 40;
            completionSpecies.verticalOverflow = VerticalWrapMode.Truncate;

            completionTitle = title.gameObject.AddComponent<CanvasGroup>();
            completionTitle.blocksRaycasts = false; completionTitle.interactable = false; completionTitle.alpha = 0;
        }

        Bounds PlantBounds()
        {
            var bounds = new Bounds(home.ProceduralPlant.transform.position + Vector3.up * .25f, Vector3.one * .5f);
            foreach (var renderer in home.ProceduralPlant.GetComponentsInChildren<Renderer>())
                if (renderer.GetComponentInParent<NaturalMemoryLeafGlow>() == null) bounds.Encapsulate(renderer.bounds);
            if (home.Planter != null) foreach (var renderer in home.Planter.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(renderer.bounds);
            return bounds;
        }
        Bounds AnimationBounds()
        {
            // Reserve the final stem and flowers before the first sprout frame.
            // CPU geometry bounds add no camera, renderer, material or owned mesh.
            var bounds = PlantBounds();
            var plant = home.ProceduralPlant.transform;
            var leaves = PlantAlbumHistory.Leaves(after, after.PlantAppearance.Recipe.InstanceId);
            for (int i = 0; i < growthFrames.Count; i++)
            {
                float scale = Mathf.Lerp(beforeScale, afterScale, (i + 1f) / growthFrames.Count);
                var matrix = plant.parent.localToWorldMatrix * Matrix4x4.TRS(plant.localPosition, plant.localRotation, Vector3.one * scale);
                var geometry = PlantMemoryGeometry.Build(growthFrames[i], leaves, home.MemoryPage, taperBasalStem:true);
                foreach (var vertex in geometry.Vertices)
                    bounds.Encapsulate(matrix.MultiplyPoint3x4(new Vector3((float)vertex.X, (float)vertex.Y, (float)vertex.Z)));
            }
            return bounds;
        }
        void LateUpdate()
        {
            if (!IsPlaying || restoring) return;
            try
            {
                if (IsPlantCompletion && MockupNavigation.BackPressed()) { Restore(); return; }
                float elapsed = Time.unscaledTime - started;
                RenderPlayback(elapsed);
                if (elapsed >= PlaybackDuration) Restore();
            }
            catch (Exception exception) { Debug.LogException(exception); Restore(); }
        }
        void RenderPlayback(float elapsed)
        {
            RenderFrame(completionOnly ? 1 : Mathf.Clamp01(elapsed / GrowthDuration));
            if (completionTitle == null) return;
            float start = completionOnly ? 0 : UsesReducedMotion ? ReducedMotionDuration : CompletionHoldStart;
            if (elapsed < start || (!completionOnly && !revealed)) return;
            Phase = "completion-hold";
            if (string.IsNullOrEmpty(completionSpecies.text))
                completionSpecies.text = GardenHomePresenter.VisiblePlantName(after.PlantAppearance.Recipe, true);
            completionTitle.alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, start + .25f, elapsed))
                * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(PlaybackDuration - .35f, PlaybackDuration, elapsed)));
        }
        // Recreate only the committed new seed's presentation before this mission.
        // Historical stored credits replay in their saved order; no domain state is changed.
        internal static PlantRecipe NextPlantBeforeGrowth(GardenState state)
        {
            var current=state.PlantAppearance.Recipe;
            var recipe=PlantGenerator.Create(state.InstallationId,current.InstanceId,current.MaxGrowthSteps,current.GrowthMode,
                current.SeedSpeciesId,current.GrowthScheduleVersion);
            recipe.MeshVersion=current.MeshVersion;
            var command=state.PlantStartCommands.FirstOrDefault(c=>c.PlantInstanceId==current.InstanceId);
            if(command==null)return recipe;
            int offset=state.PlantStartCommands.TakeWhile(c=>c!=command).Sum(c=>c.AppliedGrowthSteps);
            foreach(var credit in state.PracticeGrowthRecords.Where(r=>r.Outcome==PracticeGrowthOutcome.Stored)
                .Skip(offset).Take(command.AppliedGrowthSteps))
            {
                GrowthCategory category;
                if(credit.MissionId==DailyEmotionPolicy.MissionId)category=GrowthCategory.Reflection;
                else if(!GardenPlantVisuals.TryCategory(credit.MissionId,out category))throw new InvalidOperationException("Stored growth category is missing.");
                recipe.Counts[(int)category]++; recipe=PlantGenerator.AdvanceMission(recipe);
            }
            return recipe;
        }

        internal static IReadOnlyList<PlantRecipe> AnimationFrames(GardenState before, GardenState after)
        {
            var target=after.PlantAppearance.Recipe;
            if(before.PlantAppearance.Recipe.InstanceId!=target.InstanceId)
                return PlantGenerator.GrowthFrames(NextPlantBeforeGrowth(after),target);
            var command=after.PlantStartCommands.FirstOrDefault(c=>c.PlantInstanceId==target.InstanceId);
            var prior=before.PlantStartCommands.FirstOrDefault(c=>c.PlantInstanceId==target.InstanceId);
            int previouslyApplied=prior?.AppliedGrowthSteps??0;
            int newlyApplied=(command?.AppliedGrowthSteps??0)-previouslyApplied;
            if(newlyApplied<=0)return PlantGenerator.GrowthFrames(before.PlantAppearance.Recipe,target);

            // Several saved credits can cross the differentiation boundary in
            // one playback. Replay their original categories in order, rather
            // than letting the final combined counts change that earlier shape.
            var frames=new List<PlantRecipe>();
            var recipe=PlantCodec.Clone(before.PlantAppearance.Recipe);
            void Append(PracticeGrowthRecord credit)
            {
                GrowthCategory category;
                if(credit.MissionId==DailyEmotionPolicy.MissionId)category=GrowthCategory.Reflection;
                else if(!GardenPlantVisuals.TryCategory(credit.MissionId,out category))
                    throw new InvalidOperationException("Growth animation category is missing.");
                var counted=PlantCodec.Clone(recipe);
                counted.Counts[(int)category]++;
                var next=PlantGenerator.AdvanceMission(counted);
                frames.AddRange(PlantGenerator.GrowthFrames(recipe,next));
                recipe=next;
            }
            int offset=after.PlantStartCommands.TakeWhile(c=>c!=command).Sum(c=>c.AppliedGrowthSteps)+previouslyApplied;
            var credits=after.PracticeGrowthRecords.Where(r=>r.Outcome==PracticeGrowthOutcome.Stored)
                .Skip(offset).Take(newlyApplied).ToArray();
            if(credits.Length!=newlyApplied)throw new InvalidOperationException("Growth animation credit source is missing.");
            foreach(var credit in credits)Append(credit);
            foreach(var credit in after.PracticeGrowthRecords.Where(r=>r.PlantInstanceId==target.InstanceId
                && r.Outcome==PracticeGrowthOutcome.Grown && !before.PracticeGrowthRecords.Any(p=>p.SessionId==r.SessionId)))Append(credit);
            if(PlantCodec.Encode(recipe)!=PlantCodec.Encode(target))
                throw new InvalidOperationException("Stored growth animation differs from the committed plant appearance.");
            return frames;
        }

        void RenderFrame(float progress)
        {
            Progress = progress;
            // Mesh topology can change as organs appear. Show the generator's
            // detached intermediate recipes instead of interpolating vertex indices.
            // With two intermediate samples, each remains visible for .55 seconds.
            while (!revealed && nextGrowthFrame < growthFrames.Count)
            {
                bool final = nextGrowthFrame == growthFrames.Count - 1;
                float boundary = final ? .56f : Mathf.Lerp(.32f, .56f, nextGrowthFrame / (float)(growthFrames.Count - 1));
                if (progress < boundary) break;
                effect?.BeforePlantChanges();
                if (final)
                {
                    home.RefreshFromState(after);
                    effect?.Reveal(home.ProceduralPlant.transform);
                    revealed = true;
                    if (IsPlantCompletion && !UsesReducedMotion)
                    {
                        var finalBounds = PlantBounds();
                        focus = finalBounds.center;
                        float safeFit = finalBounds.extents.magnitude * 1.18f / Mathf.Min(1, camera.aspect);
                        completionSize = Mathf.Min(initialSize, Mathf.Max(initialSize * .76f, safeFit));
                    }
                    GardenSfxPlayer.StopGrowth();
                    if(!UsesReducedMotion)
                        GardenSfxPlayer.Play(IsPlantCompletion ? GardenSfxCue.PlantCompletion : GardenSfxCue.GrowthBloom);
                }
                else
                {
                    float fraction = (nextGrowthFrame + 1f) / growthFrames.Count;
                    home.RenderGrowthAppearance(growthFrames[nextGrowthFrame], Mathf.Lerp(beforeScale, afterScale, fraction));
                    effect?.Intermediate(home.ProceduralPlant.transform);
                }
                if (!compactFraming) focus = PlantBounds().center;
                nextGrowthFrame++;
            }
            Phase = IsMemoryReveal ? (UsesReducedMotion ? "quiet-memory" : progress < .5f ? "memory-fall" : progress < .78f ? "memory-glow" : "memory-fade")
                : UsesReducedMotion ? (revealed ? "quiet-after" : "quiet-before")
                    : progress < .43f ? "swirl" : progress < .61f ? "transform" : "burst";
            effect?.Sample(progress); PeakParticleCount = Mathf.Max(PeakParticleCount, effect?.ParticleCount ?? 0);
            // About five degrees per second, with a gentle start/stop. The same
            // offscreen camera and render target continue to feed a full-screen image.
            if (UsesReducedMotion)
            {
                // Keep the familiar full-garden framing, with no orbit, pan,
                // flashing material or particles. A small, slow dim softens the
                // committed model swap without brightening the whole screen.
                oldCamera.RestorePose(camera);
                float shade = 1 - .08f * Mathf.Sin(Mathf.PI * Mathf.InverseLerp(.25f, .85f, progress));
                presentation.color = new Color(shade, shade, shade, 1);
            }
            else
            {
                float motion = IsPlantCompletion ? Mathf.Clamp01(progress * Duration / CompletionHoldStart) : progress;
                float orbit = Mathf.SmoothStep(0, 1, motion) * 24;
                var rotation = Quaternion.Euler(23, yaw + orbit, 0);
                float panEnd = IsPlantCompletion ? CompletionHoldStart / Duration : .9f;
                var center = Vector3.Lerp(initialFocus, focus, Mathf.InverseLerp(.56f, panEnd, progress));
                camera.transform.SetPositionAndRotation(center + rotation * Vector3.back * 5.8f, rotation);
                float revealFocus = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.56f, panEnd, progress));
                camera.orthographicSize = Mathf.Lerp(initialSize, completionSize, revealFocus);
                if (IsPlantCompletion && !completionOnly)
                {
                    // Let the final silhouette stand out before the garden returns to its full color.
                    float anticipation = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.12f, .43f, progress))
                        * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.55f, panEnd, progress)));
                    float shade = 1 - .22f * anticipation;
                    presentation.color = new Color(shade, shade, shade, 1);
                }
            }
            camera.ResetProjectionMatrix();
            if (GardenSkyEnvironment.CanRenderGarden) camera.Render();
        }

        public void Interrupt() { if (IsPlaying) Restore(); }
        void OnApplicationPause(bool paused) { if (paused) Interrupt(); }
        void OnApplicationFocus(bool focused) { if (!focused) Interrupt(); }
        void OnDisable() { if (IsPlaying) Restore(); }
        void OnDestroy() { if (IsPlaying) Restore(); }
        void Restore(bool invokeContinuation = true)
        {
            if (restoring || !IsPlaying) return;
            restoring = true;
            GardenSfxPlayer.StopGrowth();
            var continuation = completed; completed = null;
            try
            {
                if (effect != null) effect.Finish();
                if (home != null && home.activity != null && home.activity.HasOpenState)
                    home.RefreshFromState(); // Show committed growth even after an interrupted effect.
            }
            catch (Exception exception) { Debug.LogException(exception); }
            finally
            {
                RestoreSafely(() => ReleaseOwned(effects));
                RestoreSafely(() => ReleaseOwned(screen));
                RestoreSafely(() => { if (home != null && home.gardenVisuals != null) home.gardenVisuals.SetActive(visualsWereActive); });
                foreach (var item in canvases) RestoreSafely(() => { if (item.Value != null) item.Value.enabled = item.Key; });
                // Orbit.OnEnable can set a pose: restore the precise captured
                // camera only after all original behaviours are re-enabled.
                for (int i = suspended.Count - 1; i >= 0; i--)
                {
                    var item = suspended[i]; RestoreSafely(() => { if (item.Value != null) item.Value.enabled = item.Key; });
                }
                RestoreSafely(() => { if (camera != null) oldCamera.Restore(camera); });
                RenderTexture.active = oldActive;
                canvases.Clear(); suspended.Clear(); effect = null; effects = null; screen = null; presentation = null;
                completionTitle = null; completionSpecies = null; completionOnly = false; IsPlantCompletion = false;
                growthFrames = Array.Empty<PlantRecipe>(); nextGrowthFrame = 0;
                IsPlaying = false; IsMemoryReveal = false; MemoryOrganId = null; Phase = "idle"; restoring = false;
            }
            // Always release the caller's one-shot latch. The caller checks its
            // own lifetime before rendering a page after disable or destruction.
            if (invokeContinuation) continuation?.Invoke();
        }

        static void RestoreSafely(Action action)
        {
            try { action(); } catch (Exception exception) { Debug.LogException(exception); }
        }

        static void ReleaseOwned(GameObject value)
        {
            if (value == null) return;
            value.SetActive(false);
            if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
        }

        sealed class CameraState
        {
            public readonly RenderTexture Target;
            public readonly Quaternion Rotation;
            readonly Vector3 position;
            readonly Matrix4x4 projection;
            readonly float size, aspect;
            readonly bool enabled;
            public CameraState(Camera camera)
            {
                Target = camera.targetTexture; Rotation = camera.transform.rotation; position = camera.transform.position;
                projection = camera.projectionMatrix; size = camera.orthographicSize; aspect = camera.aspect; enabled = camera.enabled;
            }
            public void Restore(Camera camera)
            {
                camera.targetTexture = Target; camera.transform.SetPositionAndRotation(position, Rotation);
                camera.orthographicSize = size; camera.aspect = aspect; camera.projectionMatrix = projection; camera.enabled = enabled;
            }
            public void RestorePose(Camera camera)
            {
                camera.transform.SetPositionAndRotation(position, Rotation);
                camera.orthographicSize = size;
            }
        }
    }
}
