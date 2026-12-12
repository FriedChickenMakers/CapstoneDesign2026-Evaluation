using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using CapstoneDesign.Runtime.LocalState;
using CapstoneDesign.Prototype;

namespace CapstoneDesign.Runtime
{
    // Keeps the original serialized component identity while replacing split PlayerPrefs writes.
    [DefaultExecutionOrder(-100)]
    public sealed partial class WeekOneQuestDemo : MonoBehaviour
    {
        const string ClosedStepQueryCursorKey = "capstone.garden.m15.closed_step_query_cursor";
        public Button[] questButtons = Array.Empty<Button>();
        public Text[] questLabels = Array.Empty<Text>();
        public Text summary;
        public Transform rewardPlant;
        public GardenStateService Service { get; private set; }
        public bool HasOpenState => opened;
        public AndroidPlatformSnapshot PreviewHealth;
        public DemoBalanceConfig Balance = new DemoBalanceConfig();
        GameObject view, pageViewport, gardenObjects, ghost;
        string gardenSignature;
        public double LastCourseBuildMs {get;private set;}
        public double LastFreeBuildMs {get;private set;}
        Text islandStatus, notice, stateSummary;
        Vector3 basePlantScale;
        string draftNote;
        string sessionId, mood, pendingEnvironment, pendingPurchase, error, screen = "home";
        InputField note;
        bool opened, preview;
        bool integratedPurchasePreview, coursePageInitialized;
        internal bool HasIntegratedGardenPreview => integratedPurchasePreview;
        float nextCycleCheck;
        string cycleRefreshError;
        int freeIndex, coursePage, recordsPage;
        string mode;
        string lastClosedStepQueryPeriodId;
        sealed class StepQuery
        {
            public string Id, PeriodId, SessionId;
            public GardenStateService Owner;
            public long StartMs, EndMs;
            public bool IsClosedPeriod, Aggregate;
            public float StartedAt;
        }
        readonly Queue<StepQuery> stepQueries = new Queue<StepQuery>();
        StepQuery runningStepQuery;
        float nextStepSync;
        float nextStepPoll;
        float nextClosedStepSync;
        bool forceClosedStepSync, preferNewestClosedStepPeriod;
        bool stepSyncPaused;
        string stepQueryStatus = "아직 걸음 구간을 조회하지 않았어요";

        void Awake() { Initialize(null, false); }
        public void Initialize(GardenStateService injected, bool isPreview)
        {
            if (Service != null) return;
            preview = isPreview;
            mode = preview ? "MOCK" : AndroidPlatformBridge.InputMode.ToString().ToUpperInvariant();
            lastClosedStepQueryPeriodId=PlayerPrefs.GetString(ClosedStepQueryCursorKey,string.Empty);
            basePlantScale = rewardPlant == null ? Vector3.one : rewardPlant.localScale;
            GardenUi.ResolveFont();
            transform.root.GetComponent<MockupNavigation>()?.PreparePresentation();
            var panelImage=GetComponent<Image>();if(panelImage!=null)panelImage.color=Color.clear;
            var light=GameObject.Find("MoonLight")?.GetComponent<Light>();if(light!=null)light.intensity=1.1f;
            RenderSettings.ambientLight=new Color(.27f,.32f,.40f);
            var camera=GameObject.Find("MockupCamera")?.GetComponent<Camera>();if(camera!=null)camera.transform.position=new Vector3(0,4.5f,-14.5f);
            foreach (var text in transform.root.GetComponentsInChildren<Text>(true)) GardenTypography.ApplyBody(text);
            for (int i=transform.childCount-1;i>=0;i--) transform.GetChild(i).gameObject.SetActive(false);
            try
            {
                persistentStateFile = injected == null ? GardenStatePaths.StateFile(
                    Application.persistentDataPath,mode,Application.isEditor,EditorSaveOverride) : null;
                Service = injected ?? new GardenStateService(new FileStateStore(persistentStateFile), new SystemClock(), Balance,
                    GardenStatePaths.ShouldMigrateLegacy(Application.isEditor,mode) ? ReadLegacy() : new LegacySnapshot());
                if(Application.isPlaying)Service.CaptureMeasurementContext=()=>TelemetryMeasurementContext.Capture(IsMissionDebugActive);
                opened=Service.Open();
                if (!opened) error=Service.LastError;
                else if (!Service.HasPendingFullReset) { RefreshCycle(); sessionId=Service.Snapshot.Sessions.LastOrDefault(s=>s.Status==ParticipationState.InProgress || s.Status==ParticipationState.Paused || s.Status==ParticipationState.Selected)?.SessionId; }
            }
            catch (Exception ex) { error=ex.Message; }
            SetupIsland();
            if(HasPendingFullReset) { if(!TryContinueFullReset()) ShowFullResetRecovery(); }
            else ShowHome();
            if(opened && !HasPendingFullReset){ReconcileMissionReminder();Photos.Prune(Service.Snapshot);}
        }
        static string EditorSaveOverride
        {
            get
            {
#if UNITY_EDITOR
                var smoke=Environment.GetEnvironmentVariable("CAPSTONE_SMOKE_SAVE_ROOT");
                if(!string.IsNullOrEmpty(smoke))return smoke;
#endif
                return null;
            }
        }
        static LegacySnapshot ReadLegacy()
        {
            var legacy=new LegacySnapshot { Nutrient=PlayerPrefs.GetInt("capstone.garden.nutrient",0), GardenXp=PlayerPrefs.GetInt("capstone.garden.xp",0), Growth=PlayerPrefs.GetFloat("capstone.garden.growth",0), LastUnlock=PlayerPrefs.GetString("capstone.garden.last_unlock","") };
            legacy.HasExistingState=new[]{"capstone.garden.nutrient","capstone.garden.xp","capstone.garden.growth","capstone.garden.last_unlock","capstone.garden.unlock.Week 1 seed"}.Any(PlayerPrefs.HasKey);
            foreach(var q in WeekOneQuestLibrary.Create())
            {
                string key=FirstIncompleteQuestRecommendation.CompletionKey(q.id);
                legacy.HasExistingState|=PlayerPrefs.HasKey(key);
                if(PlayerPrefs.GetInt(key,0)!=0)legacy.CompletedMissionIds.Add("free-mission:legacy-"+q.id);
            }
            if(PlayerPrefs.GetInt("capstone.garden.unlock.Week 1 seed",0)!=0) legacy.UnlockIds.Add("Week 1 seed");
            if(!string.IsNullOrEmpty(legacy.LastUnlock) && !legacy.UnlockIds.Contains(legacy.LastUnlock)) legacy.UnlockIds.Add(legacy.LastUnlock);
            return legacy;
        }
        void Update()
        {
            if(HasPendingFullReset)
            {
                PollFullResetRecovery();
                return;
            }
            if (IsMissionDebugActive && missionDebugPhotoSession!=null) { TickMissionPhoto(); return; }
            ObserveOptionalRecommendation();
            if (IsMissionDebugActive) return;
            RefreshStudyRecommendationPage();
            TickRecordHeartRefresh();
            TickWalkingPersonalization();
            TickMissionNotifications();
            TickMissionPhoto();
            if(opened && Time.unscaledTime >= nextCycleCheck) { nextCycleCheck=Time.unscaledTime+30; RefreshCycle(); }
        }
        void OnApplicationFocus(bool focus) { if(!opened || HasPendingFullReset)return; if(focus) OnAppReturned(); else SaveActivePracticeDraft(); }
        void OnApplicationPause(bool paused)
        {
            SetStepSyncPaused(paused);
            if (paused && opened && !HasPendingFullReset) SaveActivePracticeDraft();
        }
        internal void SetStepSyncPaused(bool paused)
        {
            bool wasPaused = stepSyncPaused;
            stepSyncPaused = paused;
            if (!paused && wasPaused && opened && !HasPendingFullReset && (!IsMissionDebugActive || UsesLiveWalkingInput))
                RequestStepSyncSoon(!IsMissionDebugActive);
        }
        void OnDestroy()
        {
            StopPracticeWalkSensor();
            // Close service-backed previews before disposing their source. A
            // child modal can otherwise receive OnDisable after this owner.
            CloseSeedShop(false); CloseShopDetail(false); ClosePlantMemoPopup(); RestoreMissionDebug(false);
            opened = false;
            Service?.Dispose();
            if(gardenObjects!=null) { if(Application.isPlaying) Destroy(gardenObjects); else DestroyImmediate(gardenObjects); }
        }
        public bool RefreshCycle()
        {
            using var timing = UiPerformanceProbe.Measure("Activities.RefreshCycle");
            if(!opened || HasPendingFullReset) return false;
            // Persist any earned background receipt before moving an unfinished daily window.
            if (!preview && mode == "LIVE" && !IsMissionDebugActive && !ConsumeWalkingAchievement()) return false;
            var state=Service.Snapshot;
            var candidates=EligibleCycleAnimals(state);
            if(!Service.RefreshCycle(candidates, out bool walkingDayChanged))
            {
                error=Service.LastError;
                cycleRefreshError=error;
                if(notice!=null){notice.gameObject.SetActive(true);notice.text="일일 상태 저장 실패 · 기존 진행을 보존했어요\n"+error;}
                return false;
            }
            if (cycleRefreshError != null)
            {
                if (error == cycleRefreshError)
                {
                    error = null;
                    if (notice != null) notice.gameObject.SetActive(false);
                }
                cycleRefreshError = null;
            }
            if (walkingDayChanged)
            {
                if (runningStepQuery != null)
                {
                    AndroidPlatformBridge.CancelStepsRange(runningStepQuery.Id);
                    runningStepQuery = null;
                }
                RequestStepSyncSoon();
                ScheduleMissionReminder();
                RefreshWalkingSession();
            }
            if(state.LastCycleId!=Service.Snapshot.LastCycleId)
            {
                UpdateGarden();
                if(isActiveAndEnabled)
                {
                    if(screen=="home")ShowHome();
                    else if(screen=="focus-recommendation")ShowFocusRecommendation();
                    else RefreshDailyEmotionUiDate();
                }
            }
            return true;
        }
        static System.Collections.Generic.IEnumerable<string> EligibleCycleAnimals(GardenState state) => state.Environments
            .SelectMany(e=>MindfulnessContent.FindGardenContent(e.EnvironmentId)?.candidateAnimalIds ?? Array.Empty<string>()).Where(id=>id=="animal:A07").Distinct();
        bool Apply(bool success)
        {
            error=success ? null : Service.LastError;
            if(!success)GardenSfxPlayer.Play(GardenSfxCue.Error);
            if(success) { UpdateGarden(); ObserveOptionalRecommendation(force:true); }
            else if(notice!=null){notice.gameObject.SetActive(true);notice.text="저장하지 못했어요. 입력을 유지했으니 다시 시도해 주세요.";}
            return success;
        }
        Transform Page(string title,GardenState state=null)
        {
            using var timing = UiPerformanceProbe.Measure("Activities.Page");
            ClearRecordHeartRefresh();
            ClearIntegratedPurchasePreview();
            var background=GetComponent<Image>();if(background!=null)background.color=GardenUi.Background;
            ClearPageView();
            var content=GardenUi.ScrollPage(transform,"Local garden flow",GardenUi.HasSharedHeader(transform)?.105f:0,1,
                screen=="course"?1840:screen=="home"?1200:1600);
            pageViewport=content.parent.gameObject;view=content.gameObject;
            view.AddComponent<Image>().color=GardenUi.Background;
            GardenThemeSurface.Apply(view,GardenThemeSurface.Style.Backdrop);
            if(!GardenUi.HasSharedHeader(transform))
            {
                var brand=GardenUi.Label(content,"마음 정원",48f/720f,.962f,624f/720f,.03f,30);
                GardenTypography.SetWeight(brand,true);brand.color=GardenUi.Green;PlacePageHeader(brand,24,54);
            }
            var titleBoard=GardenUi.Box(content,"Page title board",32f/720f,0,656f/720f,0);
            GardenThemeSurface.Apply(titleBoard,GardenThemeSurface.Style.Header);
            var heading=GardenUi.Label(content,title,48f/720f,.87f,624f/720f,.09f,GardenUi.TitleSize);GardenTypography.SetWeight(heading,true);
            heading.color=GardenThemeSurface.WoodInk;
            bool longTitle=heading.preferredWidth>624;
            PlacePageHeader(heading,118,longTitle?138:78);
            GardenUi.FromTop(titleBoard.transform,108,longTitle?158:98);
            if(longTitle)((RectTransform)content).sizeDelta+=new Vector2(0,240);
            var s=opened ? state??Service.Snapshot : null;
            stateSummary=GardenUi.Label(content,(mode=="LIVE"?"":"["+mode+"]  ")+ (s==null ? "저장 상태를 확인해 주세요" : CourseProgressLabel(s)),48f/720f,.81f,624f/720f,.05f,GardenUi.BodySize);
            stateSummary.color=GardenUi.Muted;
            PlacePageHeader(stateSummary,longTitle?266:206,60);
            if(screen!="placement" && screen!="growth" && (s==null || s.MbctProgramChosen))
            {
                var progress=GardenUi.Box(content,"Course progress",48f/720f,0,624f/720f,0);
                GardenUi.FromTop(progress.transform,longTitle?342:282,12);
                GardenUi.Progress(progress.transform,s==null?0:DisplayedCourseProgress(s)/(float)DisplayedCourseTotal(s),0,0,1,1);
            }
            notice=GardenUi.Label(content,string.IsNullOrEmpty(error)?"":"저장하지 못했어요. 잠시 후 다시 시도해 주세요.",48f/720f,.01f,624f/720f,.05f,GardenUi.CaptionSize);
            if(screen=="home")GardenUi.FromTop(notice.transform,1100,80);
            notice.color=GardenUi.Warning;
            return content;
        }
        static void PlacePageHeader(Text label,float top,float height)
        {
            var rect=label.rectTransform;
            rect.anchorMin=new Vector2(48f/720f,1);rect.anchorMax=new Vector2(672f/720f,1);
            rect.offsetMin=new Vector2(0,-top-height);rect.offsetMax=new Vector2(0,-top);
        }
        void ShowLegacyHome()
        {
            using var timing = UiPerformanceProbe.Measure("Activities.ShowLegacyHome");
            if(opened && !SaveActivePracticeDraft())return;ClearPracticeDraft();
            RequestWalkingBaselineRefresh();
            EnterPage("home",ShowLegacyHome);var s=opened?Service.Snapshot:null;var p=Page("오늘의 활동",s);
            if(!opened) { GardenUi.Label(p,"저장본을 보존했습니다. 새 계정으로 초기화하지 않습니다.\n앱을 닫고 저장 공간과 복구 안내를 확인해 주세요.",48f/720f,.48f,624f/720f,.25f); return; }
            var active=s.Sessions.LastOrDefault(a=>a.Status==ParticipationState.Selected || a.Status==ParticipationState.InProgress || a.Status==ParticipationState.Paused);
            sessionId=active?.SessionId;
            if(!s.MbctProgramChosen && active==null) { ShowLegacyProgramSelection();return; }
            string program=MbctPolicy.ActiveProgram(s);
            var mission=active!=null?MindfulnessContent.FindMission(active.MissionId):MbctContent.ForProgram(program).FirstOrDefault(m=>m.recommendedOrder==MbctPolicy.NextOrder(s));
            string context=active!=null?(active.Status==ParticipationState.Selected?"선택한 활동":active.Status==ParticipationState.Paused?"잠시 쉬는 활동":"진행 중인 활동"):
                mission==null?"차곡차곡 쌓인 나의 실천":"이번 추천 · "+mission.week+"주차";
            var recommendationCard=GardenUi.Card(p,"Recommended activity",48f/720f,0,624f/720f,0,GardenUi.Pale);
            GardenThemeSurface.Apply(recommendationCard,GardenThemeSurface.Style.Selected);
            GardenUi.FromTop(recommendationCard.transform,314,184);
            var week=GardenUi.Label(p,context,.10f,0,.80f,0,GardenUi.CaptionSize);
            week.color=GardenUi.Muted;GardenUi.FromTop(week.transform,338,40);
            var recommendation=GardenUi.Label(p,mission?.title ?? (active!=null?"진행하던 활동":MbctPolicy.ProgramWeeks(program)+"주 활동을 마쳤어요"),.10f,0,.80f,0,GardenUi.HeadingSize);
            GardenUi.FromTop(recommendation.transform,384,104);
            GardenTypography.SetWeight(recommendation,true);
            if(active!=null) GardenUi.FromTop(GardenUi.Button(p,active.Status==ParticipationState.Selected?"선택한 활동 안내":"진행하던 활동으로",48f/720f,0,624f/720f,0,ShowSession,true).transform,522,88);
            else if(mission!=null && MbctPolicy.Availability(s)==null) GardenUi.FromTop(GardenUi.Button(p,"추천 활동 안내",48f/720f,0,624f/720f,0,()=>SelectMission(mission),true).transform,522,88);
            if(string.IsNullOrEmpty(sessionId) && MbctPolicy.Availability(s)!=null) GardenUi.FromTop(GardenUi.Label(p,MbctPolicy.Availability(s),48f/720f,0,624f/720f,0,26).transform,522,104);
            var destinations=ActivityList(p,"Activity destinations");
            var destinationsRect=(RectTransform)destinations;
            destinationsRect.anchorMin=new Vector2(48f/720f,1);destinationsRect.anchorMax=new Vector2(672f/720f,1);
            destinationsRect.pivot=new Vector2(.5f,1);
            GardenUi.FromTop(destinations,650,0);
            destinations.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            ActivityListItem(destinations,MbctPolicy.ProgramWeeks(program)+"주 코스 둘러보기",null,ShowLegacyCourse,PrototypeUiIcon.Symbol.Journal);
            ActivityListItem(destinations,"배운 활동 다시 하기",null,ShowLegacyFree,PrototypeUiIcon.Symbol.Leaf);
            ActivityListItem(destinations,"정원 상점",null,ShowShop,PrototypeUiIcon.Symbol.Leaf);
            ActivityListItem(destinations,"참여 기록과 나의 계획",null,ShowGardenJournal,PrototypeUiIcon.Symbol.Journal);
            var study=displayedRecommendationStudy=ActiveGameplayStudy;
            AddOptionalRecommendation(destinations,s,study);
        }
        void ShowLegacyCourse()
        {
            using var timing = UiPerformanceProbe.Measure("Activities.ShowLegacyCourse");
            var timer=System.Diagnostics.Stopwatch.StartNew();long reads=Service.SnapshotReads;
            var state=Service.Snapshot;string availability=MbctPolicy.Availability(state);
            string program=MbctPolicy.ActiveProgram(state);int weeks=MbctPolicy.ProgramWeeks(program),nextOrder=MbctPolicy.NextOrder(state);
            var course=MbctContent.ForProgram(program);
            if(!coursePageInitialized)
            {
                coursePage=Mathf.Clamp((nextOrder-1)/MbctPolicy.PracticesPerWeek,0,weeks-1);
                coursePageInitialized=true;
            }
            coursePage=Mathf.Clamp(coursePage,0,weeks-1);
            EnterPage("course",ShowLegacyCourse);var p=FocusPage(weeks+"주 마음챙김 활동",(coursePage+1)+"주 · "+MbctContent.TitlesForProgram(program)[coursePage]);
            GardenUi.FlowLabel(p,"새 활동은 순서대로 열려요. 완료한 활동은 다시 할 수 있어요.",GardenUi.BodySize,GardenUi.Muted);
            var activities=ActivityList(p,"Week activities");
            for(int i=0;i<6;i++)
            {
                var m=course[coursePage*6+i];bool learned=m.recommendedOrder<nextOrder;
                bool current=m.recommendedOrder==nextOrder;
                string detail=current?(availability==null?"이번 추천 활동":"다음 참여에서 이어가기"):null;
                var b=ActivityListItem(activities,(i+1)+"일차  "+m.title,detail,()=>SelectMission(m),
                    learned?PrototypeUiIcon.Symbol.Check:current?PrototypeUiIcon.Symbol.Arrow:PrototypeUiIcon.Symbol.Lock,current);
                b.interactable=learned || (current && availability==null);
                if(!b.interactable){foreach(var label in b.GetComponentsInChildren<Text>())label.color=GardenUi.Muted;foreach(var icon in b.GetComponentsInChildren<PrototypeUiIcon>())icon.color=GardenUi.Muted;}
            }
            DockPair("이전 주",()=>{coursePage--;ShowLegacyCourse();},"다음 주",()=>{coursePage++;ShowLegacyCourse();});
            var buttons=activityActions.GetComponentsInChildren<Button>();
            buttons.First(b=>b.name=="이전 주").interactable=coursePage>0;
            buttons.First(b=>b.name=="다음 주").interactable=coursePage<weeks-1;
            DockAction("다른 기간 살펴보기",ShowLegacyProgramSelection);
            DockAction("돌아가기",ShowLegacyHome);
            LastCourseBuildMs=timer.Elapsed.TotalMilliseconds;TraceScreen("course",LastCourseBuildMs,Service.SnapshotReads-reads);
        }
        void ShowLegacyFree()
        {
            using var timing = UiPerformanceProbe.Measure("Activities.ShowFree");
            var timer=System.Diagnostics.Stopwatch.StartNew();long reads=Service.SnapshotReads;
            var state=Service.Snapshot;EnterPage("free",ShowLegacyFree);var p=FocusPage("배운 활동 다시 하기","내 속도로 복습");
            var learnedIds=new System.Collections.Generic.HashSet<string>(MbctPolicy.AllCompletedIds(state));
            var learned=MbctContent.AllCourses.Where(m=>learnedIds.Contains(m.id)).ToArray();
            if(learned.Length==0)Guidance(p,"추천 활동을 해본 뒤 다시 연습할 수 있어요.");
            else
            {
                freeIndex=Math.Min(freeIndex,learned.Length-1);var m=learned[freeIndex];
                GardenUi.FlowLabel(p,(freeIndex+1)+" / "+learned.Length+" · 배운 활동",GardenUi.CaptionSize,GardenUi.Muted);
                GardenTypography.SetWeight(GardenUi.FlowLabel(p,m.title,GardenUi.HeadingSize),true);
                Guidance(p,m.purpose);
                GardenUi.FlowLabel(p,"복습에는 추가 보상이 없어요.",GardenUi.CaptionSize,GardenUi.Muted);
                var another=GardenUi.Button(p,"다른 활동",0,0,1,0,()=>{freeIndex=(freeIndex+1)%learned.Length;ShowLegacyFree();});
                another.gameObject.AddComponent<GardenFlowButton>();
                DockAction("이 활동 안내",()=>SelectMission(m),true);
            }
            var walking=GardenUi.MenuButton(p,"걸음 기록과 걷기",null,0,0,1,0,()=>SelectMission(MindfulnessContent.FindMission("free-mission:M15")),PrototypeUiIcon.Symbol.Leaf);
            walking.gameObject.AddComponent<LayoutElement>().preferredHeight=96;
            var preference=GardenUi.MenuButton(p,"추가 활동 추천 설정",null,0,0,1,0,ShowRecommendationPreferences,PrototypeUiIcon.Symbol.Gear);
            preference.gameObject.AddComponent<LayoutElement>().preferredHeight=96;
            DockAction("돌아가기",ShowLearnedPracticeRecommendations);
            LastFreeBuildMs=timer.Elapsed.TotalMilliseconds;TraceScreen("free",LastFreeBuildMs,Service.SnapshotReads-reads);
        }
        bool UsesFocusCourseProgress => screen=="shop" || screen=="growth" || screen=="placement";
        int DisplayedCourseProgress(GardenState state) => UsesFocusCourseProgress
            ? FocusMissionPolicy.CompletedCount(state) : MbctPolicy.CompletedCount(state);
        int DisplayedCourseTotal(GardenState state) => UsesFocusCourseProgress
            ? FocusMissionPolicy.TotalPracticesFor(state.MbctProgramId) : MbctPolicy.PracticeCount(MbctPolicy.ActiveProgram(state));
        string CourseProgressLabel(GardenState state) => "코인 "+state.Coins+"  ·  "+(!state.MbctProgramChosen
            ? "아직 선택한 코스가 없어요."
            : MbctPolicy.ProgramWeeks(MbctPolicy.ActiveProgram(state))+"주 코스 "+DisplayedCourseProgress(state)+" / "+DisplayedCourseTotal(state));
        static void TraceScreen(string name,double milliseconds,long snapshots)
        {
            if(Debug.isDebugBuild)Debug.Log("MBCT_UI "+name+" buildMs="+milliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" snapshots="+snapshots);
        }
        public void SelectMission(MissionDefinition mission,RecommendationContext recommendation=null)
        {
            if(!opened){ShowHome();return;}
            if(!RefreshCycle()){ShowHome();return;}
            // One active session survives navigation and app restart. Selecting elsewhere cannot clone it.
            var active=Service.Snapshot.Sessions.LastOrDefault(s=>s.Status==ParticipationState.Selected || s.Status==ParticipationState.InProgress || s.Status==ParticipationState.Paused);
            if(active!=null) { sessionId=active.SessionId; ShowSession(); return; }
            var id=Guid.NewGuid().ToString("N");
            var study=mission.id=="free-mission:M15"?ActiveGameplayStudy:null;
            if(Apply(Service.BeginSession(id,mission.id,mission.type=="course"?mission.recommendedOrder:0,recommendation,study))) {sessionId=id; mood=null;draftNote=null;}
            ShowSession();
        }
        ActivitySession ActiveSession() => Service.Snapshot.Sessions.FirstOrDefault(s=>s.SessionId==sessionId);
        public void ShowSession()
        {
            if(FocusMissionPolicy.IsFocus(ActiveSession())){ShowFocusPractice();return;}
            using var timing = UiPerformanceProbe.Measure("Activities.ShowSession");
            // A platform refresh can arrive while the optional input is focused.
            // Save before taking the replacement view's snapshot or disabling it.
            if(opened && !SaveActivePracticeDraft())return;
            ClearPracticeDraft();
            bool enteringSession=screen!="session";
            EnterPage("session",ShowSession); var s=ActiveSession(); if(s==null){ShowHome();return;}
            if(s.Status==ParticipationState.RewardCommitted){ShowCompletion(s.SessionId);return;}
            if(!RequireMissionPlant(s.SessionId))return;
            if(s.MissionId=="free-mission:M15" && Service.GetPracticeGrowth(s.SessionId)!=null)
            { ShowReflection(); return; }
            var m=MindfulnessContent.FindMission(s.MissionId); var p=FocusPage(m?.title ?? s.MissionId,
                s.Status==ParticipationState.Selected?"활동 안내":s.Status==ParticipationState.Paused?"잠시 쉬는 중":"활동 중");
            if(m?.mbctActivity>0){ShowMbctSession(s,m,p);return;}
            bool walking=s.MissionId=="free-mission:M15";
            walkingIntroStart=null;walkingIntroGoal=null;walkingIntroExplanation=null;walkingIntroSession=null;
            if(walking && s.Status==ParticipationState.Selected && s.Study?.IsControl!=true)RequestWalkingBaselineRefresh();
            if(walking && enteringSession)RequestStepSyncSoon();
            Guidance(p,walking ? "오늘의 걸음을 확인하며 편한 속도로 걸어 보세요. 동기화가 늦어도 직접 완료할 수 있어요."
                : (m?.textOnlyInstructions ?? "편안한 만큼 참여해 주세요."));
            if(walking)
            {
                var target=s.Status==ParticipationState.Selected?EvaluateWalkingTarget(s):null;
                int goal=DebugWalkEnabled?10:target?.GoalSteps??WalkingPersonalization.TargetFor(s);
                bool today=s.Status==ParticipationState.Selected || (s.WalkingGoalSteps>0 &&
                    TimeZoneInfo.ConvertTime(WalkingPersonalization.QueryStartFor(s),Service.CurrentTimeZone).Date==TimeZoneInfo.ConvertTime(Service.CurrentUtc,Service.CurrentTimeZone).Date);
                string scope=s.WalkingGoalSteps==0 && s.Status!=ParticipationState.Selected?"시작 후":today?"오늘 총":"시작한 날";
                var goalLabel=GardenUi.FlowLabel(p,scope+" "+goal.ToString("N0")+"걸음",GardenUi.HeadingSize);GardenTypography.SetWeight(goalLabel,true);
                var explanation=GardenUi.FlowLabel(p,target==null?WalkingPersonalization.Explanation(s):WalkingPersonalization.Explanation(target,s.Study?.IsControl==true),GardenUi.BodySize,GardenUi.Muted);
                if(s.Status==ParticipationState.Selected){walkingIntroGoal=goalLabel;walkingIntroExplanation=explanation;walkingIntroSession=s.SessionId;}
                if(s.Status!=ParticipationState.Selected)
                {
                    GardenUi.FlowLabel(p,"실제 "+s.RealStepHighWater+"걸음"+(DebugWalkEnabled?" · 연습 "+s.VirtualSteps+"걸음":""));
                    GardenUi.FlowLabel(p,stepQueryStatus,GardenUi.CaptionSize,GardenUi.Muted);
                    var retry=GardenUi.Button(p,"걸음 다시 조회",0,0,1,0,()=>{RequestStepSyncSoon(true,true);TickStepSync();ShowSession();});
                    retry.gameObject.AddComponent<LayoutElement>().preferredHeight=88;
                }
            }
            else GardenUi.FlowLabel(p,(m?.suggestedDurationSeconds ?? 0)>0?"권장 "+m.suggestedDurationLabel:"시간은 편한 만큼",GardenUi.BodySize,GardenUi.Muted);
            if(s.Status==ParticipationState.Selected)
            {
                var start=DockAction("시작",()=>
                {
                    if(walking){StartSelectedWalking();return;}
                    if(Apply(Service.StartSession(sessionId)))
                    {GardenSfxPlayer.Play(GardenSfxCue.PracticeStart);RequestStepSyncSoon();ScheduleMissionReminder();}
                    ShowSession();
                },true);
                if(walking){walkingIntroStart=start;ApplyWalkingBaselinePreview(s.Study?.IsControl==true?null:ReadWalkingHealth());}
                DockAction("선택 취소",()=>CancelSelectedPractice(s));
            }
            else if(s.Status==ParticipationState.Paused)
            {
                GardenUi.FlowLabel(p,"진행은 저장됐어요. 종료하면 완료 보상 없이 참여 기록만 남아요.",GardenUi.BodySize,GardenUi.Muted);
                DockAction("이어서 하기",()=>{if(Apply(Service.ResumeSession(sessionId)) && walking)ScheduleMissionReminder();ShowSession();},true);
                DockAction("오늘은 여기까지",()=>EndPractice(s));
            }
            else
            {
                DockAction("실습 마치기",ShowReflection,true);
                DockAction("잠시 쉬기",()=>PausePractice(s));
            }
        }
        public void ShowReflection()
        {
            if (!SaveActivePracticeDraft()) return;
            var session = ActiveSession();
            if (session == null) { ShowHome(); return; }
            if (FocusMissionPolicy.IsFocus(session)) { FinishFocusMission(); return; }
            HandlePracticeCompletion(session.SessionId, () =>
            {
                if (session.MissionId == "free-mission:M15" && !preview)
                    AndroidPlatformBridge.CancelMissionRewardReminder(session.SessionId);
                sessionId = null;
                ResetCompletedNavigation();
                ShowCompletion(session.SessionId);
            });
        }
        public void Finish(string selectedMood,string selectedNote)
        {
            var finishing=ActiveSession();
            if(finishing==null){ShowHome();return;}
            string id=finishing.SessionId;
            // Retained legacy callers can still submit their existing draft.
            // Capture it across a failed save instead of falling back to older values.
            HandlePracticeCompletion(id,()=>
            {
                if(finishing.MissionId=="free-mission:M15" && !preview)AndroidPlatformBridge.CancelMissionRewardReminder(id);
                sessionId=null;
                ResetCompletedNavigation();
                ShowCompletion(id);
            },()=>Service.CompleteSession(id,selectedMood,selectedNote,EligibleCycleAnimals(Service.Snapshot)));
        }
        void ShowCompletion(string completedSessionId)
        {
            EnterPage("complete",()=>ShowCompletion(completedSessionId));var p=FocusPage("활동을 마쳤어요","오늘의 작은 참여",true);
            Guidance(p,"활동을 기록했어요.");
            GardenUi.Emblem(p,PrototypeUiIcon.Symbol.Flower,92);
            GardenUi.FlowLabel(p,"오늘의 작은 참여가 정원에 남아요.");
            var state=Service.Snapshot;
            var completed=state.Sessions.FirstOrDefault(item=>item.SessionId==completedSessionId);
            if(completed!=null && completed.RewardAmount>0)
                GardenUi.FlowLabel(p,"코인 +"+completed.RewardAmount).name="Mission.CoinReward";
            if(GardenPlantVisuals.HasCurrentPlant(state) && GardenPlantVisuals.IsCompleted(state))
            {
                GardenUi.FlowLabel(p,"식물이 완성됐어요. 완성한 모습은 사진첩에 자동으로 보관돼요.").name="PlantGrowth.CompletedNotice";
                DockAction("사진첩으로 이동",ShowPlantAlbum,true);
            }
            AddStoredGrowthGuide(p, state);
            DockAction("정원으로",GoGarden,true);
            DockAction("정원 상점",ShowShop);
        }
        public void PreviewEnvironment(string id) => ShowShopProductDetail(id);
        public void PreviewGrowth()
        {
            if(!opened){ShowHome();return;}
            RenderGrowthPreview();
        }
        void RenderGrowthPreview()
        {
            ClearGhost();
            EnterPage("growth",RenderGrowthPreview);
            var current=Service.Snapshot;
            RefreshNewPlantAttempt(current);
            if(!GardenPlantVisuals.HasCurrentPlant(current))
            {
                RenderEmptyPlanter(current);
                return;
            }
            if(GardenPlantVisuals.IsCompleted(current))
            {
                RenderPlantCompletion(current);
                return;
            }
            var p=FocusPage("식물 키우기","지금 정원의 식물");
            GardenUi.FlowLabel(p,"미션을 완료하면 식물이 자라요.").name="PlantGrowth.MissionGuidance";
            ShowIntegratedPurchasePreview(current);
            DockAction("미션으로 이동",ShowHome,true);
            DockAction("정원으로",GoGarden);
        }
        void RenderPlantCompletion(GardenState current)
        {
            // There is no pending growth purchase to retry after completion.
            error=null;
            var p=FocusPage("완성한 식물", "지금 정원의 식물",true);
            var completedNotice=GardenUi.FlowLabel(p,"완성한 식물이에요.\n사진첩에 지금 모습을 간직했어요.");
            completedNotice.name="PlantGrowth.CompletedNotice";
            ShowIntegratedPurchasePreview(current);
            GardenUi.FlowLabel(p,"정원에서 다음 씨앗을 심을 수 있어요.\n함께한 식물과 기록은 사진첩에 남아요.",GardenUi.CaptionSize,GardenUi.Muted);
            AddStoredGrowthGuide(p, current);
            DockAction("사진첩으로 이동",ShowPlantAlbum,true);
            DockAction("정원으로",GoGarden);
        }
        void RenderEmptyPlanter(GardenState current)
        {
            if(!IsNewPlantFailure(current))error=null;
            var p=FocusPage("새 식물을 기다려요","지금 정원의 빈 화분");
            var emptyFrame=activityFrame;
            GardenUi.FlowLabel(p,"함께한 식물은 자연으로 돌아갔어요.\n간직한 모습은 사진첩에서 다시 만날 수 있어요.");
            AddStoredGrowthGuide(p, current);
            ShowIntegratedPurchasePreview(current);
            string archivedSource=current.PlantAppearance?.Recipe?.InstanceId;
            DockAction("새 식물 키우기",()=>{if(IsPlantPageCurrent(emptyFrame,"growth"))StartNewGardenPlant(archivedSource);},true);
            DockAction("사진첩으로 이동",ShowPlantAlbum);
            DockAction("정원으로",GoGarden);
        }
        void SetPurchaseAvailability(Transform parent,Button confirm,string unavailable)
        {
            confirm.interactable=unavailable==null;
            if(unavailable!=null)confirm.GetComponentInChildren<Text>().color=GardenThemeSurface.Foreground(confirm.transform,GardenUi.Muted);
            var explanation=GardenUi.Label(parent,unavailable??"확정할 때만 코인이 차감돼요.",.07f,.10f,.86f,.10f,25);
            explanation.color=unavailable==null?GardenUi.Muted:GardenUi.Warning;
        }

        // Render a detached state snapshot through the same art/camera used at
        // home. Previewing never submits that snapshot to the state service.
        struct PurchasePreviewFrame
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public float Size;
            public PurchasePreviewFrame(Camera camera)
            { Position=camera.transform.position;Rotation=camera.transform.rotation;Size=camera.orthographicSize; }
        }
        bool ShowIntegratedPurchasePreview(GardenState candidate,PurchasePreviewFrame? framing=null,RectTransform target=null)
        {
            var home=transform.root.GetComponent<GardenHomePresenter>();
            if(home==null || home.gardenCamera==null || home.gardenCamera.targetTexture==null)return false;
            integratedPurchasePreview=true;
            home.gardenVisuals.SetActive(true);
            home.RefreshFromState(candidate);
            var orbit=home.homeCanvas.GetComponentInChildren<PrototypeIslandDrag>(true);
            orbit?.ResetView();
            float radius=0;Vector3 focus=orbit!=null?orbit.focus:home.gardenRoot.position;
            foreach(var filter in home.gardenRoot.GetComponentsInChildren<MeshFilter>())
                if(filter.sharedMesh!=null)foreach(var vertex in filter.sharedMesh.vertices)
                    radius=Mathf.Max(radius,(filter.transform.TransformPoint(vertex)-focus).magnitude);
            home.gardenCamera.ResetProjectionMatrix();
            home.gardenCamera.aspect=1.6f;
            home.gardenCamera.orthographicSize=Mathf.Max(.1f,radius*1.04f);
            if(screen=="growth" && home.ProceduralPlant!=null && home.Planter!=null)
                FrameGrowthSubject(home);
            if(framing.HasValue)
            {
                var fixedFrame=framing.Value;
                home.gardenCamera.transform.SetPositionAndRotation(fixedFrame.Position,fixedFrame.Rotation);
                home.gardenCamera.orthographicSize=fixedFrame.Size;
            }
            home.gardenVisuals.GetComponent<GardenSkyEnvironment>()?.UpdateClouds(Time.unscaledTime);
            if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null && GardenSkyEnvironment.CanRenderGarden)
                home.gardenCamera.Render();
            var existing=view.transform.Find("Purchase garden viewport");
            var viewport=target!=null?target.gameObject:existing!=null?existing.gameObject:screen=="growth"
                ?GardenUi.Box(view.transform,"Purchase garden viewport",0,0,1,0)
                :GardenUi.Box(view.transform,"Purchase garden viewport",.07f,.345f,.86f,.275f);
            if(screen=="growth" && viewport.GetComponent<LayoutElement>()==null)
                viewport.AddComponent<LayoutElement>().preferredHeight=400;
            GardenThemeSurface.Apply(viewport,GardenThemeSurface.Style.Paper);
            var existingImage=viewport.GetComponentInChildren<RawImage>();
            if(existingImage==null)
            {
                var inset=GardenUi.Box(viewport.transform,"Garden preview inset",.02f,.03f,.96f,.94f);
                var picture=GardenUi.Box(inset.transform,"Garden preview",0,0,1,1);
                existingImage=picture.AddComponent<RawImage>();existingImage.raycastTarget=false;
                var fit=picture.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;fit.aspectRatio=1.6f;
            }
            existingImage.texture=home.gardenCamera.targetTexture;
            var surface=view.GetComponent<Image>();if(surface!=null)surface.color=GardenUi.Background;
            return true;
        }
        static void FrameGrowthSubject(GardenHomePresenter home)
        {
            var camera=home.gardenCamera;
            var rotation=camera.transform.rotation;
            var inverse=Quaternion.Inverse(rotation);
            var bounds=new Bounds(inverse*home.ProceduralPlant.transform.position,Vector3.zero);
            // Measure in camera axes so both the planter and the whole plant fit
            // without making the surrounding island the subject of comparison.
            foreach(var root in new[]{home.ProceduralPlant.transform,home.Planter.transform})
                foreach(var filter in root.GetComponentsInChildren<MeshFilter>())
                    if(filter.sharedMesh!=null)foreach(var vertex in filter.sharedMesh.vertices)
                        bounds.Encapsulate(inverse*filter.transform.TransformPoint(vertex));
            camera.transform.position=rotation*bounds.center-camera.transform.forward*PrototypeIslandDrag.DefaultDistance;
            camera.orthographicSize=Mathf.Max(.25f,Mathf.Max(bounds.extents.y,bounds.extents.x/camera.aspect)*1.18f);
        }
        void ClearIntegratedPurchasePreview()
        {
            if(!integratedPurchasePreview)return;
            integratedPurchasePreview=false;
            var home=transform.root.GetComponent<GardenHomePresenter>();
            if(home==null)return;
            home.RefreshFromState();
            home.gardenVisuals.SetActive(home.IsGardenVisible);
        }
        void ThemePreview()
        {
            if(transform.root.GetComponent<GardenHomePresenter>()==null)
            {
                var background=GetComponent<Image>();if(background!=null)background.color=Color.clear;
            }
            var tint=GardenUi.Background;tint.a=.30f;view.GetComponent<Image>().color=tint;
            var backdrop=view.transform.Find("Garden theme surface")?.GetComponent<GardenThemeSurface>();
            if(backdrop!=null)backdrop.color=new Color(1,1,1,.30f);
            GardenUi.Card(view.transform,"Preview heading",.03f,.63f,.94f,.35f,GardenUi.Background).transform.SetAsFirstSibling();
            GardenUi.Card(view.transform,"Preview actions",.03f,.01f,.94f,.33f,GardenUi.Background).transform.SetAsFirstSibling();
            if(backdrop!=null)backdrop.transform.SetAsFirstSibling();
        }
        public void ShowGardenJournal()
        {
            if(!opened || !SaveActivePracticeDraft())return;
            ShowLegacyRecords();
        }
        void ShowLegacyRecords()
        {
            EnterPage("records",ShowGardenJournal);var p=FocusPage("참여 기록","나의 활동");var s=Service.Snapshot;
            var all=s.Sessions.Where(x=>x.Status==ParticipationState.RewardCommitted || x.Status==ParticipationState.Ended).Reverse().ToArray();
            int pages=Math.Max(1,(all.Length+2)/3);recordsPage=Math.Min(recordsPage,pages-1);
            var sessions=all.Skip(recordsPage*3).Take(3).ToArray();
            if(all.Length>0)HistorySection(p,"남긴 활동 · "+all.Length+"개");
            var records=sessions.Length>0?ActivityList(p,"Participation history"):null;
            for(int i=0;i<sessions.Length;i++)
            {
                var entry=sessions[i];
                string detail=LocalTime(entry.EndedUtc)+" · "+StateLabel(entry.Status);
                ActivityListItem(records,FocusSessionTitle(entry),detail,()=>ShowRecord(entry.SessionId),PrototypeUiIcon.Symbol.Journal);
            }
            if(sessions.Length==0)
            {
                GardenUi.Emblem(p,PrototypeUiIcon.Symbol.Journal,88);
                Guidance(p,"아직 참여 기록이 없어요. 활동을 마치면 이곳에서 볼 수 있어요.");
            }
            if(pages>1)
            {
                DockPair("이전 기록",()=>{recordsPage--;ShowGardenJournal();},"다음 기록",()=>{recordsPage++;ShowGardenJournal();});
                var buttons=activityActions.GetComponentsInChildren<Button>();
                buttons.First(b=>b.name=="이전 기록").interactable=recordsPage>0;
                buttons.First(b=>b.name=="다음 기록").interactable=recordsPage<pages-1;
            }
            HistorySection(p,"경험과 계획");
            var destinations=ActivityList(p,"Record destinations");
            ActivityListItem(destinations,"경험 알아차리기","기억하고 싶은 순간 남기기",ShowExperienceTypes,PrototypeUiIcon.Symbol.Journal);
            ActivityListItem(destinations,"경험 기록과 나의 계획","남긴 경험과 내가 정한 방법",ShowExperienceHistory,PrototypeUiIcon.Symbol.Journal);
            HistorySection(p,"기록 돌아보기");
            var summaries=ActivityList(p,"Record summary destinations");
            ActivityListItem(summaries,"이번 주와 지금까지","활동과 경험 기록의 수",ShowRecordSummary,PrototypeUiIcon.Symbol.Journal);
            ActivityListItem(summaries,"식물 성장 기록","이전 버전에 남긴 성장",ShowGrowthHistory,PrototypeUiIcon.Symbol.Leaf);
            ActivityListItem(summaries,"발견한 동물","정원에 찾아왔던 친구들",ShowDiscoveries,PrototypeUiIcon.Symbol.Leaf);
            DockAction("돌아가기",ShowHome);
        }
        void ShowLegacyRecord(string id)
        {
            EnterPage("record",()=>ShowRecord(id),id);var s=Service.Snapshot.Sessions.First(x=>x.SessionId==id);var p=FocusPage("활동과 측정 기록","활동 기록");
            var overview=HistoryCard(p,"Activity record overview");
            HistorySection(overview,MindfulnessContent.FindMission(s.MissionId)?.title ?? s.MissionId);
            GardenUi.FlowLabel(overview,LocalTime(s.StartedUtc)+" ~ "+LocalTime(s.EndedUtc),GardenUi.CaptionSize,GardenUi.Muted);
            GardenUi.FlowLabel(overview,StateLabel(s.Status),GardenUi.CaptionSize,GardenUi.Muted);
            HistoryField(p,"기분",s.Mood);
            if(!string.IsNullOrEmpty(s.Note))HistoryField(p,"남긴 글",s.Note);
            if(MbctPolicy.IsMbct(s.MissionId))
                ActivityListItem(ActivityList(p,"Practice answer destination"),"실습에서 적은 내용",null,()=>ShowPracticeAnswers(id),PrototypeUiIcon.Symbol.Journal);
            BuildRecordHeart(p,s);
            DockAction("기록 목록",()=>ReturnToActivityJournalIfSource(ShowGardenJournal));
        }
        public void ShowDiscoveries()
        {
            EnterPage("discoveries",ShowDiscoveries);var p=FocusPage("정원에서 만난 친구들","나의 정원");
            var ids=Service.Snapshot.DiscoveredAnimalIds;
            if(ids.Count==0)
            {
                GardenUi.Emblem(p,PrototypeUiIcon.Symbol.Leaf,88);
                Guidance(p,"아직 만난 동물이 없어요. 아무도 방문하지 않는 날도 자연스러워요.");
            }
            else
            {
                GardenUi.FlowLabel(p,"만난 친구 · "+ids.Count+"종",GardenUi.CaptionSize,GardenUi.Muted);
                foreach(string id in ids)
                {
                    var animal=MindfulnessContent.FindAnimal(id);
                    var row=HistoryCard(p,"Discovered animal · "+id);
                    HistorySection(row,animal?.title ?? id);
                    if(!string.IsNullOrEmpty(animal?.autonomousBehavior))
                        GardenUi.FlowLabel(row,animal.autonomousBehavior,GardenUi.BodySize,GardenUi.Muted);
                }
            }
            DockAction("돌아가기",ShowGardenJournal);
        }
        static string StateLabel(ParticipationState s) => s==ParticipationState.Selected?"선택됨":s==ParticipationState.InProgress?"참여 중":s==ParticipationState.Paused?"일시정지":s==ParticipationState.Ended?"참여 종료":"완료";
        static string LocalTime(string iso) => DateTimeOffset.TryParse(iso,out var time)?time.ToLocalTime().ToString("MM/dd HH:mm"):"시작 전";
        public bool LeaveActivityPanel()
        {
            RestoreMissionDebug();
            if(!SaveActivePracticeDraft())return false;
            DiscardPendingDemoLeaf();ClearGhost();UpdateGarden();
            if(screen=="placement" || screen=="growth" || screen=="growth-link")ShowShop();
            return true;
        }
        public void GoGarden()
        {
            bool demo = screen=="shop" && shopFromPlantDemo && DebugAccess.Enabled;
            RestoreMissionDebug(); ClearGhost(); UpdateGarden();
            var navigation=transform.root.GetComponent<MockupNavigation>();
            if (demo) navigation?.ShowPlantDemoGarden(); else navigation?.ShowIsland();
        }
        void ClearGhost(){ClearIntegratedPurchasePreview();if(ghost!=null){ghost.SetActive(false);if(Application.isPlaying)Destroy(ghost);else DestroyImmediate(ghost);ghost=null;}}
        void SetupIsland()
        {
            var nav=transform.root.GetComponent<MockupNavigation>(); if(nav==null)return;
            islandStatus=GardenUi.Label(nav.islandPanel.transform,"",.07f,.17f,.86f,.11f,27);
            GardenUi.Button(nav.islandPanel.transform,"정원 상점",.07f,.30f,.40f,.055f,()=>{nav.ShowActivities();ShowShop();});
            GardenUi.Button(nav.islandPanel.transform,"방문 감상",.53f,.30f,.40f,.055f,()=>{if(islandStatus!=null)islandStatus.text=VisitorText()+"\n조용히 함께 쉬어요.";});
            UpdateGarden();
        }
        string VisitorText(GardenState state=null){if(!opened)return "저장 상태 확인 필요";var d=(state??Service.Snapshot).DailyDecisions.LastOrDefault();return string.IsNullOrEmpty(d?.VisitorId)?"오늘은 방문한 동물이 없어요":(MindfulnessContent.FindAnimal(d.VisitorId)?.title ?? d.VisitorId)+" · "+(MindfulnessContent.FindAnimal(d.VisitorId)?.tapReaction ?? "쉬고 있어요");}
        public void UpdateGarden()
        {
            if(!opened)return;RefreshMissionNavigation();var s=Service.Snapshot;
            if(stateSummary!=null)stateSummary.text=(mode=="LIVE"?"":"["+mode+"]  ")+CourseProgressLabel(s);
            var home=transform.root.GetComponent<GardenHomePresenter>();
            bool integratedHome=home!=null && home.gardenRoot!=null;
            // The integrated presenter owns the saved scenery. Legacy copies
            // at the scene root also reach its camera and escape plant focus.
            if(integratedHome)
            {
                if(gardenObjects!=null)
                {
                    gardenObjects.SetActive(false);
                    if(Application.isPlaying)Destroy(gardenObjects);else DestroyImmediate(gardenObjects);
                    gardenObjects=null;
                }
                gardenSignature=null;
            }
            if (!integratedPurchasePreview) home?.RefreshFromState(s);
            if(rewardPlant!=null)
            {
                if(!integratedHome)rewardPlant.gameObject.SetActive(GardenPlantVisuals.HasCurrentPlant(s));
                rewardPlant.localScale=basePlantScale*(1+Mathf.Clamp(GardenPlantVisuals.TotalGrowth(s),0,2));
            }
            if(islandStatus!=null)islandStatus.text=(mode=="LIVE"?"":"["+mode+"] ")+"코인 "+s.Coins+"\n"+VisitorText(s);
            if(integratedHome)return;
            var signature=string.Join("|",s.Environments.Select(e=>e.EnvironmentId+":"+e.Slot))+"/"+s.DailyDecisions.LastOrDefault()?.VisitorId;
            if(gardenObjects!=null && signature==gardenSignature)return;gardenSignature=signature;
            if(gardenObjects!=null){gardenObjects.SetActive(false);if(Application.isPlaying)Destroy(gardenObjects);else DestroyImmediate(gardenObjects);}
            gardenObjects=new GameObject("Saved garden additions");
            foreach(var e in s.Environments)CreateEnvironment(e.EnvironmentId,false).transform.SetParent(gardenObjects.transform,true);
            var visitor=s.DailyDecisions.LastOrDefault()?.VisitorId;
            if(!string.IsNullOrEmpty(visitor))CreateVisitor(visitor).transform.SetParent(gardenObjects.transform,true);
        }
        static GameObject CreateEnvironment(string id,bool isGhost)
        {
            var go=GardenSceneModels.CreateEnvironment(id);
            if(isGhost)go.name="PREVIEW "+id;
            return go;
        }
        static GameObject CreateVisitor(string id) => GardenSceneModels.CreateVisitor(id);
        public string CurrentScreen => screen;

        public bool DebugWalkEnabled => DebugAccess.Enabled && opened && Service.Snapshot.DebugWalkPeriods.Any(p=>string.IsNullOrEmpty(p.EndedUtc));
        public string DebugWalkSummary
        {
            get
            {
                if(!opened)return "걸음 보상: 저장 상태를 확인해 주세요";
                var p=Service.Snapshot.DebugWalkPeriods.LastOrDefault(x=>string.IsNullOrEmpty(x.EndedUtc));
                if(p==null)return "디버그 걸음 보상 OFF · 일반 걷기는 개인별 목표를 사용해요.";
                return "디버그 걸음 보상 ON · 실제 "+p.RealStepHighWater+" + 가상 "+p.VirtualSteps+
                    " = "+(p.RealStepHighWater+p.VirtualSteps)+"걸음\n10걸음당 코인 1개 · 지급 "+p.RewardedUnits+
                    "개 · 다음 보상 "+((p.RealStepHighWater+p.VirtualSteps)%10)+"/10\n"+stepQueryStatus;
            }
        }
        public bool AddTestCoins() => DebugAccess.Enabled && opened && Apply(Service.AddTestCoins());
        public bool AddTestNutrients() => AddTestCoins();
        public bool CanDebugClearPlant => DebugAccess.Enabled && opened && !HasPendingFullReset && !IsMissionDebugActive && !SeedPlantingInProgress
            && !(transform.root.GetComponentInChildren<GardenMissionGrowthSequence>(true)?.IsPlaying ?? false)
            && GardenPlantVisuals.HasCurrentPlant(Service.Snapshot);
        public bool DebugClearPlant(string requestId, string expectedPlantId)
        {
            if (!CanDebugClearPlant || Service.CurrentPlantInstanceId != expectedPlantId) return false;
            if (!Service.DebugClearPlant(requestId, expectedPlantId)) return false;
            UpdateGarden();
            return true;
        }

        public bool ToggleDebugWalk()
        {
            if(!DebugAccess.Enabled || !opened)return false;
            bool wasEnabled=DebugWalkEnabled;
            if(!Apply(wasEnabled?Service.DisableDebugWalk():Service.EnableDebugWalk()))return false;
            RequestStepSyncSoon(wasEnabled,wasEnabled);
            ReconcileMissionReminder();
            MaybeNotifyMissionReady();
            if(screen=="session")ShowSession();
            return true;
        }
        public bool AddVirtualDebugStep()
        {
            if(!opened || !DebugWalkEnabled)return false;
            if(!Apply(Service.AddVirtualStep()))return false;
            ScheduleMissionReminder();
            MaybeNotifyMissionReady();
            if(screen=="session")ShowSession();
            return true;
        }
        public void RequestStepSyncSoon(bool includeClosedPeriod=false,bool newestClosedFirst=false)
        {
            nextPracticeWalkPoll = nextPracticeWalkStart = 0;
            nextStepSync=0;
            stepQueries.Clear();
            if(includeClosedPeriod)forceClosedStepSync=true;
            if(newestClosedFirst)preferNewestClosedStepPeriod=true;
        }
        public void TickStepSync()
        {
            TickPracticeWalkSensor();
            if(!opened || !UsesLiveWalkingInput || stepSyncPaused || HasPendingFullReset)return;
            // Live walking tests refresh only their memory-backed local-day
            // window. Keep the rest of debug Update (photos/notifications) off.
            if(IsMissionDebugActive && Time.unscaledTime>=nextCycleCheck)
            {
                nextCycleCheck=Time.unscaledTime+30;
                if(!RefreshCycle())return;
            }
            if(runningStepQuery!=null && Time.unscaledTime-runningStepQuery.StartedAt>45f)
            {
                // The native query has its own shorter bound. Recover if the bridge lost
                // its result; a stale response cannot match a new request/window.
                RecordFocusWalkingRead(runningStepQuery, PlatformStatus.Error);
                AndroidPlatformBridge.CancelStepsRange(runningStepQuery.Id);
                runningStepQuery=null;stepQueries.Clear();nextStepSync=Time.unscaledTime+5f;
                stepQueryStatus="걸음 조회가 늦어지고 있어요. 잠시 후 다시 확인해요.";
                RefreshWalkingSession();
                return;
            }
            if(runningStepQuery!=null)
            {
                if(Time.unscaledTime<nextStepPoll)return;
                nextStepPoll=Time.unscaledTime+0.75f;
                var result=AndroidPlatformBridge.GetStepRangeSnapshot();
                if(result!=null && result.requestId==runningStepQuery.Id && !result.refreshing
                    && result.queryStartEpochMs==runningStepQuery.StartMs && result.queryEndEpochMs==runningStepQuery.EndMs)
                {
                    if(result.queryComplete && result.hasValue && result.status=="AVAILABLE")
                    {
                        bool applied=true;
                        if(runningStepQuery.PeriodId!=null)applied=Apply(Service.ObserveDebugWalk(runningStepQuery.PeriodId,result.count,result.source));
                        if(runningStepQuery.SessionId!=null)applied=ReferenceEquals(runningStepQuery.Owner,Service) &&
                            ApplyQueriedMissionSteps(runningStepQuery.SessionId,runningStepQuery.Id,runningStepQuery.StartMs,runningStepQuery.EndMs,runningStepQuery.Aggregate,result);
                        if(applied)
                        {
                            stepQueryStatus="실제 걸음 갱신됨 · "+result.sourceLabel+" · "+DateTime.Now.ToString("HH:mm");
                            MaybeNotifyMissionReady();
                        }
                        else {stepQueryStatus="걸음 갱신을 다시 확인하고 있어요.";nextStepSync=0;}
                    }
                    else
                    {
                        var status=PlatformStatusParser.Parse(result.status);
                        RecordFocusWalkingRead(runningStepQuery, status==PlatformStatus.Available?PlatformStatus.Partial:status);
                        stepQueryStatus=(result.status=="NO_DATA"?"이 구간의 걸음 기록 없음 · 동기화 대기 가능":result.status+" · "+result.message)+" · "+DateTime.Now.ToString("HH:mm");
                    }
                    runningStepQuery=null;
                    RefreshWalkingSession();
                }
            }
            if(runningStepQuery!=null)return;
            if(stepQueries.Count==0 && Time.unscaledTime>=nextStepSync)
            {
                bool watching = QueueStepQueries(DateTimeOffset.UtcNow);
                nextStepSync=Time.unscaledTime+(watching?5f:60f);
            }
            if(stepQueries.Count==0)return;
            var query=stepQueries.Dequeue();
            if(IsMissionDebugActive && (query.PeriodId!=null || !ReferenceEquals(query.Owner,Service) || query.SessionId!=sessionId))
            { nextStepSync=0;return; }
            stepQueryStatus="걸음 구간 조회 중 · "+DateTime.Now.ToString("HH:mm");
            nextStepPoll=Time.unscaledTime+0.75f;
            if(query.IsClosedPeriod)
            {
                lastClosedStepQueryPeriodId=query.PeriodId;
                PlayerPrefs.SetString(ClosedStepQueryCursorKey,lastClosedStepQueryPeriodId);
                PlayerPrefs.Save();
                nextClosedStepSync=Time.unscaledTime+300f;
                forceClosedStepSync=false;
                preferNewestClosedStepPeriod=false;
            }
            var action=AndroidPlatformBridge.RefreshStepsRange(query.StartMs,query.EndMs,query.Id,query.Aggregate);
            if(action?.ParsedStatus==PlatformStatus.Available){query.StartedAt=Time.unscaledTime;runningStepQuery=query;}
            else
            {
                if (action?.errorCode != "STEP_QUERY_BUSY") RecordFocusWalkingRead(query, action?.ParsedStatus ?? PlatformStatus.Error);
                stepQueryStatus=(action==null?"걸음 조회에 실패했어요.":action.status+" · "+action.message)+" · "+DateTime.Now.ToString("HH:mm");
                nextStepSync=Time.unscaledTime+5f;RefreshWalkingSession();
            }
        }
        void RefreshWalkingSession()
        {
            // A background step query must never rebuild an unrelated practice input.
            if(screen=="session" && ActiveSession()?.MissionId=="free-mission:M15")ShowSession();
        }
        bool QueueStepQueries(DateTimeOffset observedAt)
        {
            var state=Service.Snapshot;
            if(IsMissionDebugActive)
            {
                // Never visit real reward/debug periods or write their cursor
                // while the temporary mission owns the presenter.
                var target=state.Sessions.FirstOrDefault(s=>s.SessionId==sessionId && WalkingPersonalization.HasStepWindow(s));
                if(!UsesLiveWalkingInput || target==null)return false;
                QueueMissionStepRead(target,observedAt);
                return screen=="focus-practice" && isActiveAndEnabled;
            }
            long now=observedAt.ToUnixTimeMilliseconds();
            var walks = state.Sessions.Where(WalkingPersonalization.HasStepWindow).ToArray();
            var visible = screen == "focus-practice" && isActiveAndEnabled
                ? walks.FirstOrDefault(mission => mission.SessionId == sessionId) : null;
            if (visible != null) QueueMissionStepRead(visible, observedAt);
            // Returning from the background queries from the saved start, not the
            // last poll. Both missions may be paused at once in separate daily slots.
            foreach (var mission in walks)
                if (mission != visible) QueueMissionStepRead(mission, observedAt);
            foreach (string id in focusWalkingReads.Keys.Where(id => !walks.Any(mission => mission.SessionId == id)).ToArray())
                focusWalkingReads.Remove(id);
            var activePeriod=state.DebugWalkPeriods.LastOrDefault(x=>string.IsNullOrEmpty(x.EndedUtc));
            if(activePeriod!=null)
            {
                long start=DateTimeOffset.Parse(activePeriod.StartedUtc).ToUnixTimeMilliseconds();
                if(now>start)stepQueries.Enqueue(new StepQuery{Id=Guid.NewGuid().ToString("N"),PeriodId=activePeriod.Id,StartMs=start,EndMs=now});
            }
            // Closed windows remain eligible indefinitely so late Health Connect
            // sync can still be observed. Refresh at most one every five minutes,
            // except an app return, explicit refresh, or debug-mode stop.
            if(!forceClosedStepSync && Time.unscaledTime<nextClosedStepSync)return visible != null;
            var closedPeriods=state.DebugWalkPeriods.Where(x=>!string.IsNullOrEmpty(x.EndedUtc)).ToArray();
            if(closedPeriods.Length==0)return visible != null;
            int lastIndex=Array.FindIndex(closedPeriods,x=>x.Id==lastClosedStepQueryPeriodId);
            int nextIndex=preferNewestClosedStepPeriod || lastIndex<0
                ? closedPeriods.Length-1
                : (lastIndex+1)%closedPeriods.Length;
            var closed=closedPeriods[nextIndex];

            long closedStart=DateTimeOffset.Parse(closed.StartedUtc).ToUnixTimeMilliseconds();
            long closedEnd=DateTimeOffset.Parse(closed.EndedUtc).ToUnixTimeMilliseconds();
            if(closedEnd>closedStart)
                stepQueries.Enqueue(new StepQuery{Id=Guid.NewGuid().ToString("N"),PeriodId=closed.Id,StartMs=closedStart,EndMs=closedEnd,IsClosedPeriod=true});
            else
            {
                // Skip an empty interval without letting it pin the round-robin cursor.
                lastClosedStepQueryPeriodId=closed.Id;
                PlayerPrefs.SetString(ClosedStepQueryCursorKey,lastClosedStepQueryPeriodId);
                PlayerPrefs.Save();
                nextClosedStepSync=Time.unscaledTime+300f;
                forceClosedStepSync=false;
                preferNewestClosedStepPeriod=false;
            }
            return visible != null;
        }
        void MaybeNotifyMissionReady()
        {
            if(!opened || IsMissionDebugActive)return;
            var mission=Service.Snapshot.Sessions.LastOrDefault(s=>s.MissionId=="free-mission:M15" &&
                (s.Status==ParticipationState.InProgress || s.Status==ParticipationState.Paused));
            if(mission==null)return;
            if(!DebugWalkEnabled && !WalkingEvidence.CanAutomaticallyComplete(mission,false))return;
            int goal=DebugWalkEnabled?10:WalkingPersonalization.TargetFor(mission);
            if(mission.RealStepHighWater+(DebugWalkEnabled?mission.VirtualSteps:0)<goal)return;
            if(!mission.GoalNotificationCommitted)
            {
                ScheduleMissionReminder();
                var action=AndroidPlatformBridge.NotifyMissionRewardReady(mission.SessionId,mission.RealStepHighWater);
                if(action.ParsedStatus==PlatformStatus.Available)Apply(Service.MarkMissionGoalNotified(mission.SessionId));
            }
            if(!DebugWalkEnabled)CompleteWalkingGoal(mission.SessionId);
        }
        void ScheduleMissionReminder()
        {
            if(!opened || mode!="LIVE" || IsMissionDebugActive)return;
            var mission=Service.Snapshot.Sessions.LastOrDefault(s=>s.MissionId=="free-mission:M15" &&
                (s.Status==ParticipationState.InProgress || s.Status==ParticipationState.Paused));
            if(mission==null || !DateTimeOffset.TryParse(DebugWalkEnabled?mission.StartedUtc:WalkingPersonalization.QueryStartFor(mission).ToString("o"),out var started))return;
            long end=!DebugWalkEnabled && DateTimeOffset.TryParse(mission.WalkingQueryEndUtc,out var until)?until.ToUnixTimeMilliseconds():long.MaxValue;
            AndroidPlatformBridge.ScheduleMissionRewardReminder(mission.SessionId,started.ToUnixTimeMilliseconds(),DebugWalkEnabled?10:WalkingPersonalization.TargetFor(mission),
                DebugWalkEnabled?mission.VirtualSteps:0,end,!DebugWalkEnabled && mission.WalkingGoalSteps>0);
        }
        void ReconcileMissionReminder()
        {
            if(!opened || mode!="LIVE" || IsMissionDebugActive)return;
            ScheduleMissionReminder();
            foreach(var closed in Service.Snapshot.Sessions.Where(s=>s.MissionId=="free-mission:M15" &&
                (s.Status==ParticipationState.Ended || s.Status==ParticipationState.RewardCommitted)))
                if(closed.Status==ParticipationState.RewardCommitted)AndroidPlatformBridge.AcknowledgeMissionAchievement(closed.SessionId);
                else AndroidPlatformBridge.CancelMissionRewardReminder(closed.SessionId);
        }
        public void OnAppReturned()
        {
            if(!opened)return;
            if(IsMissionDebugActive)
            {
                if(missionDebugPhotoSession!=null) { nextPhotoPoll=0; TickMissionPhoto(); return; }
                if(!UsesLiveWalkingInput)return;
                SetStepSyncPaused(false);
                if(RefreshCycle())RequestStepSyncSoon();
                return;
            }
            SetStepSyncPaused(false);
            nextNotificationPoll=0;
            if (!RefreshCycle()) return;
            RequestStepSyncSoon(true);
            RequestWalkingBaselineRefresh();
            ReconcileMissionReminder();
        }
    }
    public sealed class GardenMaterialCleanup : MonoBehaviour
    {
        void OnDestroy(){var r=GetComponent<Renderer>();if(r!=null && r.sharedMaterial!=null){if(Application.isPlaying)Destroy(r.sharedMaterial);else DestroyImmediate(r.sharedMaterial);}}
    }
}
