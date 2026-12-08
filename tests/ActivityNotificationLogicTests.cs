using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
class NotificationLogicTests
{
    static int checks;
    static DateTimeOffset now=DateTimeOffset.Parse("2026-10-12T01:30:00+09:00");
    static TimeZoneInfo zone=TimeZoneInfo.CreateCustomTimeZone("Synthetic/Korea",TimeSpan.FromHours(9),"Synthetic/Korea","Synthetic/Korea");
    static void Check(bool ok,string message){checks++;if(!ok)throw new Exception(message);}
    static void Main()
    {
        var cache=new ReminderSyncCache();int calls=0;
        Func<PlatformActionResult> fail=()=>{calls++;return new PlatformActionResult{status="ERROR"};};
        Func<PlatformActionResult> success=()=>{calls++;return new PlatformActionResult{status="AVAILABLE"};};
        Check(!cache.Sync("today",fail) && !cache.Sync("today",fail) && calls==2,"JNI failure does not poison same-state retries");
        Check(cache.Sync("today",success) && cache.Sync("today",success) && calls==3,"confirmed state avoids redundant JNI writes");
        Check(!cache.Sync("changed",()=>null) && cache.Sync("changed",success) && calls==4,"null JNI result remains retryable");
        Check(!cache.Sync("third",()=>{throw new IOException("synthetic bridge failure");}) && cache.Sync("third",success),"bridge exception remains retryable");
        cache.Invalidate();Check(cache.Sync("third",success) && calls==6,"invalidated cache synchronizes unchanged payload again");

        var store=new Store();var clock=new Clock();var service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open() && service.RefreshCycle(new string[0]),"open");
        Check(service.CurrentCycleId=="2026-10-11","fixture intentionally lies before 4am reward reset");
        service.BeginSession("walk","free-mission:M15");service.StartWalkingSession("walk",WalkingPersonalization.Evaluate(null,now,zone));
        var session=service.Snapshot.Sessions.Single();
        int goal=session.WalkingGoalSteps;
        Check(goal==3000,"new M15 uses a 3000-step calendar goal without baseline data");
        var receipt=new WalkingAchievement {sessionId="walk",source=WalkingPersonalization.AggregateSource,
            startEpochMs=WalkingPersonalization.QueryStartFor(session).ToUnixTimeMilliseconds(),
            endEpochMs=DateTimeOffset.Parse(session.WalkingQueryEndUtc).ToUnixTimeMilliseconds(),goalSteps=goal,steps=goal,
            achievedAtEpochMs=now.ToUnixTimeMilliseconds(),queryComplete=true};
        Check(WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"exact native achievement accepted");
        Check(!WalkingEvidence.AcceptsAchievement(session,receipt,true,now),"debug mode cannot consume automatic reward receipt");
        receipt.queryComplete=false;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"partial receipt rejected");receipt.queryComplete=true;
        receipt.source="DEBUG_VIRTUAL";Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"virtual receipt cannot become real goal");
        receipt.source="HEALTH_CONNECT_PREFERRED";Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"since-start source cannot certify day-total target");
        receipt.source=WalkingPersonalization.AggregateSource;receipt.steps=goal-1;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"below-target receipt rejected");receipt.steps=goal;
        receipt.goalSteps=10000;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"changed goal rejected");receipt.goalSteps=goal;
        receipt.startEpochMs++;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"changed start rejected");receipt.startEpochMs--;
        receipt.endEpochMs++;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"changed end rejected");receipt.endEpochMs--;
        receipt.sessionId="previous";Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"old session receipt rejected");receipt.sessionId="walk";
        receipt.achievedAtEpochMs=0;Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"missing achievement time rejected");
        receipt.achievedAtEpochMs=now.AddSeconds(10).ToUnixTimeMilliseconds();Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"future achievement rejected");
        receipt.achievedAtEpochMs=now.AddSeconds(-1).ToUnixTimeMilliseconds();Check(!WalkingEvidence.AcceptsAchievement(session,receipt,false,now),"pre-session achievement rejected");
        receipt.achievedAtEpochMs=now.ToUnixTimeMilliseconds();
        Check(WalkingEvidence.AcceptsAchievement(session,receipt,false,now.AddDays(3)),"earned fixed-window receipt survives delayed app return");

        var result=new StepRangeSnapshot {requestId="query",queryStartEpochMs=receipt.startEpochMs,queryEndEpochMs=now.ToUnixTimeMilliseconds(),
            lastUpdatedEpochMs=now.ToUnixTimeMilliseconds(),count=goal,status="AVAILABLE",queryComplete=true,hasValue=true,
            source=WalkingPersonalization.AggregateSource};
        long start=result.queryStartEpochMs,end=result.queryEndEpochMs;
        Check(WalkingEvidence.AcceptsMissionQuery(session,false,"query",start,end,true,result,now),"normal day query accepted");
        Check(!WalkingEvidence.AcceptsMissionQuery(session,true,"query",start,end,true,result,now),"normal query arriving after debug toggle ignored");
        Check(!WalkingEvidence.MatchesQuery("old-query",start,end,result,now),"different request id ignored");
        result.queryEndEpochMs++;Check(!WalkingEvidence.MatchesQuery("query",start,end,result,now),"same id with different response interval ignored");result.queryEndEpochMs--;
        result.lastUpdatedEpochMs=end-1;Check(!WalkingEvidence.MatchesQuery("query",start,end,result,now),"stale response ignored");result.lastUpdatedEpochMs=end;
        var later=now.AddMinutes(5);long debugStart=DateTimeOffset.Parse(session.StartedUtc).ToUnixTimeMilliseconds();
        result.queryStartEpochMs=debugStart;result.queryEndEpochMs=later.ToUnixTimeMilliseconds();result.lastUpdatedEpochMs=result.queryEndEpochMs;result.source="synthetic.origin|1";
        Check(WalkingEvidence.AcceptsMissionQuery(session,true,"query",debugStart,result.queryEndEpochMs,false,result,later),"debug since-start query accepted while debug remains enabled");
        Check(!WalkingEvidence.AcceptsMissionQuery(session,false,"query",debugStart,result.queryEndEpochMs,false,result,later),"debug result arriving after normal toggle cannot complete personal target");
        service.ObserveMissionSteps("walk",goal,"synthetic.origin|1");
        Check(!WalkingEvidence.CanAutomaticallyComplete(service.Snapshot.Sessions.Single(),false),"persisted debug source cannot be relabelled as personal goal evidence");
        service.ObserveMissionSteps("walk",goal,receipt.source);
        Check(WalkingEvidence.CanAutomaticallyComplete(service.Snapshot.Sessions.Single(),false),"valid observed target can retry completion without another sensor read");
        Check(!WalkingEvidence.CanAutomaticallyComplete(service.Snapshot.Sessions.Single(),true),"debug virtual completion never becomes automatic");
        string beforeGrowth=StateCodec.Encode(service.Snapshot);store.Fail=true;
        Check(!service.TryCommitWalkingPracticeGrowth("walk") && StateCodec.Encode(service.Snapshot)==beforeGrowth,"automatic practice-end save failure leaves the stage, ledger and wallet uncommitted");
        store.Fail=false;
        Check(service.TryCommitWalkingPracticeGrowth("walk") && service.Snapshot.Coins==0
            && service.Snapshot.Sessions.Single().Status==ParticipationState.InProgress
            && service.GetPracticeGrowth("walk").Outcome==PracticeGrowthOutcome.Grown,"walking goal grows once before optional reflection without coins or final completion");
        string grown=CapstoneDesign.Plants.PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe);
        Check(service.TryCommitWalkingPracticeGrowth("walk") && CapstoneDesign.Plants.PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe)==grown,
            "repeated native goal receipt cannot grow the same practice twice");
        store.Fail=true;Check(!service.TryCompleteWalkingGoal("walk","synthetic mood","synthetic reflection draft") && service.Snapshot.Nutrient==0,"final completion save failure remains uncommitted");
        Check(service.Snapshot.Sessions.Single().Mood==null && service.Snapshot.Sessions.Single().Note==null,"failed reward save does not partially publish reflection");
        store.Fail=false;Check(service.TryCompleteWalkingGoal("walk","synthetic mood","synthetic reflection draft") && service.Snapshot.Coins==30
            && service.Snapshot.Sessions.Single().RewardAmount==30
            && CapstoneDesign.Plants.PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe)==grown,"retry atomically saves reflection and 30 coins without another growth");
        Check(service.Snapshot.Sessions.Single().Mood=="synthetic mood" && service.Snapshot.Sessions.Single().Note=="synthetic reflection draft","automatic completion atomically retains the drafted reflection");
        Check(service.TryCompleteWalkingGoal("walk") && service.Snapshot.Coins==30,"duplicate receipt does not grant more coins");
        Check(service.Snapshot.Sessions.Single().Note=="synthetic reflection draft","duplicate completion with no draft cannot erase saved reflection");
        var reopened=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(reopened.Open() && reopened.Snapshot.Coins==30 && reopened.Snapshot.Sessions.Single().Note=="synthetic reflection draft" && reopened.Snapshot.Sessions.Single().Mood=="synthetic mood","auto-completed reflection and coin award survive restart");
        reopened.Dispose();
        Check(!WalkingEvidence.AcceptsAchievement(service.Snapshot.Sessions.Single(),receipt,false,now),"completed session rejects stale receipt");
        Check(ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now,zone)=="2026-10-12","calendar completion suppresses reminder even before 4am cycle reset");
        Check(ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now.AddDays(1),zone)=="","previous-day completion does not suppress following day");
        Check(ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now.AddSeconds(-1),zone)=="","future completion not treated as current evidence after clock rollback");
        Check(service.BeginSession("daily-basic","course:P01",1)&&service.StartSession("daily-basic")&&service.CompletePracticeSession("daily-basic"),"Complete independent basic after additional walking mission");
        Check(service.Snapshot.Coins==80,"Independent basic completion adds another 50 coins");
        Check(DailyEmotionPolicy.Availability(service.Snapshot)==null&&ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now,zone)=="",
            "P/M completion does not suppress a reminder while the unlocked daily emotion mission remains unfinished");
        string emotionId=DailyEmotionPolicy.RecordId(service.CurrentCycleId);
        Check(service.BeginDailyEmotion(service.CurrentCycleId)&&service.SaveDailyEmotionDraft(emotionId,"평온함","synthetic reminder draft",0),"Prepare daily reminder draft");
        Check(ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now,zone)=="","An unfinished daily emotion draft still permits the reminder");
        string beforeEmotion=StateCodec.Encode(service.Snapshot);
        string emotionPlant=CapstoneDesign.Plants.PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe);
        store.Fail=true;Check(!service.CompleteDailyEmotion(emotionId,"평온함","synthetic reminder draft")&&ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now,zone)==""
            && StateCodec.Encode(service.Snapshot)==beforeEmotion,
            "Failed daily completion cannot suppress a pending reminder");store.Fail=false;
        Check(service.CompleteDailyEmotion(emotionId,"평온함","synthetic reminder draft")&&ActivityNotificationLogic.CompletedCalendarDay(service.Snapshot,now,zone)=="2026-10-12",
            "Successful third completion suppresses the current calendar-day reminder even before 04:00");
        Check(service.Snapshot.Coins==180 && service.Snapshot.PlantAppearance.Memos.Count==1 && service.GetPracticeGrowth(emotionId)==null
            && CapstoneDesign.Plants.PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe)==emotionPlant,
            "Third completion adds 100 coins and one memo without growth");
        string afterEmotion=StateCodec.Encode(service.Snapshot);
        Check(service.CompleteDailyEmotion(emotionId,"ignored","ignored") && StateCodec.Encode(service.Snapshot)==afterEmotion,
            "Repeated completion retains the reminder and exact memo/coin award");
        CheckPracticeWalkingWindow();
        WalkingDayRollover();
        Console.WriteLine("PASS "+checks+" activity notification integration assertions (synthetic data)");
    }

    static void CheckPracticeWalkingWindow()
    {
        const string id="synthetic-practice-walk";
        var store=new Store();var clock=new Clock();
        var service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open()&&service.RefreshCycle(Array.Empty<string>())&&service.SelectMbctProgram("8w"),"prepare P22 fixture");
        var definition=FocusMissionCatalog.Find("P22");
        var prepared=service.Snapshot;
        prepared.Sessions.Add(new ActivitySession {
            SessionId=id,MissionId=definition.Id,InstanceId=prepared.LastCycleId,SelectedUtc=now.AddMinutes(-1).ToString("O"),
            StartedUtc=now.AddMinutes(-1).ToString("O"),Status=ParticipationState.InProgress,
            FocusVersion=FocusMissionCatalog.Version,FocusOrder=22,FocusProgramId="8w",FocusRole=definition.Role,
            MissionTitleSnapshot=definition.Title,MissionDescriptionSnapshot=definition.Overview,
            FocusStepRecords=definition.Steps.Select((step,index)=>new FocusStepRecord {Step=index,Key=step.Key,Title=step.Title,Prompt=step.Body}).ToList()
        });
        store.Save(prepared);
        service.Dispose();
        service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open(),"open active P22 fixture");
        Check(!WalkingPersonalization.HasStepWindow(service.GetActivitySession(id))
            && !service.EnsureFocusPracticeWalkingTarget(id),"P22 cannot count before the walking choice is confirmed");
        store.Fail=true;
        Check(!service.ConfirmFocusStep(id,0,"걷기")&&!WalkingPersonalization.HasStepWindow(service.GetActivitySession(id)),
            "failed choice save cannot create a walking window");
        store.Fail=false;
        Check(service.ConfirmFocusStep(id,0,"걷기"),"confirm walking route");
        var session=service.GetActivitySession(id);
        var start=WalkingPersonalization.QueryStartFor(session);
        Check(session.WalkingGoalSteps==30&&start==now&&session.WalkingQueryEndUtc==null,
            "P22 starts a 30-step window at route confirmation rather than before the practice");
        string walkingStart=session.WalkingQueryStartUtc;
        int writes=store.Writes;
        Check(service.EnsureFocusPracticeWalkingTarget(id)&&store.Writes==writes,"reopening the active walking screen doesn't save or move the start");

        // A previously installed build had the same confirmation without the step window.
        var historical=service.Snapshot;
        var old=historical.Sessions.Single();
        old.WalkingGoalSteps=0;old.WalkingQueryStartUtc=old.WalkingQueryEndUtc=old.WalkingTargetBasis=null;
        store.Save(historical);
        service.Dispose();
        service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open()&&service.EnsureFocusPracticeWalkingTarget(id)&&service.GetActivitySession(id).WalkingQueryStartUtc==walkingStart,
            "old active walking choice resumes from its recorded time without a data migration");

        now=now.AddMinutes(1);
        long startMs=start.ToUnixTimeMilliseconds(),endMs=now.ToUnixTimeMilliseconds();
        var response=new StepRangeSnapshot {
            requestId="practice-query",queryStartEpochMs=startMs,queryEndEpochMs=endMs,lastUpdatedEpochMs=endMs,
            count=17,source=WalkingPersonalization.AggregateSource,hasValue=true,status="AVAILABLE",queryComplete=true
        };
        Check(service.PauseSession(id),"simulate background pause");
        session=service.GetActivitySession(id);
        Check(WalkingEvidence.AcceptsMissionQuery(session,false,response.requestId,startMs,endMs,true,response,now)
            &&!WalkingEvidence.AcceptsMissionQuery(session,true,response.requestId,startMs,endMs,true,response,now)
            &&!WalkingEvidence.AcceptsMissionQuery(session,false,"older-id",startMs,endMs,true,response,now),
            "a matching aggregate read during pause is accepted, while debug and stale reads are rejected");
        Check(service.ObserveMissionSteps(id,response.count,response.source),"save observed background steps");
        writes=store.Writes;
        Check(service.ObserveMissionSteps(id,17,response.source)&&service.ObserveMissionSteps(id,12,response.source)
            &&store.Writes==writes&&!service.ObserveMissionSteps(id,99,"DEBUG_VIRTUAL"),
            "duplicate, decreasing and virtual evidence cannot change the saved total");
        service.Dispose();
        service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open()&&service.ResumeSession(id)&&service.GetActivitySession(id).RealStepHighWater==17
            &&service.GetActivitySession(id).WalkingQueryStartUtc==walkingStart,
            "restart preserves the exact interval and steps");
        now=now.AddDays(1);
        Check(service.RefreshCycle(Array.Empty<string>(),out bool walkingDayChanged) && !walkingDayChanged
            && service.GetActivitySession(id).WalkingQueryStartUtc==walkingStart
            && service.GetActivitySession(id).RealStepHighWater==17,"P22's practice interval survives midnight without M15's daily reset");
        Check(service.ConfirmFocusStep(id,1)&&service.ConfirmFocusStep(id,2),"finish both movement slides");
        session=service.GetActivitySession(id);
        long stop=WalkingPersonalization.QueryEndFor(session,now.AddHours(1)).ToUnixTimeMilliseconds();
        Check(stop==now.ToUnixTimeMilliseconds()&&!WalkingEvidence.CanAutomaticallyComplete(session,false),
            "finishing movement caps catch-up reads and never auto-submits P22");
        response.queryEndEpochMs=response.lastUpdatedEpochMs=stop+1000;
        Check(!WalkingEvidence.AcceptsMissionQuery(session,false,response.requestId,startMs,stop+1000,true,response,now.AddSeconds(1)),
            "a delayed result extending beyond the walking window cannot inflate P22 progress");
        response.queryEndEpochMs=response.lastUpdatedEpochMs=stop;
        Check(WalkingEvidence.AcceptsMissionQuery(session,false,response.requestId,startMs,stop,true,response,now)
            &&service.ObserveMissionSteps(id,30,response.source),"finished walking window can still catch up as Health Connect syncs");
        Check(service.MoveFocusStep(id,0)&&service.ConfirmFocusStep(id,0,"앉아서 살피기"),"change the practice to seated");
        session=service.GetActivitySession(id);
        Check(!WalkingPersonalization.HasStepWindow(session)&&session.RealStepHighWater==0
            &&!WalkingEvidence.AcceptsMissionQuery(session,false,response.requestId,startMs,stop,true,response,now),
            "changing to seated clears the walk window and rejects queued results");
    }
    static void WalkingDayRollover()
    {
        now=DateTimeOffset.Parse("2026-10-12T23:59:00+09:00");
        var store=new Store(); var clock=new Clock();
        var service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open() && service.RefreshCycle(Array.Empty<string>()),"open rollover fixture");
        Check(service.BeginSession("overnight","free-mission:M15")
            && service.StartWalkingSession("overnight",WalkingPersonalization.Evaluate(null,now,zone))
            && service.ObserveMissionSteps("overnight",1200,WalkingPersonalization.AggregateSource)
            && service.PauseSession("overnight"),"persist paused 1200/3000 day-total mission");
        var old=service.GetActivitySession("overnight");
        var oldResult=new StepRangeSnapshot {requestId="late-old-day",status="AVAILABLE",queryComplete=true,hasValue=true,
            queryStartEpochMs=WalkingPersonalization.QueryStartFor(old).ToUnixTimeMilliseconds(),queryEndEpochMs=now.ToUnixTimeMilliseconds(),
            lastUpdatedEpochMs=now.ToUnixTimeMilliseconds(),count=3200,source=WalkingPersonalization.AggregateSource};
        string before=StateCodec.Encode(service.Snapshot),cycle=service.Snapshot.LastCycleId;
        now=now.AddMinutes(2);store.Fail=true;
        Check(!service.RefreshCycle(Array.Empty<string>(),out bool changed) && !changed && StateCodec.Encode(service.Snapshot)==before,
            "failed midnight save preserves old count/window and all ledgers atomically");
        store.Fail=false; service.Dispose();service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open() && service.RefreshCycle(Array.Empty<string>(),out changed) && changed,"cold restart retries midnight rollover");
        var current=service.GetActivitySession("overnight");
        Check(service.Snapshot.LastCycleId==cycle && current.SessionId==old.SessionId && current.InstanceId==old.InstanceId
            && current.Status==ParticipationState.Paused && current.WalkingGoalSteps==3000 && current.RealStepHighWater==0 && current.StepSource==""
            && WalkingPersonalization.QueryStartFor(current)==DateTimeOffset.Parse("2026-10-13T00:00:00+09:00"),
            "midnight uses today's count before the 4am reward cycle while preserving mission identity and goal");
        Check(!WalkingEvidence.AcceptsMissionQuery(current,false,oldResult.requestId,oldResult.queryStartEpochMs,oldResult.queryEndEpochMs,true,oldResult,now),
            "old-day result cannot overwrite today's zero or complete the carried mission");
        var staleReceipt=new WalkingAchievement {sessionId=old.SessionId,goalSteps=3000,steps=3200,queryComplete=true,
            startEpochMs=oldResult.queryStartEpochMs,endEpochMs=DateTimeOffset.Parse(old.WalkingQueryEndUtc).ToUnixTimeMilliseconds(),
            achievedAtEpochMs=oldResult.lastUpdatedEpochMs,source=WalkingPersonalization.AggregateSource};
        Check(!WalkingEvidence.AcceptsAchievement(current,staleReceipt,false,now),"receipt for superseded window cannot grant a new-day reward");
        int writes=store.Writes;
        Check(service.RefreshCycle(Array.Empty<string>(),out changed) && !changed && store.Writes==writes,"duplicate resume does not rewrite or reset today");
        Check(service.ObserveMissionSteps("overnight",800,WalkingPersonalization.AggregateSource)
            && service.RefreshCycle(Array.Empty<string>()) && service.GetActivitySession("overnight").RealStepHighWater==800,
            "today's 800 replaces yesterday's 1200 without mixing totals");
        now=now.AddHours(-2);
        Check(service.RefreshCycle(Array.Empty<string>(),out changed) && !changed && service.GetActivitySession("overnight").RealStepHighWater==800,
            "clock rollback never regresses the saved day");
        now=DateTimeOffset.Parse("2026-10-16T08:00:00+09:00");
        Check(service.RefreshCycle(Array.Empty<string>(),out changed) && changed
            && WalkingPersonalization.QueryStartFor(service.GetActivitySession("overnight"))==DateTimeOffset.Parse("2026-10-16T00:00:00+09:00"),
            "multiple absent days jump directly to current local day");
        Check(service.ObserveMissionSteps("overnight",3200,WalkingPersonalization.AggregateSource),"receive today's completed count");
        string earnedStart=service.GetActivitySession("overnight").WalkingQueryStartUtc;
        now=now.AddDays(1);
        Check(service.RefreshCycle(Array.Empty<string>(),out changed) && !changed
            && service.GetActivitySession("overnight").WalkingQueryStartUtc==earnedStart
            && service.GetActivitySession("overnight").RealStepHighWater==3200,"earned goal survives next-day delayed completion");
        store.Fail=true; before=StateCodec.Encode(service.Snapshot);
        Check(!service.CompletePracticeSession("overnight") && StateCodec.Encode(service.Snapshot)==before,"failed reward save is atomic after rollover");
        store.Fail=false;
        Check(service.CompletePracticeSession("overnight"),service.LastError);
        int coins=service.Snapshot.Coins,receipts=service.Snapshot.RewardReceipts.Count,growth=service.Snapshot.PracticeGrowthRecords.Count;
        Check(coins==30 && service.CompletePracticeSession("overnight") && service.TryCompleteWalkingGoal("overnight")
            && service.Snapshot.Coins==coins && service.Snapshot.RewardReceipts.Count==receipts
            && service.Snapshot.PracticeGrowthRecords.Count==growth,"repeated completion grants exactly one 30-coin reward and one growth receipt");
        service.Dispose();service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open() && service.RefreshCycle(Array.Empty<string>()) && service.CompletePracticeSession("overnight")
            && service.Snapshot.Coins==coins && service.Snapshot.PracticeGrowthRecords.Count==growth,"restart cannot duplicate rolled-over mission reward");
        service.Dispose();
        // Fixed practice windows do not follow M15's midnight rule.
        Check(GardenStateService.WalkingDayBoundary(new DateTime(2026,10,13),zone)==DateTimeOffset.Parse("2026-10-13T00:00:00+09:00"),
            "calendar boundary uses local timezone rather than UTC");
        var spring=TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),3,2,DayOfWeek.Sunday);
        var autumn=TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1,1,1,2,0,0),11,1,DayOfWeek.Sunday);
        var rule=TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026,1,1),new DateTime(2026,12,31),TimeSpan.FromHours(1),spring,autumn);
        var dst=TimeZoneInfo.CreateCustomTimeZone("Synthetic/DST",TimeSpan.FromHours(-5),"Synthetic/DST","Standard","Daylight",new[]{rule});
        Check((GardenStateService.WalkingDayBoundary(new DateTime(2026,3,9),dst)-GardenStateService.WalkingDayBoundary(new DateTime(2026,3,8),dst)).TotalHours==23,
            "spring day window is 23 hours rather than a fixed 24");
        Check((GardenStateService.WalkingDayBoundary(new DateTime(2026,11,2),dst)-GardenStateService.WalkingDayBoundary(new DateTime(2026,11,1),dst)).TotalHours==25,
            "autumn day window is 25 hours rather than a fixed 24");
    }
    class Clock:IClock {public DateTimeOffset UtcNow=>now;public TimeZoneInfo TimeZone=>zone;}
    class Store:IStateStore
    {
        GardenState value;public bool Fail;public int Writes;
        public GardenState Load()=>value==null?null:StateCodec.Clone(value);
        public void Save(GardenState state){if(Fail)throw new IOException("Synthetic save failure");value=StateCodec.Clone(state);Writes++;}
    }
}
