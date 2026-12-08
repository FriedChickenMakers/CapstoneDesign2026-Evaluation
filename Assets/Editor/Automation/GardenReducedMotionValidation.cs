using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    // Explicit graphics batch entry only. The same runtime presenter/effect is
    // sampled against a real copied scene and a synthetic in-memory save. This
    // is deterministic frame validation, not elapsed-time Play/device evidence.
    public static class GardenReducedMotionValidation
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        const string Preference = "ui.reduce-motion";
        [Serializable] sealed class Check { public string name, status, detail; }
        [Serializable] sealed class Report
        {
            public string utc, unityVersion;
            public string environment = "Isolated synthetic Unity graphics batch; actual runtime frame sampling; no user preferences, save, device or OS input";
            public int passed, failed, assertions;
            public bool preferenceRestored, runtimeMotionRestored;
            public List<Check> checks = new List<Check>();
        }
        sealed class Store : IStateStore
        {
            string xml;
            public int Writes;
            public GardenState Load() => xml == null ? null : StateCodec.Decode(xml);
            public void Save(GardenState state) { xml = StateCodec.Encode(state); Writes++; }
        }
        sealed class Clock : IClock
        {
            public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.Parse("2026-11-12T10:00:00+09:00");
            public TimeZoneInfo TimeZone => TimeZoneInfo.CreateCustomTimeZone("Synthetic-KST", TimeSpan.FromHours(9), "Synthetic KST", "Synthetic KST");
        }
        static Report report;
        static string output;

        public static void RunBatch()
        {
            string artifacts = Environment.GetEnvironmentVariable("CAPSTONE_ARTIFACTS");
            string project = Path.GetFullPath(Directory.GetCurrentDirectory());
            if (!Application.isBatchMode || Application.isPlaying || Application.companyName != "CapstoneSyntheticValidation"
                || project.IndexOf(Path.DirectorySeparatorChar + "artifacts" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) < 0
                || string.IsNullOrWhiteSpace(artifacts) || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("A copied synthetic graphics batch project and explicit output are required.");
            output = Path.Combine(Path.GetFullPath(artifacts), "reduced-motion-validation");
            if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new InvalidOperationException("Use a fresh output directory.");
            Directory.CreateDirectory(output);
            report = new Report { utc = DateTimeOffset.UtcNow.ToString("O"), unityVersion = Application.unityVersion };
            // This identity check precedes every preference access. Only the
            // copied project's own setting is temporarily changed and restored.
            bool hadPreference = PlayerPrefs.HasKey(Preference);
            int originalPreference = PlayerPrefs.GetInt(Preference, 0);
            bool originalReducedMotion = FigmaMissionUi.ReducedMotion;
            try
            {
                AndroidPlatformBridge.UseMockProvider();
                Run("Legacy saved reduced motion cannot enable the runtime mode", () =>
                {
                    PlayerPrefs.SetInt(Preference, 1);
                    PlayerPrefs.Save();
                    Assert(!FigmaMissionUi.ReducedMotion, "Normal motion remains the default even when the copied project's legacy preference is enabled.");
                });
                Run("Normal motion retains orbit, white stage and celebration", () => Validate(false, false));
                Run("Reduced motion keeps a static camera and quiet committed reveal", () => Validate(true, false));
                Run("Reduced-motion interruption restores state and releases UI once", () => Validate(true, true));
                Run("Historical single-step plants retain their reveal boundary", () => Validate(false, false, 0, true));
                foreach (var size in new[] { new Vector2Int(360, 640), new Vector2Int(390, 844) })
                {
                    var portrait = size;
                    Run("Compact differentiation shows step 7 without clipping " + size,
                        () => Validate(false, false, 3, false, portrait.x, portrait.y));
                    Run("Compact completion shows steps 19 and 20 before one burst " + size,
                        () => Validate(false, false, 9, false, portrait.x, portrait.y));
                }
                Run("Interrupting an intermediate frame restores the completed plant", () => Validate(false, true, 9));
                foreach (var size in new[] { new Vector2Int(320, 568), new Vector2Int(390, 844) })
                {
                    var portrait = size;
                    Run("Recommended seed falls and reveals the committed garden " + size, () => ValidateSeed(portrait, 0));
                }
                Run("Pausing seed planting before its flash reveals once and releases input", () => ValidateSeed(new Vector2Int(390, 844), 1));
                Run("Pausing seed planting after its flash does not reveal twice", () => ValidateSeed(new Vector2Int(390, 844), 2));
                Run("Manual stored growth replays mixed categories through differentiation", () => ValidateStoredGrowth(true));
                Run("First mission replays stored growth before its own credited stage", () => ValidateStoredGrowth(false));
            }
            finally
            {
                FigmaMissionUi.ReducedMotion = originalReducedMotion;
                report.runtimeMotionRestored = FigmaMissionUi.ReducedMotion == originalReducedMotion;
                if (hadPreference) PlayerPrefs.SetInt(Preference, originalPreference); else PlayerPrefs.DeleteKey(Preference);
                PlayerPrefs.Save();
                report.preferenceRestored = PlayerPrefs.HasKey(Preference) == hadPreference
                    && PlayerPrefs.GetInt(Preference, 0) == originalPreference;
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                File.WriteAllText(Path.Combine(output, "report.json"), JsonUtility.ToJson(report, true));
            }
            if (report.failed > 0 || !report.preferenceRestored || !report.runtimeMotionRestored) throw new InvalidOperationException("Reduced-motion validation failed; inspect its report.");
        }

        static void Run(string name, Action action)
        {
            try { action(); report.passed++; report.checks.Add(new Check { name = name, status = "pass" }); }
            catch (Exception error) { report.failed++; report.checks.Add(new Check { name = name, status = "fail", detail = error.ToString() }); }
        }
        static void Assert(bool condition, string message)
        {
            report.assertions++;
            if (!condition) throw new InvalidOperationException(message);
        }

        static void Validate(bool reduced, bool interrupt, int initialMissions = 0, bool legacy = false, int width = 390, int height = 844)
        {
            FigmaMissionUi.ReducedMotion = reduced;
            EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single);
            var nav = UnityEngine.Object.FindFirstObjectByType<MockupNavigation>(FindObjectsInactive.Include);
            var ui = nav.activitiesPanel.GetComponent<WeekOneQuestDemo>();
            var store = new Store();
            var clock = new Clock();
            if (legacy)
            {
                // Synthetic pre-change schema 3 seed: the field was absent and
                // must remain a one-visual-step, 21-mission plant after reopening.
                using var seed = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 });
                Assert(seed.Open(), seed.LastError);
                var old = seed.Snapshot;
                old.PlantAppearance.Recipe.GrowthScheduleVersion = 0;
                WeeklyPlants.Active(old).Recipe.GrowthScheduleVersion = 0;
                StateCodec.Validate(old); store.Save(old);
            }
            using var service = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 });
            ui.Initialize(service, true);
            Assert(service.SelectMbctProgram("8w"), service.LastError);
            for (int i = 0; i < initialMissions; i++)
            {
                string previous = "synthetic-growth-preparation-" + i;
                Assert(service.BeginSession(previous, "free-mission:M17") && service.StartSession(previous)
                    && service.CompleteSession(previous), service.LastError);
                clock.UtcNow = clock.UtcNow.AddDays(1);
                Assert(service.RefreshCycle(null), service.LastError);
            }
            Assert(service.BeginSession("synthetic-reduced-motion", "free-mission:M03", 0)
                && service.StartSession("synthetic-reduced-motion"), service.LastError);
            var before = service.Snapshot;
            Assert(service.CompleteSession("synthetic-reduced-motion"), service.LastError);
            var after = service.Snapshot;
            Assert(PlantGrowthSchedule.CompletedMissions(after.PlantAppearance.Recipe)
                    == PlantGrowthSchedule.CompletedMissions(before.PlantAppearance.Recipe) + 1
                && after.PlantAppearance.Recipe.Counts.Sum() == before.PlantAppearance.Recipe.Counts.Sum() + 1,
                "Fixture earns one real committed growth step before any presentation.");
            Assert(after.PlantAppearance.Recipe.GrowthStep == (legacy ? 1 : initialMissions == 9 ? 21 : (initialMissions + 1) * 2),
                "The visible mesh step follows the versioned schedule, including the final three-sample transition.");
            nav.ShowIsland();
            var home = UnityEngine.Object.FindFirstObjectByType<GardenHomePresenter>(FindObjectsInactive.Include);
            if (!(bool)typeof(MonoBehaviour).GetProperty("didAwake").GetValue(home))
                typeof(GardenHomePresenter).GetMethod("Awake", Private).Invoke(home, null);
            home.RefreshFromState(before);
            Canvas.ForceUpdateCanvases();
            var camera = home.gardenCamera;
            Assert(camera != null && camera.targetTexture != null && home.ProceduralPlant != null, "Real garden camera, RenderTexture and procedural plant exist.");
            var originalTarget = camera.targetTexture;
            var portraitTarget = new RenderTexture(width, height, 24) { name = "Synthetic growth portrait target" };
            portraitTarget.Create(); camera.targetTexture = portraitTarget; camera.aspect = width / (float)height;
            var position = camera.transform.position; var rotation = camera.transform.rotation;
            float size = camera.orthographicSize; var target = camera.targetTexture; var active = RenderTexture.active;
            int cameraCount = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .ToDictionary(canvas => canvas, canvas => canvas.enabled);
            string saved = StateCodec.Encode(service.Snapshot); int writes = store.Writes, callbacks = 0;
            var sequence = home.gameObject.AddComponent<GardenMissionGrowthSequence>();
            var begin = typeof(GardenMissionGrowthSequence).GetMethod("Begin", Private);
            var frame = typeof(GardenMissionGrowthSequence).GetMethod("RenderFrame", Private);
            try
            {
                begin.Invoke(sequence, new object[] { home, before, after, (Action)(() => callbacks++) });
                // Batch mode has no phone Screen. Apply the same Begin framing
                // equation to this explicit portrait surface before sampling it.
                float portraitAspect = width / (float)height;
                var sizeField = typeof(GardenMissionGrowthSequence).GetField("initialSize", Private);
                var boundsMethod = typeof(GardenMissionGrowthSequence).GetMethod(!reduced && !legacy ? "AnimationBounds" : "PlantBounds", Private);
                var framing = (Bounds)boundsMethod.Invoke(sequence, null);
                sizeField.SetValue(sequence, Mathf.Max(.72f, framing.extents.magnitude * 1.45f / Mathf.Min(1, portraitAspect)));
                camera.aspect = portraitAspect;
                bool completion = GardenPlantVisuals.IsCompleted(after);
                float duration = completion ? (reduced ? 2.8f : GardenMissionGrowthSequence.CompletionDuration) : (reduced ? 1.2f : 4.6f);
                Assert(sequence.IsPlaying && sequence.UsesReducedMotion == reduced && sequence.IsPlantCompletion == completion
                    && Mathf.Approximately(sequence.PlaybackDuration, duration), "The runtime mode selects the correct playback duration.");
                foreach (float progress in interrupt ? new[] { .2f, .35f, .45f } : new[] { .2f, .35f, .49f, .7f, .95f })
                {
                    frame.Invoke(sequence, new object[] { progress });
                    Assert(sequence.OrdinaryUiHidden && camera.targetTexture == target, "Both modes hide ordinary UI and retain the original render target.");
                    Assert(StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes, "Sampling growth never writes records, progression or currency.");
                    var materials = home.ProceduralPlant.GetComponentsInChildren<Renderer>(true).SelectMany(renderer => renderer.sharedMaterials).ToArray();
                    if (reduced)
                    {
                        Assert(Vector3.Distance(position, camera.transform.position) < .001f && Quaternion.Angle(rotation, camera.transform.rotation) < .01f
                            && Mathf.Approximately(camera.orthographicSize, size), "Reduced motion has no orbit, pan or zoom at any sampled stage.");
                        Assert(sequence.PeakParticleCount == 0 && !sequence.GetComponentsInChildren<GardenGrowthEffect>(true).Any()
                            && !materials.Any(material => material.shader.name == "Capstone/Plant Growth White"), "Quiet presentation allocates no effect and never flashes plant materials.");
                        var image = UnityEngine.Object.FindObjectsByType<RawImage>(FindObjectsSortMode.None).Single(item => item.name == "Unobstructed garden");
                        Assert(image.color.r >= .92f && image.color.r <= 1 && Mathf.Approximately(image.color.a, 1), "Quiet reveal uses only gentle bounded dimming, with no bright flash.");
                    }
                    else
                    {
                        Assert(Quaternion.Angle(rotation, camera.transform.rotation) > 1, "Normal cinematic retains its moving camera.");
                        if (Mathf.Approximately(progress, .49f)) Assert(materials.All(material => material.shader.name == "Capstone/Plant Growth White"), "Normal pre-reveal frame keeps its white silhouette.");
                        if (Mathf.Approximately(progress, .7f)) Assert(sequence.PeakParticleCount > 56, "Normal reveal keeps its celebration burst.");
                        if (progress < .56f) Assert(sequence.PeakParticleCount <= 56, "Intermediate frames never emit a completion burst.");
                        AssertPlantFits(home, camera);
                    }
                    int expected = progress >= .56f ? after.PlantAppearance.Recipe.GrowthStep : before.PlantAppearance.Recipe.GrowthStep;
                    if (!reduced && !legacy && progress >= .32f && progress < .56f)
                        expected += initialMissions == 9 && progress >= .44f ? 2 : 1;
                    Assert(home.RenderedRecipe.GrowthStep == expected,
                        "The model shows the scheduled intermediate recipe and only reaches the committed endpoint at the reveal boundary.");
                    if (!interrupt && progress >= .32f && progress < .9f)
                        Capture(target, (legacy ? "legacy" : reduced ? "reduced" : "compact") + "-from-" + initialMissions
                            + "-visual-" + expected + "-" + width + "x" + height + ".png");
                }
                if (interrupt) typeof(GardenMissionGrowthSequence).GetMethod("OnApplicationPause", Private).Invoke(sequence, new object[] { true });
                else sequence.Interrupt();
                sequence.Interrupt();
                Assert(!sequence.IsPlaying && callbacks == 1, "Finishing or interrupting releases its continuation exactly once.");
                Assert(Vector3.Distance(position, camera.transform.position) < .001f && Quaternion.Angle(rotation, camera.transform.rotation) < .01f
                    && Mathf.Approximately(camera.orthographicSize, size) && camera.targetTexture == target && RenderTexture.active == active,
                    "Camera pose, target and active RenderTexture are restored exactly.");
                Assert(canvases.All(item => item.Key == null || item.Key.enabled == item.Value), "Every surviving ordinary canvas restores its prior enabled state.");
                Assert(home.RenderedRecipe.GrowthStep == after.PlantAppearance.Recipe.GrowthStep
                    && StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes, "Interruption shows the committed plant without another save or reward.");
                Assert(UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == cameraCount,
                    "Neither growth mode adds a camera.");
                Assert(!UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Any(item => item.name == "Mission growth effects (temporary)" || item.name == "Mission growth full-screen garden"), "Temporary presentation roots are released.");
            }
            finally
            {
                sequence.Interrupt();
                if (camera != null) camera.targetTexture = originalTarget;
                portraitTarget.Release(); UnityEngine.Object.DestroyImmediate(portraitTarget);
            }
        }

        static void AssertPlantFits(GardenHomePresenter home, Camera camera)
        {
            foreach (var renderer in home.ProceduralPlant.GetComponentsInChildren<MeshRenderer>())
            {
                var bounds = renderer.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var point = camera.WorldToViewportPoint(bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                    Assert(point.z > 0 && point.x >= .015f && point.x <= .985f && point.y >= .015f && point.y <= .985f,
                        "Plant bounds remain visible in portrait at every intermediate and final recipe.");
                }
            }
        }

        static void ValidateStoredGrowth(bool manual)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single);
            var nav = UnityEngine.Object.FindFirstObjectByType<MockupNavigation>(FindObjectsInactive.Include);
            var ui = nav.activitiesPanel.GetComponent<WeekOneQuestDemo>();
            var historical = new GardenState { MigrationCompleted = true, Nutrient = 71, LegacyGrowth = .3f };
            GardenPlantVisuals.Sync(historical);
            string[] missions = { "course:P01", "free-mission:M02", "free-mission:M17", "course:P04", "free-mission:M03", "course:P02" };
            for (int i = 0; i < missions.Length; i++)
            {
                var at = DateTimeOffset.Parse("2026-09-01T10:00:00Z").AddDays(i);
                string cycle = at.ToString("yyyy-MM-dd"); historical.LastCycleId = cycle;
                historical.DailyDecisions.Add(new DailyDecision { CycleId = cycle, AppliedUtc = at.ToString("O"), TimeZoneId = "UTC", VisitorId = "" });
                historical.PracticeGrowthRecords.Add(new PracticeGrowthRecord { SessionId = "synthetic-animation-bank-" + i,
                    EligibilityKey = cycle + "|" + missions[i], CycleId = cycle, MissionId = missions[i],
                    CommittedUtc = at.ToString("O"), Outcome = PracticeGrowthOutcome.Stored });
            }
            historical.StoredGrowthSteps = missions.Length;
            var store = new Store(); store.Save(historical);
            using var service = new GardenStateService(store, new Clock(), new DemoBalanceConfig { VisitorChancePercent = 0 });
            ui.Initialize(service, true);
            string source = service.CurrentPlantInstanceId;
            Assert(service.MoveCurrentPlantToAlbum("synthetic-animation-bank-album", source)
                && service.PlantRecommendedSeed("synthetic-animation-bank-seed", source), service.LastError);
            if (!manual)
                Assert(service.RefreshCycle(null) && service.BeginSession("synthetic-animation-bank-mission", "free-mission:M17", 0)
                    && service.StartSession("synthetic-animation-bank-mission"), service.LastError);
            var before = service.Snapshot;
            Assert(before.PlantAppearance.Recipe.GrowthStep == 0 && before.StoredGrowthSteps == 6,
                "The bank remains unapplied on the newly planted seed before its explicit growth action.");
            Assert(manual ? service.ApplyStoredPlantGrowth("synthetic-animation-bank-apply", service.CurrentPlantInstanceId)
                : service.CompletePracticeSession("synthetic-animation-bank-mission"), service.LastError);
            var after = service.Snapshot; string saved = StateCodec.Encode(after); int writes = store.Writes;
            int credits = manual ? 6 : 7;
            Assert(after.PlantAppearance.Recipe.GrowthStep == credits * 2 && after.PlantAppearance.Recipe.Counts.Sum() == credits
                && after.StoredGrowthSteps == 0 && after.Coins == before.Coins + (manual ? 0 : GardenEconomyPolicy.AdditionalMissionCoins),
                "Six historical credits and at most one actual mission are committed once with their correct wallet result.");
            var method = typeof(GardenMissionGrowthSequence).GetMethod("AnimationFrames", BindingFlags.Static | BindingFlags.NonPublic);
            string beforeSaved = StateCodec.Encode(before);
            var frames = (IReadOnlyList<PlantRecipe>)method.Invoke(null, new object[] { before, after });
            Assert(frames.Count == credits * 2 && frames.Select(item => item.GrowthStep).SequenceEqual(Enumerable.Range(1, credits * 2))
                && PlantCodec.Encode(frames.Last()) == PlantCodec.Encode(after.PlantAppearance.Recipe),
                "Stored playback retains every intermediate sample in order and ends at the exact committed recipe.");
            var expected = PlantCodec.Clone(before.PlantAppearance.Recipe);
            var categories = manual ? missions : missions.Concat(new[] { "free-mission:M17" }).ToArray();
            for (int i = 0; i < categories.Length; i++)
            {
                Assert(GardenPlantVisuals.TryCategory(categories[i], out var category), "Every synthetic bank category is recognized.");
                expected.Counts[(int)category]++; expected = PlantGenerator.AdvanceMission(expected);
                Assert(PlantCodec.Encode(frames[i * 2 + 1]) == PlantCodec.Encode(expected)
                    && frames[i * 2].Counts.SequenceEqual(expected.Counts),
                    "Each stored category is applied once at its own step, before later categories can affect differentiation.");
            }
            Assert(StateCodec.Encode(before) == beforeSaved && StateCodec.Encode(after) == saved
                && StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes,
                "Computing detached frames leaves both snapshots and durable state untouched.");

            nav.ShowIsland(); var home = nav.home;
            if (!(bool)typeof(MonoBehaviour).GetProperty("didAwake").GetValue(home))
                typeof(GardenHomePresenter).GetMethod("Awake", Private).Invoke(home, null);
            home.RefreshFromState(before); Canvas.ForceUpdateCanvases();
            var camera = home.gardenCamera; var originalTarget = camera.targetTexture;
            var target = new RenderTexture(390, 844, 24) { name = "Synthetic stored growth portrait" }; target.Create();
            camera.targetTexture = target; camera.aspect = 390f / 844;
            int callbacks = 0;
            var sequence = home.gameObject.AddComponent<GardenMissionGrowthSequence>();
            var frame = typeof(GardenMissionGrowthSequence).GetMethod("RenderFrame", Private);
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .ToDictionary(canvas => canvas, canvas => canvas.enabled);
            try
            {
                FigmaMissionUi.ReducedMotion = false;
                typeof(GardenMissionGrowthSequence).GetMethod("Begin", Private).Invoke(sequence, new object[] { home, before, after, (Action)(() => callbacks++) });
                camera.aspect = 390f / 844;
                var bounds = (Bounds)typeof(GardenMissionGrowthSequence).GetMethod("AnimationBounds", Private).Invoke(sequence, null);
                typeof(GardenMissionGrowthSequence).GetField("initialSize", Private).SetValue(sequence,
                    Mathf.Max(.72f, bounds.extents.magnitude * 1.45f / camera.aspect));
                for (int i = 0; i < frames.Count; i++)
                {
                    float boundary = i == frames.Count - 1 ? .56f : Mathf.Lerp(.32f, .56f, i / (float)(frames.Count - 1));
                    frame.Invoke(sequence, new object[] { boundary + .0001f });
                    Assert(PlantCodec.Encode(home.RenderedRecipe) == PlantCodec.Encode(frames[i]),
                        "The actual garden renderer displays stored-growth intermediate " + frames[i].GrowthStep + " with its original profile.");
                    Assert(sequence.OrdinaryUiHidden && camera.targetTexture == target
                        && StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes,
                        "Stored playback hides ordinary UI and cannot reapply any persisted credit or award.");
                    Assert(i == frames.Count - 1 ? sequence.PeakParticleCount > 56 && sequence.PeakParticleCount <= 144 : sequence.PeakParticleCount <= 56,
                        "Only the final stored-growth appearance emits one celebration burst.");
                    AssertPlantFits(home, camera);
                    if (frames[i].GrowthStep == 7 || frames[i].GrowthStep == 8 || i == frames.Count - 1)
                        Capture(target, "stored-" + (manual ? "manual" : "first-mission") + "-visual-" + frames[i].GrowthStep + ".png");
                }
                frame.Invoke(sequence, new object[] { .75f });
                sequence.Interrupt(); sequence.Interrupt();
                Assert(callbacks == 1 && !sequence.IsPlaying && canvases.All(item => item.Key == null || item.Key.enabled == item.Value)
                    && PlantCodec.Encode(home.RenderedRecipe) == PlantCodec.Encode(after.PlantAppearance.Recipe),
                    "Stored growth restores the final committed model and ordinary UI exactly once.");
                Assert(!UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Any(item => item.name == "Mission growth effects (temporary)" || item.name == "Mission growth full-screen garden")
                    && StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes,
                    "Stored-growth cleanup releases owned effects without another wallet or growth transaction.");
            }
            finally
            {
                sequence.Interrupt(); if (camera != null) camera.targetTexture = originalTarget;
                target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
        }

        static void ValidateSeed(Vector2Int size, int interruption)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single);
            var nav = UnityEngine.Object.FindFirstObjectByType<MockupNavigation>(FindObjectsInactive.Include);
            var home = nav.home;
            var ui = nav.activitiesPanel.GetComponent<WeekOneQuestDemo>();
            var store = new Store(); var clock = new Clock();
            using var service = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 });
            ui.Initialize(service, true);
            Assert(service.DebugClearPlant("synthetic-animation-clear", service.CurrentPlantInstanceId), service.LastError);
            var empty = service.Snapshot;
            nav.ShowIsland();
            if (!(bool)typeof(MonoBehaviour).GetProperty("didAwake").GetValue(home))
                typeof(GardenHomePresenter).GetMethod("Awake", Private).Invoke(home, null);

            // Reuse the scene's legacy UI camera solely for offscreen test
            // capture. Production seed playback never creates or configures it.
            var captureCamera = home.oldCamera;
            Assert(captureCamera != null && captureCamera != home.gardenCamera, "The copied scene supplies its existing capture camera.");
            var captureTarget = new RenderTexture(size.x, size.y, 24) { name = "Synthetic seed overlay capture" };
            captureTarget.Create(); captureCamera.targetTexture = captureTarget;
            captureCamera.enabled = false; captureCamera.orthographic = true; captureCamera.orthographicSize = 5;
            captureCamera.aspect = size.x / (float)size.y; captureCamera.nearClipPlane = .1f; captureCamera.farClipPlane = 100;
            captureCamera.cullingMask = 1 << 5; captureCamera.clearFlags = CameraClearFlags.SolidColor; captureCamera.backgroundColor = Color.black;
            captureCamera.transform.SetPositionAndRotation(new Vector3(0, 0, -10), Quaternion.identity);
            foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = captureCamera; canvas.planeDistance = 1;
            }
            home.RefreshFromState(empty); Canvas.ForceUpdateCanvases();
            foreach (var layout in home.homeCanvas.GetComponentsInChildren<CapstoneDesign.Prototype.PrototypeGardenPreviewLayout>(true)) layout.Apply();
            Assert(home.RenderedRecipe == null && home.Planter != null, "Seed presentation starts from the actual empty planter.");
            string emptyId = service.CurrentPlantInstanceId;
            Assert(service.PlantRecommendedSeed("synthetic-animation-plant", emptyId), service.LastError);
            var committed = service.Snapshot; string saved = StateCodec.Encode(committed); int writes = store.Writes;
            Assert(committed.PlantAppearance.Recipe.InstanceId != emptyId && committed.PlantAppearance.Recipe.GrowthStep == 0,
                "The recommended individual is durably committed before its presentation begins.");
            var progressField = typeof(WeekOneQuestDemo).GetField("<SeedPlantingInProgress>k__BackingField", Private);
            var revealedField = typeof(WeekOneQuestDemo).GetField("<SeedPlantingRevealed>k__BackingField", Private);
            progressField.SetValue(ui, true); revealedField.SetValue(ui, false);
            var camera = home.gardenCamera; var target = camera.targetTexture; var active = RenderTexture.active;
            var position = camera.transform.position; var rotation = camera.transform.rotation;
            float zoom = camera.orthographicSize;
            int cameraCount = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            var canvasStates = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .ToDictionary(canvas => canvas, canvas => canvas.enabled);
            var groups = UnityEngine.Object.FindObjectsByType<CanvasGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(group => group.GetInstanceID()).OrderBy(id => id).ToArray();
            var behaviours = new Behaviour[] { home, home.navigation, home.activity }.Where(item => item != null)
                .ToDictionary(item => item, item => item.enabled);
            var orbit = home.homeCanvas.GetComponentInChildren<CapstoneDesign.Prototype.PrototypeIslandDrag>(true);
            var oldInput = orbit == null ? null : orbit.InputBlocked;
            int reveals = 0, finishes = 0;
            Action reveal = () =>
            {
                reveals++; revealedField.SetValue(ui, true); home.RefreshFromState(committed);
                // The normal garden presenter owns framing the newly visible
                // plant. Playback must not add its own orbit/zoom around that pose.
                position = camera.transform.position; rotation = camera.transform.rotation; zoom = camera.orthographicSize;
            };
            Action finish = () => { finishes++; progressField.SetValue(ui, false); home.RefreshFromState(committed); };
            var sequence = home.gameObject.AddComponent<GardenSeedPlantingSequence>();
            var registered = new List<KeyValuePair<Canvas, Graphic>>();
            try
            {
                typeof(GardenSeedPlantingSequence).GetMethod("Begin", Private).Invoke(sequence, new object[] { home, reveal, finish });
                var overlay = sequence.OverlayRoot.GetComponent<Canvas>();
                overlay.renderMode = RenderMode.ScreenSpaceCamera; overlay.worldCamera = captureCamera; overlay.planeDistance = .3f;
                foreach (var child in overlay.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 5;
                // Batch Screen remains the host desktop's size. The synthetic
                // capture target represents this phone's entire garden viewport.
                var backdrop = overlay.GetComponentsInChildren<RawImage>(true).Single();
                backdrop.rectTransform.anchorMin = Vector2.zero; backdrop.rectTransform.anchorMax = Vector2.one;
                backdrop.rectTransform.offsetMin = backdrop.rectTransform.offsetMax = Vector2.zero;
                foreach (var graphic in overlay.GetComponentsInChildren<Graphic>(true))
                {
                    GraphicRegistry.RegisterGraphicForCanvas(graphic.canvas, graphic);
                    registered.Add(new KeyValuePair<Canvas, Graphic>(graphic.canvas, graphic));
                }
                Canvas.ForceUpdateCanvases();
                var seed = overlay.transform.Find("Seed planting falling seed").GetComponent<Graphic>();
                var shield = overlay.transform.Find("Seed planting input shield").GetComponent<Image>();
                var art = overlay.transform.Find("Seed planting starlight").GetComponent<Graphic>();
                float previousY = float.MaxValue, leftmost = float.MaxValue, rightmost = float.MinValue;
                float[] samples = interruption == 1 ? new[] { .28f, .45f }
                    : interruption == 2 ? new[] { .28f, .40f, .54f, .72f }
                    : new[] { 0f, .28f, .40f, .54f, .70f, .88f, .98f };
                foreach (float sample in samples)
                {
                    sequence.SampleForValidation(sample);
                    Canvas.ForceUpdateCanvases();
                    foreach (var entry in registered)
                    {
                        entry.Value.SetAllDirty(); entry.Value.Rebuild(CanvasUpdate.PreRender); entry.Value.Rebuild(CanvasUpdate.LatePreRender);
                    }
                    Canvas.ForceUpdateCanvases(); captureCamera.Render();
                    Assert(sequence.IsPlaying && backdrop.texture == target && camera.targetTexture == target,
                        "Seed playback reuses the exact garden texture without replacing its camera output.");
                    Assert(StateCodec.Encode(service.Snapshot) == saved && StateCodec.Encode(store.Load()) == saved && store.Writes == writes,
                        "Every seed frame preserves the one committed individual and performs no additional save.");
                    Assert(Vector3.Distance(position, camera.transform.position) < .001f && Quaternion.Angle(rotation, camera.transform.rotation) < .01f
                        && Mathf.Approximately(zoom, camera.orthographicSize), "Seed playback does not orbit, pan or zoom the ordinary garden camera.");
                    Assert(reveals == (sample >= .70f ? 1 : 0) && finishes == 0 && sequence.HasRevealed == (sample >= .70f),
                        "Only the central flash invokes reveal, exactly once, before final cleanup.");
                    if (sample < .82f)
                        Assert(sequence.OrdinaryUiHidden && home.homeCanvas.GetComponents<CanvasGroup>().Any(group => group.alpha == 0),
                            "The actual separate home canvas and ordinary navigation remain hidden during the fall and flash.");
                    Assert(seed.rectTransform.anchoredPosition.y <= previousY + .01f, "The 2D seed descends continuously toward the center.");
                    previousY = seed.rectTransform.anchoredPosition.y;
                    if (sample > .1f && sample < .6f)
                    {
                        leftmost = Mathf.Min(leftmost, seed.rectTransform.anchoredPosition.x);
                        rightmost = Mathf.Max(rightmost, seed.rectTransform.anchoredPosition.x);
                        Assert(shield.color.a >= .5f && shield.color.a <= .65f,
                            "The falling seed remains above a translucent dark garden instead of a replacement opaque screen.");
                        var geometry = art.canvasRenderer.GetMesh();
                        Assert(geometry != null && geometry.vertexCount > 60, "The live vector mesh includes a visible starlight trail beyond its seed halo.");
                    }
                    if (sample >= .70f && sample < .8f)
                    {
                        var geometry = art.canvasRenderer.GetMesh();
                        Assert(geometry != null && geometry.vertexCount > 300 && seed.rectTransform.anchoredPosition.magnitude < .01f
                            && home.RenderedRecipe.InstanceId == committed.PlantAppearance.Recipe.InstanceId,
                            "A distinct centered star, expanding glow and sparks cover the newly revealed 3D seed.");
                    }
                    if (sample >= .88f)
                        Assert(overlay.GetComponent<CanvasGroup>().alpha < 1 && seed.color.a == 0,
                            "The 2D seed disappears while the complete overlay fades back to the ordinary garden.");
                    AssertSeedInputBlocked(overlay, shield, captureCamera, size);
                    if (interruption == 0)
                        Capture(captureTarget, "seed-planting-" + (sample < .1f ? "start" : sample < .3f ? "fall" : sample < .5f ? "sway" : sample < .65f ? "approach"
                            : sample < .8f ? "flash" : sample < .95f ? "fade" : "end") + "-" + size.x + "x" + size.y + ".png");
                }
                Assert(rightmost - leftmost > seed.rectTransform.rect.width * .06f,
                    "Across successive falling frames the seed visibly sways relative to its own responsive size; crossing the center is valid.");
                if (interruption > 0)
                    typeof(GardenSeedPlantingSequence).GetMethod("OnApplicationPause", Private).Invoke(sequence, new object[] { true });
                else
                {
                    typeof(GardenSeedPlantingSequence).GetField("started", Private).SetValue(sequence, Time.unscaledTime - GardenSeedPlantingSequence.Duration - .01f);
                    typeof(GardenSeedPlantingSequence).GetMethod("LateUpdate", Private).Invoke(sequence, null);
                }
                sequence.Interrupt();
                typeof(GardenSeedPlantingSequence).GetMethod("OnApplicationPause", Private).Invoke(sequence, new object[] { true });
                Assert(!sequence.IsPlaying && reveals == 1 && finishes == 1 && home.RenderedRecipe != null
                    && home.RenderedRecipe.InstanceId == committed.PlantAppearance.Recipe.InstanceId,
                    "Finish and repeated pause/interruption reveal the durable seed and release the caller exactly once.");
                Assert(canvasStates.All(item => item.Key != null && item.Key.enabled == item.Value)
                    && behaviours.All(item => item.Key != null && item.Key.enabled == item.Value)
                    && (orbit == null || orbit.InputBlocked == oldInput), "All original canvas, controller and gesture states are preserved.");
                Assert(UnityEngine.Object.FindObjectsByType<CanvasGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Select(group => group.GetInstanceID()).OrderBy(id => id).SequenceEqual(groups)
                    && sequence.OverlayRoot == null, "Every owned input guard and overlay object is removed after normal or interrupted playback.");
                Assert(UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == cameraCount
                    && camera.targetTexture == target && RenderTexture.active == active, "The seed effect adds no camera and retains the original render target.");
                Assert(StateCodec.Encode(service.Snapshot) == saved && store.Writes == writes,
                    "Presentation cleanup does not duplicate the seed command or modify wallet, history or saved state.");
            }
            finally
            {
                sequence.Interrupt();
                foreach (var entry in registered) if (entry.Key != null && entry.Value != null) GraphicRegistry.UnregisterGraphicForCanvas(entry.Key, entry.Value);
                captureCamera.targetTexture = null;
                captureTarget.Release(); UnityEngine.Object.DestroyImmediate(captureTarget);
                progressField.SetValue(ui, false);
            }
        }

        static void AssertSeedInputBlocked(Canvas overlay, Image shield, Camera camera, Vector2Int size)
        {
            var context = UnityEngine.Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            Assert(context != null && shield.raycastTarget && overlay.GetComponent<CanvasGroup>().blocksRaycasts,
                "The seed overlay retains a real fullscreen input shield through its fade.");
            var raycaster = overlay.GetComponent<GraphicRaycaster>();
            foreach (var point in new[] { new Vector2(size.x / 2f, size.y / 2f), new Vector2(8, 8), new Vector2(size.x - 8, size.y - 8) })
            {
                var hits = new List<RaycastResult>();
                raycaster.Raycast(new PointerEventData(context) { position = point }, hits);
                Assert(hits.Count > 0 && hits[0].gameObject == shield.gameObject,
                    "The input shield receives the live UI hit at the center and both screen corners.");
            }
        }

        static void Capture(RenderTexture target, string name)
        {
            var previous = RenderTexture.active;
            var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply();
                File.WriteAllBytes(Path.Combine(output, name), texture.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
