using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    // RunBatch uses only a separately copied project with a synthetic application
    // identity and a temporary portrait Game view preset. The optional interactive
    // request uses the already-open product scene with an explicit isolated MOCK
    // save root. An explicit option can reload the unchanged scene after an old
    // fixture reused it; it never saves scenes, changes interactive Game-view presets, closes
    // the Editor, or accesses a device. SessionState survives Play domain reloads.
    [InitializeOnLoad]
    public static class GardenMissionGrowthPlayValidation
    {
        const string SessionKey = "Capstone.MissionGrowthPlayValidation.Session";
        const string ErrorKey = SessionKey + ".FirstError";
        const string ErrorCountKey = SessionKey + ".ErrorCount";
        const string SmokeVariable = "CAPSTONE_SMOKE_SAVE_ROOT";
        const string PersonalizationVariable = "CAPSTONE_PERSONALIZATION_TEST_ROOT";
        static string Root => Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "mission-growth-20261105");
        static string RequestPath => Path.Combine(Root, "play-request.json");
        static double nextPoll;

        [Serializable] public sealed class Request { public string runId, output; public bool restoreCleanSceneAfterLegacyFixture, batch, completionRoutesOnly; }
        [Serializable] sealed class Session
        {
            public string runId, utc, output, saveRoot, stage, error, unityVersion, firstRuntimeError;
            public string oldSmoke, oldPersonalization;
            public bool smokeWasSet, personalizationWasSet, originalPaused, environmentRestored, cleanSceneRestored, batch, completionRoutesOnly;
            public bool gizmosCaptured, originalDrawGizmos, originalShowGizmos, gizmosRestored;
            public int focusWindow, gameViewWindow, phase, assertions, clicks, raycasts, width, height, runtimeErrors;
            public string gizmoApi = "Unity 6000.3.24f1 UnityEditor.CoreModule metadata verified: GameView.drawGizmos and PlayModeView.showGizmos";
            public double deadline;
            public string expectedState;
            public List<string> checks = new List<string>();
            public List<string> captures = new List<string>();
            public List<float> editorFrameMs = new List<float>();
            public string environment = "Actual Unity Editor Play / isolated synthetic MOCK store / 10-mission growth with intermediate meshes, explicit completed-plant album action, recommended seed planting animation, practice rewards, emotion memory leaf, restart and background cleanup; not Android performance";
        }

        static GardenMissionGrowthPlayValidation()
        {
            EditorApplication.update += Tick;
            Application.logMessageReceived += ObserveLog;
        }
        static void ObserveLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (string.IsNullOrEmpty(SessionState.GetString(SessionKey, ""))) return;
            SessionState.SetInt(ErrorCountKey, SessionState.GetInt(ErrorCountKey, 0) + 1);
            if (!string.IsNullOrEmpty(SessionState.GetString(ErrorKey, ""))) return;
            string detail = type + ": " + message + "\n" + stack;
            SessionState.SetString(ErrorKey, detail.Length > 6000 ? detail.Substring(0, 6000) : detail);
        }
        static Session ReadSession()
        {
            string value = SessionState.GetString(SessionKey, "");
            return string.IsNullOrEmpty(value) ? null : JsonUtility.FromJson<Session>(value);
        }
        static void Save(Session session) => SessionState.SetString(SessionKey, JsonUtility.ToJson(session));

        public static void RunBatch()
        {
            try
            {
                string project = Path.GetFullPath(Directory.GetCurrentDirectory());
                var args = Environment.GetCommandLineArgs();
                int outputIndex = Array.IndexOf(args, "-missionPlayOutput");
                Assert(Application.isBatchMode && Application.companyName == "CapstoneSyntheticValidation"
                    && Application.productName.StartsWith("DailyEmotionPlay-", StringComparison.Ordinal),
                    "Batch Play requires the isolated synthetic application identity before Editor startup.");
                Assert(project.IndexOf(Path.DirectorySeparatorChar + "artifacts" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0
                    && Path.GetFileName(project) == "project", "Batch Play must run in a copied artifacts project.");
                Assert(outputIndex >= 0 && outputIndex + 1 < args.Length, "Missing isolated Play output path.");
                string output = Path.GetFullPath(args[outputIndex + 1]);
                Assert(output == Path.GetFullPath(Path.Combine(project, "..", "play")), "Play output must belong to this copied project run.");
                EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single);
                // A fresh project's Search database initializes in delayed Editor
                // callbacks. Entering Play immediately can interrupt its enumeration
                // with a domain reload. Let those callbacks finish before Play.
                double earliest = EditorApplication.timeSinceStartup + 3;
                EditorApplication.CallbackFunction beginAfterStartup = null;
                beginAfterStartup = () =>
                {
                    if (EditorApplication.timeSinceStartup < earliest || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                    EditorApplication.update -= beginAfterStartup;
                    Begin(new Request { runId = "isolated-play", output = output, batch = true,
                        completionRoutesOnly = args.Contains("-plantCompletionRoutesOnly") });
                };
                EditorApplication.update += beginAfterStartup;
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        // Verified against the installed 6000.3.24f1 UnityEditor.CoreModule.dll:
        // GameView.drawGizmos wraps m_Gizmos, and OnGUI copies that preference to
        // PlayModeView.showGizmos. Set both before rendering; preserve both values.
        static PropertyInfo GizmoProperty(EditorWindow window, bool draw)
        {
            var owner = draw ? window.GetType() : window.GetType().BaseType;
            var property = owner.GetProperty(draw ? "drawGizmos" : "showGizmos",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            Assert(property != null && property.PropertyType == typeof(bool) && property.CanRead && property.CanWrite,
                "The installed Game view no longer provides the verified gizmo property.");
            return property;
        }
        static bool ReadGizmos(EditorWindow window, bool draw) => (bool)GizmoProperty(window, draw).GetValue(window);
        static EditorWindow GameView(Session session)
        {
            var window = EditorUtility.InstanceIDToObject(session.gameViewWindow) as EditorWindow;
            Assert(window != null && window.GetType().FullName == "UnityEditor.GameView", "The original Game view was closed during validation.");
            return window;
        }
        static void SuppressGizmos(Session session)
        {
            var window = GameView(session);
            GizmoProperty(window, true).SetValue(window, false);
            GizmoProperty(window, false).SetValue(window, false);
            window.Repaint();
            Assert(!ReadGizmos(window, true) && !ReadGizmos(window, false), "Game-view gizmos could not be suppressed for synthetic captures.");
        }
        static void RestoreGizmos(Session session)
        {
            if (!session.gizmosCaptured) { session.gizmosRestored = true; return; }
            var window = GameView(session);
            GizmoProperty(window, true).SetValue(window, session.originalDrawGizmos);
            GizmoProperty(window, false).SetValue(window, session.originalShowGizmos);
            window.Repaint();
            session.gizmosRestored = ReadGizmos(window, true) == session.originalDrawGizmos
                && ReadGizmos(window, false) == session.originalShowGizmos;
            Assert(session.gizmosRestored, "Original Game-view gizmo settings were not restored.");
        }

        static void Tick()
        {
            var session = ReadSession();
            if (session == null)
            {
                if (EditorApplication.timeSinceStartup < nextPoll) return;
                nextPoll = EditorApplication.timeSinceStartup + 1;
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating || !File.Exists(RequestPath)) return;
                var request = JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath));
                File.Delete(RequestPath);
                Begin(request ?? new Request());
                return;
            }
            try
            {
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                if (EditorApplication.timeSinceStartup > session.deadline && session.stage != "finish")
                { Stop(session, new TimeoutException("Mission growth Play validation exceeded its bounded phase deadline.")); return; }
                if (session.stage == "finish")
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Finish(session);
                    return;
                }
                if (session.stage == "between")
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                    session.phase++;
                    if (StoredCompletionPhase(session))
                    {
                        var storedGrowth = SeedStoredCompletion();
                        using (var store = new FileStateStore(Path.Combine(session.saveRoot, "garden-mock", "state.xml")))
                            store.Save(storedGrowth);
                        session.expectedState = StateCodec.Encode(storedGrowth);
                    }
                    session.stage = "starting";
                    session.deadline = EditorApplication.timeSinceStartup + 120;
                    Save(session); EditorApplication.EnterPlaymode(); return;
                }
                if (session.stage == "running")
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode)
                        Stop(session, new InvalidOperationException("Play mode stopped before the validation finished."));
                    return;
                }
                if (!EditorApplication.isPlaying) return;
                if (session.batch && (Screen.width != 390 || Screen.height != 844)) return;
                var nav = UnityEngine.Object.FindFirstObjectByType<MockupNavigation>(FindObjectsInactive.Include);
                var ui = nav?.activitiesPanel?.GetComponent<WeekOneQuestDemo>();
                if (ui?.Service == null || !ui.HasOpenState) return;
                Assert(AndroidPlatformBridge.InputMode == PlatformInputMode.Mock, "Synthetic Play must remain MOCK.");
                Assert(Environment.GetEnvironmentVariable(SmokeVariable) == session.saveRoot, "Synthetic save override was lost during reload.");
                session.stage = "running"; session.deadline = EditorApplication.timeSinceStartup + 120;
                Save(session);
                if (!session.batch)
                {
                    var gameView = GameView(session);
                    SuppressGizmos(session);
                    gameView.Focus();
                }
                Application.runInBackground = true;
                nav.StartCoroutine(RunGuarded(session, nav, ui));
            }
            catch (Exception error) { Stop(session, error); }
        }

        static void Begin(Request request)
        {
            string runId = request.runId ?? "play-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            Assert(Regex.IsMatch(runId, "^[A-Za-z0-9][A-Za-z0-9_-]{0,80}$"), "Use a simple unique Play run ID.");
            string output = request.batch ? request.output : Path.Combine(Root, runId);
            Assert(!Directory.Exists(output), "A fresh Play run directory is required.");
            Directory.CreateDirectory(output);
            var session = new Session {
                runId = runId, utc = DateTimeOffset.UtcNow.ToString("O"), output = output, batch = request.batch,
                completionRoutesOnly = request.completionRoutesOnly,
                saveRoot = Path.Combine(output, "synthetic-save"), phase = 1, stage = "starting",
                originalPaused = EditorApplication.isPaused, focusWindow = EditorWindow.focusedWindow == null ? 0 : EditorWindow.focusedWindow.GetInstanceID(),
                unityVersion = Application.unityVersion, deadline = EditorApplication.timeSinceStartup + 120,
                oldSmoke = Environment.GetEnvironmentVariable(SmokeVariable), oldPersonalization = Environment.GetEnvironmentVariable(PersonalizationVariable)
            };
            session.smokeWasSet = session.oldSmoke != null;
            session.personalizationWasSet = session.oldPersonalization != null;
            SessionState.EraseString(ErrorKey); SessionState.EraseInt(ErrorCountKey);
            Save(session);
            try
            {
                Assert(!EditorApplication.isPlayingOrWillChangePlaymode, "Begin outside Play mode.");
                Assert(SceneManager.GetActiveScene().path == "Assets/Scenes/MockupMain.unity", "Keep MockupMain open; the validator will not change the user's open scene.");
                if (request.restoreCleanSceneAfterLegacyFixture)
                {
                    // Opt-in repair for the former LocalLoop fixture which reused an
                    // already-open scene. Never save its synthetic UI or discard edits.
                    Assert(!SceneManager.GetActiveScene().isDirty, "Unsaved scene edits prevent legacy-fixture restoration.");
                    EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single);
                    session.cleanSceneRestored = true; Save(session);
                }
                if (!session.batch)
                {
                    var gameView = Resources.FindObjectsOfTypeAll(typeof(Editor).Assembly.GetType("UnityEditor.GameView", true)).FirstOrDefault() as EditorWindow;
                    Assert(gameView != null, "Open a Game view before requesting graphical Play validation.");
                    session.gameViewWindow = gameView.GetInstanceID();
                    session.originalDrawGizmos = ReadGizmos(gameView, true);
                    session.originalShowGizmos = ReadGizmos(gameView, false);
                    session.gizmosCaptured = true;
                    Save(session); SuppressGizmos(session);
                }
                else
                {
                    SyntheticPortraitGameView.Set(SessionKey);
                    session.environment += " / hidden portrait batch mode; captures show the garden camera RenderTexture";
                }
                using (var store = new FileStateStore(Path.Combine(session.saveRoot, "garden-mock", "state.xml"))) store.Save(SeedMission());
                Environment.SetEnvironmentVariable(SmokeVariable, session.saveRoot);
                // An unrelated personalization fixture override could otherwise
                // defeat the product's explicit smoke-mode collection suppression.
                Environment.SetEnvironmentVariable(PersonalizationVariable, null);
                EditorApplication.isPaused = false;
                Save(session);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Stop(session, error); }
        }

        static GardenState SeedMission()
        {
            var clock=new SystemClock();var created=clock.UtcNow.AddDays(-10);
            string cycle=TimeZoneInfo.ConvertTime(created,clock.TimeZone).DateTime.AddHours(-4).ToString("yyyy-MM-dd");
            var state = new GardenState { MigrationCompleted = true, InstallationId = "synthetic-mission-growth-play-owner",
                Coins = 137, MbctProgramSelectionVersion = 1, MbctProgramChosen = true };
            CombinedPlants.InitializeFresh(state,"synthetic-play-plant-a",created.ToString("O"),cycle);
            var recipe=state.PlantAppearance.Recipe;
            for(int stage=0;stage<9;stage++){recipe.Counts[(int)GrowthCategory.Breath]++;recipe=PlantGenerator.AdvanceMission(recipe);}
            // Explicit synthetic baseline: logical 9 -> 10 displays 18 -> 19 ->
            // 20 -> 21, without inventing extra mission receipts or real data.
            state.PlantAppearance.Recipe=recipe;state.PlantAppearance.MissionGrowthBaseStep=18;
            state.PlantAppearance.MissionGrowthBaseGrowth=.3f*9/10;
            state.PlantAppearance.BaselineProfileCounts=(int[])recipe.Counts.Clone();
            var plant=WeeklyPlants.Active(state);plant.BaselineStep=18;plant.BaselineCounts=(int[])recipe.Counts.Clone();
            CombinedPlants.CaptureCurrent(state,clock.UtcNow.ToString("O"),cycle);
            var store = new MemoryStore(); store.Save(state);
            using (var service = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 }))
            {
                Assert(service.Open() && service.RefreshCycle(Array.Empty<string>()), service.LastError);
                PrepareLastStep(service, "synthetic-play-full", "M17");
                return service.Snapshot;
            }
        }

        static GardenState SeedStoredCompletion()
        {
            var clock = new SystemClock();
            var state = new GardenState { MigrationCompleted = true, Nutrient = 71, LegacyGrowth = .3f };
            GardenPlantVisuals.Sync(state);
            const string mission = "free-mission:M17";
            for (int i = 0; i < PlantGrowthSchedule.CompactMissionTarget; i++)
            {
                var at = clock.UtcNow.AddDays(i - PlantGrowthSchedule.CompactMissionTarget - 2);
                string cycle = TimeZoneInfo.ConvertTime(at, clock.TimeZone).DateTime.AddHours(-4).ToString("yyyy-MM-dd");
                state.LastCycleId = cycle;
                state.DailyDecisions.Add(new DailyDecision { CycleId = cycle, AppliedUtc = at.ToString("O"), TimeZoneId = clock.TimeZone.Id, VisitorId = "" });
                state.PracticeGrowthRecords.Add(new PracticeGrowthRecord {
                    SessionId = "synthetic-bank-completion-" + i, EligibilityKey = cycle + "|" + mission,
                    CycleId = cycle, MissionId = mission, CommittedUtc = at.ToString("O"), Outcome = PracticeGrowthOutcome.Stored
                });
                state.StoredGrowthSteps++;
            }
            var store = new MemoryStore();
            store.Save(state);
            using var service = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 });
            Assert(service.Open() && service.RefreshCycle(Array.Empty<string>()), service.LastError);
            string prior = service.CurrentPlantInstanceId;
            Assert(service.MoveCurrentPlantToAlbum("synthetic-bank-completion-album", prior)
                && service.PlantRecommendedSeed("synthetic-bank-completion-seed", prior), service.LastError);
            return service.Snapshot;
        }
        static void CheckStoredGrowthPresentation(Session report)
        {
            var clock=new SystemClock();var state=new GardenState{MigrationCompleted=true,InstallationId="synthetic-stored-presentation",LegacyGrowth=.3f};
            GardenPlantVisuals.Sync(state);
            var missions=new[]{"free-mission:M17",DailyEmotionPolicy.MissionId};
            for(int i=0;i<missions.Length;i++)
            {
                var at=clock.UtcNow.AddDays(i-3);string cycle=TimeZoneInfo.ConvertTime(at,clock.TimeZone).DateTime.AddHours(-4).ToString("yyyy-MM-dd");
                string id=i==1?DailyEmotionPolicy.RecordId(cycle):"synthetic-stored-presentation-"+i;
                state.LastCycleId=cycle;state.DailyDecisions.Add(new DailyDecision{CycleId=cycle,AppliedUtc=at.ToString("O"),TimeZoneId=clock.TimeZone.Id,VisitorId=""});
                state.PracticeGrowthRecords.Add(new PracticeGrowthRecord{SessionId=id,EligibilityKey=i==1?"daily-emotion|"+cycle:cycle+"|"+missions[i],
                    CycleId=cycle,MissionId=missions[i],CommittedUtc=at.ToString("O"),Outcome=PracticeGrowthOutcome.Stored});
                state.StoredGrowthSteps++;
            }
            var store=new MemoryStore();store.Save(state);
            using(var service=new GardenStateService(store,clock,new DemoBalanceConfig{VisitorChancePercent=0}))
            {
                Assert(service.Open()&&service.RefreshCycle(Array.Empty<string>())
                    && service.BuySeed("synthetic-stored-seed", service.CurrentPlantInstanceId, "species:chamomile")
                    &&service.BeginSession("synthetic-next-presentation","free-mission:M03",0)
                    &&service.StartSession("synthetic-next-presentation")&&service.CompleteSession("synthetic-next-presentation"),service.LastError);
                var after=service.Snapshot;string saved=StateCodec.Encode(after);
                var method=typeof(GardenMissionGrowthSequence).GetMethod("NextPlantBeforeGrowth",BindingFlags.Static|BindingFlags.NonPublic);
                Assert(method!=null,"New-individual presentation helper is missing.");
                var presented=(PlantRecipe)method.Invoke(null,new object[]{after});
                var expected=PlantGenerator.Create(after.InstallationId,after.PlantAppearance.Recipe.InstanceId,21,PlantGrowthMode.MissionCompletions,
                    "species:chamomile",PlantGrowthSchedule.CurrentVersion);
                expected.MeshVersion=PlantGeometry.CurrentMeshVersion;
                foreach(var category in new[]{GrowthCategory.Breath,GrowthCategory.Reflection}){expected.Counts[(int)category]++;expected=PlantGenerator.AdvanceMission(expected);}
                Check(report,PlantCodec.Encode(presented)==PlantCodec.Encode(expected)&&presented.GrowthStep==4&&after.PlantAppearance.Recipe.GrowthStep==6,
                    "New-individual cinematic reconstructs historical stored categories in their saved order before only the newly earned stage");
                Check(report,StateCodec.Encode(after)==saved&&StateCodec.Encode(service.Snapshot)==saved,
                    "Preparing the new seed's appearance never changes its persisted recipe, receipts, bank or wallet");
            }
        }
        sealed class MemoryStore : IStateStore
        {
            string xml;
            public GardenState Load() => xml == null ? null : StateCodec.Decode(xml);
            public void Save(GardenState state) { xml = StateCodec.Encode(state); }
        }
        static void PrepareLastStep(GardenStateService service, string id, string code)
        {
            Assert(service.BeginFocusSession(id, code) && service.StartSession(id), "Prepare real practice: " + service.LastError);
            var session = service.Snapshot.Sessions.Single(item => item.SessionId == id);
            var mission = FocusMissionCatalog.FindForSession(session);
            for (int step = 0; step < mission.Steps.Length - 1; step++)
            {
                var item = mission.Steps[step];
                string value = item.Kind == "draw" ? "DRAW1|AA_B" : item.RequiredAnswer ? "synthetic input" : null;
                Assert(service.ConfirmFocusStep(id, step, value, value == null), "Prepare preceding practice step: " + service.LastError);
            }
        }

        static IEnumerator RunGuarded(Session session, MockupNavigation nav, WeekOneQuestDemo ui)
        {
            var steps = Steps(session, nav, ui);
            while (true)
            {
                bool moved = false; object yielded = null; Exception failure = null;
                try { moved = steps.MoveNext(); if (moved) yielded = steps.Current; }
                catch (Exception error) { failure = error; }
                if (failure != null) { Stop(session, failure); yield break; }
                if (!moved) yield break;
                yield return yielded;
            }
        }

        static GardenMissionGrowthSequence Sequence() => UnityEngine.Object.FindFirstObjectByType<GardenMissionGrowthSequence>(FindObjectsInactive.Include);
        static bool SequencePlaying() { var sequence = Sequence(); return sequence != null && sequence.IsPlaying; }
        static bool StoredCompletionPhase(Session session) => session.phase == (session.completionRoutesOnly ? 2 : 4);
        static CanvasGroup CompletionTitle() => GameObject.Find("Plant completion title")?.GetComponent<CanvasGroup>();
        static Text CompletionLabel(string name) => GameObject.Find(name)?.GetComponent<Text>();
        static bool CompletionLabelVisible(Text label) => label != null && label.isActiveAndEnabled
            && !string.IsNullOrWhiteSpace(label.text) && label.color.a > .001f && label.canvasRenderer.GetAlpha() > .001f
            && label.GetComponentsInParent<CanvasGroup>().All(group => group.alpha > .001f);
        static bool CompletionNameVisible() => CompletionLabelVisible(CompletionLabel("Plant completion species"));

        static void CheckGrowingGardenTitle(Session session, GardenHomePresenter home, PlantRecipe recipe)
        {
            string species = PlantCatalog.Get(PlantGenerator.SpeciesFor(recipe)).Name;
            string expected = recipe.GrowthStep == 0 ? "작은 씨앗" : GardenHomePresenter.GrowthStageName(recipe);
            Check(session, home.IsGardenVisible && home.title.isActiveAndEnabled && home.title.text == expected
                && home.title.text != species && (home.stage == null || !(home.stage.text ?? "").Contains(species)),
                "A growing plant uses its localized stage as the garden heading and keeps its species name secret.");
        }

        static void CheckCompletedGardenTitle(Session session, GardenHomePresenter home, string name)
        {
            Check(session, home.IsGardenVisible && home.title.isActiveAndEnabled && home.title.text == name
                && (home.stage == null || !home.stage.isActiveAndEnabled || string.IsNullOrWhiteSpace(home.stage.text))
                && (home.progressDots == null || home.progressDots.All(dot => dot == null || !dot.isActiveAndEnabled)),
                "The completed garden displays the revealed plant name without any growth label or progress icons.");
        }

        static void CheckCompletionIdentity(Session session, string expectedName)
        {
            var caption = CompletionLabel("Plant completion caption");
            var species = CompletionLabel("Plant completion species");
            Check(session, CompletionLabelVisible(caption) && caption.text == "함께 키운 식물이 완성됐어요"
                && CompletionLabelVisible(species) && species.text == expectedName
                && species.fontSize > caption.fontSize,
                "The visible completion reveal gives the committed plant name greater emphasis than the celebration caption.");
        }

        static object RenderedFrame(Session session) => session.batch ? null : new WaitForEndOfFrame();
        static IEnumerator Steps(Session session, MockupNavigation nav, WeekOneQuestDemo ui)
        {
            yield return null; yield return null; yield return RenderedFrame(session);
            session.width = Screen.width; session.height = Screen.height;
            Check(session, SessionState.GetInt(ErrorCountKey, 0) == 0, "Actual scene startup logs no errors or exceptions");
            if (!session.batch) Check(session, !ReadGizmos(GameView(session), true) && !ReadGizmos(GameView(session), false), "Actual captures exclude editor gizmos");
            Check(session, !PersonalizationClient.Instance.Configured && !PersonalizationClient.Instance.Consented,
                "Synthetic MOCK run does not enroll research or transmit records");
            int expectedBalance = StoredCompletionPhase(session) ? 71 : session.phase == 1 ? 137 : session.phase == 2 ? 167 : 317;
            Check(session, ui.Service.CoinBalance == expectedBalance && nav.home.RenderedRecipe != null,
                "The real garden restores the exact committed coin balance and current plant");
            if (session.phase == 1) CheckGrowingGardenTitle(session, nav.home, nav.home.RenderedRecipe);
            if (session.phase > 1)
                Check(session, StateCodec.Encode(ui.Service.Snapshot) == session.expectedState, "Restart restores exact committed growth, wallet, session and records");
            if (session.phase == 1 || session.phase == 3)
                foreach (var frame in CheckSceneReentry(session, nav, ui)) yield return frame;
            nav.ShowActivities();
            if (session.phase == 1)
            {
                GardenVisualClock.SetOverrideMinutes(12 * 60);
                CheckStoredGrowthPresentation(session);
                ui.SelectFocusSession("synthetic-play-full");
                // Exercise the real page factory in Play, including AddComponent
                // and Unity's native-null semantics, rather than invoking Awake.
                Canvas.ForceUpdateCanvases();
                var entrance = ui.GetComponentsInChildren<FocusMissionEntrance>(false).SingleOrDefault();
                Check(session, !FigmaMissionUi.ReducedMotion && entrance != null,
                    "Actual practice page creates its entrance animation through the mobile layout");
                var entranceGroup = entrance.GetComponent<CanvasGroup>();
                Check(session, entranceGroup != null && entrance.GetComponents<CanvasGroup>().Length == 1
                    && !float.IsNaN(entranceGroup.alpha) && entranceGroup.alpha >= .65f && entranceGroup.alpha <= 1,
                    "RequireComponent and real Awake retain exactly one live CanvasGroup without fake-null errors");
                yield return new WaitForSecondsRealtime(.25f); yield return RenderedFrame(session);
                Check(session, entrance == null && entranceGroup != null && Mathf.Approximately(entranceGroup.alpha, 1),
                    "Entrance finishes normally and leaves the live page fully visible");
                var finalAction = Reveal(ui, "Focus.IconAction");
                string before = StateCodec.Encode(ui.Service.Snapshot), path = Path.Combine(session.saveRoot, "garden-mock", "state.xml");
                string disk = File.ReadAllText(path), staging = path + ".tmp";
                Directory.CreateDirectory(staging);
                try { Click(session, finalAction); }
                finally { Directory.Delete(staging); }
                yield return null; yield return RenderedFrame(session);
                Check(session, StateCodec.Encode(ui.Service.Snapshot) == before && File.ReadAllText(path) == disk
                    && !SequencePlaying(), "Failed actual final-step save does not grow, charge, start the effect or alter the committed file");
                Capture(session, "practice-final-step-save-failed");
                yield return new WaitForSecondsRealtime(.25f);
                finalAction = Reveal(ui, "Focus.IconAction");
                var previousRecipe = ui.Service.Snapshot.PlantAppearance.Recipe;
                var originalShaders = nav.home.ProceduralPlant.GetComponentsInChildren<Renderer>(true)
                    .SelectMany(renderer => renderer.sharedMaterials).Select(material => material.shader.name).Distinct().OrderBy(name => name).ToArray();
                var target = nav.home.gardenCamera.targetTexture;
                var position = nav.home.gardenCamera.transform.position;
                var rotation = nav.home.gardenCamera.transform.rotation;
                int cameraCount = Resources.FindObjectsOfTypeAll<Camera>().Length;
                var originalCanvases = Resources.FindObjectsOfTypeAll<Canvas>().Where(canvas => canvas.gameObject.scene.IsValid())
                    .ToDictionary(canvas => canvas.GetInstanceID(), canvas => canvas.enabled);
                Click(session, finalAction);
                yield return null; yield return RenderedFrame(session);
                Check(session, SequencePlaying() && ui.CurrentScreen != "focus-complete"
                    && ui.Service.Snapshot.Sessions.Single(item => item.SessionId == "synthetic-play-full").Status == ParticipationState.RewardCommitted,
                    "Last practice action atomically completes the mission and starts growth before the completion screen");
                var receipt = ui.Service.GetPracticeGrowth("synthetic-play-full");
                Check(session, receipt != null && receipt.Outcome == PracticeGrowthOutcome.Grown
                    && PlantGrowthSchedule.MissionStepForVisualStep(previousRecipe, receipt.AfterStep)
                        == PlantGrowthSchedule.CompletedMissions(previousRecipe) + 1 && ui.Service.CoinBalance == 167,
                    "Exactly one next stage and thirty additional-mission coins are durable before cinematic playback");
                Check(session,receipt.BeforeStep==18&&receipt.AfterStep==21&&ui.Service.Snapshot.PlantAppearance.IsCompleted
                    &&ui.Service.Snapshot.PlantPhotos.Single().SourcePlantInstanceId==previousRecipe.InstanceId
                    &&ui.Service.Snapshot.PlantPhotos.Single().Recipe.GrowthStep==21,
                    "The tenth mission automatically archives plant A at visual sample 21 while the completed cinematic remains visible");
                string revealedName = ui.Service.Snapshot.PlantPhotos.Single().DisplayName;
                bool swirl = false, intermediate = false, white = false, burst = false, orbit = false, celebrated = false;
                string committed = StateCodec.Encode(ui.Service.Snapshot);
                float deadline = Time.realtimeSinceStartup + 12;
                while (SequencePlaying() && Time.realtimeSinceStartup < deadline)
                {
                    var sequence = Sequence();
                    Check(session, sequence.OrdinaryUiHidden && nav.home.gardenCamera.targetTexture == target,
                        "Cinematic hides ordinary UI and reuses the existing garden camera output");
                    if (nav.home.RenderedRecipe.GrowthStep < receipt.AfterStep)
                        Assert(!CompletionNameVisible(), "The plant name must remain hidden while an intermediate growth mesh is playing.");
                    orbit |= Quaternion.Angle(rotation, nav.home.gardenCamera.transform.rotation) > 1;
                    if (!swirl && sequence.Phase == "swirl" && sequence.Progress > .1f)
                    { Capture(session, "cinematic-white-whirlwind"); swirl = true; }
                    Check(session, StateCodec.Encode(ui.Service.Snapshot) == committed,
                        "Elapsed intermediate animation never changes the one saved growth, reward or archive transaction");
                    if (!intermediate && sequence.Progress >= .32f && sequence.Progress < .44f)
                    {
                        Check(session, nav.home.RenderedRecipe.GrowthStep == 19 && sequence.PeakParticleCount <= 56,
                            "The first intermediate mesh 19 is visible during the live swirl, without another burst");
                        Capture(session, "cinematic-intermediate-19"); intermediate = true;
                    }
                    if (!white && sequence.Phase == "transform" && sequence.Progress >= .46f && sequence.Progress <= .53f)
                    {
                        Check(session, nav.home.RenderedRecipe.GrowthStep == 20
                            && nav.home.ProceduralPlant.GetComponentsInChildren<Renderer>(true).SelectMany(renderer => renderer.sharedMaterials)
                                .All(material => material.shader.name == "Capstone/Plant Growth White"),
                            "The second intermediate mesh 20 glows before the saved final appearance is revealed");
                        Capture(session, "cinematic-intermediate-20"); white = true;
                    }
                    if (!burst && sequence.Phase == "burst")
                    {
                        Check(session, nav.home.RenderedRecipe.GrowthStep == receipt.AfterStep && sequence.PeakParticleCount > 56,
                            "Burst reveals the committed next stage and emits celebratory particles beyond the swirling motes");
                        Capture(session, "cinematic-next-stage-burst"); burst = true;
                    }
                    if (!celebrated && CompletionTitle()?.alpha >= .95f && CompletionNameVisible())
                    {
                        Check(session, sequence.IsPlantCompletion && sequence.Phase == "completion-hold"
                            && sequence.PlaybackDuration == GardenMissionGrowthSequence.CompletionDuration
                            && nav.home.RenderedRecipe.GrowthStep == receipt.AfterStep && ui.CurrentScreen != "focus-complete",
                            "The last mission holds its fully grown plant and title before returning to its result.");
                        CheckCompletionIdentity(session, revealedName);
                        CaptureCompletion(session, "completion-last-mission");
                        celebrated = true;
                    }
                    yield return new WaitForSecondsRealtime(.12f); yield return RenderedFrame(session);
                }
                yield return null; yield return RenderedFrame(session);
                Check(session, !SequencePlaying() && ui.CurrentScreen == "focus-complete" && swirl && intermediate && white && burst && orbit && celebrated,
                    "Slow orbit, both intermediate appearances and the final burst finish on the immediate mission completion screen");
                Check(session, Sequence().PeakParticleCount > 0
                    && !Resources.FindObjectsOfTypeAll<GameObject>().Any(item => item.name == "Mission growth effects (temporary)" || item.name == "Mission growth full-screen garden"),
                    "Visible particle effects ran and all temporary cinematic roots were released");
                Check(session, Resources.FindObjectsOfTypeAll<Canvas>().Where(canvas => originalCanvases.ContainsKey(canvas.GetInstanceID()))
                    .All(canvas => canvas.enabled == originalCanvases[canvas.GetInstanceID()]), "Every surviving ordinary canvas restores its original enabled state");
                Check(session, nav.home.ProceduralPlant.GetComponentsInChildren<Renderer>(true).SelectMany(renderer => renderer.sharedMaterials)
                    .Select(material => material.shader.name).Distinct().OrderBy(name => name).SequenceEqual(originalShaders),
                    "Final plant restores its normal shader instead of retaining the white cinematic material");
                Check(session, Vector3.Distance(position, nav.home.gardenCamera.transform.position) < .001f
                    && Quaternion.Angle(rotation, nav.home.gardenCamera.transform.rotation) < .01f
                    && nav.home.gardenCamera.targetTexture == target && Resources.FindObjectsOfTypeAll<Camera>().Length == cameraCount,
                    "Cinematic restores camera transform and target without adding a camera");
                string saved = StateCodec.Encode(ui.Service.Snapshot);
                ui.ShowFocusEmotion(); yield return null;
                Check(session, !SequencePlaying() && StateCodec.Encode(ui.Service.Snapshot) == saved,
                    "Legacy emotion entry redirects to completion without replaying growth");
                Capture(session, "immediate-completion-after-growth");
                nav.ShowIsland(); yield return null; yield return RenderedFrame(session);
                CheckCompletedGardenTitle(session, nav.home, revealedName);
            }
            else if (StoredCompletionPhase(session))
                foreach (var frame in CheckStoredCompletion(session, nav, ui)) yield return frame;
            else if (session.phase == 2)
            {
                string restored = StateCodec.Encode(ui.Service.Snapshot);
                ui.SelectFocusSession("synthetic-play-full"); yield return null; yield return RenderedFrame(session);
                Check(session, ui.CurrentScreen == "focus-complete" && !SequencePlaying()
                    && StateCodec.Encode(ui.Service.Snapshot) == restored,
                    "Restart restores an already completed additional mission without reflection or another award");
                foreach(var frame in CheckRecommendedSeedPlanting(session,nav,ui))yield return frame;
                nav.ShowActivities();
                Check(session, ui.Service.BeginFocusSession("synthetic-play-background", "P01")
                    && ui.Service.StartGuidedFocusSession("synthetic-play-background", "코"),
                    "The same day allows the independent basic mission slot: " + ui.Service.LastError);
                ui.SelectFocusSession("synthetic-play-background"); yield return new WaitForSecondsRealtime(.25f); yield return RenderedFrame(session);
                var practiceClock = ui.GetComponentsInChildren<FocusPracticeClock>(false).Single();
                Click(session, Reveal(ui, "Focus.TimerToggle"));
                yield return new WaitForSecondsRealtime(1.25f); yield return RenderedFrame(session);
                Check(session, practiceClock.Running && practiceClock.ElapsedSeconds >= 1,
                    "The resumed guided practice runs its real elapsed timer after the start control is pressed");
                Click(session, Reveal(ui, "Focus.IconAction")); yield return null; yield return RenderedFrame(session);
                Check(session, ui.CurrentScreen == "focus-practice" && !SequencePlaying()
                    && ui.Service.Snapshot.Sessions.Single(item => item.SessionId == "synthetic-play-background").Status == ParticipationState.InProgress
                    && ui.GetComponentsInChildren<Text>(false).Any(item => item.name == "Guided.ReflectionPrompt")
                    && ui.Service.GetPracticeGrowth("synthetic-play-background") == null && ui.Service.CoinBalance == 167,
                    "The practice icon opens the current reflection slide without prematurely completing or awarding growth");
                Click(session, Reveal(ui, "Guided.Reflection.코")); yield return null; yield return RenderedFrame(session);
                var action = Reveal(ui, "Focus.IconAction");
                var previous=ui.Service.Snapshot;string archivedA=PlantCodec.Encode(previous.PlantPhotos.Single());
                string previousId=previous.PlantAppearance.Recipe.InstanceId;
                var target = nav.home.gardenCamera.targetTexture; var position = nav.home.gardenCamera.transform.position;
                var rotation = nav.home.gardenCamera.transform.rotation;
                Click(session, action); yield return null; yield return RenderedFrame(session);
                var completedBasic = ui.Service.Snapshot.Sessions.Single(item => item.SessionId == "synthetic-play-background");
                Check(session, SequencePlaying()
                    && completedBasic.Status == ParticipationState.RewardCommitted
                    && completedBasic.FocusStepRecords[0].ElapsedSeconds >= 1 && completedBasic.FocusStepRecords[1].Value == "코",
                    "The final reflection icon completes the timed basic practice and starts its distinct one-stage cinematic");
                var nextState=ui.Service.Snapshot;var nextReceipt=ui.Service.GetPracticeGrowth("synthetic-play-background");
                Check(session,nextState.PlantAppearance.Recipe.InstanceId==previousId&&nextReceipt.BeforeStep==0&&nextReceipt.AfterStep==2
                    &&nav.home.RenderedRecipe.InstanceId==nextState.PlantAppearance.Recipe.InstanceId&&nav.home.RenderedRecipe.GrowthStep==0
                    &&PlantCodec.Encode(nextState.PlantPhotos.Single())==archivedA,
                    "The explicitly planted seed B initially appears in its own one-mission cinematic while completed A stays archived");
                Check(session,Sequence().OrdinaryUiHidden&&nav.home.gardenCamera.targetTexture==target
                    && !Sequence().IsPlantCompletion && CompletionTitle() == null,
                    "The new-individual cinematic also hides ordinary UI and retains the shared garden RenderTexture");
                yield return new WaitForSecondsRealtime(1.6f); yield return RenderedFrame(session);
                var sequence = Sequence();
                var pause = typeof(GardenMissionGrowthSequence).GetMethod("OnApplicationPause", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert(pause != null, "Cinematic must expose the Unity pause lifecycle callback.");
                pause.Invoke(sequence, new object[] { true });
                yield return null; yield return null; yield return RenderedFrame(session);
                Check(session, !SequencePlaying() && ui.CurrentScreen == "focus-complete"
                    && Vector3.Distance(position, nav.home.gardenCamera.transform.position) < .001f
                    && Quaternion.Angle(rotation, nav.home.gardenCamera.transform.rotation) < .01f
                    && nav.home.gardenCamera.targetTexture == target,
                    "Unity pause callback restores camera and immediately completed mission UI");
                Check(session,nav.home.RenderedRecipe.InstanceId==nextState.PlantAppearance.Recipe.InstanceId&&nav.home.RenderedRecipe.GrowthStep==2
                    &&PlantCodec.Encode(ui.Service.Snapshot.PlantPhotos.Single())==archivedA,
                    "Interrupting new-individual growth restores the committed B stage and leaves archived A unchanged");
                Check(session, !nav.home.ProceduralPlant.GetComponentsInChildren<Renderer>(true).SelectMany(renderer => renderer.sharedMaterials)
                    .Any(material => material.shader.name == "Capstone/Plant Growth White")
                    && !Resources.FindObjectsOfTypeAll<GameObject>().Any(item => item.name == "Mission growth effects (temporary)"),
                    "Interruption while glowing releases the effect and restores normal plant materials");
                string interrupted = StateCodec.Encode(ui.Service.Snapshot);
                ui.ShowFocusEmotion(); yield return null;
                pause.Invoke(sequence, new object[] { true }); yield return null;
                Check(session, StateCodec.Encode(ui.Service.Snapshot) == interrupted && !SequencePlaying()
                    && ui.CurrentScreen == "focus-complete",
                    "Repeated pause and legacy reflection reentry cannot duplicate the completion callback or earned stage");
                Capture(session, "completion-after-background-interruption");
                Check(session, ui.Service.CoinBalance == 217
                    && ui.Service.Snapshot.PracticeGrowthRecords.Count(r => r.Outcome == PracticeGrowthOutcome.Grown) == 2
                    && DailyEmotionPolicy.Availability(ui.Service.Snapshot) == null,
                    "Two earned practice stages and the thirty- and fifty-coin awards unlock the independent emotion mission");

                ui.ShowDailyEmotion(); yield return null; yield return RenderedFrame(session);
                var emotion = DailyEmotionPolicy.Current(ui.Service.Snapshot);
                Check(session, emotion != null && !emotion.IsCompleted && ui.CurrentScreen == "daily-emotion",
                    "Daily emotion opens only after both real practice completions");
                var note = ui.GetComponentsInChildren<InputField>(false).Single(item => item.name == "DailyEmotion.Note");
                note.text = "synthetic daily emotion PlayMode note";
                yield return null;
                Check(session,ui.SaveDailyEmotionUiDraft(),"Save the synthetic emotion draft before testing its final transaction");
                var save = Reveal(ui, "DailyEmotion.Save");
                var beforeEmotion=ui.Service.Snapshot;
                int beforeStep = beforeEmotion.PlantAppearance.Recipe.GrowthStep;
                string emotionBeforeXml=StateCodec.Encode(beforeEmotion);
                string emotionPath=Path.Combine(session.saveRoot,"garden-mock","state.xml");
                string emotionDisk=File.ReadAllText(emotionPath),emotionStaging=emotionPath+".tmp";
                Directory.CreateDirectory(emotionStaging);
                try{Click(session,save);}finally{Directory.Delete(emotionStaging);}
                yield return null;yield return RenderedFrame(session);
                Check(session,!SequencePlaying()&&ui.CurrentScreen=="daily-emotion"
                    &&StateCodec.Encode(ui.Service.Snapshot)==emotionBeforeXml&&File.ReadAllText(emotionPath)==emotionDisk
                    &&note.text=="synthetic daily emotion PlayMode note",
                    "Failed actual emotion save retains draft and original file without particles, payment or a cinematic");
                save=Reveal(ui,"DailyEmotion.Save");
                var oldEmotionSave=save.onClick;
                var emotionCamera=new MemoryCameraSnapshot(nav.home.gardenCamera);
                var emotionCanvases=Resources.FindObjectsOfTypeAll<Canvas>().Where(canvas=>canvas.gameObject.scene.IsValid())
                    .ToDictionary(canvas=>canvas.GetInstanceID(),canvas=>canvas.enabled);
                Click(session, save); yield return null; yield return RenderedFrame(session);
                var receipt = ui.Service.GetPracticeGrowth(emotion.Id);
                var completedEmotion=ui.Service.GetDailyEmotion(emotion.Id);
                var memo=ui.Service.Snapshot.PlantAppearance.Memos.Single();
                Check(session, SequencePlaying() && Sequence().IsMemoryReveal && completedEmotion.IsCompleted && completedEmotion.RewardAmount==100
                    && completedEmotion.MemoId==memo.Id && receipt == null
                    && ui.Service.Snapshot.PlantAppearance.Recipe.GrowthStep==beforeStep && ui.Service.CoinBalance == 317
                    &&PlantCodec.Encode(ui.Service.Snapshot.PlantAppearance.Recipe)==PlantCodec.Encode(beforeEmotion.PlantAppearance.Recipe),
                    "Emotion commits exactly one hundred coins and one memo before its memory cinematic, without changing growth or the botanical recipe");
                Check(session, memo.PlantInstanceId==ui.Service.Snapshot.PlantAppearance.Recipe.InstanceId
                    && memo.Note=="synthetic daily emotion PlayMode note"
                    &&WeeklyPlants.Active(ui.Service.Snapshot).Memories.Single().RecordId==memo.Id
                    &&nav.home.ProceduralPlant.Geometry.Organs.Single().OrganId==WeeklyPlants.Active(ui.Service.Snapshot).Memories.Single().OrganId
                    &&nav.home.ProceduralPlant.Geometry.Organs.Single().Selectable,
                    "The real garden renders the durable emotion as the current plant's selectable memory leaf");
                string committedEmotion = StateCodec.Encode(ui.Service.Snapshot);
                foreach(var frame in ObserveMemoryReveal(session,nav,ui,beforeEmotion,committedEmotion,emotionCamera,emotionCanvases))yield return frame;
                Check(session,nav.home.IsGardenVisible&&nav.home.IsMemorySpotlightActive,
                    "The first successful emotion completion opens the garden and spotlights the plant information control.");
                var toggle=nav.home.OverlayTopBoundary.GetComponent<Button>();
                int VisibleMemoryCallouts()=>nav.home.homeCanvas.GetComponentsInChildren<RectTransform>(false)
                    .Count(item=>item.name=="Garden.MemoryCallout");
                Check(session,VisibleMemoryCallouts()==0&&nav.TryNavigateBack()&&nav.home.IsMemorySpotlightActive,
                    "The first-use overlay keeps the notes closed and intercepts Back.");
                Click(session,toggle);yield return null;
                Check(session,!nav.home.IsMemorySpotlightActive&&VisibleMemoryCallouts()==1&&nav.home.IsGardenVisible
                    &&StateCodec.Encode(ui.Service.Snapshot)==committedEmotion,
                    "One hit on the plant information control teaches the toggle and reveals the note without another save.");
                Click(session,toggle);yield return null;
                Check(session,VisibleMemoryCallouts()==0,"The same plant information control closes the note display.");
                oldEmotionSave.Invoke();yield return null;
                Check(session,!SequencePlaying()&&ui.CurrentScreen=="home"&&StateCodec.Encode(ui.Service.Snapshot)==committedEmotion,
                    "The stale save callback after the memory cinematic cannot replay it or award a second memo");
                var memoryView = nav.home.ProceduralPlant;
                var glow = memoryView.MemoryGlow;
                var naturalMesh = PlantGeometry.Build(ui.Service.Snapshot.PlantAppearance.Recipe);
                Check(session, memoryView.Geometry.TriangleCount == naturalMesh.TriangleCount
                    && memoryView.Geometry.NaturalLeaves.Count == naturalMesh.NaturalLeaves.Count
                    && glow != null && glow.BoundLeafCount == 1 && glow.PerimeterMesh.vertexCount > 0,
                    "Emotion binds a real botanical leaf and a separate thin rim without adding foliage");
                int botanicalMeshId = memoryView.GetComponent<MeshFilter>().sharedMesh.GetInstanceID();
                int glowMeshId = glow.PerimeterMesh.GetInstanceID();
                int glowRebuilds = glow.RebuildCount;
                yield return new WaitForSecondsRealtime(.4f); yield return RenderedFrame(session);
                Check(session, !glow.IsSuspended && glow.ParticleCount > 0 && glow.ParticleCount <= 12
                    && glow.PerimeterMesh.GetInstanceID() == glowMeshId && glow.RebuildCount == glowRebuilds
                    && memoryView.GetComponent<MeshFilter>().sharedMesh.GetInstanceID() == botanicalMeshId
                    && StateCodec.Encode(ui.Service.Snapshot) == committedEmotion,
                    "Real Play updates sparse leaf motes without rebuilding either mesh or saving state");
                Check(session, ui.Service.CompleteDailyEmotion(emotion.Id, "ignored duplicate", "ignored duplicate")
                    && StateCodec.Encode(ui.Service.Snapshot) == committedEmotion,
                    "A duplicate emotion command cannot change the memo or award coins twice");
                yield return null; yield return RenderedFrame(session);
                Check(session, !SequencePlaying() && ui.CurrentScreen == "home"
                    && StateCodec.Encode(ui.Service.Snapshot) == committedEmotion
                    && ui.Service.Snapshot.PracticeGrowthRecords.Count(r => r.Outcome == PracticeGrowthOutcome.Grown) == 2,
                    "Emotion completion retains only the two practice stages and unchanged committed data");
                Check(session, Vector3.Distance(position, nav.home.gardenCamera.transform.position) < .001f
                    && Quaternion.Angle(rotation, nav.home.gardenCamera.transform.rotation) < .01f
                    && nav.home.gardenCamera.targetTexture == target
                    && !Resources.FindObjectsOfTypeAll<GameObject>().Any(item => item.name == "Mission growth effects (temporary)" || item.name == "Mission growth full-screen garden"),
                    "Emotion reveal restores the existing camera and releases every temporary cinematic object");
                foreach(var frame in CheckMemoryRevealRecovery(session,nav,ui,beforeEmotion,ui.Service.Snapshot))yield return frame;
                Capture(session, "garden-after-daily-emotion-memo");
            }
            else if (session.phase == 3)
            {
                string before = StateCodec.Encode(ui.Service.Snapshot);
                var emotion = DailyEmotionPolicy.Current(ui.Service.Snapshot);
                Check(session,!nav.home.IsMemorySpotlightActive,"The acknowledged first-use overlay stays dismissed after restart.");
                Check(session, emotion?.IsCompleted == true && ui.Service.GetPracticeGrowth(emotion.Id) == null
                    && emotion.RewardAmount==100 && nav.home.ProceduralPlant.Geometry.Organs.Count==1
                    && WeeklyPlants.Active(ui.Service.Snapshot).Memories.Single().RecordId==emotion.MemoId
                    && nav.home.ProceduralPlant.Geometry.Organs.Single().OrganId==WeeklyPlants.Active(ui.Service.Snapshot).Memories.Single().OrganId,
                    "Second restart restores the emotion coin award and the same rendered memo without a growth receipt");
                ui.ShowDailyEmotion(emotion.Id); yield return null; yield return RenderedFrame(session);
                Check(session, !SequencePlaying() && ui.CurrentScreen == "daily-emotion"
                    && !EnabledButton(ui, "DailyEmotion.Save") && StateCodec.Encode(ui.Service.Snapshot) == before,
                    "Completed emotion reopens read-only without replay, loss or duplicate growth");
                ui.ShowFocusCompletion("synthetic-play-background"); yield return null; yield return RenderedFrame(session);
                Check(session, !SequencePlaying() && ui.CurrentScreen == "focus-complete" && StateCodec.Encode(ui.Service.Snapshot) == before,
                    "Practice completion remains directly accessible after emotion completion and restart");
                var garden = Reveal(ui, "Focus.GoGarden"); Click(session, garden); yield return null; yield return RenderedFrame(session);
                Check(session, nav.home.IsGardenVisible && nav.home.homeCanvas.gameObject.activeSelf
                    && PlantCodec.Encode(nav.home.RenderedRecipe) == PlantCodec.Encode(ui.Service.Snapshot.PlantAppearance.Recipe),
                    "Normal garden navigation, two earned stages and the plant-owned memo survive both restarts");
                Capture(session, "garden-after-mission-and-emotion-restarts");
            }
            Check(session, SessionState.GetInt(ErrorCountKey, 0) == 0, "No runtime errors occurred during the actual cinematic flow");
            session.expectedState = StateCodec.Encode(ui.Service.Snapshot);
            File.WriteAllText(Path.Combine(session.output, "phase-" + session.phase + "-synthetic-state.xml"), session.expectedState);
            session.stage = StoredCompletionPhase(session) ? "finish" : "between";
            session.deadline = EditorApplication.timeSinceStartup + 120;
            Save(session); EditorApplication.ExitPlaymode();
        }

        static IEnumerable<object> CheckStoredCompletion(Session session, MockupNavigation nav, WeekOneQuestDemo ui)
        {
            GardenVisualClock.SetOverrideMinutes(20 * 60);
            var home = nav.home;
            nav.ShowIsland(); yield return null; yield return RenderedFrame(session);
            var before = ui.Service.Snapshot;
            string source = ui.Service.CurrentPlantInstanceId;
            Check(session, home.IsGardenVisible && before.StoredGrowthSteps == PlantGrowthSchedule.CompactMissionTarget
                && !GardenPlantVisuals.IsCompleted(before) && ui.CanApplyStoredPlantGrowth
                && home.PlantSeedButton.GetComponentInChildren<TMPro.TMP_Text>().text == "성장 반영",
                "The live garden exposes the stored growth button for a seed with enough banked stages to finish.");
            CheckGrowingGardenTitle(session, home, before.PlantAppearance.Recipe);
            var chime = Resources.Load<AudioClip>("Audio/Sfx/PlantCompletion");
            Check(session, chime != null && chime.channels == 1 && Mathf.Abs(chime.length - 1.1f) < .01f,
                "Unity imports the original monophonic completion chime.");
            var camera = new MemoryCameraSnapshot(home.gardenCamera);
            Click(session, home.PlantSeedButton); yield return null; yield return RenderedFrame(session);
            var saved = ui.Service.Snapshot;
            string committed = StateCodec.Encode(saved);
            Check(session, SequencePlaying() && Sequence().IsPlantCompletion && saved.StoredGrowthSteps == 0
                && ui.Service.CurrentPlantInstanceId == source && GardenPlantVisuals.IsCompleted(saved)
                && saved.Coins == before.Coins && saved.PlantPhotos.Count == before.PlantPhotos.Count + 1,
                "The real stored growth action consumes its bank once and saves the completed plant before playing.");
            string revealedName = saved.PlantPhotos.Single(photo => photo.SourcePlantInstanceId == source).DisplayName;
            float deadline = Time.realtimeSinceStartup + 9;
            while (SequencePlaying() && !(CompletionTitle()?.alpha >= .95f && CompletionNameVisible()) && Time.realtimeSinceStartup < deadline)
            {
                if (home.RenderedRecipe.GrowthStep < saved.PlantAppearance.Recipe.GrowthStep)
                    Assert(!CompletionNameVisible(), "Stored growth must also withhold the species name until the completed plant is shown.");
                yield return null;
            }
            var title = CompletionTitle();
            Check(session, SequencePlaying() && title != null && title.alpha >= .95f
                && Sequence().OrdinaryUiHidden && home.RenderedRecipe.GrowthStep == saved.PlantAppearance.Recipe.GrowthStep,
                "Stored growth shows the same celebration title with the final, normally lit plant.");
            CheckCompletionIdentity(session, revealedName);
            CaptureCompletion(session, "completion-stored-growth");
            var holdRotation = home.gardenCamera.transform.rotation;
            yield return new WaitForSecondsRealtime(.4f);
            Check(session, SequencePlaying() && Quaternion.Angle(holdRotation, home.gardenCamera.transform.rotation) < .01f,
                "The garden camera is stationary during the final hold.");
            while (SequencePlaying() && Time.realtimeSinceStartup < deadline) yield return null;
            yield return null; yield return RenderedFrame(session);
            Check(session, !SequencePlaying() && home.IsGardenVisible && camera.SamePose
                && CompletionTitle() == null && StateCodec.Encode(ui.Service.Snapshot) == committed
                && home.PlantSeedButton.GetComponentInChildren<TMPro.TMP_Text>().text == "사진첩으로 보내기",
                "Stored growth returns to the same garden and restores its camera, with one archived plant result.");
            CheckCompletedGardenTitle(session, home, revealedName);
            Check(session, !ui.ApplyStoredPlantGrowth() && !SequencePlaying() && StateCodec.Encode(ui.Service.Snapshot) == committed,
                "Retrying the stored growth action cannot replay the celebration or consume any more credits.");

            Check(session, ui.Service.MoveCurrentPlantToAlbum("synthetic-quiet-completion-album", source)
                && ui.Service.PlantRecommendedSeed("synthetic-quiet-completion-seed", source), ui.Service.LastError);
            var early = ui.Service.Snapshot;
            Check(session, ui.Service.SetPlantCompleted(ui.Service.CurrentPlantInstanceId, true), ui.Service.LastError);
            var earlySaved = ui.Service.Snapshot;
            bool originalMotion = FigmaMissionUi.ReducedMotion;
            int completions = 0;
            try
            {
                FigmaMissionUi.ReducedMotion = true;
                home.RefreshFromState(early);
                var quietCamera = new MemoryCameraSnapshot(home.gardenCamera);
                Check(session, GardenMissionGrowthSequence.TryPlay(home, early, earlySaved, () => completions++),
                    "A committed completion flag at the same growth stage can present a quiet celebration.");
                yield return new WaitForSecondsRealtime(.4f); yield return RenderedFrame(session);
                Check(session, SequencePlaying() && Sequence().UsesReducedMotion && Sequence().PeakParticleCount == 0
                    && quietCamera.SamePose && CompletionTitle()?.alpha >= .95f
                    && home.RenderedRecipe.GrowthStep == early.PlantAppearance.Recipe.GrowthStep,
                    "Reduced motion retains the plant's true lower stage and camera pose while displaying the completion title.");
                CheckCompletionIdentity(session, earlySaved.PlantPhotos.Single(photo => photo.SourcePlantInstanceId == ui.Service.CurrentPlantInstanceId).DisplayName);
                Check(session, nav.TryNavigateBack() && completions == 1 && !SequencePlaying()
                    && StateCodec.Encode(ui.Service.Snapshot) == StateCodec.Encode(earlySaved),
                    "Back finishes the celebration once and leaves the committed completion intact.");
            }
            finally
            {
                Sequence()?.Interrupt();
                FigmaMissionUi.ReducedMotion = originalMotion;
                GardenVisualClock.UseSystemTime();
            }
        }

        sealed class MemoryCameraSnapshot
        {
            readonly Camera camera;
            readonly Vector3 position;
            readonly Quaternion rotation;
            readonly Matrix4x4 projection;
            readonly float size,aspect;
            readonly bool enabled;
            public readonly RenderTexture Target;
            public readonly int CameraCount;
            public MemoryCameraSnapshot(Camera source)
            {
                camera=source;position=source.transform.position;rotation=source.transform.rotation;
                projection=source.projectionMatrix;size=source.orthographicSize;aspect=source.aspect;enabled=source.enabled;
                Target=source.targetTexture;CameraCount=Resources.FindObjectsOfTypeAll<Camera>().Length;
            }
            public bool Restored=>camera!=null&&camera.targetTexture==Target&&camera.enabled==enabled
                &&Vector3.Distance(position,camera.transform.position)<.001f&&Quaternion.Angle(rotation,camera.transform.rotation)<.01f
                &&Mathf.Approximately(size,camera.orthographicSize)&&Mathf.Approximately(aspect,camera.aspect)
                &&camera.projectionMatrix==projection&&Resources.FindObjectsOfTypeAll<Camera>().Length==CameraCount;
            public bool SamePose=>Vector3.Distance(position,camera.transform.position)<.001f
                &&Quaternion.Angle(rotation,camera.transform.rotation)<.01f&&Mathf.Approximately(size,camera.orthographicSize);
        }

        static GardenMemoryLeafRevealEffect MemoryEffect(GardenHomePresenter home)=>home.gardenVisuals
            .GetComponentsInChildren<GardenMemoryLeafRevealEffect>(true).FirstOrDefault();
        static bool NoMemoryCinematicObjects()=>!Resources.FindObjectsOfTypeAll<GardenMemoryLeafRevealEffect>().Any()
            &&!Resources.FindObjectsOfTypeAll<GameObject>().Any(item=>item.name=="Mission growth effects (temporary)"
                ||item.name=="Mission growth full-screen garden"||item.name=="Memory leaf reveal highlight"||item.name=="Memory leaf reveal falling light")
            &&!Resources.FindObjectsOfTypeAll<Mesh>().Any(mesh=>mesh.name=="Memory leaf reveal highlight (owned)")
            &&!Resources.FindObjectsOfTypeAll<Material>().Any(material=>material.name=="Memory leaf reveal glow (owned)"
                ||material.name=="Memory leaf reveal motes (owned)");
        static bool FirstParticleWorld(GardenMemoryLeafRevealEffect effect,out Vector3 point)
        {
            point=Vector3.zero;
            foreach(var particles in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                if(particles.particleCount==0)continue;
                var values=new ParticleSystem.Particle[particles.particleCount];
                if(particles.GetParticles(values)==0)continue;
                var main=particles.main;point=values[0].position;
                if(main.simulationSpace!=ParticleSystemSimulationSpace.World)
                {
                    var space=main.simulationSpace==ParticleSystemSimulationSpace.Custom&&main.customSimulationSpace!=null
                        ?main.customSimulationSpace:particles.transform;
                    point=space.TransformPoint(point);
                }
                return true;
            }
            return false;
        }
        static IEnumerable<object> ObserveMemoryReveal(Session session,MockupNavigation nav,WeekOneQuestDemo ui,
            GardenState before,string committed,MemoryCameraSnapshot camera,Dictionary<int,bool> canvases)
        {
            var home=nav.home;var state=ui.Service.Snapshot;
            var memory=WeeklyPlants.Active(state).Memories.Single(m=>m.RecordId==DailyEmotionPolicy.Current(state).MemoId);
            var natural=home.ProceduralPlant.Geometry.NaturalLeaves.Single(leaf=>leaf.LeafId==memory.NaturalLeafId);
            Vector3 expectedTarget=home.ProceduralPlant.transform.TransformPoint(new Vector3((float)natural.Center.X,(float)natural.Center.Y,(float)natural.Center.Z));
            string recipe=PlantCodec.Encode(state.PlantAppearance.Recipe);
            int meshId=home.ProceduralPlant.GetComponent<MeshFilter>().sharedMesh.GetInstanceID();
            var startRotation=home.gardenCamera.transform.rotation;
            bool fall=false,glow=false,fade=false,orbit=false,startedAbove=false,descended=false;
            Vector3 firstParticle=Vector3.zero;float firstProgress=-1;
            int rejectedCallbacks=0;
            Check(session,!GardenMissionGrowthSequence.TryPlayMemory(home,before,state,memory.OrganId,()=>rejectedCallbacks++)
                &&!ui.PlantRecommendedSeed()&&!ui.MoveCurrentPlantToAlbum()&&!ui.ApplyStoredPlantGrowth(),
                "An in-flight memory reveal rejects overlapping presentation and seed actions");
            float deadline=Time.realtimeSinceStartup+12;
            while(SequencePlaying()&&Time.realtimeSinceStartup<deadline)
            {
                var sequence=Sequence();var effect=MemoryEffect(home);
                Check(session,sequence.IsMemoryReveal&&sequence.OrdinaryUiHidden&&home.gardenCamera.targetTexture==camera.Target
                    &&Resources.FindObjectsOfTypeAll<Camera>().Length==camera.CameraCount,
                    "Memory playback owns the fullscreen presentation while reusing the original camera and target");
                Check(session,effect!=null&&effect.BoundLeafId==memory.NaturalLeafId&&Vector3.Distance(effect.WorldTarget,expectedTarget)<.002f
                    &&effect.ParticleCount<=48,
                    "Sky particles and leaf emphasis target the exact newly linked highest natural leaf");
                Check(session,PlantCodec.Encode(home.RenderedRecipe)==recipe&&home.ProceduralPlant.GetComponent<MeshFilter>().sharedMesh.GetInstanceID()==meshId
                    &&StateCodec.Encode(ui.Service.Snapshot)==committed,
                    "Memory presentation never advances growth, rebuilds the botanical mesh or writes another reward");
                orbit|=Quaternion.Angle(startRotation,home.gardenCamera.transform.rotation)>2;
                if(sequence.Progress>=.12f&&sequence.Progress<.35f&&firstProgress<0&&FirstParticleWorld(effect,out firstParticle))
                {
                    firstProgress=sequence.Progress;startedAbove=firstParticle.y>expectedTarget.y+.04f;
                }
                if(firstProgress>=0&&sequence.Progress>firstProgress+.13f&&sequence.Progress<.52f
                    &&FirstParticleWorld(effect,out var later))
                    descended|=later.y<firstParticle.y-.015f&&Vector3.Distance(later,expectedTarget)<Vector3.Distance(firstParticle,expectedTarget);
                if(!fall&&sequence.Progress>=.18f&&sequence.Progress<.50f&&effect.ParticleCount>0)
                {Capture(session,"emotion-sky-particles-descending");fall=true;}
                if(!glow&&sequence.Phase=="memory-glow"&&effect.HighlightStrength>.01f)
                {Capture(session,"emotion-one-natural-leaf-glows");glow=true;}
                if(!fade&&sequence.Phase=="memory-fade")
                {Capture(session,"emotion-leaf-returning-to-idle");fade=true;}
                yield return null;yield return RenderedFrame(session);
            }
            yield return null;
            Check(session,!SequencePlaying()&&ui.CurrentScreen=="home"&&fall&&glow&&fade&&orbit&&startedAbove&&descended,
                "Actual Play shows descending sky particles, a single leaf glow and a gentle orbit before returning to mission home");
            Check(session,rejectedCallbacks==0&&camera.Restored&&NoMemoryCinematicObjects()
                &&Resources.FindObjectsOfTypeAll<Canvas>().Where(canvas=>canvases.ContainsKey(canvas.GetInstanceID()))
                    .All(canvas=>canvas.enabled==canvases[canvas.GetInstanceID()]),
                "Memory finish restores camera, canvases and input with no rejected callback or temporary object left behind");
        }

        static IEnumerable<object> CheckMemoryRevealRecovery(Session session,MockupNavigation nav,WeekOneQuestDemo ui,GardenState before,GardenState after)
        {
            var home=nav.home;string saved=StateCodec.Encode(after);
            string memoryId=WeeklyPlants.Active(after).Memories.Single(m=>m.RecordId==DailyEmotionPolicy.Current(after).MemoId).OrganId;
            bool originalReduced=FigmaMissionUi.ReducedMotion;
            try
            {
                // These detached presentation-only replays do not simulate another
                // user completion or change its already verified durable result.
                foreach(float stopAt in new[]{.22f,.63f})
                {
                    FigmaMissionUi.ReducedMotion=false;
                    var camera=new MemoryCameraSnapshot(home.gardenCamera);int callbacks=0;
                    Check(session,GardenMissionGrowthSequence.TryPlayMemory(home,before,after,memoryId,()=>callbacks++),
                        "Begin isolated memory interruption presentation");
                    float deadline=Time.realtimeSinceStartup+8;
                    while(SequencePlaying()&&Sequence().Progress<stopAt&&Time.realtimeSinceStartup<deadline)yield return null;
                    Check(session,SequencePlaying()&&Sequence().IsMemoryReveal,"Memory interruption reaches its intended active phase");
                    var sequence=Sequence();
                    typeof(GardenMissionGrowthSequence).GetMethod("OnApplicationPause",BindingFlags.Instance|BindingFlags.NonPublic)
                        .Invoke(sequence,new object[]{true});
                    sequence.Interrupt();yield return null;yield return RenderedFrame(session);
                    Check(session,!SequencePlaying()&&callbacks==1&&camera.Restored&&NoMemoryCinematicObjects()
                        &&StateCodec.Encode(ui.Service.Snapshot)==saved&&home.ProceduralPlant.MemoryGlow!=null&&!home.ProceduralPlant.MemoryGlow.IsSuspended,
                        "Pause during memory descent or glow restores ambient leaf display exactly once without another save");
                }
                FigmaMissionUi.ReducedMotion=true;
                var quietCamera=new MemoryCameraSnapshot(home.gardenCamera);int quietCallbacks=0;
                Check(session,GardenMissionGrowthSequence.TryPlayMemory(home,before,after,memoryId,()=>quietCallbacks++),
                    "Begin isolated quiet memory presentation");
                float quietDeadline=Time.realtimeSinceStartup+5;bool quietObserved=false;
                while(SequencePlaying()&&Time.realtimeSinceStartup<quietDeadline)
                {
                    var sequence=Sequence();var effect=MemoryEffect(home);
                    Check(session,sequence.UsesReducedMotion&&sequence.IsMemoryReveal&&sequence.OrdinaryUiHidden&&quietCamera.SamePose
                        &&(effect==null||effect.ParticleCount==0)&&StateCodec.Encode(ui.Service.Snapshot)==saved,
                        "Quiet memory mode retains a static garden with no descending particles or second transaction");
                    quietObserved=true;yield return null;yield return RenderedFrame(session);
                }
                yield return null;
                Check(session,quietObserved&&!SequencePlaying()&&quietCallbacks==1&&quietCamera.Restored&&NoMemoryCinematicObjects(),
                    "Quiet memory presentation restores its camera and releases owned resources once");
            }
            finally{Sequence()?.Interrupt();FigmaMissionUi.ReducedMotion=originalReduced;}
            int fallbackCallbacks=0;var target=home.gardenCamera.targetTexture;
            try
            {
                home.gardenCamera.targetTexture=null;
                Check(session,!GardenMissionGrowthSequence.TryPlayMemory(home,before,after,memoryId,()=>fallbackCallbacks++)
                    &&!SequencePlaying()&&StateCodec.Encode(ui.Service.Snapshot)==saved,
                    "Unavailable camera output declines memory presentation without undoing the saved record or rewarding again");
            }
            finally{home.gardenCamera.targetTexture=target;}
            Check(session,fallbackCallbacks==0,"A declined presentation leaves its one-shot fallback continuation to the controller");
            home.RefreshFromState();
        }

        static IEnumerable<object> CheckRecommendedSeedPlanting(Session session,MockupNavigation nav,WeekOneQuestDemo ui)
        {
            var home=nav.home;var completed=ui.Service.Snapshot;
            string source=ui.Service.CurrentPlantInstanceId;
            var originalPhoto=completed.PlantPhotos.Single();
            Check(session,ui.Service.MissionPlantAvailability!=null&&ui.CanMoveCurrentPlantToAlbum&&!ui.CanPlantRecommendedSeed,
                "A completed visible plant requires its album action before a new recommended seed");
            nav.ShowIsland();yield return null;yield return RenderedFrame(session);home.SyncSeedActions();
            Check(session,home.IsGardenVisible&&home.RenderedRecipe?.InstanceId==source&&home.PlantSeedButton!=null&&home.PlantSeedButton.IsActive()
                &&home.PlantSeedButton.GetComponentInChildren<TMPro.TMP_Text>()?.text=="사진첩으로 보내기",
                "The completed plant stays visible beside its explicit home album action");
            Capture(session,"garden-polaroid-action");
            Click(session,home.PlantSeedButton);yield return null;yield return RenderedFrame(session);
            Check(session,ui.CurrentScreen=="plant-reflection" && !EnabledButton(ui,"PlantReflection.Send")
                && StateCodec.Encode(ui.Service.Snapshot)==StateCodec.Encode(completed),
                "Opening the reflection kept the plant and waited for a representative emotion");
            Click(session,Reveal(ui,"PlantReflection.Emotion.뿌듯함"));
            ui.GetComponentsInChildren<InputField>(false).Single(input=>input.name=="PlantReflection.Note").text="함께 자란 시간";
            yield return null;yield return RenderedFrame(session);
            Capture(session,"plant-archive-reflection");
            Click(session,Reveal(ui,"PlantReflection.Send"));yield return null;yield return RenderedFrame(session);
            Check(session,ui.CurrentScreen.StartsWith("plant-album",StringComparison.Ordinal)
                &&!GardenPlantVisuals.HasCurrentPlant(ui.Service.Snapshot)&&ui.Service.CanPlantRecommendedSeed,
                "Confirming the reflection opens the album and durably leaves an empty planter");
            var savedPhoto=ui.Service.Snapshot.PlantPhotos.Single();
            string photo=PlantCodec.Encode(savedPhoto);
            var highest=PlantGeometry.Build(originalPhoto.Recipe).HighestFlower();
            Check(session,savedPhoto.Id==originalPhoto.Id && PlantCodec.Encode(savedPhoto.Recipe)==PlantCodec.Encode(originalPhoto.Recipe)
                && highest!=null && savedPhoto.Reflection?.FlowerHead==highest.Head && savedPhoto.Reflection.FlowerFloret==highest.Floret
                &&ui.Service.CoinBalance==completed.Coins&&ui.Service.Snapshot.PlantCollection.Plants.Count==completed.PlantCollection.Plants.Count,
                "The reflection attaches to the highest flower while preserving the frozen photo, wallet and one source plant");
            ui.ShowPlantPhoto(savedPhoto.Id);yield return null;yield return RenderedFrame(session);
            var preview=ui.GetComponentsInChildren<GardenPlantPhotoView>(false).Single();
            Check(session,preview.transform.Find("PlantAlbum.FlowerReflection")==null,
                "The live album preview no longer overlays the flower with an emoji");
            preview.RestoreViewState(new GardenPlantPhotoView.ViewState(35, 8, 1, 0));
            yield return null;yield return RenderedFrame(session);
            var note=ui.GetComponentsInChildren<Text>(false).Single(label=>label.name=="PlantAlbum.RecordNote.representative");
            Check(session,preview.Yaw==35 && !GardenDetailSheet.IsOpen && note.text=="함께 자란 시간"
                && note.GetComponentInParent<Button>()==null && note.GetComponentInParent<ScrollRect>()!=null,
                "The album can orbit while displaying the representative note directly in the record list");
            string empty=StateCodec.Encode(ui.Service.Snapshot);
            nav.ShowIsland();yield return null;yield return RenderedFrame(session);home.SyncSeedActions();
            Check(session,home.IsGardenVisible&&home.RenderedRecipe==null&&home.ProceduralPlant==null
                &&home.PlantSeedButton.IsActive()&&home.PlantSeedButton.GetComponentInChildren<TMPro.TMP_Text>().text=="씨앗 심기"
                &&StateCodec.Encode(ui.Service.Snapshot)==empty,
                "Returning home shows the empty planter and seed button without auto-planting");

            var camera=home.gardenCamera;var target=camera.targetTexture;
            int cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
            bool homeEnabled=home.enabled,navigationEnabled=nav.enabled,uiEnabled=ui.enabled;
            var canvases=Resources.FindObjectsOfTypeAll<Canvas>().Where(item=>item.gameObject.scene.IsValid())
                .Select(item=>new{Canvas=item,Enabled=item.enabled,Groups=item.GetComponents<CanvasGroup>().Length}).ToArray();
            var groups=canvases.SelectMany(item=>item.Canvas.GetComponents<CanvasGroup>())
                .Select(item=>new{Group=item,Alpha=item.alpha,Interactable=item.interactable,Blocks=item.blocksRaycasts}).ToArray();
            var seedButton=home.PlantSeedButton;var rect=(RectTransform)seedButton.transform;
            var canvas=seedButton.GetComponentInParent<Canvas>().rootCanvas;
            var eventCamera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
            var buttonPoint=RectTransformUtility.WorldToScreenPoint(eventCamera,rect.TransformPoint(rect.rect.center));
            Click(session,seedButton);
            var planting=home.GetComponent<GardenSeedPlantingSequence>();var planted=ui.Service.Snapshot;
            string plantedId=ui.Service.CurrentPlantInstanceId,committed=StateCodec.Encode(planted);
            Check(session,plantedId!=source&&planted.PlantAppearance.Recipe.GrowthStep==0
                &&planted.PlantAppearance.Recipe.Counts.Sum()==0&&!planted.PlantAppearance.IsCompleted
                &&planted.PlantCollection.Plants.Count==completed.PlantCollection.Plants.Count+1
                &&planted.PlantCollection.Plants.Select(item=>item.Id).Distinct().Count()==planted.PlantCollection.Plants.Count
                &&ui.Service.MissionPlantAvailability==null&&ui.Service.CoinBalance==completed.Coins
                &&PlantCodec.Encode(planted.PlantPhotos.Single())==photo,
                "The seed click commits exactly one distinct stage-zero plant before any planting frames");
            Check(session,planting!=null&&planting.IsPlaying&&!planting.HasRevealed&&ui.SeedPlantingInProgress
                &&!ui.SeedPlantingRevealed&&home.RenderedRecipe==null&&planting.OrdinaryUiHidden,
                "Planting starts with hidden ordinary UI while the saved seed stays visually unrevealed");
            Check(session,!ui.PlantRecommendedSeed()&&!ui.MoveCurrentPlantToAlbum()&&!ui.ApplyStoredPlantGrowth(),
                "Repeated controller actions are rejected while the committed seed presentation owns input");
            seedButton.onClick.Invoke();
            Check(session,StateCodec.Encode(ui.Service.Snapshot)==committed,
                "A retained hidden button callback cannot plant a second seed or change the wallet");
            bool fall=false,flash=false,fade=false,revealed=false;float deadline=Time.realtimeSinceStartup+8;
            while(planting.IsPlaying&&Time.realtimeSinceStartup<deadline)
            {
                Check(session,ui.SeedPlantingInProgress&&camera==home.gardenCamera&&camera.targetTexture==target
                    &&Resources.FindObjectsOfTypeAll<Camera>().Length==cameras&&StateCodec.Encode(ui.Service.Snapshot)==committed,
                    "Elapsed planting frames reuse the camera and preserve the single saved seed transaction");
                if(planting.Progress<.82f)Check(session,planting.OrdinaryUiHidden,
                    "Falling seed and flash hide the ordinary garden controls");
                if(!planting.HasRevealed)Check(session,home.RenderedRecipe==null&&!ui.SeedPlantingRevealed,
                    "The garden remains empty until the flash reveal callback");
                else
                {
                    revealed=true;
                    Check(session,ui.SeedPlantingRevealed&&home.RenderedRecipe!=null&&home.RenderedRecipe.InstanceId==plantedId
                        &&home.RenderedRecipe.GrowthStep==0,"The flash reveals the exact committed seed without growing it");
                }
                var pointer=new PointerEventData(EventSystem.current){position=buttonPoint,button=PointerEventData.InputButton.Left};
                var hits=new List<RaycastResult>();EventSystem.current.RaycastAll(pointer,hits);session.raycasts++;
                Check(session,planting.OverlayRoot!=null&&hits.Count>0&&hits[0].gameObject.name=="Seed planting input shield"
                    &&hits[0].gameObject.transform.IsChildOf(planting.OverlayRoot.transform),
                    "The full-screen planting shield intercepts the former seed button even during fade");
                if(planting.Phase=="fall")fall=true;
                if(planting.Phase=="flash")flash=true;
                if(planting.Phase=="fade")fade=true;
                yield return new WaitForSecondsRealtime(.08f);yield return RenderedFrame(session);
            }
            yield return null;yield return null;yield return RenderedFrame(session);
            Check(session,!planting.IsPlaying&&!ui.SeedPlantingInProgress&&planting.HasRevealed&&fall&&flash&&fade&&revealed,
                "Actual elapsed fall, flash, reveal and fade phases finish without deterministic sampling or manual interruption");
            Check(session,planting.OverlayRoot==null&&!Resources.FindObjectsOfTypeAll<GameObject>()
                .Any(item=>item.name=="Seed planting presentation (temporary)")
                &&canvases.All(item=>item.Canvas==null||item.Canvas.enabled==item.Enabled&&item.Canvas.GetComponents<CanvasGroup>().Length==item.Groups)
                &&groups.All(item=>item.Group==null||Mathf.Approximately(item.Group.alpha,item.Alpha)
                    &&item.Group.interactable==item.Interactable&&item.Group.blocksRaycasts==item.Blocks),
                "Planting releases its overlay and only its owned CanvasGroups, restoring existing canvas state");
            Check(session,home.enabled==homeEnabled&&nav.enabled==navigationEnabled&&ui.enabled==uiEnabled
                &&home.IsGardenVisible&&home.homeCanvas.gameObject.activeSelf&&!nav.activitiesPanel.activeSelf
                &&home.RenderedRecipe.InstanceId==plantedId&&home.RenderedRecipe.GrowthStep==0
                &&home.shopButton.IsActive()&&home.shopButton.IsInteractable()&&!home.PlantSeedButton.gameObject.activeSelf
                &&StateCodec.Encode(ui.Service.Snapshot)==committed,
                "Planting restores the normal garden and centered shop with the same stage-zero seed");
            CheckGrowingGardenTitle(session, home, home.RenderedRecipe);
            // In batch mode this existing capture is the garden RenderTexture,
            // not evidence of the 2D falling-seed overlay. A separate sampled UI
            // validator captures that overlay with its own screen-space camera.
            Capture(session,"garden-after-explicit-seed-planting");
        }

        static IEnumerable<object> CheckSceneReentry(Session session, MockupNavigation nav, WeekOneQuestDemo ui)
        {
            var home = nav.home;
            Check(session, SceneManager.GetActiveScene().path == "Assets/Scenes/MockupMain.unity"
                && home.IsGardenVisible && ui.HasOpenState, "Reentry starts in the real open-state MockupMain garden");
            var service = ui.Service;
            string saved = StateCodec.Encode(service.Snapshot);
            var camera = home.gardenCamera;
            var target = camera.targetTexture;
            int cameraCount = Resources.FindObjectsOfTypeAll<Camera>().Length;
            var sky = home.gardenVisuals.GetComponent<GardenSkyEnvironment>();
            Check(session, sky != null && sky.Clouds != null && target != null && target.IsCreated(),
                "Actual garden owns an existing render target and cloud particle system");
            var clouds = sky.Clouds;
            for (int round = 1; round <= 2; round++)
            {
                Click(session, home.NavigationBar.MissionButton);
                yield return null; yield return new WaitForSecondsRealtime(.25f);
                Check(session, nav.activitiesPanel.activeInHierarchy && !home.IsGardenVisible
                    && ui.HasOpenState && ui.CurrentScreen == "home", "Home tab pointer opens the real mission page");
                var bar = ui.GetComponentsInChildren<MissionBottomNavigation>(false).Single();
                Check(session, bar.ActiveTab == "미션", "Mission navigation visibly selects the mission tab");
                Click(session, bar.CourseButton);
                yield return null; yield return new WaitForSecondsRealtime(.25f);
                bar = ui.GetComponentsInChildren<MissionBottomNavigation>(false).Single();
                Check(session, ui.CurrentScreen == "course" && bar.ActiveTab == "기록"
                    && ReferenceEquals(service, ui.Service), "Records tab opens the records landing page");
                var journal = Reveal(ui, "DailyEmotion.History");
                yield return null;
                Click(session, journal);
                yield return null; yield return new WaitForSecondsRealtime(.25f);
                bar = ui.GetComponentsInChildren<MissionBottomNavigation>(false).Single();
                Check(session, ui.HasOpenState && ui.CurrentScreen == "daily-emotion-history" && bar.ActiveTab == "기록"
                    && ReferenceEquals(service, ui.Service)
                    && ui.GetComponentsInChildren<Text>(false).Any(text => text.name == "ActivityJournal.Month"),
                    "Activity journal opens from records with the same loaded service");
                Check(session, !home.gardenVisuals.activeInHierarchy,
                    "The garden and its cloud system are actually disabled while viewing records");
                if (round == 2)
                {
                    // Reproduce a stopped particle system after suspension. Only
                    // normal product navigation may restart it on return.
                    clouds.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    Check(session, !clouds.isPlaying, "Stopped-cloud reentry precondition is established");
                }
                // A retained texture can look valid while containing a stale
                // frame. Poison this synthetic target, then require the normal
                // return/render lifecycle to replace it; never call Camera.Render.
                var oldActive = RenderTexture.active;
                try { RenderTexture.active = target; GL.Clear(true, true, Color.magenta); }
                finally { RenderTexture.active = oldActive; }
                Click(session, bar.HomeButton);
                yield return null; yield return new WaitForSecondsRealtime(.25f); yield return RenderedFrame(session);
                Check(session, home.IsGardenVisible && !nav.activitiesPanel.activeInHierarchy
                    && home.gardenVisuals.activeInHierarchy && ui.HasOpenState && ReferenceEquals(service, ui.Service),
                    "Home pointer restores the actual garden without reopening or losing its state service");
                Check(session, home.gardenCamera == camera && camera.targetTexture == target && target.IsCreated()
                    && Resources.FindObjectsOfTypeAll<Camera>().Length == cameraCount,
                    "Tab reentry keeps the same camera and live RenderTexture without extra cameras");
                var displays = home.homeCanvas.GetComponentsInChildren<RawImage>(false)
                    .Where(image => image.texture == target && image.enabled).ToArray();
                Check(session, displays.Length == 1 && displays[0].rectTransform.rect.width > 0
                    && displays[0].rectTransform.rect.height > 0,
                    "The visible garden RawImage still displays that exact RenderTexture");
                CheckRenderTargetContent(session, target);
                Check(session, clouds == sky.Clouds && clouds.gameObject.activeInHierarchy
                    && clouds.isPlaying && clouds.particleCount > 0,
                    "Cloud particles resume playing and remain populated after returning home");
                var first = new ParticleSystem.Particle[clouds.particleCount]; int count = clouds.GetParticles(first);
                yield return new WaitForSecondsRealtime(.25f);
                var later = new ParticleSystem.Particle[clouds.particleCount]; int laterCount = clouds.GetParticles(later);
                Check(session, count == laterCount && count > 0
                    && Enumerable.Range(0, count).Any(index => (first[index].position - later[index].position).sqrMagnitude > .00000001f),
                    "Returned clouds keep moving across actual Play frames");
                Check(session, StateCodec.Encode(service.Snapshot) == saved,
                    "Home, mission and records navigation preserves exact plant, wallet and record state");
                Capture(session, "phase-" + session.phase + "-scene-reentry-" + round);
            }
            Check(session, SessionState.GetInt(ErrorCountKey, 0) == 0,
                "Repeated actual-scene tab reentry logs no errors, destroyed-component or render-target exceptions");
        }

        static void CheckRenderTargetContent(Session session, RenderTexture target)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                var pixels = image.GetPixels32(); int min = 765, max = 0, samples = 0, refreshed = 0;
                for (int index = 0; index < pixels.Length; index += 31)
                {
                    var pixel = pixels[index]; int value = pixel.r + pixel.g + pixel.b;
                    min = Math.Min(min, value); max = Math.Max(max, value); samples++;
                    if (pixel.r < 245 || pixel.g > 10 || pixel.b < 245) refreshed++;
                }
                Check(session, max - min >= 90 && refreshed > samples / 2,
                    "Normal return redraws varied garden pixels over the sentinel instead of retaining a stale or blank target");
            }
            finally { RenderTexture.active = previous; UnityEngine.Object.Destroy(image); }
        }

        static int ProceduralMeshCount() => Resources.FindObjectsOfTypeAll<Mesh>().Count(mesh => mesh.name.StartsWith("ProceduralPlant_", StringComparison.Ordinal));
        static bool EnabledButton(WeekOneQuestDemo ui, string name) => ui.GetComponentsInChildren<Button>(false).Any(button => button.IsActive() && button.IsInteractable()
            && (button.name == name || button.GetComponentsInChildren<Text>(false).Any(text => text.text.Trim() == name)));
        static Button Reveal(Component ui, string name)
        {
            var button = ui.GetComponentsInChildren<Button>(false).FirstOrDefault(item => item.IsActive() && item.IsInteractable()
                && (item.name == name || item.GetComponentsInChildren<Text>(false).Any(text => text.text.Trim() == name)));
            Assert(button != null, "Visible enabled control missing: " + name);
            foreach (var scroll in button.GetComponentsInParent<ScrollRect>(false))
            {
                if (scroll.content == null || scroll.viewport == null) continue;
                Canvas.ForceUpdateCanvases(); scroll.StopMovement();
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, button.transform);
                float hidden = scroll.content.rect.height - scroll.viewport.rect.height;
                if (hidden > 0) scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition
                    + (bounds.center.y - scroll.viewport.rect.center.y) / hidden);
            }
            return button;
        }
        static void Click(Session session, Button button)
        {
            Assert(button != null && button.IsActive() && button.IsInteractable(), "Click target disappeared or became disabled.");
            var system = EventSystem.current; Assert(system != null, "Actual EventSystem is absent.");
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var rect = (RectTransform)button.transform;
            var point = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            Assert(new Rect(0, 0, Screen.width, Screen.height).Contains(point), "Click target is outside the live Game view: " + button.name);
            var pointer = new PointerEventData(system) { position = point, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>(); system.RaycastAll(pointer, hits);
            Assert(hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() == button,
                "Live input is blocked for " + button.name + "; first hit=" + (hits.Count == 0 ? "none" : hits[0].gameObject.name));
            pointer.pointerPressRaycast = hits[0]; session.raycasts++;
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            session.clicks++; Save(session);
        }
        static void Capture(Session session, string name)
        {
            if (!session.batch) Assert(!ReadGizmos(GameView(session), true) && !ReadGizmos(GameView(session), false),
                "Game-view gizmos were re-enabled before capture: " + name);
            Texture2D image;
            if (session.batch)
            {
                var home = UnityEngine.Object.FindFirstObjectByType<GardenHomePresenter>(FindObjectsInactive.Include);
                var target = home?.gardenCamera?.targetTexture;
                Assert(target != null && target.IsCreated(), "Existing garden render target is unavailable.");
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    image.Apply();
                }
                finally { RenderTexture.active = previous; }
                name += "-garden-target-only";
            }
            else image = ScreenCapture.CaptureScreenshotAsTexture();
            WriteCapture(session, name, image);
        }

        static void CaptureCompletion(Session session, string name)
        {
            if (!session.batch) { Capture(session, name); return; }
            // Batch mode does not draw overlay canvases into its backbuffer.
            // Render the actual live canvas to a portrait texture for evidence.
            var canvas = CompletionTitle().GetComponentInParent<Canvas>();
            var nodes = canvas.GetComponentsInChildren<Transform>(true);
            var layers = nodes.Select(node => node.gameObject.layer).ToArray();
            var target = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
            var camera = new GameObject("Synthetic completion capture").AddComponent<Camera>();
            var previous = RenderTexture.active;
            try
            {
                target.Create();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.cullingMask = 1 << 5;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                foreach (var node in nodes) node.gameObject.layer = 5;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera; canvas.planeDistance = .5f;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                WriteCapture(session, name, image);
            }
            finally
            {
                canvas.worldCamera = null;
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                for (int i = 0; i < nodes.Length; i++) nodes[i].gameObject.layer = layers[i];
                RenderTexture.active = previous;
                camera.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
        }

        static void WriteCapture(Session session, string name, Texture2D image)
        {
            Assert(image != null && image.width > 0 && image.height > 0, "Actual player screenshot is unavailable.");
            try
            {
                string path = Path.Combine(session.output, name + ".png"); File.WriteAllBytes(path, image.EncodeToPNG());
                var pixels = image.GetPixels32(); int min = 765, max = 0;
                for (int index = 0; index < pixels.Length; index += 31)
                {
                    int value = pixels[index].r + pixels[index].g + pixels[index].b;
                    min = Math.Min(min, value); max = Math.Max(max, value);
                }
                Assert(max - min >= 90, "Actual player screenshot is blank.");
                session.captures.Add(path); Save(session);
            }
            finally { UnityEngine.Object.Destroy(image); }
        }
        static void Check(Session session, bool condition, string description)
        {
            Assert(condition, description); session.assertions++; session.checks.Add("Phase " + session.phase + ": " + description); Save(session);
        }
        static void Assert(bool value, string message) { if (!value) throw new InvalidOperationException(message); }

        static void Stop(Session session, Exception error)
        {
            if (session == null) return;
            if (string.IsNullOrEmpty(session.error)) session.error = error.ToString();
            session.stage = "finish"; Save(session);
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
            else Finish(session);
        }
        static void Finish(Session session)
        {
            try
            {
                session.runtimeErrors = SessionState.GetInt(ErrorCountKey, 0);
                session.firstRuntimeError = SessionState.GetString(ErrorKey, "");
                if (session.runtimeErrors > 0 && string.IsNullOrEmpty(session.error))
                    session.error = string.IsNullOrEmpty(session.firstRuntimeError)
                        ? "A runtime error was logged during Play validation." : session.firstRuntimeError;
                Environment.SetEnvironmentVariable(SmokeVariable, session.smokeWasSet ? session.oldSmoke : null);
                Environment.SetEnvironmentVariable(PersonalizationVariable, session.personalizationWasSet ? session.oldPersonalization : null);
                EditorApplication.isPaused = session.originalPaused;
                try { if (session.batch) SyntheticPortraitGameView.Restore(SessionKey); }
                catch (Exception restoreError) { session.error = (session.error ?? "") + "\nPortrait Game view restoration failed: " + restoreError; }
                try { RestoreGizmos(session); }
                catch (Exception restoreError) { session.error = (session.error ?? "") + "\nGame-view preference restoration failed: " + restoreError; }
                var focused = EditorUtility.InstanceIDToObject(session.focusWindow) as EditorWindow;
                if (!session.batch && focused != null) focused.Focus();
                session.environmentRestored = Environment.GetEnvironmentVariable(SmokeVariable) == (session.smokeWasSet ? session.oldSmoke : null)
                    && Environment.GetEnvironmentVariable(PersonalizationVariable) == (session.personalizationWasSet ? session.oldPersonalization : null);
                if (!session.environmentRestored && string.IsNullOrEmpty(session.error)) session.error = "Process environment restoration did not match original values.";
                session.stage = string.IsNullOrEmpty(session.error) ? "pass" : "fail";
            }
            finally
            {
                File.WriteAllText(Path.Combine(session.output, "play-report.json"), JsonUtility.ToJson(session, true));
                SessionState.EraseString(SessionKey);
                SessionState.EraseString(ErrorKey); SessionState.EraseInt(ErrorCountKey);
            }
            Debug.Log("MISSION_GROWTH_PLAY " + session.stage + " phases=" + session.phase + " assertions=" + session.assertions
                + " clicks=" + session.clicks + " output=" + session.output);
            if (session.batch) EditorApplication.Exit(session.stage == "pass" ? 0 : 1);
        }
    }
}
