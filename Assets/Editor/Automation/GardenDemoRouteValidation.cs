using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    public static class GardenDemoRouteValidation
    {
        // Measures main-thread callbacks plus the canvas update, without screenshot/readback.
        // Timings from an Editor preview do not measure frame delivery or Android sensor latency.
        [Serializable] sealed class Timing { public string route; public double milliseconds; }
        [Serializable] sealed class Result
        {
            public List<string> checks = new List<string>();
            public List<Timing> editorCallbackTimings = new List<Timing>();
            public string error;
        }

        public static void RunBatch()
        {
            string output = Environment.GetEnvironmentVariable("CAPSTONE_ARTIFACTS");
            if (!Application.isBatchMode || Application.companyName != "CapstoneSyntheticValidation" || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("An isolated synthetic preview project and explicit output are required.");
            Directory.CreateDirectory(output);
            var result = new Result();
            void Check(bool passed, string description)
            {
                if (!passed) throw new InvalidOperationException(description);
                result.checks.Add(description);
            }
            void Measure(string route, Action action)
            {
                var clock = Stopwatch.StartNew();
                action();
                Canvas.ForceUpdateCanvases();
                clock.Stop();
                result.editorCallbackTimings.Add(new Timing { route = route, milliseconds = clock.Elapsed.TotalMilliseconds });
            }

            try
            {
                using var gate = new DebugValidationScope(true);
                var report = new FocusMissionValidation.Report();
                using var f = new FocusMissionValidation.Fixture(report, true);
                f.Resize(390, 844);
                string saved = StateCodec.Encode(f.Service.Snapshot);
                Button Control(Component page, string name) => page.GetComponentsInChildren<Button>(false).Single(b => b.name == name);
                for (int i = 0; i < 10; i++)
                {
                    var bar = f.Ui.GetComponentInChildren<MissionBottomNavigation>(false);
                    Measure("Mission home to garden", bar.HomeButton.onClick.Invoke);
                    var garden = f.Navigation.home.NavigationBar;
                    Measure("Garden to mission home", garden.MissionButton.onClick.Invoke);
                    Check(f.Ui.CurrentScreen == "home", "Normal mission tab returned to the home screen.");
                }
                CheckMissionOrderEditor(f, Check);
                foreach (string id in new[]{"M11", "M15", "M03", "Photo"})
                {
                    var settings = f.OpenMissionSettings();
                    if (!DebugAccess.Enabled) f.ClickControl(settings.TestToolsToggleButton);
                    f.ClickControl(Control(settings, "Settings.MissionDemo"));
                    Check(f.Ui.CurrentScreen == "mission-debug-picker", "Protected launcher opened for " + id);
                    string key = "Focus.Debug." + id;
                    f.Click(key);
                    Check(f.Ui.IsMissionDebugActive && !ReferenceEquals(f.Service, f.Ui.Service), "Isolated " + id + " demo");
                    if (id == "Photo")
                    {
                        Check(f.Ui.CurrentScreen == "focus-photo" && f.Has("Photo.Capture") && f.Has("Photo.Skip"),
                            "M03 direct camera entry reached capture and skip controls.");
                        f.Capture("demo-camera", true);
                        var provider=new CameraMissionValidation.Provider(Path.Combine(output,"synthetic-camera"))
                            {Status="capturing",CapturedUtc=f.Ui.Service.CurrentUtc.ToString("O")};
                        f.Ui.SetPhotoProviderForValidation(provider);
                        void Tick()
                        {
                            typeof(WeekOneQuestDemo).GetField("nextPhotoPoll", BindingFlags.NonPublic|BindingFlags.Instance).SetValue(f.Ui,0f);
                            typeof(WeekOneQuestDemo).GetMethod("Update", BindingFlags.NonPublic|BindingFlags.Instance).Invoke(f.Ui,null);
                        }
                        f.Click("Photo.Capture");
                        void Lifecycle(string method,bool value)=>typeof(WeekOneQuestDemo).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f.Ui,new object[]{value});
                        Lifecycle("OnApplicationFocus",false);Lifecycle("OnApplicationPause",true);
                        Check(StateCodec.Encode(f.Service.Snapshot)==saved && !ReferenceEquals(f.Ui.Service,f.Service),
                            "Native camera focus loss and pause keep the real service untouched.");
                        Check(!f.Has("Photo.Capture"),"Pending native capture disables double taps.");
                        provider.Result.status="cancelled";Lifecycle("OnApplicationPause",false);Lifecycle("OnApplicationFocus",true);Tick();
                        Check(f.Has("Photo.Capture"),"Cancelled native capture reenables retake in the demo Update path.");
                        f.Click("Photo.Capture");
                        var pending=provider.Result;
                        provider.Status="matched";provider.Start(pending.id,"container");
                        f.Ui.OnAppReturned();Tick();
                        Check(f.Has("Photo.Register"),"Completed async inference offers registration after focus returns.");
                        f.Click("Photo.Register");
                        Check(f.Ui.CurrentScreen == "focus-complete", "Registering the photo completes only the isolated demo.");
                    }
                    else if (id == "M03")
                    {
                        for(int presses=0; presses<6 && f.Ui.CurrentScreen=="focus-practice"; presses++)
                        {
                            Check(!f.Has("Photo.Capture"),"Ordinary M03 sandbox step has no capture action.");
                            f.Click("Focus.IconAction");
                        }
                        Check(f.Ui.CurrentScreen=="focus-complete" && !f.Has("Photo.Capture")
                            && f.Ui.Service.Snapshot.Sessions.All(session=>session.Photo==null && string.IsNullOrEmpty(session.PendingPhotoId)),
                            "Ordinary M03 ends in its sandbox without a photo session or temporary capture.");
                    }
                    else if (id == "M11")
                    {
                        f.Click("Focus.IconAction");
                        Check(f.Ui.GetComponentInChildren<FocusDrawingSurface>(false) != null, "Drawing page accepts strokes.");
                        f.Capture("demo-drawing", true);
                    }
                    else
                    {
                        var walk = f.Ui.Service.Snapshot.Sessions.Single(s => FocusMissionPolicy.IsActive(s));
                        Check(walk.MissionId == "free-mission:M15" && walk.WalkingGoalSteps > 0, "M15 direct entry starts the walking goal.");
                        f.Capture("demo-walking", true);
                    }
                    f.Ui.RestoreMissionDebug();
                    if(id=="Photo")Check(!Directory.EnumerateFiles(Path.Combine(output,"synthetic-camera"),"*.jpg").Any(),"Exiting the demo deletes its temporary captured file.");
                    f.Ui.ShowHome();
                    Check(StateCodec.Encode(f.Service.Snapshot) == saved, "The " + id + " demo preserved the original state.");
                }
                var ready=f.OpenMissionSettings();
                string originalCycle=f.Service.CurrentCycleId;
                int coins=f.Service.CoinBalance, step=f.Service.Snapshot.PlantAppearance.Recipe.GrowthStep;
                int sessions=f.Service.Snapshot.Sessions.Count, growth=f.Service.Snapshot.PracticeGrowthRecords.Count, stamps=0;
                f.Service.CaptureMeasurementContext=()=>{stamps++;return null;};
                f.Clock.UtcNow=f.Clock.UtcNow.AddDays(1);
                f.ClickControl(Control(ready,"Settings.DailyLeafDemo"));
                Check(f.Ui.CurrentScreen=="daily-emotion" && f.Service.CurrentCycleId!=originalCycle
                    && f.Service.Snapshot.LastCycleId==f.Service.CurrentCycleId,"Daily demo reconciles the changed garden day.");
                Check(DailyEmotionPolicy.Availability(f.Service.Snapshot)!=null,"Normal prerequisites remain locked.");
                f.Click("DailyEmotion.Emotion.편안함");
                var stale=Control(f.Ui,"DailyEmotion.Save").onClick;
                string priorDay=f.Service.Snapshot.LastCycleId;
                f.Clock.UtcNow=f.Clock.UtcNow.AddDays(1);
                stale.Invoke();
                Check(f.Service.CurrentCycleId!=priorDay && f.Service.Snapshot.LastCycleId==priorDay
                    && f.VisibleText.Contains("작성 시간이 지났어요") && !f.Has("DailyEmotion.Save")
                    && !f.Service.Snapshot.DailyEmotionRecords.Any(),"Rollover locks an old UI callback before the periodic refresh.");
                f.Ui.ShowDebugDailyLeaf();
                var drafts=(System.Collections.IDictionary)typeof(WeekOneQuestDemo).GetField("dailyEmotionDrafts",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f.Ui);
                Check(!drafts.Contains(DailyEmotionPolicy.RecordId(priorDay)),"A new day discards the expired demo text.");
                f.Click("DailyEmotion.Emotion.편안함");
                var disabled=Control(f.Ui,"DailyEmotion.Save").onClick;
                DebugAccess.Exit();disabled.Invoke();
                Check(f.VisibleText.Contains("디버그 모드를 꺼서") && !f.Has("DailyEmotion.Save")
                    && !f.Service.Snapshot.DailyEmotionRecords.Any(),"Disabling debug revokes the old save callback with the correct status.");
                DebugAccess.Enter();f.Ui.RefreshDailyEmotionUiDate();
                f.Capture("demo-daily-leaf",true);
                f.Store.FailNextSaves=1;f.Click("DailyEmotion.Save");
                Check(f.Ui.CurrentScreen=="daily-emotion" && f.VisibleText.Contains("저장하지 못했어요")
                    && !f.Service.Snapshot.DailyEmotionRecords.Any() && f.Has("DailyEmotion.Save"),"Failed write preserves retry and reports the error.");
                f.Click("DailyEmotion.Save");
                var after=f.Service.Snapshot;var leaf=DailyEmotionPolicy.Current(after);
                Check(leaf!=null && leaf.RewardVersion==DailyEmotionPolicy.DebugLeafVersion && leaf.IsCompleted && leaf.RewardAmount==0
                    && WeeklyPlants.FindMemory(after,MemoryRecordKind.DailyEmotion,leaf.MemoId)!=null,"One real persistent demo leaf is attached.");
                Check(after.Coins==coins && after.Sessions.Count==sessions && after.PlantAppearance.Recipe.GrowthStep==step
                    && after.PracticeGrowthRecords.Count==growth && stamps==0,"No coins, mission sessions, growth, or study stamps.");
                Check(step==0 && f.VisibleText.Contains("잎이 자라면") && !PlantMemoryGeometry.Build(after.PlantAppearance.Recipe,
                    PlantAlbumHistory.Leaves(after,after.PlantCollection.ActiveId)).Organs.Any(),
                    "At the seed stage the read-only receipt explains when the stored leaf becomes visible.");
                string bytes=StateCodec.Encode(after);
                Check(f.Service.SaveDebugDailyLeaf(leaf.CycleId,"기쁨","retry") && StateCodec.Encode(f.Service.Snapshot)==bytes,"Retry preserves the original leaf.");
                using(var reopened=new GardenStateService(f.Store,f.Clock,new DemoBalanceConfig()))
                {
                    Check(reopened.Open() && DailyEmotionPolicy.Current(reopened.Snapshot)?.MemoId==leaf.MemoId && reopened.CoinBalance==coins,
                        "Reopening the durable state preserves the no-reward leaf and wallet.");
                    const string id="synthetic-first-growth";
                    Check(reopened.BeginSession(id,"free-mission:M03") && reopened.StartSession(id) && reopened.CompletePracticeSession(id),
                        "A normal subsequent practice can grow the seed independently.");
                    var grown=reopened.Snapshot;
                    var organs=PlantMemoryGeometry.Build(grown.PlantAppearance.Recipe,PlantAlbumHistory.Leaves(grown,grown.PlantCollection.ActiveId)).Organs;
                    Check(organs.Any(o=>o.OrganId==WeeklyPlants.FindMemory(grown,MemoryRecordKind.DailyEmotion,leaf.MemoId).OrganId),
                        "The saved demo memory appears on a renderable leaf after real growth.");
                }
                var plantSettings = f.OpenMissionSettings();
                f.ClickControl(Control(plantSettings, "Settings.PlantDemo"));
                Check(f.Ui.CurrentScreen == "debug-plant" && f.VisibleText.Contains("현재 정원의 잎 기록도 함께 보여요"),
                    "Settings opens the controls and discloses that existing memories are visible.");
                var staleGrow = Control(f.Ui, "PlantDemo.Grow").onClick;
                DebugAccess.Exit();
                staleGrow.Invoke();
                Check(f.Service.Snapshot.DebugPlant == null, "A stale button cannot start a preview after debug is disabled.");
                DebugAccess.Enter();
                f.SetInput("시연 초안");
                f.Click("PlantDemo.Species");
                Check(f.Navigation.TryNavigateBack() && f.Ui.CurrentScreen == "debug-plant" && f.Input.text == "시연 초안",
                    "Android Back from species selection preserves the draft and returns to the controls.");
                f.Click("PlantDemo.Mood.편안함");
                f.SetInput("시연 첫 번째 잎");
                f.Capture("plant-demo-new-leaf", true);
                f.Store.FailNextSaves = 1;
                f.Click("PlantDemo.AddLeaf");
                Check(f.Ui.CurrentScreen == "debug-plant" && f.Input.text == "시연 첫 번째 잎"
                    && f.Service.Snapshot.DebugPlant == null, "A failed leaf save preserves the draft for retry.");
                f.Click("PlantDemo.AddLeaf");
                f.Click("PlantDemo.Grow");
                f.SetInput("시연 두 번째 잎");
                Check(f.Service.SelectDebugPlant(DebugGardenPlant.For(f.Service.Snapshot), "species:sunflower"), f.Service.LastError);
                f.Click("PlantDemo.AddLeaf");
                Check(f.VisibleText.Contains("식물 상태가 바뀌었어요") && f.Input.text == "시연 두 번째 잎"
                    && f.Service.Snapshot.DebugPlant.Leaves.Count == 1, "A changed preview refreshes without saving or losing the draft.");
                f.Click("PlantDemo.AddLeaf");
                f.Capture("plant-demo-controls", true);
                f.Click("PlantDemo.Species");
                f.Capture("plant-demo-species", true);
                f.Click("PlantDemo.Pick.species:lavender");
                Check(f.Service.Snapshot.DebugPlant.Leaves.Count == 2, "A retry creates exactly one entry for its stage.");
                f.Click("PlantDemo.History");
                Check(f.VisibleText.Contains("시연 첫 번째 잎") && f.VisibleText.Contains("시연 두 번째 잎") && f.VisibleText.Contains("편안함"),
                    "Both same-day entries are readable after selecting lavender.");
                f.Capture("plant-demo-leaves", true);
                f.Click("PlantDemo.Back");
                for (int i = 0; i < 4; i++) f.Click("PlantDemo.Grow");
                f.Click("PlantDemo.View");
                Check(!f.Navigation.activitiesPanel.activeSelf && f.Service.Snapshot.DebugPlant.Recipe.SeedSpeciesId == "species:lavender"
                    && f.Service.CoinBalance == coins && stamps == 0, "Garden preview opens without rewards or measurement stamps.");
                // This fixture starts on Missions. The shipped scene starts with only Garden in its history.
                var history = (List<GameObject>)typeof(MockupNavigation).GetField("panelHistory",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(f.Navigation);
                history.Clear();
                foreach (bool fromMissions in new[] { false, true })
                {
                    f.Navigation.ShowIsland();
                    if (fromMissions) f.Navigation.ShowActivities();
                    var settings = f.OpenMissionSettings();
                    f.ClickControl(Control(settings, "Settings.PlantDemo"));
                    f.Click("PlantDemo.View");
                    Check(f.Navigation.TryNavigateBack() && f.Navigation.activitiesPanel.activeSelf && f.Ui.CurrentScreen == "debug-plant",
                        "Back from the garden preview returns to the controls.");
                    Check(f.Navigation.TryNavigateBack() && f.Navigation.settingsPanel.activeSelf,
                        "Back from the controls returns to settings.");
                    Check(f.Navigation.TryNavigateBack(), "Back from settings returns to the tab that opened it.");
                    if (fromMissions)
                    {
                        Check(f.Navigation.activitiesPanel.activeSelf && f.Ui.CurrentScreen == "home",
                            "A genuine mission tab visit restores the mission home instead of stale controls.");
                        Check(f.Navigation.TryNavigateBack(), "Back from the restored mission tab returns to the garden.");
                    }
                    Check(!f.Navigation.settingsPanel.activeSelf && !f.Navigation.activitiesPanel.activeSelf && !f.Navigation.TryNavigateBack(),
                        "The normal garden is the navigation root after leaving the demo.");
                    if (!fromMissions)
                    {
                        f.Navigation.ShowCourse();
                        Check(f.Ui.CurrentScreen == "course", "The Records tab opens directly after the garden demo.");
                        Check(f.Navigation.TryNavigateBack() && (!f.Navigation.activitiesPanel.activeSelf || f.Ui.CurrentScreen != "debug-plant"),
                            "Back from Records does not reopen the closed demo.");
                    }
                }
            }
            catch (Exception exception) { result.error = exception.ToString(); }
            File.WriteAllText(Path.Combine(output, "demo-route-report.json"), JsonUtility.ToJson(result, true));
            EditorApplication.Exit(result.error == null ? 0 : 1);
        }

        static void CheckMissionOrderEditor(FocusMissionValidation.Fixture f, Action<bool, string> check)
        {
            Button Control(Component page, string name) =>
                page.GetComponentsInChildren<Button>(false).Single(button => button.name == name);
            var settings = f.OpenMissionSettings();
            if (!DebugAccess.Enabled) f.ClickControl(settings.TestToolsToggleButton);
            string[] previous = f.Ui.ReadDemoMissionOrder();
            string savedGarden = StateCodec.Encode(f.Service.Snapshot);
            try
            {
                f.Ui.ClearDemoMissionOrder();
                f.ClickControl(Control(settings, "Settings.MissionDemoOrder"));
                string[] rehearsal = {"P22", "M03", "P08", "M14", "P24", "M11"};
                check(f.Ui.CurrentScreen == "mission-demo-order" && Control(f.Ui, "MissionOrder.Start").interactable
                    && f.Ui.ReadDemoMissionOrder().SequenceEqual(rehearsal), "The three-day preset starts without manually filling any slot.");
                for (int i = 0; i < rehearsal.Length; i++)
                    check(Control(f.Ui, "MissionOrder.Slot." + (i + 1)).GetComponentInChildren<Text>().text.Contains(rehearsal[i]),
                        "The displayed preset matches rehearsal slot " + (i + 1));
                f.Capture("demo-mission-order", true);
                f.Click("MissionOrder.Slot.1");
                f.Click("MissionOrder.Additional");
                f.Click("MissionOrder.Choose.M03");
                f.Click("MissionOrder.Save");
                var custom = (string[])rehearsal.Clone();
                custom[0] = "M03";
                check(!f.Ui.SaveDemoMissionOrder(new[]{"M99"}) && f.Ui.ReadDemoMissionOrder().SequenceEqual(custom),
                    "Repeated codes are valid and incomplete edits preserve the saved order.");
                f.Click("MissionOrder.Slot.6");
                f.Click("MissionOrder.Basic");
                f.Click("MissionOrder.Choose.P02");
                f.Click("MissionOrder.Close");
                f.Click("Focus.Debug.Order");
                check(Control(f.Ui, "MissionOrder.Slot.6").GetComponentInChildren<Text>().text.Contains("M11"),
                    "Reopening through the picker discards unsaved edits.");
                f.Click("MissionOrder.Start");
                check(f.Ui.IsMissionDebugActive && f.Ui.Service.Snapshot.Sessions.Any(s => s.MissionId == "free-mission:M03"),
                    "Starting a saved custom order opens the selected first mission.");
                f.Ui.RestoreMissionDebug();
                f.Ui.ClearDemoMissionOrder();
                f.Ui.StartDemoMissionOrder();
                for (int i = 0; i < rehearsal.Length; i++)
                {
                    var session = f.Ui.Service.Snapshot.Sessions.Single(s => FocusMissionPolicy.IsActive(s));
                    check(FocusMissionCatalog.FindForSession(session).Code == rehearsal[i], "Expected rehearsal slot " + (i + 1));
                    f.Capture("filming-"+rehearsal[i]+"-intro",true);
                    for (int step = 0; step < 18 && f.Ui.CurrentScreen == "focus-practice"; step++)
                    {
                        if (f.Ui.GetComponentsInChildren<FocusDrawingSurface>(false).Any(surface => !surface.ReadOnly)) f.DrawSyntheticStroke();
                        var option = f.Ui.GetComponentsInChildren<Button>(false)
                            .FirstOrDefault(b => b.interactable && b.name.StartsWith("Focus.Option.", StringComparison.Ordinal));
                        if (step==2 || f.Ui.GetComponentsInChildren<FocusDrawingSurface>(false).Any(surface=>!surface.ReadOnly))
                            f.Capture("filming-"+rehearsal[i]+"-practice",true);
                        if (f.Has("Focus.Option.앱의 짧은 이야기")) f.Click("Focus.Option.앱의 짧은 이야기");
                        else if (option != null)
                        {
                            bool textEntry = f.Input != null;
                            f.ClickControl(option);
                            if (textEntry && f.Has("Focus.IconAction") && f.Input != null) f.Click("Focus.IconAction");
                        }
                        else f.Click("Focus.IconAction");
                    }
                    if (f.Has("Photo.Skip")) f.Click("Photo.Skip");
                    check(f.Ui.CurrentScreen == "focus-complete" && f.VisibleText.Contains($"{i / 2 + 1}일차 · 시연 {i + 1}/6 완료"),
                        "Practice finished in the isolated sequence at slot " + (i + 1));
                    if (i == rehearsal.Length - 1)
                    {
                        check(!f.Has("Focus.DebugNext"), "No seventh mission is offered.");
                        f.Click("Focus.DebugExit");
                    }
                    else
                    {
                        var oldNext = Control(f.Ui, "Focus.DebugNext").onClick;
                        f.Click("Focus.DebugNext");
                        var nextService = f.Ui.Service;
                        oldNext.Invoke();
                        check(ReferenceEquals(f.Ui.Service, nextService), "A stale next button cannot skip a slot.");
                    }
                }
                check(ReferenceEquals(f.Ui.Service, f.Service) && StateCodec.Encode(f.Service.Snapshot) == savedGarden,
                    "Exiting the sixth mission restores the original service, progress, wallet and awards.");
                CheckWalkOwnerAcrossRehearsal(f, check);
            }
            finally
            {
                f.Ui.RestoreMissionDebug();
                if (previous.Length == 0) f.Ui.ClearDemoMissionOrder();
                else f.Ui.SaveDemoMissionOrder(previous);
                f.Ui.ShowHome();
            }
            check(StateCodec.Encode(f.Service.Snapshot) == savedGarden, "Editing and launching the order leaves the original garden untouched.");
        }

        static void CheckWalkOwnerAcrossRehearsal(FocusMissionValidation.Fixture f, Action<bool, string> check)
        {
            // Synthetic ownership marker only. No Android step sensor is connected in this fixture.
            const string marker = "fixture-existing-P22-walk";
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var session = typeof(WeekOneQuestDemo).GetField("practiceWalkSession", flags);
            var owner = typeof(WeekOneQuestDemo).GetField("practiceWalkOwner", flags);
            var priorSession = session.GetValue(f.Ui);
            var priorOwner = owner.GetValue(f.Ui);
            try
            {
                session.SetValue(f.Ui, marker);
                owner.SetValue(f.Ui, f.Service);
                f.Ui.StartDemoMissionOrder();
                f.Ui.TickStepSync();
                check(f.Ui.IsMissionDebugActive && Equals(session.GetValue(f.Ui), marker)
                    && ReferenceEquals(owner.GetValue(f.Ui), f.Service), "An active real walk retains sensor ownership during rehearsal.");
                f.Navigation.ShowSettings();
                check(!f.Ui.IsMissionDebugActive && ReferenceEquals(f.Ui.Service, f.Service)
                    && Equals(session.GetValue(f.Ui), marker) && ReferenceEquals(owner.GetValue(f.Ui), f.Service),
                    "Leaving rehearsal for Settings preserves the original walk counter and service.");
            }
            finally
            {
                f.Ui.RestoreMissionDebug(false);
                session.SetValue(f.Ui, priorSession);
                owner.SetValue(f.Ui, priorOwner);
            }
        }
    }
}
