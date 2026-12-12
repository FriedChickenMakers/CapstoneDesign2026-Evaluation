using System;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        public bool IsMissionDebugActive
        {
            get
            {
                return missionDebugOriginalService != null;
            }
        }

        // Debug tools have one protected entry in Settings.
        void BuildMissionDebugLauncher(Transform root) { }

        public void ShowMissionDebugPicker()
        {
            if (!DebugAccess.Enabled || !opened || presentingPracticeGrowthSession != null) return;
            RestoreMissionDebug();
            if (!SaveActivePracticeDraft()) return;
            ClearMissionDebugPresentation();
            var root = BeginFigmaPage("mission-debug-picker", ShowMissionDebugPicker, FigmaMissionUi.Background);
            FigmaHeader(root, "미션 테스트", "개발용 · 실제 기록에는 반영되지 않아요.");
            var body = FigmaScroll(root, 132, 550, 948);
            FigmaMissionUi.Label(body, "기본 미션", 24, 8, 342, 28, 18, null, true);
            BuildMissionDebugGrid(root, body, "P", 28, 48);
            FigmaMissionUi.Label(body, "추가 미션", 24, 448, 342, 28, 18, null, true);
            BuildMissionDebugGrid(root, body, "M", 17, 488);
            FigmaMissionUi.Label(body, "코드를 누르면 해당 실습을 바로 열어요.", 24, 778, 342, 28, 14, FigmaMissionUi.Muted);
            FigmaMissionUi.Button(body, "사진 인증 화면 시연 · M03", 24, 816, 342, 48, () =>
            {
                if (MissionDebugPickerIsCurrent(root)) OpenMissionDebug("M03", true);
            }).name = "Focus.Debug.Photo";
            FigmaMissionUi.Button(body, "첫 3일 미션 시연 순서", 24, 878, 342, 48, () =>
            {
                if (MissionDebugPickerIsCurrent(root)) ShowMissionDemoSequenceEditor();
            }).name = "Focus.Debug.Order";
            FigmaMissionUi.Button(root, "테스트 닫기", 24, 730, 342, 56, () =>
            {
                if (!MissionDebugPickerIsCurrent(root)) return;
                RestoreMissionDebug();
                ShowHome();
            }).name = "Focus.DebugPickerClose";
            FocusEnter(root);
        }

        public void StartMissionDebug(string code) => OpenMissionDebug(code, false);

        void OpenMissionDebug(string code, bool photoScreen, string[] order = null, int orderIndex = 0)
        {
            if (!DebugAccess.Enabled || !opened || presentingPracticeGrowthSession != null) return;
            var mission = FocusMissionCatalog.Find((code ?? "").Trim().ToUpperInvariant());
            if (mission == null) return;
            RestoreMissionDebug();
            if (!SaveActivePracticeDraft()) return;

            GardenStateService candidate = null;
            try
            {
                // Build the complete sandbox before replacing anything owned by the
                // live presenter. No file store or platform provider participates.
                // The device has a single practice step counter. A rehearsal must
                // leave a real P22 walk counting under its original session ID.
                bool keepWalk = order != null && (practiceWalkSession != null || Service.GetActivePracticeWalk() != null);
                bool liveWalking = !(keepWalk && mission.Code == "P22") && CanUseLiveWalkingInput(Application.platform == RuntimePlatform.Android,
                    AndroidPlatformBridge.InputMode, true, preview, mode, mission.Id);
                candidate = CreateMissionDebugService(mission, out string debugSession, liveWalking);
                if (photoScreen)
                {
                    if (candidate.GetActivitySession(debugSession).Status == ParticipationState.Selected)
                        RequireMissionDebug(candidate.StartSession(debugSession), candidate);
                    ConfirmMissionDebugSteps(candidate, debugSession);
                    if (!CameraMissionPolicy.Ready(candidate.GetActivitySession(debugSession)))
                        throw new InvalidOperationException("Photo demonstration is unavailable.");
                }
                var originalService = Service;
                bool originalPreview = preview;
                string originalMode = mode, originalSession = sessionId, originalError = error;
                var originalHealth = PreviewHealth;
                ClearMissionDebugPresentation();
                if (!keepWalk) StopPracticeWalkSensor();
                missionDebugOriginalService = originalService;
                demoPreservesWalkSensor = keepWalk;
                activeDemoMissionOrder = order;
                demoMissionIndex = orderIndex;
                missionDebugOriginalPreview = originalPreview;
                missionDebugOriginalMode = originalMode;
                missionDebugOriginalHealth = originalHealth;
                missionDebugOriginalSession = originalSession;
                missionDebugOriginalError = originalError;
                missionDebugUsesLiveWalking = liveWalking;
                Service = candidate;
                if(Application.isPlaying)Service.CaptureMeasurementContext=()=>TelemetryMeasurementContext.Capture(true);
                candidate = null; // The presenter now owns only this temporary service.
                preview = true;
                mode = "MOCK";
                PreviewHealth = new AndroidPlatformSnapshot
                {
                    inputMode = "MOCK", status = "NO_DATA",
                    message = "Synthetic mission test",
                    healthConnect = null, // No injected device capability; live walking uses its range response.
                    generatedAtEpochMs = Service.CurrentUtc.ToUnixTimeMilliseconds()
                };
                sessionId = debugSession;
                error = null;
                if (photoScreen)
                {
                    missionDebugPhotoSession = debugSession;
                    ShowMissionPhoto();
                    return;
                }
                var debugEntry = ActiveSession();
                if (FocusMissionCatalog.IsGuided(debugEntry))
                {
                    BindGuidedFocus(debugEntry);
                    guidedResumeClock = false;
                }
                ShowFocusPractice();
                ObserveOptionalRecommendation(true);
            }
            catch (Exception exception)
            {
                candidate?.Dispose();
                RestoreMissionDebug();
                ShowMissionDebugPicker();
                error = exception.Message;
                if (notice != null)
                {
                    notice.text = "테스트를 준비하지 못했어요. 코드를 다시 선택해 주세요.";
                    notice.gameObject.SetActive(true);
                    notice.transform.SetAsLastSibling();
                }
            }
        }

        public void RestoreMissionDebug(bool refreshGarden = true)
        {
            if (!IsMissionDebugActive) return;
            if (!demoPreservesWalkSensor) StopPracticeWalkSensor();
            var sandbox = Service;
            try
            {
                // Only the optional capture taken in this explicitly selected demo may be removed.
                // Other private photos belong to the real garden; never prune by the sandbox's state.
                if (missionDebugPhotoSession != null)
                {
                    var photoSession = sandbox.GetActivitySession(missionDebugPhotoSession);
                    Photos.Delete(photoSession?.PendingPhotoId);
                    Photos.Delete(photoSession?.Photo?.Id);
                    missionDebugPhotoSession = null;
                }
                ClearMissionDebugPresentation();
            }
            finally
            {
                // Restore ownership before disposing the sandbox, including when a
                // caller is closing or destroying the presenter rather than navigating.
                Service = missionDebugOriginalService;
                preview = missionDebugOriginalPreview;
                mode = missionDebugOriginalMode;
                PreviewHealth = missionDebugOriginalHealth;
                sessionId = missionDebugOriginalSession;
                error = missionDebugOriginalError;
                missionDebugOriginalService = null;
                demoPreservesWalkSensor = false;
                activeDemoMissionOrder = null;
                demoMissionIndex = 0;
                missionDebugUsesLiveWalking = false;
                missionDebugOriginalHealth = null;
                missionDebugOriginalMode = missionDebugOriginalSession = missionDebugOriginalError = null;
                screen = "home";
                sandbox?.Dispose();
            }
            if (refreshGarden && this != null && opened && gameObject.activeInHierarchy) UpdateGarden();
        }

        GardenStateService missionDebugOriginalService;
        bool missionDebugOriginalPreview;
        bool missionDebugUsesLiveWalking;
        string missionDebugPhotoSession;
        string missionDebugOriginalMode, missionDebugOriginalSession, missionDebugOriginalError;
        AndroidPlatformSnapshot missionDebugOriginalHealth;

        bool MissionDebugPickerIsCurrent(RectTransform page) => page != null && page.gameObject.activeInHierarchy
            && view == page.gameObject && screen == "mission-debug-picker";

        void BuildMissionDebugGrid(RectTransform page, Transform parent, string prefix, int count, float top)
        {
            for (int index = 0; index < count; index++)
            {
                string code = prefix + (index + 1).ToString("00");
                FigmaMissionUi.Button(parent, code, 24 + index % 4 * 87, top + index / 4 * 54, 81, 48,
                    () => { if (MissionDebugPickerIsCurrent(page)) StartMissionDebug(code); }, Color.white,
                    prefix == "P" ? FigmaMissionUi.Green : FigmaMissionUi.Brown, 16).name = "Focus.Debug." + code;
            }
        }

        void ClearMissionDebugPresentation()
        {
            // A native read belongs to the old presenter service. Cancel by its
            // immutable request ID before swapping or disposing that owner.
            if (runningStepQuery != null) AndroidPlatformBridge.CancelStepsRange(runningStepQuery.Id);
            ResetDailyEmotionUiDraft();
            // The active draft was saved before entry. Disable the old clock before
            // destroying its view so a deferred callback cannot save to another service.
            if (focusPracticeClock != null) focusPracticeClock.enabled = false;
            if (activityFrame != null)
                foreach (var source in activityFrame.GetComponentsInChildren<AudioSource>(true)) source.Stop();
            ClearRecordHeartRefresh();
            ClearIntegratedPurchasePreview();
            ClearPageView();
            view = null;
            notice = null;
            ClearPracticeDraft();
            focusAdjustmentCancel = null; focusPlanPersist = null;
            planDrafts.Clear();
            pageHistory.Clear();
            restoringPage = false;
            recordsPage = 0;
            coursePageInitialized = false;
            focusPracticeClock = null;
            focusDrawing = null;
            focusInteractionSession = null;
            focusInteractionStep = -1;
            focusDraftSession = null;
            focusDraftStep = -1;
            focusAnswer = focusMood = focusNote = "";
            focusDirty = focusAllEmotions = false;
            focusAnswerInput = focusNoteInput = null;
            focusNextAction = 0;
            guidedDraftSession = null;
            guidedChoice = guidedReflection = "";
            guidedElapsed = 0;
            guidedResumeClock = false; guidedSlide = guidedHelpReturn = GuidedSlide.Overview;
            guidedHelpIndex = 0; guidedViewRevision++;
            ResetBasicFocusSlides();
            ResetM01LightGuide();
            mood = draftNote = null;
            note = null;
            presentingPracticeGrowthSession = null;
            stepQueries.Clear();
            runningStepQuery = null;
            focusWalkingReads.Clear();
            forceClosedStepSync = preferNewestClosedStepPeriod = false;
            nextStepSync = nextStepPoll = nextClosedStepSync = nextWalkingBaselinePoll = 0;
            walkingBaselineRefresh.Request("MOCK", null, DateTimeOffset.UtcNow, TimeZoneInfo.Utc, 0, null);
            walkingBaselineSnapshot = null;
            walkingIntroSession = null;
            walkingIntroGoal = walkingIntroExplanation = null;
            walkingIntroStart = null;
            nextCycleCheck = Time.unscaledTime + 30;
        }

        static GardenStateService CreateMissionDebugService(FocusMissionDefinition target, out string targetSession, bool liveWalking = false)
        {
            var clock = new MissionDebugClock(liveWalking);
            var service = new GardenStateService(new MissionDebugMemoryStore(), clock, new DemoBalanceConfig());
            try
            {
                RequireMissionDebug(service.Open(), service);
                RequireMissionDebug(service.RefreshCycle(Array.Empty<string>()), service);
                int targetOrder = 0;
                if (target.Role == FocusMissionCatalog.BasicRole)
                {
                    targetOrder = int.Parse(target.Code.Substring(1), System.Globalization.CultureInfo.InvariantCulture);
                    RequireMissionDebug(service.SelectMbctProgram("8w"), service);
                    // The first 28 occurrences in the existing 8-week course are P01-P28.
                    if (targetOrder < 1 || targetOrder > 28 || FocusMissionPolicy.MissionAt(targetOrder, "8w")?.Id != target.Id)
                        throw new InvalidOperationException("Unsupported synthetic course occurrence.");
                    for (int order = 1; order < targetOrder; order++)
                    {
                        AdvanceMissionDebugToAvailableDay(service, clock);
                        EnsureMissionDebugGrowingPlant(service);
                        var previous = FocusMissionPolicy.MissionAt(order, "8w");
                        string id = "mission-debug-prior-" + order;
                        RequireMissionDebug(service.BeginFocusSession(id, previous.Id, order, false, "8w"), service);
                        RequireMissionDebug(service.StartSession(id), service);
                        CompleteMissionDebugPredecessor(service, id);
                        clock.AdvanceDay();
                        RequireMissionDebug(service.RefreshCycle(Array.Empty<string>()), service);
                    }
                    AdvanceMissionDebugToAvailableDay(service, clock);
                }
                if (liveWalking)
                {
                    // Historical setup remains in memory and in the past. Only
                    // the target uses the actual local day and an advancing clock.
                    clock.StartLiveTarget();
                    RequireMissionDebug(service.RefreshCycle(Array.Empty<string>()), service);
                }
                EnsureMissionDebugGrowingPlant(service);
                targetSession = "mission-debug-" + target.Code + "-" + Guid.NewGuid().ToString("N");
                if(Application.isPlaying)service.CaptureMeasurementContext=()=>TelemetryMeasurementContext.Capture(true);
                RequireMissionDebug(service.BeginFocusSession(targetSession, target.Id, targetOrder, false,
                    target.Role == FocusMissionCatalog.BasicRole ? "8w" : null), service);
                string createdSessionId = targetSession;
                if (target.Code == "M15")
                    RequireMissionDebug(service.StartWalkingSession(targetSession,
                        WalkingPersonalization.Evaluate(null, service.CurrentUtc, service.CurrentTimeZone)), service);
                else if (!FocusMissionCatalog.IsGuided(service.Snapshot.Sessions.First(item => item.SessionId == createdSessionId))
                    && !UsesBasicFocusSlides(service.Snapshot.Sessions.First(item => item.SessionId == createdSessionId)))
                    RequireMissionDebug(service.StartSession(targetSession), service);
                return service;
            }
            catch { service.Dispose(); throw; }
        }

        static void CompleteMissionDebugPredecessor(GardenStateService service, string id)
        {
            ConfirmMissionDebugSteps(service, id);
            RequireMissionDebug(service.CompleteFocusSession(id), service);
        }

        static void ConfirmMissionDebugSteps(GardenStateService service, string id)
        {
            var session = service.Snapshot.Sessions.First(item => item.SessionId == id);
            var definition = FocusMissionCatalog.FindForSession(session);
            while (session.InstructionStep < definition.Steps.Length)
            {
                var step = definition.Steps[session.InstructionStep];
                string answer = step.Options.FirstOrDefault() ?? "";
                RequireMissionDebug(service.ConfirmFocusStep(id, session.InstructionStep, answer), service);
                session = service.Snapshot.Sessions.First(item => item.SessionId == id);
            }
        }

        static void AdvanceMissionDebugToAvailableDay(GardenStateService service, MissionDebugClock clock)
        {
            // Respect the real daily and weekly limits; the clock is synthetic,
            // so no product quota or stored user date needs a developer bypass.
            for (int skipped = 0; FocusMissionPolicy.Availability(service.Snapshot, "8w") != null; skipped++)
            {
                if (skipped >= 7) throw new InvalidOperationException("Synthetic course did not become available.");
                clock.AdvanceDay();
                RequireMissionDebug(service.RefreshCycle(Array.Empty<string>()), service);
            }
        }

        static void EnsureMissionDebugGrowingPlant(GardenStateService service)
        {
            var state = service.Snapshot;
            if (GardenPlantVisuals.HasCurrentPlant(state) && !GardenPlantVisuals.IsCompleted(state)) return;
            string plant = state.PlantAppearance.Recipe.InstanceId;
            if (GardenPlantVisuals.HasCurrentPlant(state))
                RequireMissionDebug(service.SavePlantPhoto("mission-debug-photo-" + plant, plant), service);
            RequireMissionDebug(service.StartNewPlant("mission-debug-plant-" + plant, plant), service);
        }

        static void RequireMissionDebug(bool succeeded, GardenStateService service)
        {
            if (!succeeded) throw new InvalidOperationException(service.LastError ?? "Synthetic mission setup failed.");
        }

        sealed class MissionDebugClock : IClock
        {
            readonly bool liveWalking;
            DateTimeOffset setupTime;
            bool liveTarget;
            public MissionDebugClock(bool liveWalking = false)
            {
                this.liveWalking = liveWalking;
                // At most 28 predecessors with a seven-day availability wait.
                // Leave enough history that setup never advances beyond today.
                setupTime = liveWalking ? DateTimeOffset.UtcNow.AddDays(-240)
                    : new DateTimeOffset(2031, 1, 6, 12, 0, 0, TimeSpan.Zero);
            }
            public DateTimeOffset UtcNow => liveTarget ? DateTimeOffset.UtcNow : setupTime;
            public TimeZoneInfo TimeZone => liveWalking ? TimeZoneInfo.Local : TimeZoneInfo.Utc;
            public void AdvanceDay() => setupTime = setupTime.AddDays(1);
            public void StartLiveTarget() => liveTarget = liveWalking;
        }

        sealed class MissionDebugMemoryStore : IStateStore, IDisposable
        {
            GardenState saved;
            public GardenState Load() => saved == null ? null : StateCodec.Clone(saved);
            public void Save(GardenState candidate) => saved = StateCodec.Clone(candidate);
            public void Dispose() => saved = null;
        }
    }
}
