using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using CapstoneDesign.Runtime.LocalState;

sealed class BasicSkipClock:IClock
{
    public DateTimeOffset Time=DateTimeOffset.Parse("2030-03-20T12:00:00Z");
    public DateTimeOffset UtcNow=>Time;
    public TimeZoneInfo TimeZone=>TimeZoneInfo.Utc;
}
sealed class BasicSkipStore:IStateStore
{
    public GardenState State;public bool Fail;
    public GardenState Load()=>State==null?null:StateCodec.Clone(State);
    public void Save(GardenState state){if(Fail)throw new IOException("Synthetic basic skip save failure");State=StateCodec.Clone(state);}
}
static class FocusBasicSkipRecommendationTests
{
    static int assertions,identity;
    static readonly DateTimeOffset Now=DateTimeOffset.Parse("2030-03-20T12:00:00Z");
    static void Check(bool value,string reason){assertions++;if(!value)throw new Exception(reason);}
    static void Near(double actual,double expected,string reason)=>Check(Math.Abs(actual-expected)<.00000001,reason+"; expected "+expected+", got "+actual);
    static string Id(string code)=>"free-mission:"+code;
    static GardenState State(params ActivitySession[] sessions)
    {var state=new GardenState {LastCycleId="2030-03-20"};state.Sessions.AddRange(sessions);return state;}
    static ActivitySession Skip(string code,string key,string context=FocusBasicSkipPolicy.Step,int version=FocusMissionCatalog.Version,DateTimeOffset? ended=null,params string[] choices)
    {
        var definition=FocusMissionCatalog.Find(code,version);var at=ended??Now;var started=at.AddMinutes(-10);
        int current=Array.FindIndex(definition.Steps,step=>step.Key==key);
        if(current<0)throw new Exception("Unknown synthetic step "+code+":"+key);
        var session=new ActivitySession {SessionId="synthetic-basic-skip-"+(++identity),MissionId=definition.Id,
            FocusVersion=version,FocusRole=definition.Role,FocusProgramId="8w",FocusOrder=int.Parse(code.Substring(1)),
            Status=ParticipationState.Ended,FocusEndReason="skipped",FocusSkipContext=context,InstructionStep=current,
            SelectedUtc=started.AddSeconds(-1).ToString("O"),StartedUtc=started.ToString("O"),EndedUtc=at.ToString("O"),
            FocusStepRecords=definition.Steps.Select((step,index)=>new FocusStepRecord {Step=index,Key=step.Key,Title=step.Title,Prompt=step.Body,
                Value="",ConfirmedUtc=index<current?started.AddSeconds(index+1).ToString("O"):null}).ToList()};
        for(int i=0;i<choices.Length;i+=2)Choice(session,choices[i],choices[i+1]);
        return session;
    }
    static FocusStepRecord Record(ActivitySession session,string key)=>session.FocusStepRecords.Single(record=>record.Key==key);
    static void Choice(ActivitySession session,string key,string value)
    {var record=Record(session,key);record.Value=value;record.Skipped=string.IsNullOrEmpty(value);record.UpdatedUtc=DateTimeOffset.Parse(session.StartedUtc).AddSeconds(record.Step+1).ToString("O");}
    static void Target(string code,string key,string target,params string[] choices)
    {var session=Skip(code,key,choices:choices);Check(FocusBasicSkipPolicy.TargetFor(session)==(target==null?null:Id(target)),code+":"+key+" targets only "+(target??"no activity"));}
    static string Serialized(GardenState state)
    {using(var writer=new StringWriter()){new XmlSerializer(typeof(GardenState)).Serialize(writer,state);return writer.ToString();}}
    static void Main()
    {
        ExactMappings();GuidedAndHistoricalContext();ChoiceEvidence();Eligibility();DecayAndDeduplication();RankingBoundaries();PersistenceAndRetry();
        Console.WriteLine("Focus basic skip recommendations: "+assertions+" assertions PASS");
    }
    static void ExactMappings()
    {
        Target("P08","feeling","M07");Target("P08","breath","M17");Target("P08","finish",null);
        Target("P10","breath","M17");Target("P10","awareness",null);Target("P10","expand",null);Target("P10","ready",null);
        Target("P11","breath","M17");Target("P11","return","M17");Target("P11","thought",null);Target("P11","notice",null);
        Target("P13","before","M07");Target("P13","after","M07");Target("P13","breath","M17");Target("P13","awareness",null);Target("P13","expand",null);
        Target("P15","breath","M17");Target("P15","prepare",null);Target("P15","kindness",null);
        Target("P17","breath","M17");Target("P17","awareness",null);Target("P17","expand",null);
        foreach(var pair in new[]{new[]{"물 마시기","M03"},new[]{"쉬기","M09"},new[]{"창밖 보기","M02"}})
            foreach(string key in new[]{"activity","action"})Target("P17",key,pair[1],"activity",pair[0]);
        foreach(var pair in new[]{new[]{"음료","M03"},new[]{"음악","M08"},new[]{"햇볕",null},new[]{"다른 경험",null}})
            foreach(string key in new[]{"experience","observe"})Target("P12",key,pair[1],"experience",pair[0]);
        Target("P12","notice",null,"experience","음료");
        foreach(string code in new[]{"P14","P18","P20","P21","P27","P28"})
        {
            Target(code,"activity","M17","activity","호흡");Target(code,"practice","M17","activity","호흡");
            Target(code,"activity",null);Target(code,"practice",null);
            foreach(string choice in FocusMissionCatalog.Find(code).Steps.Single(step=>step.Key=="activity").Options.Where(value=>value!="호흡"))
                Target(code,"practice",null,"activity",choice);
        }
        Target("P14","preference",null,"activity","호흡");Target("P18","notice",null,"activity","호흡");
        Target("P20","action",null,"activity","호흡");Target("P21","save",null,"activity","호흡");
        Target("P27","trigger",null);Target("P27","wait",null,"activity","호흡");Target("P27","notice",null,"activity","호흡");
        foreach(string key in new[]{"activity","contact","move"})
        {Target("P22",key,"M15","activity","걷기");Target("P22",key,null,"activity","앉아서 살피기");Target("P22",key,null);}
        Target("P22","notice",null,"activity","걷기");
        Target("P28","next-activity","M10");Target("P28","time","M10");Target("P28","review",null,"activity","호흡");
        Check(FocusBasicSkipPolicy.TargetFor(Skip("P28","review",FocusBasicSkipPolicy.PlanReview))==Id("M10"),"P28 future-plan review maps to planning");
        foreach(string code in new[]{"P02","P03","P06","P09","P16","P19","P23","P24","P25","P26"})
        {
            var definition=FocusMissionCatalog.Find(code);
            foreach(var step in definition.Steps)Target(code,step.Key,null);
        }
    }
    static void GuidedAndHistoricalContext()
    {
        foreach(int version in new[]{FocusMissionCatalog.GuidedVersion,FocusMissionCatalog.Version})
        {
            foreach(var pair in new[]{new[]{"P01","M17"},new[]{"P04","M03"},new[]{"P05","M17"}})
            {
                var session=Skip(pair[0],"practice",FocusBasicSkipPolicy.GuidedPractice,version);
                Check(FocusBasicSkipPolicy.TargetFor(session)==Id(pair[1]),"guided practice maps directly "+pair[0]+" v"+version);
                foreach(string context in new[]{FocusBasicSkipPolicy.Overview,FocusBasicSkipPolicy.Reflection,FocusBasicSkipPolicy.Step,null,"unknown"})
                {session.FocusSkipContext=context;Check(FocusBasicSkipPolicy.TargetFor(session)==null,"guided nonpractice or missing context is neutral "+pair[0]+" "+context);}
            }
            var chosen=Skip("P07","practice",FocusBasicSkipPolicy.GuidedPractice,version,choices:new[]{"practice","호흡"});
            Check(FocusBasicSkipPolicy.TargetFor(chosen)==Id("M17"),"guided current breathing choice maps without waiting for practice completion");
            foreach(string choice in new[]{"", "몸의 접촉", "주변 소리", "synthetic breathing text"})
            {Choice(chosen,"practice",choice);Check(FocusBasicSkipPolicy.TargetFor(chosen)==null,"guided unknown/unmapped choice neutral: "+choice);}
            Choice(chosen,"practice","호흡");chosen.FocusSkipContext=FocusBasicSkipPolicy.Reflection;
            Check(FocusBasicSkipPolicy.TargetFor(chosen)==null,"guided P07 reflection does not reuse previous breathing choice");
        }
        foreach(int version in new[]{FocusMissionCatalog.Version2,FocusMissionCatalog.TextureVersion})
        {
            foreach(var row in new[]{new[]{"P01","breath","M17"},new[]{"P04","drink","M03"},new[]{"P05","breath","M17"},new[]{"P05","return","M17"}})
                Check(FocusBasicSkipPolicy.TargetFor(Skip(row[0],row[1],version:version))==Id(row[2]),"historical saved step retains exact meaning "+row[0]+":"+row[1]+" v"+version);
            var choice=Skip("P07","practice",version:version,choices:new[]{"activity","호흡"});
            Check(FocusBasicSkipPolicy.TargetFor(choice)==Id("M17"),"historical P07 reads confirmed selected practice");
            choice.FocusSkipContext=null;Near(FocusBasicSkipPolicy.PenaltyFor(State(choice),Id("M17"),Now),0,"old historical skip without captured context stays neutral");
        }
        var overview=Skip("P08","feeling",FocusBasicSkipPolicy.Overview);
        Check(FocusBasicSkipPolicy.TargetFor(overview)==null,"back to basic overview cannot masquerade as its retained current step");
        var ended=Skip("P08","feeling");ended.InstructionStep=ended.FocusStepRecords.Count;
        Check(FocusBasicSkipPolicy.TargetFor(ended)==null,"reflection after final domain step is neutral");
    }
    static void ChoiceEvidence()
    {
        var session=Skip("P18","practice",choices:new[]{"activity","호흡"});
        Check(FocusBasicSkipPolicy.TargetFor(session)==Id("M17"),"P18 unchanged practice uses earlier confirmed choice");
        Choice(session,"practice","주변 소리");Check(FocusBasicSkipPolicy.TargetFor(session)==null,"P18 current sound overrides earlier breathing");
        Choice(session,"activity","주변 소리");Choice(session,"practice","호흡");
        Check(FocusBasicSkipPolicy.TargetFor(session)==Id("M17"),"P18 current breathing overrides earlier sound");
        Choice(session,"activity","호흡");Choice(session,"practice","");
        Check(FocusBasicSkipPolicy.TargetFor(session)==null,"P18 explicitly cleared practice does not revive prior breathing");
        Record(session,"practice").UpdatedUtc=null;
        Check(FocusBasicSkipPolicy.TargetFor(session)==null,"P18 skipped practice suppresses earlier choice even without update time");
        Record(session,"practice").Skipped=false;
        Check(FocusBasicSkipPolicy.TargetFor(session)==Id("M17"),"P18 never-edited empty practice can use earlier confirmed choice");
        foreach(string fault in new[]{"unconfirmed","skipped","invalid-choice","future-confirmed","before-start","duplicate","future-updated"})
        {
            var invalid=Skip("P14","practice",choices:new[]{"activity","호흡"});var record=Record(invalid,"activity");
            if(fault=="unconfirmed")record.ConfirmedUtc=null;
            if(fault=="skipped")record.Skipped=true;
            if(fault=="invalid-choice")record.Value="호흡을 해보려고 함";
            if(fault=="future-confirmed")record.ConfirmedUtc=Now.AddSeconds(1).ToString("O");
            if(fault=="before-start")record.ConfirmedUtc=DateTimeOffset.Parse(invalid.StartedUtc).AddSeconds(-1).ToString("O");
            if(fault=="duplicate")invalid.FocusStepRecords.Add(new FocusStepRecord {Key=record.Key,Value=record.Value,ConfirmedUtc=record.ConfirmedUtc});
            if(fault=="future-updated")record.UpdatedUtc=Now.AddSeconds(1).ToString("O");
            Check(FocusBasicSkipPolicy.TargetFor(invalid)==null,"choice evidence rejected: "+fault);
        }
        var rewind=Skip("P17","breath",choices:new[]{"activity","물 마시기"});
        Check(FocusBasicSkipPolicy.TargetFor(rewind)==Id("M17"),"future saved choice cannot change current breathing step");
        var planning=Skip("P28","next-activity",choices:new[]{"activity","호흡","next-activity","호흡"});
        Check(FocusBasicSkipPolicy.TargetFor(planning)==Id("M10"),"future plan selection is planning context, not another breathing skip");
    }
    static void Eligibility()
    {
        foreach(string fault in new[]{"selected","progress","paused","completed","stopped","alternative","missing-reason","review","support","additional-role","additional-mission","bad-version","missing-id","blank-id","missing-context","future-end","bad-end","bad-selected","end-before-selected","bad-start","end-before-start"})
        {
            var session=Skip("P08","breath");
            if(fault=="selected")session.Status=ParticipationState.Selected;
            if(fault=="progress")session.Status=ParticipationState.InProgress;
            if(fault=="paused")session.Status=ParticipationState.Paused;
            if(fault=="completed")session.Status=ParticipationState.RewardCommitted;
            if(fault=="stopped")session.FocusEndReason="stopped";
            if(fault=="alternative")session.FocusEndReason="alternative";
            if(fault=="missing-reason")session.FocusEndReason=null;
            if(fault=="review")session.FocusReview=true;
            if(fault=="support")session.FocusSupport=true;
            if(fault=="additional-role")session.FocusRole=FocusMissionCatalog.AdditionalRole;
            if(fault=="additional-mission")session.MissionId=Id("M17");
            if(fault=="bad-version")session.FocusVersion=99;
            if(fault=="missing-id")session.SessionId=null;
            if(fault=="blank-id")session.SessionId="   ";
            if(fault=="missing-context")session.FocusSkipContext=null;
            if(fault=="future-end")session.EndedUtc=Now.AddSeconds(1).ToString("O");
            if(fault=="bad-end")session.EndedUtc="invalid";
            if(fault=="bad-selected")session.SelectedUtc="invalid";
            if(fault=="end-before-selected")session.SelectedUtc=Now.AddSeconds(1).ToString("O");
            if(fault=="bad-start")session.StartedUtc="invalid";
            if(fault=="end-before-start")session.StartedUtc=Now.AddSeconds(1).ToString("O");
            Near(FocusBasicSkipPolicy.PenaltyFor(State(session),Id("M17"),Now),0,"ineligible history ignored: "+fault);
        }
        var selected=Skip("P07","practice",FocusBasicSkipPolicy.GuidedPractice,choices:new[]{"practice","호흡"});selected.StartedUtc=null;
        Near(FocusBasicSkipPolicy.PenaltyFor(State(selected),Id("M17"),Now),.10,"explicit selected guided method can be skipped before timer/session starts");
        var noChoice=Skip("P07","practice",FocusBasicSkipPolicy.GuidedPractice);noChoice.StartedUtc=null;
        Near(FocusBasicSkipPolicy.PenaltyFor(State(noChoice),Id("M17"),Now),0,"prestart guided default does not invent a breathing choice");
    }
    static void DecayAndDeduplication()
    {
        Near(FocusBasicSkipPolicy.PenaltyPerSkip,.10,"single skip has small ranking weight");
        Near(FocusBasicSkipPolicy.MaximumPenalty,.20,"negative history has a bounded total weight");
        Near(FocusBasicSkipPolicy.DecayDays,14,"negative history expires after fourteen days");
        foreach(double days in new[]{0.0,3.5,7.0,13.0,14.0,15.0})
        {
            var session=Skip("P08","breath",ended:Now.AddDays(-days));
            Near(FocusBasicSkipPolicy.PenaltyFor(State(session),Id("M17"),Now),.10*Math.Max(0,1-days/14),"linear age decay at "+days+" days");
            Near(FocusBasicSkipPolicy.PenaltyFor(State(session),Id("M07"),Now),0,"breathing skip never reduces mood recording");
        }
        var recent=Skip("P08","breath");var duplicate=Skip("P10","breath",ended:Now.AddDays(-7));duplicate.SessionId=recent.SessionId;
        var duplicates=State(recent,duplicate,recent);
        Near(FocusBasicSkipPolicy.PenaltyFor(duplicates,Id("M17"),Now),.10,"same session contributes at most once across repeated reads and dates");
        duplicates.Sessions.Reverse();Near(FocusBasicSkipPolicy.PenaltyFor(duplicates,Id("M17"),Now),.10,"deduplication is independent of history order");
        var sameDay=State(Skip("P08","breath",ended:Now.AddHours(-2)),Skip("P10","breath",ended:Now.AddHours(-1)),recent);
        Near(FocusBasicSkipPolicy.PenaltyFor(sameDay,Id("M17"),Now),.10,"multiple source missions on same UTC day take maximum contribution");
        sameDay.Sessions.Add(Skip("P08","feeling"));Near(FocusBasicSkipPolicy.PenaltyFor(sameDay,Id("M07"),Now),.10,"same-day deduplication is separate for each target activity");
        var daysState=State(Skip("P08","breath"),Skip("P10","breath",ended:Now.AddDays(-1)));
        Near(FocusBasicSkipPolicy.PenaltyFor(daysState,Id("M17"),Now),.10+.10*13/14,"distinct UTC days combine their decayed contributions");
        daysState.Sessions.Add(Skip("P11","breath",ended:Now.AddDays(-2)));
        Near(FocusBasicSkipPolicy.PenaltyFor(daysState,Id("M17"),Now),.20,"repeated distinct-day skips cannot exceed the cap");
        var first=Skip("P08","breath",ended:Now.AddHours(-11).ToOffset(TimeSpan.FromHours(-2)));
        var second=Skip("P10","breath",ended:Now.AddHours(-10).ToOffset(TimeSpan.FromHours(9)));
        Near(FocusBasicSkipPolicy.PenaltyFor(State(first,second),Id("M17"),Now),.10*(1-10.0/24/14),"different local end dates on the same UTC date deduplicate");
        string before=Serialized(daysState);FocusBasicSkipPolicy.PenaltyFor(daysState,Id("M17"),Now);
        Check(Serialized(daysState)==before,"reading penalty does not mutate historical records or progress");
    }
    static void RankingBoundaries()
    {
        var rotation=State();
        var rankAt=Enumerable.Range(0,17).Select(day=>Now.AddDays(day))
            .First(at=>FocusAdditionalRecommendationPolicy.Select(rotation,at).MissionId==Id("M17"));
        rotation.Sessions.Add(Skip("P01","practice",FocusBasicSkipPolicy.GuidedPractice,ended:rankAt));
        Check(FocusAdditionalRecommendationPolicy.Select(rotation,rankAt).MissionId!=Id("M17"),
            "an explicit basic breathing skip changes an otherwise tied M17 recommendation to another activity");
        rotation.Sessions[0].FocusSkipContext=FocusBasicSkipPolicy.Overview;
        Check(FocusAdditionalRecommendationPolicy.Select(rotation,rankAt).MissionId==Id("M17"),
            "overview-only skips leave the existing daily rotation unchanged");
        var plain=State();plain.PracticePreferences.Add(new PracticeAnswer {Key="favorite",Value="호흡 관찰"});
        var baseline=FocusAdditionalRecommendationPolicy.Select(plain,Now);plain.Sessions.Add(Skip("P08","breath"));
        var after=FocusAdditionalRecommendationPolicy.Select(plain,Now);
        Check(baseline.MissionId==Id("M17")&&after.MissionId==Id("M17"),"small penalty can coexist with a stronger explicit preference");
        Near(after.Score,baseline.Score-.10,"recommendation subtracts only matching basic-skip history");
        Near(after.BasicSkipPenalty,.10,"decision exposes the applied penalty separately from its existing features");
        Check(after.Features.SequenceEqual(baseline.Features)&&after.Features.Length==4,"basic skip retains the established four-feature contract");
        Check(after.PolicyId=="focus-additional-history-preference-skip-v3","recommendation policy version records skip-aware behavior");
        var active=new ActivitySession {SessionId="synthetic-active-additional",MissionId=Id("M17"),FocusVersion=FocusMissionCatalog.Version,
            FocusRole=FocusMissionCatalog.AdditionalRole,Status=ParticipationState.Paused};plain.Sessions.Add(active);
        var resumed=FocusAdditionalRecommendationPolicy.Select(plain,Now);
        Check(resumed.MissionId==active.MissionId&&resumed.Reason=="resume-active-activity","active additional mission keeps resume priority despite matching skips");
        Near(resumed.BasicSkipPenalty,0,"resuming active activity does not apply a selection penalty");
        plain.Sessions.Remove(active);
        foreach(var mission in FocusMissionCatalog.Additional.Where(mission=>mission.Code!="M17"))
            plain.Sessions.Add(new ActivitySession {SessionId="synthetic-done-"+mission.Code,MissionId=mission.Id,FocusVersion=FocusMissionCatalog.Version,
                FocusRole=FocusMissionCatalog.AdditionalRole,Status=ParticipationState.RewardCommitted,InstanceId=plain.LastCycleId});
        Check(FocusAdditionalRecommendationPolicy.Select(plain,Now).MissionId==Id("M17"),"penalty lowers priority but never bans the remaining available activity");
        Check(FocusMissionCatalog.Additional.Any(mission=>mission.Code=="M17")&&FocusMissionCatalog.Find("M17").Steps.Single(step=>step.Key=="breath").RecommendedSeconds==60,"explicit activity choice and recommended duration remain available and unchanged");
        string before=Serialized(plain);FocusAdditionalRecommendationPolicy.Select(plain,Now);
        Check(Serialized(plain)==before,"ranking changes no answers, rewards, course progress, or session records");
    }
    static GardenStateService Open(BasicSkipStore store,BasicSkipClock clock)
    {var service=new GardenStateService(store,clock,new DemoBalanceConfig());Check(service.Open(),"open persistence fixture: "+service.LastError);Check(service.RefreshCycle(Array.Empty<string>()),"refresh persistence cycle");return service;}
    static ActivitySession Session(GardenStateService service,string id)=>service.Snapshot.Sessions.Single(session=>session.SessionId==id);
    static void PersistenceAndRetry()
    {
        var store=new BasicSkipStore();var clock=new BasicSkipClock();var service=Open(store,clock);
        Check(service.SelectMbctProgram("8w")&&service.BeginFocusSession("synthetic-save-skip","P01",1),"select first guided basic mission");
        Check(service.StartGuidedFocusSession("synthetic-save-skip","코")&&service.SaveGuidedFocusDraft("synthetic-save-skip","코","",5),"save actual guided choice and elapsed time");
        string before=StateCodec.Encode(service.Snapshot);store.Fail=true;
        Check(!service.EndFocusParticipation("synthetic-save-skip","skipped",FocusBasicSkipPolicy.GuidedPractice),"failed skip persistence reports failure");
        Check(StateCodec.Encode(service.Snapshot)==before,"failed skip saves neither ending nor context");
        store.Fail=false;Check(service.EndFocusParticipation("synthetic-save-skip","skipped",FocusBasicSkipPolicy.GuidedPractice),"skip retry commits atomically");
        var ended=Session(service,"synthetic-save-skip");
        Check(ended.FocusSkipContext==FocusBasicSkipPolicy.GuidedPractice&&ended.Status==ParticipationState.Ended&&ended.FocusEndReason=="skipped","successful skip records exact ending context");
        Check(ended.FocusStepRecords[0].Value=="코"&&ended.FocusStepRecords[0].ElapsedSeconds==5,"skip preserves actual saved choice and elapsed duration");
        Check(ended.RewardAmount==0&&service.Snapshot.Nutrient==0&&FocusMissionPolicy.NextOrder(service.Snapshot,"8w")==1,"skip changes no rewards or required course order");
        before=StateCodec.Encode(service.Snapshot);clock.Time=clock.Time.AddMinutes(3);
        Check(service.EndFocusParticipation("synthetic-save-skip","skipped",FocusBasicSkipPolicy.Reflection)&&StateCodec.Encode(service.Snapshot)==before,"duplicate ending preserves original context and timestamp");
        service.Dispose();service=Open(store,clock);
        Check(Session(service,"synthetic-save-skip").FocusSkipContext==FocusBasicSkipPolicy.GuidedPractice,"skip context survives reload and clone");
        Near(FocusBasicSkipPolicy.PenaltyFor(service.Snapshot,Id("M17"),clock.UtcNow),.10*(1-3.0/60/24/14),"reloaded saved skip contributes its actual age");
        Check(service.BeginFocusSession("synthetic-stop","P01",1)&&service.StartGuidedFocusSession("synthetic-stop","배"),"same basic occurrence remains retryable");
        Check(service.EndFocusParticipation("synthetic-stop","stopped",FocusBasicSkipPolicy.GuidedPractice),"ordinary stop can end practice");
        Check(string.IsNullOrEmpty(Session(service,"synthetic-stop").FocusSkipContext),"stopped ending does not persist skip context");
        Check(service.BeginFocusSession("synthetic-old-api","P01",1)&&service.EndFocusParticipation("synthetic-old-api"),"legacy API without context remains valid");
        Check(Session(service,"synthetic-old-api").FocusSkipContext==null,"legacy call does not invent displayed context");
        Check(service.BeginFocusSession("synthetic-explicit-additional","M17"),"penalized M17 remains explicitly selectable through service");
        service.Dispose();
        store.State.Sessions.Single(session=>session.SessionId=="synthetic-save-skip").FocusSkipContext=null;
        service=Open(store,clock);Near(FocusBasicSkipPolicy.PenaltyFor(service.Snapshot,Id("M17"),clock.UtcNow),0,"older records without context remain loadable and neutral");service.Dispose();
    }
}
