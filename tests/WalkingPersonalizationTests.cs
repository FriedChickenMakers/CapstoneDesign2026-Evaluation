using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;

class WalkingTests
{
    static int checks;
    static void Check(bool ok,string message){checks++;if(!ok)throw new Exception(message);}
    static DateTimeOffset Now=DateTimeOffset.Parse("2026-10-12T12:00:00+09:00");
    static TimeZoneInfo Zone=TimeZoneInfo.CreateCustomTimeZone("Synthetic/Korea",TimeSpan.FromHours(9),"Synthetic/Korea","Synthetic/Korea");
    static WalkingBaselineSnapshot Baseline(params long[] counts)
    {
        var midnight=DateTimeOffset.Parse("2026-10-12T00:00:00+09:00");
        return new WalkingBaselineSnapshot {status="AVAILABLE",queryComplete=true,lastUpdatedEpochMs=Now.ToUnixTimeMilliseconds(),
            queryEndEpochMs=midnight.ToUnixTimeMilliseconds(),days=counts.Select((n,i)=>new DailyStepBaseline {
                count=Math.Max(0,n),hasValue=n>=0,endEpochMs=midnight.AddDays(-i).ToUnixTimeMilliseconds()}).ToArray()};
    }
    static WalkingTarget Evaluate(WalkingBaselineSnapshot data)=>WalkingPersonalization.Evaluate(data,Now,Zone);
    static void Main()
    {
        Check(Evaluate(null).GoalSteps==3000,"missing snapshot uses the 3000-step default");
        var low=Baseline(2100,2900,2600,2300,2800);
        Check(Evaluate(low).GoalSteps==5000 && Evaluate(low).UsedBaseline,"low baseline gets 5000");
        Check(Evaluate(Baseline(11000,10500,13000,16000,10000)).GoalSteps==10000,"active user capped at 10000");
        Check(Evaluate(Baseline(6200,6400,6800,7300,7500)).GoalSteps==7000,"middle activity gets rounded median");
        Check(Evaluate(Baseline(7000,7000,7000,7000,99999)).GoalSteps==7000,"outlier does not dominate median");
        Check(!Evaluate(Baseline(9000,9000,9000,9000)).UsedBaseline,"at least five observed days");
        Check(!Evaluate(Baseline(9000,9000,9000,9000,-1,-1,-1)).UsedBaseline,"missing days do not count as zero");
        Check(Evaluate(Baseline(0,0,0,0,0)).UsedBaseline,"recorded zero is valid unlike missing");
        var stale=Baseline(10000,10000,10000,10000,10000);stale.lastUpdatedEpochMs-=7*3600000;
        Check(!Evaluate(stale).UsedBaseline,"query older than six hours is not fresh");
        stale.lastUpdatedEpochMs=Now.AddDays(1).ToUnixTimeMilliseconds();Check(!Evaluate(stale).UsedBaseline,"future query rejected");
        var partial=Baseline(10000,10000,10000,10000,10000);partial.queryComplete=false;
        Check(!Evaluate(partial).UsedBaseline,"partial query cannot tune goal");
        partial.queryComplete=true;partial.status="PERMISSION_DENIED";Check(!Evaluate(partial).UsedBaseline,"denied query uses default");
        var noRecent=Baseline(10000,10000,10000,10000,10000);foreach(var day in noRecent.days)day.endEpochMs-=4*86400000L;
        Check(!Evaluate(noRecent).UsedBaseline,"old valid days do not pretend activity is recent");
        var duplicates=Baseline(10000,10000,10000,10000,10000);duplicates.days[4].endEpochMs=duplicates.days[0].endEpochMs;
        Check(!Evaluate(duplicates).UsedBaseline,"duplicate daily buckets cannot fill baseline");
        var sleep=Baseline(10000,10000,10000,10000,10000);
        sleep.sleep=new HealthMetricSnapshot {status="AVAILABLE",hasValue=true,queryComplete=true,value=300,
            measuredAtEpochMs=Now.AddHours(-4).ToUnixTimeMilliseconds()};
        Check(Evaluate(sleep).GoalSteps==8000 && Evaluate(sleep).ReducedForSleep,"short recorded sleep reduces goal 20 percent");
        sleep.sleep.value=360;Check(Evaluate(sleep).GoalSteps==10000,"six hours is not reduced");
        sleep.sleep.value=0;Check(!Evaluate(sleep).ReducedForSleep,"invalid zero sleep not treated as no sleep");
        sleep.sleep.value=300;sleep.sleep.hasValue=false;Check(!Evaluate(sleep).ReducedForSleep,"absent sleep is not short sleep");
        sleep.sleep.hasValue=true;sleep.sleep.status="PARTIAL";Check(!Evaluate(sleep).ReducedForSleep,"partial sleep cannot reduce goal");
        sleep.sleep.status="AVAILABLE";sleep.sleep.measuredAtEpochMs=Now.AddHours(-37).ToUnixTimeMilliseconds();
        Check(!Evaluate(sleep).ReducedForSleep,"stale sleep cannot change goal");
        sleep.sleep.measuredAtEpochMs=Now.AddHours(1).ToUnixTimeMilliseconds();Check(!Evaluate(sleep).ReducedForSleep,"future sleep rejected");
        var target=Evaluate(low);
        Check(DateTimeOffset.Parse(target.QueryStartUtc)==DateTimeOffset.Parse("2026-10-12T00:00:00+09:00"),"today includes pre-start steps");
        var transitionTime = new DateTime(1,1,1,2,0,0);
        var dstRule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026,1,1),new DateTime(2026,12,31),
            TimeSpan.FromHours(1),TimeZoneInfo.TransitionTime.CreateFixedDateRule(transitionTime,3,8),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(transitionTime,11,1));
        var ny=TimeZoneInfo.CreateCustomTimeZone("Synthetic/Eastern",TimeSpan.FromHours(-5),
            "Synthetic Eastern","Synthetic Standard","Synthetic Daylight",new[]{dstRule});
        var spring=WalkingPersonalization.Evaluate(null,DateTimeOffset.Parse("2026-03-08T12:00:00-04:00"),ny);
        var fall=WalkingPersonalization.Evaluate(null,DateTimeOffset.Parse("2026-11-01T12:00:00-05:00"),ny);
        Check((DateTimeOffset.Parse(spring.QueryEndUtc)-DateTimeOffset.Parse(spring.QueryStartUtc)).TotalHours==23,"DST spring day is 23 hours");
        Check((DateTimeOffset.Parse(fall.QueryEndUtc)-DateTimeOffset.Parse(fall.QueryStartUtc)).TotalHours==25,"DST fall day is 25 hours");

        var store=new MemoryStore();var clock=new TestClock();var service=new GardenStateService(store,clock,new DemoBalanceConfig());
        Check(service.Open() && service.RefreshCycle(new string[0]),"open garden");
        Check(service.BeginSession("synthetic-walk","free-mission:M15") && service.StartWalkingSession("synthetic-walk",target),"start personalized activity");
        target.GoalSteps=10000;Check(service.Snapshot.Sessions[0].WalkingGoalSteps==5000,"target detached from caller");
        Check(service.StartWalkingSession("synthetic-walk",target) && service.Snapshot.Sessions[0].WalkingGoalSteps==5000,"active target never changes");
        Check(WalkingPersonalization.QueryStartFor(service.Snapshot.Sessions[0])<DateTimeOffset.Parse(service.Snapshot.Sessions[0].StartedUtc),"query includes steps before starting");
        Check(WalkingPersonalization.QueryEndFor(service.Snapshot.Sessions[0],Now.AddDays(2))==DateTimeOffset.Parse("2026-10-13T00:00:00+09:00"),"next-day steps excluded from frozen target");
        service.ObserveMissionSteps("synthetic-walk",4999,WalkingPersonalization.AggregateSource);
        Check(!service.TryCompleteWalkingGoal("synthetic-walk") && service.Snapshot.Nutrient==0,"below target not completed");
        service.ObserveMissionSteps("synthetic-walk",5000,WalkingPersonalization.AggregateSource);
        store.Fail=true;Check(!service.TryCompleteWalkingGoal("synthetic-walk") && service.Snapshot.Nutrient==0,"failed save never commits reward");
        store.Fail=false;Check(service.TryCompleteWalkingGoal("synthetic-walk") && service.Snapshot.Nutrient==30,"observed target auto-completes and grants the additional mission reward");
        Check(service.Snapshot.Sessions[0].Status==ParticipationState.RewardCommitted,"automatic completion is durable session result");
        Check(service.TryCompleteWalkingGoal("synthetic-walk") && service.Snapshot.Nutrient==30,"duplicate automatic completion idempotent");
        service=new GardenStateService(store,clock,new DemoBalanceConfig());Check(service.Open(),"reopen");
        Check(service.Snapshot.Sessions[0].WalkingGoalSteps==5000 && service.TryCompleteWalkingGoal("synthetic-walk") && service.Snapshot.Nutrient==30,"target and receipt survive restart");
        string completedState=StateCodec.Encode(service.Snapshot);
        Check(!service.BeginSession("repeat","free-mission:M15") && StateCodec.Encode(service.Snapshot)==completedState,"second same-day additional mission is rejected without changing prior reward or records");
        Check(service.AdvancePreviewDay(),"legacy walking uses the next unclaimed day");
        Check(service.BeginSession("legacy","free-mission:M15") && service.StartSession("legacy"),"legacy session starts through old contract");
        var legacy=service.Snapshot.Sessions.Last();
        Check(WalkingPersonalization.TargetFor(legacy)==300 && WalkingPersonalization.QueryStartFor(legacy)==DateTimeOffset.Parse(legacy.StartedUtc),"legacy keeps old goal and interval");
        service.ObserveMissionSteps("legacy",299);Check(!service.TryCompleteWalkingGoal("legacy"),"legacy threshold preserved");
        service.ObserveMissionSteps("legacy",300);Check(service.TryCompleteWalkingGoal("legacy"),"legacy completes at 300");
        var encoded=StateCodec.Encode(service.Snapshot);var decoded=StateCodec.Decode(encoded);
        Check(decoded.Sessions[0].WalkingGoalSteps==5000 && decoded.Sessions.Last().WalkingGoalSteps==0,"serialization preserves both generations");
        Check(service.AdvancePreviewDay(),"invalid target test uses an unclaimed day");
        var invalid=Evaluate(low);invalid.GoalSteps=50001;
        Check(service.BeginSession("invalid","free-mission:M15") && !service.StartWalkingSession("invalid",invalid),"invalid goal rejected atomically");
        Check(service.Snapshot.Sessions.Last().Status==ParticipationState.Selected,"invalid start did not modify state");
        int selectionsBefore=service.Snapshot.Sessions.Count;
        int nutrientsBefore=service.Snapshot.Nutrient;
        store.Fail=true;Check(!service.CancelSelection("invalid") && service.Snapshot.Sessions.Count==selectionsBefore,"failed cancellation preserves selected activity");
        store.Fail=false;Check(service.CancelSelection("invalid") && service.Snapshot.Sessions.Count==selectionsBefore-1,"unstarted selection can be discarded");
        Check(service.Snapshot.Nutrient==nutrientsBefore,"selection cancellation grants no reward");
        service=new GardenStateService(store,clock,new DemoBalanceConfig());Check(service.Open() && !service.Snapshot.Sessions.Any(x=>x.SessionId=="invalid"),"selection cancellation survives reload");
        Check(service.BeginSession("different","free-mission:M01"),"discarding introduction unlocks another activity choice");
        Check(service.StartSession("different") && !service.CancelSelection("different"),"started participation cannot be silently discarded");
        Check(service.PauseSession("different") && !service.CancelSelection("different"),"paused participation retains its history");
        Check(service.EndParticipation("different") && !service.CancelSelection("different"),"ended history cannot be discarded");
        Check(!service.CancelSelection("synthetic-walk"),"rewarded history cannot be discarded");
        PracticeSensorWindowGuards();
        PracticeSensorProgress();
        PracticeSensorPersistenceAndLegacyHandoff();
        Console.WriteLine("PASS "+checks+" walking personalization assertions (synthetic data)");
    }
    const string PracticeId="synthetic-practice-walk";
    static void RejectPracticeUpdate(PracticeFixture fixture,Func<bool> update,string reason)
    {
        string before=StateCodec.Encode(fixture.Service.Snapshot);int saves=fixture.Store.Saves;
        Check(!update(),reason+": rejected");
        Check(StateCodec.Encode(fixture.Service.Snapshot)==before && fixture.Store.Saves==saves,
            reason+": leaves the full state and store untouched");
    }
    static void PracticeSensorWindowGuards()
    {
        using(var fixture=new PracticeFixture(selected:true))
        {
            Check(fixture.Service.GetActivePracticeWalk()==null,"selected P22 is absent from live polling");
            RejectPracticeUpdate(fixture,()=>fixture.Service.ObservePracticeWalkSteps(PracticeId,Now.ToUnixTimeMilliseconds(),10),
                "a selected, unstarted P22 cannot receive sensor steps");
        }
        using(var fixture=new PracticeFixture())
        {
            var service=fixture.Service;
            Check(service.GetActivePracticeWalk()==null,"unconfirmed P22 is absent from live polling");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,Now.ToUnixTimeMilliseconds(),10),
                "unconfirmed P22 cannot receive sensor steps");
            Check(service.SaveFocusDraft(PracticeId,0,"걷기"),"save unconfirmed walking choice");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,Now.ToUnixTimeMilliseconds(),10),
                "a walking draft cannot receive sensor steps");
            fixture.ConfirmWalk();long start=fixture.Start;
            long reads=service.SnapshotReads;
            var active=service.GetActivePracticeWalk();
            Check(active!=null&&active.SessionId==PracticeId&&service.SnapshotReads==reads,
                "live polling reads the confirmed walking session without copying full state history");
            active.RealStepHighWater=999;active.FocusStepRecords[0].Value="synthetic detached choice";
            Check(service.GetActivePracticeWalk().RealStepHighWater==0
                && service.GetActivePracticeWalk().FocusStepRecords[0].Value=="걷기",
                "active walking lookup returns a detached session and nested focus records");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps("synthetic-unknown-session",start,10),
                "unknown session cannot receive sensor steps");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,start-1,10),
                "a preceding window cannot update current P22");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,start+1,10),
                "a later window cannot update current P22");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,start,-1),
                "negative cumulative sensor count is invalid");
            Check(service.BeginSession("synthetic-daily-walk","free-mission:M15")
                && service.StartWalkingSession("synthetic-daily-walk",Evaluate(null)),"start independent M15");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps("synthetic-daily-walk",start,10),
                "M15 cannot consume practice sensor counts");
            Check(service.ObserveMissionSteps("synthetic-daily-walk",20,"legacy")
                && service.ObserveMissionSteps("synthetic-daily-walk",8,WalkingPersonalization.AggregateSource)
                && service.GetActivitySession("synthetic-daily-walk").RealStepHighWater==8,
                "M15 retains its existing source replacement behavior");
            Check(service.ConfirmFocusStep(PracticeId,1)&&service.ConfirmFocusStep(PracticeId,2),"close P22 movement window");
            Check(service.GetActivePracticeWalk()==null,"closed movement window stops live polling");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,start,30),
                "closed movement window rejects delayed sensor events");
        }
        using(var fixture=new PracticeFixture())
        {
            Check(fixture.Service.ConfirmFocusStep(PracticeId,0,"앉아서 살피기"),"confirm seated P22 route");
            Check(fixture.Service.GetActivePracticeWalk()==null,"seated route is absent from live polling");
            RejectPracticeUpdate(fixture,()=>fixture.Service.ObservePracticeWalkSteps(PracticeId,Now.ToUnixTimeMilliseconds(),10),
                "seated P22 cannot receive sensor steps");
        }
        using(var fixture=new PracticeFixture())
        {
            fixture.ConfirmWalk();long start=fixture.Start;
            Check(fixture.Service.EndFocusParticipation(PracticeId),"end walking participation before window completes");
            Check(fixture.Service.GetActivePracticeWalk()==null,"ended walking participation stops live polling");
            RejectPracticeUpdate(fixture,()=>fixture.Service.ObservePracticeWalkSteps(PracticeId,start,30),
                "ended P22 rejects delayed sensor events even with an unclosed window");
        }
    }
    static void PracticeSensorProgress()
    {
        using(var fixture=new PracticeFixture())
        {
            fixture.ConfirmWalk();var service=fixture.Service;long start=fixture.Start;
            Check(service.ObservePracticeWalkSteps(PracticeId,start,0)
                && service.GetActivitySession(PracticeId).StepSource==WalkingPersonalization.StepSensorSource,
                "zero-count sensor baseline selects the independent Android sensor source");
            Check(service.ObservePracticeWalkSteps(PracticeId,start,1)
                && service.ObservePracticeWalkSteps(PracticeId,start,2)
                && service.GetActivitySession(PracticeId).RealStepHighWater==2,
                "successive cumulative counts replace the high-water mark rather than sum events");
            string saved=StateCodec.Encode(service.Snapshot);int saves=fixture.Store.Saves;
            Check(service.ObservePracticeWalkSteps(PracticeId,start,2)
                && service.ObservePracticeWalkSteps(PracticeId,start,1)
                && StateCodec.Encode(service.Snapshot)==saved && fixture.Store.Saves==saves,
                "duplicate and lower sensor events are no-write idempotent successes");
            Check(service.PauseSession(PracticeId)&&service.ObservePracticeWalkSteps(PracticeId,start,5)
                && service.GetActivePracticeWalk().RealStepHighWater==5&&service.ResumeSession(PracticeId),
                "active paused practice accepts cumulative background sensor progress");
            Check(service.ObservePracticeWalkSteps(PracticeId,start,long.MaxValue)
                && service.GetActivitySession(PracticeId).RealStepHighWater==30,
                "new sensor counts cap at the thirty-step practice goal without overflow");
            Check(service.GetActivitySession(PracticeId).Status==ParticipationState.InProgress
                && service.GetActivitySession(PracticeId).InstructionStep==1
                && service.Snapshot.Nutrient==0&&service.Snapshot.PracticeGrowthRecords.Count==0,
                "reaching the P22 step guide never advances practice, completes it or awards growth");
            fixture.Reload();service=fixture.Service;
            Check(service.GetActivitySession(PracticeId).RealStepHighWater==30
                && service.GetActivitySession(PracticeId).StepSource==WalkingPersonalization.StepSensorSource
                && fixture.Start==start,"sensor source, progress and exact window survive restart");
            RejectPracticeUpdate(fixture,()=>service.ObserveMissionSteps(PracticeId,99,WalkingPersonalization.AggregateSource),
                "Health Connect cannot replace selected sensor progress after reload");
            Check(service.MoveFocusStep(PracticeId,0)&&service.ConfirmFocusStep(PracticeId,0,"앉아서 살피기"),
                "changing to seated ends and clears the old sensor window");
            Check(service.GetActivitySession(PracticeId).RealStepHighWater==0
                && service.GetActivitySession(PracticeId).StepSource=="","seated route clears only its superseded walking progress");
            fixture.Clock.Time=fixture.Clock.Time.AddSeconds(1);
            Check(service.MoveFocusStep(PracticeId,0)&&service.ConfirmFocusStep(PracticeId,0,"걷기")&&fixture.Start>start,
                "a reselected walking route captures a new window identity");
            RejectPracticeUpdate(fixture,()=>service.ObservePracticeWalkSteps(PracticeId,start,30),
                "queued sensor events for superseded walking choice are rejected");
            Check(service.ObservePracticeWalkSteps(PracticeId,fixture.Start,4)
                && service.GetActivitySession(PracticeId).RealStepHighWater==4,"new walking window counts independently");
        }
    }
    static void PracticeSensorPersistenceAndLegacyHandoff()
    {
        using(var fixture=new PracticeFixture())
        {
            fixture.ConfirmWalk();var service=fixture.Service;long start=fixture.Start;
            Check(service.ObserveMissionSteps(PracticeId,17,WalkingPersonalization.AggregateSource),"load legacy HC progress");
            string before=StateCodec.Encode(service.Snapshot);int saves=fixture.Store.Saves;
            fixture.Store.Fail=true;
            Check(!service.ObservePracticeWalkSteps(PracticeId,start,4)
                && !string.IsNullOrEmpty(service.LastError)
                && StateCodec.Encode(service.Snapshot)==before&&StateCodec.Encode(fixture.Store.Load())==before
                && fixture.Store.Saves==saves,"failed source handoff leaves HC source and progress durable and retryable");
            fixture.Store.Fail=false;fixture.Reload();service=fixture.Service;
            Check(service.ObservePracticeWalkSteps(PracticeId,start,4)
                && service.GetActivitySession(PracticeId).RealStepHighWater==17
                && service.GetActivitySession(PracticeId).StepSource==WalkingPersonalization.StepSensorSource,
                "sensor handoff after reload preserves HC high-water without adding the counts");
            RejectPracticeUpdate(fixture,()=>service.ObserveMissionSteps(PracticeId,25,WalkingPersonalization.AggregateSource),
                "delayed HC cannot reclaim source ownership or alter handed-off progress");
            Check(service.ObservePracticeWalkSteps(PracticeId,start,19)
                && service.GetActivitySession(PracticeId).RealStepHighWater==19,
                "sensor only advances once its own count exceeds preserved HC progress");
            before=StateCodec.Encode(service.Snapshot);fixture.Store.Fail=true;
            Check(!service.ObservePracticeWalkSteps(PracticeId,start,25)
                && StateCodec.Encode(service.Snapshot)==before&&StateCodec.Encode(fixture.Store.Load())==before,
                "failed sensor increase changes neither the memory snapshot nor persistence");
            fixture.Store.Fail=false;
            Check(service.ObservePracticeWalkSteps(PracticeId,start,25),"retry the same sensor increase");
            fixture.Reload();service=fixture.Service;saves=fixture.Store.Saves;
            Check(service.GetActivitySession(PracticeId).RealStepHighWater==25
                && service.ObservePracticeWalkSteps(PracticeId,start,25)&&fixture.Store.Saves==saves,
                "successful sensor retry persists once and replay after restart does not write again");
        }
        using(var fixture=new PracticeFixture())
        {
            fixture.ConfirmWalk();long start=fixture.Start;
            Check(fixture.Service.ObserveMissionSteps(PracticeId,75,WalkingPersonalization.AggregateSource)
                && fixture.Service.ObservePracticeWalkSteps(PracticeId,start,100)
                && fixture.Service.GetActivitySession(PracticeId).RealStepHighWater==75,
                "sensor cap never erases an older HC total already larger than thirty");
            fixture.Reload();
            Check(fixture.Service.GetActivitySession(PracticeId).RealStepHighWater==75
                && fixture.Service.ObservePracticeWalkSteps(PracticeId,start,0)
                && fixture.Service.GetActivitySession(PracticeId).RealStepHighWater==75,
                "larger legacy high-water survives reload and a restarted sensor baseline");
        }
    }
    sealed class PracticeClock:IClock
    {
        public DateTimeOffset Time=Now;
        public DateTimeOffset UtcNow=>Time;
        public TimeZoneInfo TimeZone=>Zone;
    }
    sealed class PracticeFixture:IDisposable
    {
        public readonly MemoryStore Store=new MemoryStore();
        public readonly PracticeClock Clock=new PracticeClock();
        public GardenStateService Service;
        public PracticeFixture(bool selected=false)
        {
            Service=new GardenStateService(Store,Clock,new DemoBalanceConfig());
            Check(Service.Open()&&Service.RefreshCycle(Array.Empty<string>())&&Service.SelectMbctProgram("8w"),
                "prepare synthetic P22 fixture");
            var definition=FocusMissionCatalog.Find("P22");var prepared=Service.Snapshot;
            prepared.Sessions.Add(new ActivitySession {
                SessionId=PracticeId,MissionId=definition.Id,InstanceId=prepared.LastCycleId,
                SelectedUtc=Clock.Time.AddMinutes(-1).ToString("O"),
                StartedUtc=selected?null:Clock.Time.AddMinutes(-1).ToString("O"),
                Status=selected?ParticipationState.Selected:ParticipationState.InProgress,
                FocusVersion=FocusMissionCatalog.Version,FocusOrder=22,FocusProgramId="8w",FocusRole=definition.Role,
                MissionTitleSnapshot=definition.Title,MissionDescriptionSnapshot=definition.Overview,
                FocusStepRecords=definition.Steps.Select((step,index)=>new FocusStepRecord {
                    Step=index,Key=step.Key,Title=step.Title,Prompt=step.Body}).ToList()
            });
            Store.Save(prepared);Reload();
        }
        public long Start=>DateTimeOffset.Parse(Service.GetActivitySession(PracticeId).WalkingQueryStartUtc).ToUnixTimeMilliseconds();
        public void ConfirmWalk()=>Check(Service.ConfirmFocusStep(PracticeId,0,"걷기"),"confirm synthetic walking route");
        public void Reload()
        {
            Service.Dispose();Service=new GardenStateService(Store,Clock,new DemoBalanceConfig());
            Check(Service.Open(),"reopen synthetic P22 fixture: "+Service.LastError);
        }
        public void Dispose()=>Service.Dispose();
    }
    class TestClock:IClock {public DateTimeOffset UtcNow=>Now;public TimeZoneInfo TimeZone=>Zone;}
    class MemoryStore:IStateStore
    {
        GardenState value;public bool Fail;public int Saves;
        public GardenState Load()=>value==null?null:StateCodec.Clone(value);
        public void Save(GardenState state){if(Fail)throw new IOException("Synthetic save failure");value=StateCodec.Clone(state);Saves++;}
    }
}
