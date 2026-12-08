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
            }
            catch (Exception exception) { result.error = exception.ToString(); }
            File.WriteAllText(Path.Combine(output, "demo-route-report.json"), JsonUtility.ToJson(result, true));
            EditorApplication.Exit(result.error == null ? 0 : 1);
        }
    }
}
