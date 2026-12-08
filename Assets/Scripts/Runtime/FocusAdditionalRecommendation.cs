using System;
using System.Linq;
using System.Collections.Generic;
namespace CapstoneDesign.Runtime.LocalState
{
    public sealed class FocusAdditionalRecommendation
    {
        readonly float[] features;
        public string MissionId { get; private set; }
        public string PolicyId { get; private set; }
        public string Reason { get; private set; }
        public double Score { get; private set; }
        public double BasicSkipPenalty { get; private set; }
        public float[] Features=>(float[])features.Clone();
        internal FocusAdditionalRecommendation(string id,string reason,float[] values,double score,double basicSkipPenalty=0,
            string policyId=FocusAdditionalRecommendationPolicy.PolicyId)
        {MissionId=id;PolicyId=policyId;Reason=reason;features=(float[])values.Clone();Score=score;BasicSkipPenalty=basicSkipPenalty;}
    }
    public static class FocusAdditionalRecommendationPolicy
    {
        public const string PolicyId="focus-additional-history-preference-skip-v3";
        public const string CalendarPolicyId="focus-additional-calendar-v1";
        public const string CalendarReason="calendar-rotation";
        internal sealed class PreferenceSignal
        {
            public string MissionId, Reason, Identity;
            public int Direction, Priority;
            public DateTimeOffset At;
        }
        // Local choice only: it cannot change the required course, start an activity or issue rewards.
        // It deliberately consumes no health values or notification click times.
        public static FocusAdditionalRecommendation Select(GardenState state,DateTimeOffset now,bool useCalendar=false)
        {
            if(state==null)throw new ArgumentNullException(nameof(state));
            var active=FocusMissionPolicy.Active(state,FocusMissionCatalog.AdditionalRole);
            if(active!=null)return new FocusAdditionalRecommendation(active.MissionId,"resume-active-activity",new[]{0f,.5f,0f,.5f},1);
            var all=FocusMissionCatalog.Additional;
            // Use the same UTC rotation as equal-evidence recommendations, with
            // no ranking inputs from preferences, completion history or skips.
            int rotation=(int)(now.UtcDateTime.Date.Ticks/TimeSpan.TicksPerDay%all.Length);
            if(useCalendar)
                return new FocusAdditionalRecommendation(all[rotation].Id,CalendarReason,new[]{0f,.5f,1f,.5f},0,
                    policyId:CalendarPolicyId);
            var candidates=all.Where(m=>!FocusMissionPolicy.AdditionalCompletedToday(state,m.Id)).ToArray();
            if(candidates.Length==0)candidates=all;
            var favorite=PreferenceFor(state,now);
            var skipPenalties=FocusBasicSkipPolicy.PenaltiesFor(state,now);
            var decisions=candidates.Select(m=>
            {
                var started=state.Sessions.Where(s=>FocusMissionPolicy.IsFocus(s)&&s.MissionId==m.Id&&StartedBefore(s,now)).ToArray();
                var last=started.Select(s=>DateTimeOffset.Parse(s.StartedUtc)).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
                float completion=started.Length==0?.5f:started.Count(s=>s.Status==ParticipationState.RewardCommitted)/(float)started.Length;
                float recency=started.Length==0?1:(float)Math.Max(0,Math.Min(1,(now-last).TotalDays/14));
                bool preferenceApplies=favorite!=null&&favorite.MissionId==m.Id;
                float preference=preferenceApplies&&favorite.Direction>0?1:0;
                // Feature order matches the historical contract, but this local policy is not sent
                // to its model: duration fit is unknown, not an invented available-time response.
                var values=new[]{preference,completion,recency,.5f};
                // A frequency response changes ranking only. It never changes practice seconds,
                // removes a course step or prohibits the user's explicit choice of this activity.
                double frequencyPenalty=preferenceApplies&&favorite.Direction<0?.30:0;
                double skipPenalty;skipPenalties.TryGetValue(m.Id,out skipPenalty);
                double score=.30*preference+.20*completion+.15*recency-frequencyPenalty-skipPenalty;
                string reason=preferenceApplies&&favorite.Direction!=0?favorite.Reason:started.Length>0?"participation-history":"catalog-default-no-history";
                if(skipPenalty>0)reason+="+basic-skip";
                return new FocusAdditionalRecommendation(m.Id,reason,values,score,skipPenalty);
            }).ToArray();
            // Equal-evidence suggestions rotate deterministically by date, rather than always M03.
            return decisions.OrderByDescending(d=>d.Score)
                .ThenBy(d=>(Array.FindIndex(all,m=>m.Id==d.MissionId)-rotation+all.Length)%all.Length).First();
        }
        static bool StartedBefore(ActivitySession session,DateTimeOffset now)
        {DateTimeOffset time;return DateTimeOffset.TryParse(session.StartedUtc,out time)&&time<=now;}
        internal static PreferenceSignal PreferenceFor(GardenState state,DateTimeOffset now)
        {
            var signals=new List<PreferenceSignal>();
            var saved=state.PracticePreferences.FirstOrDefault(p=>p.Key=="favorite");
            if(saved!=null)
            {
                DateTimeOffset at;
                // Untimestamped old settings remain the fallback. Do not invent their date.
                if(string.IsNullOrEmpty(saved.UpdatedUtc))at=DateTimeOffset.MinValue;
                else if(!DateTimeOffset.TryParse(saved.UpdatedUtc,out at)||at>now)at=DateTimeOffset.MaxValue;
                if(at<=now)signals.Add(new PreferenceSignal {MissionId=FocusMissionCatalog.Additional.FirstOrDefault(m=>MatchesPreference(m,saved.Value))?.Id,
                    Direction=1,Reason="saved-preference",At=at,Priority=2,Identity="settings"});
            }
            foreach(var session in state.Sessions)
            {
                DateTimeOffset started,ended;
                if(!FocusMissionPolicy.IsFocus(session)||session.Status!=ParticipationState.RewardCommitted
                    ||!DateTimeOffset.TryParse(session.StartedUtc,out started)||!DateTimeOffset.TryParse(session.EndedUtc,out ended)
                    ||ended<started||ended>now)continue;
                var definition=FocusMissionCatalog.FindForSession(session);
                if(definition==null||session.FocusStepRecords==null)continue;
                // Read only exact choices whose own prompt supports a future preference. Merely
                // choosing today's practice, an unconfirmed draft, or arbitrary free text is not it.
                FocusStepRecord record=null;string method=null,reason="focus-method-preference";int direction=1;
                if(definition.Code=="P07")
                {
                    // The retained guided P07 asks the same explicit future-preference
                    // question in its final notice slide. Its practice choice is not consent.
                    record=ConfirmedChoice(session,definition,
                        FocusMissionCatalog.IsGuided(session)?"notice":"next",started,ended);
                    if(record==null||record.Value=="잘 모르겠음")continue;
                    method=record.Value;
                }
                else if(definition.Code=="P21")
                {
                    record=ConfirmedChoice(session,definition,"save",started,ended);
                    var activity=ConfirmedChoice(session,definition,"activity",started,ended);
                    if(record?.Value!="내 쉬는 방법으로 저장"||activity==null)continue;
                    method=activity.Value;
                }
                else if(definition.Code=="P28")
                {
                    record=ConfirmedChoice(session,definition,"next-activity",started,ended);
                    if(record==null)continue;
                    method=record.Value;
                }
                else if(definition.Code=="P14")
                {
                    record=ConfirmedChoice(session,definition,"preference",started,ended);
                    var activity=ConfirmedChoice(session,definition,"activity",started,ended);
                    // "As now" keeps the current ranking input, rather than erasing a previous
                    // preference/less-often response and thereby changing it.
                    if(record==null||activity==null||record.Value=="잘 모르겠음"||record.Value=="지금처럼")continue;
                    method=activity.Value;
                    direction=record.Value=="더 자주"?1:-1;
                    reason=direction>0?"focus-frequency-more":"focus-frequency-less";
                }
                else continue;
                var answered=DateTimeOffset.Parse(record.ConfirmedUtc);DateTimeOffset updated;
                if(DateTimeOffset.TryParse(record.UpdatedUtc,out updated)&&updated>answered&&updated<=ended)answered=updated;
                signals.Add(new PreferenceSignal {MissionId=AdditionalForMethod(method),Direction=direction,Reason=reason,
                    At=answered,Priority=1,Identity=session.SessionId??""});
            }
            // The newest explicit answer wins. Unknown/skip/free text never erases an older one.
            // A valid but unmapped choice (or P07 'none') removes an obsolete preference boost;
            // it does not turn body contact into stretching or ambient sound into music.
            return signals.OrderByDescending(signal=>signal.At).ThenByDescending(signal=>signal.Priority)
                .ThenBy(signal=>signal.Identity,StringComparer.Ordinal).FirstOrDefault();
        }
        static FocusStepRecord ConfirmedChoice(ActivitySession session,FocusMissionDefinition definition,string key,DateTimeOffset started,DateTimeOffset ended)
        {
            var step=definition.Steps.FirstOrDefault(item=>item.Key==key);
            var records=session.FocusStepRecords.Where(item=>item.Key==key).ToArray();
            if(step==null||records.Length!=1)return null;
            var record=records[0];DateTimeOffset at;
            return !record.Skipped&&step.Options.Contains(record.Value)&&DateTimeOffset.TryParse(record.ConfirmedUtc,out at)
                &&at>=started&&at<=ended?record:null;
        }
        static string AdditionalForMethod(string method)
            =>method=="호흡"?"free-mission:M17":method=="잠시 멈춤"?"free-mission:M09":null;
        static bool MatchesPreference(FocusMissionDefinition mission,string value)
        {
            if(string.IsNullOrWhiteSpace(value))return false;
            if(mission.Title==value)return true;
            return value=="호흡 관찰"&&mission.Code=="M17"||value=="몸 살펴보기"&&mission.Code=="M05"
                ||value=="잠시 멈추기"&&mission.Code=="M09";
        }
    }

    // Local, bounded negative evidence. Never infer a diagnosis, change a saved preference,
    // spend currency or advance a course. Deriving from committed sessions makes reload/retry
    // idempotent; no competing counter or persistence store is needed.
    public static class FocusBasicSkipPolicy
    {
        public const string Overview="overview", GuidedPractice="guided-practice", Reflection="reflection",
            Step="step", PlanReview="plan-review";
        public const double PenaltyPerSkip=.10, MaximumPenalty=.20, DecayDays=14;

        internal static bool ValidContext(ActivitySession session)
        {
            if(session.Status!=ParticipationState.Ended || session.FocusEndReason!="skipped"
                || session.FocusRole!=FocusMissionCatalog.BasicRole)return false;
            switch(session.FocusSkipContext)
            {
                case Overview: case Reflection: return true;
                case GuidedPractice: return FocusMissionCatalog.IsGuided(session) && session.InstructionStep==0;
                case Step: return !FocusMissionCatalog.IsGuided(session);
                case PlanReview: return session.MissionId=="course:P28" && CurrentKey(session)=="review";
                default: return false;
            }
        }

        static string CurrentKey(ActivitySession session)
        {
            var definition=FocusMissionCatalog.FindForSession(session);
            int index=session.InstructionStep;
            if(definition==null || index<0 || index>=definition.Steps.Length || session.FocusStepRecords==null
                || index>=session.FocusStepRecords.Count || session.FocusStepRecords[index]==null
                || session.FocusStepRecords[index].Key!=definition.Steps[index].Key)return null;
            return definition.Steps[index].Key;
        }

        static FocusStepRecord Record(ActivitySession session,string key)
        {
            var records=session.FocusStepRecords?.Where(record=>record!=null && record.Key==key).ToArray();
            return records?.Length==1?records[0]:null;
        }

        static string Choice(ActivitySession session,string key)
        {
            var definition=FocusMissionCatalog.FindForSession(session);
            if(definition==null)return null;
            int index=Array.FindIndex(definition.Steps,step=>step.Key==key);
            var record=Record(session,key);
            if(index<0 || index>session.InstructionStep || record==null || record.Skipped
                || !definition.Steps[index].Options.Contains(record.Value))return null;
            // A previous page must actually have been confirmed. The displayed choice may
            // still be a draft: the skip modal saves it before committing the skip.
            if(index<session.InstructionStep && string.IsNullOrEmpty(record.ConfirmedUtc))return null;
            DateTimeOffset first,ended,at;
            if(!DateTimeOffset.TryParse(session.StartedUtc??session.SelectedUtc,out first)
                || !DateTimeOffset.TryParse(session.EndedUtc,out ended))return null;
            foreach(string timestamp in new[]{record.ConfirmedUtc,record.UpdatedUtc})
                if(!string.IsNullOrEmpty(timestamp) && (!DateTimeOffset.TryParse(timestamp,out at) || at<first || at>ended))return null;
            return record.Value;
        }

        static string BreathingChoice(ActivitySession session,string key)
            =>Choice(session,key)=="호흡"?"free-mission:M17":null;

        public static string TargetFor(ActivitySession session)
        {
            if(!FocusMissionPolicy.IsFocus(session) || session.FocusReview || session.FocusSupport
                || !ValidContext(session))return null;
            string context=session.FocusSkipContext;
            if(context==Overview || context==Reflection)return null;
            var definition=FocusMissionCatalog.FindForSession(session);
            string key=CurrentKey(session);
            if(definition==null || key==null)return null;
            if(context==PlanReview)return "free-mission:M10";
            if(context==GuidedPractice)
            {
                switch(definition.Code)
                {
                    case "P01": case "P05": return "free-mission:M17";
                    case "P04": return "free-mission:M03";
                    case "P07": return BreathingChoice(session,"practice");
                    default: return null;
                }
            }
            // Only the accepted direct matches. Adjacent reflection/wait pages and weak
            // similarities (sound/music, body/stretch, mountain/park) stay neutral.
            switch(definition.Code)
            {
                case "P01": case "P05":
                    return key=="prepare" || key=="breath" || key=="return"?"free-mission:M17":null;
                case "P04":
                    return key=="prepare" || key=="touch" || key=="drink"?"free-mission:M03":null;
                case "P07": case "P14": case "P20": case "P21":
                    return key=="activity" || key=="practice"?BreathingChoice(session,"activity"):null;
                case "P08": return key=="feeling"?"free-mission:M07":key=="breath"?"free-mission:M17":null;
                case "P10": case "P15": return key=="breath"?"free-mission:M17":null;
                case "P11": return key=="breath" || key=="return"?"free-mission:M17":null;
                case "P12":
                    if(key!="experience" && key!="observe")return null;
                    string experience=Choice(session,"experience");
                    return experience=="음료"?"free-mission:M03":experience=="음악"?"free-mission:M08":null;
                case "P13": return key=="before" || key=="after"?"free-mission:M07":key=="breath"?"free-mission:M17":null;
                case "P17":
                    if(key=="breath")return "free-mission:M17";
                    if(key!="activity" && key!="action")return null;
                    string action=Choice(session,"activity");
                    return action=="물 마시기"?"free-mission:M03":action=="쉬기"?"free-mission:M09":action=="창밖 보기"?"free-mission:M02":null;
                case "P18":
                    if(key=="activity")return BreathingChoice(session,"activity");
                    if(key!="practice")return null;
                    var practice=Record(session,"practice");
                    // An explicitly cleared/replaced choice must not resurrect the previous
                    // breathing choice. An untouched practice inherits the confirmed route.
                    return practice!=null && (!string.IsNullOrEmpty(practice.UpdatedUtc) || !string.IsNullOrEmpty(practice.Value) || practice.Skipped)
                        ?BreathingChoice(session,"practice"):BreathingChoice(session,"activity");
                case "P22":
                    return (key=="activity" || key=="contact" || key=="move") && Choice(session,"activity")=="걷기"?"free-mission:M15":null;
                case "P27":
                    return key=="activity" || key=="practice"?BreathingChoice(session,"activity"):null;
                case "P28":
                    if(key=="next-activity" || key=="time")return "free-mission:M10";
                    return key=="activity" || key=="practice"?BreathingChoice(session,"activity"):null;
                default: return null;
            }
        }

        public static double PenaltyFor(GardenState state,string missionId,DateTimeOffset now)
        {
            if(state==null)throw new ArgumentNullException(nameof(state));
            if(string.IsNullOrEmpty(missionId))return 0;
            double penalty;PenaltiesFor(state,now).TryGetValue(missionId,out penalty);return penalty;
        }

        internal static Dictionary<string,double> PenaltiesFor(GardenState state,DateTimeOffset now)
        {
            // One pass for all M candidates; discard old evidence before resolving its choices.
            var targets=new Dictionary<string,Dictionary<string,DateTimeOffset>>(StringComparer.Ordinal);
            // A valid state has unique IDs. Also tolerate repeated copies of the same event
            // without counting twice. Same-day retries across new session IDs do not stack.
            foreach(var session in state.Sessions)
            {
                if(session==null || string.IsNullOrWhiteSpace(session.SessionId) || session.Status!=ParticipationState.Ended
                    || session.FocusEndReason!="skipped" || string.IsNullOrEmpty(session.FocusSkipContext))continue;
                DateTimeOffset ended,selected,started;
                if(!DateTimeOffset.TryParse(session.EndedUtc,out ended) || ended>now
                    || !DateTimeOffset.TryParse(session.SelectedUtc,out selected) || ended<selected
                    || (!string.IsNullOrEmpty(session.StartedUtc) && (!DateTimeOffset.TryParse(session.StartedUtc,out started) || started<selected || ended<started)))continue;
                double age=(now-ended).TotalDays;
                if(age>=DecayDays)continue;
                string target=TargetFor(session);if(target==null)continue;
                Dictionary<string,DateTimeOffset> events;
                if(!targets.TryGetValue(target,out events))targets[target]=events=new Dictionary<string,DateTimeOffset>(StringComparer.Ordinal);
                DateTimeOffset previousEnd;
                if(!events.TryGetValue(session.SessionId,out previousEnd) || ended>previousEnd)events[session.SessionId]=ended;
            }
            var penalties=new Dictionary<string,double>(StringComparer.Ordinal);
            foreach(var target in targets)
            {
                var days=new Dictionary<DateTime,double>();
                foreach(var ended in target.Value.Values)
                {
                    double penalty=PenaltyPerSkip*(1-(now-ended).TotalDays/DecayDays);
                    DateTime day=ended.UtcDateTime.Date;
                    double previous;
                    if(!days.TryGetValue(day,out previous) || penalty>previous)days[day]=penalty;
                }
                penalties[target.Key]=Math.Min(MaximumPenalty,days.Values.Sum());
            }
            return penalties;
        }
    }

}
