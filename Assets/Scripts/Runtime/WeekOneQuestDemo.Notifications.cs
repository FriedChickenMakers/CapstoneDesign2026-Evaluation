using System;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        float nextNotificationPoll;
        readonly ReminderSyncCache reminderSync = new ReminderSyncCache();

        public void TickMissionNotifications()
        {
            if(!opened || preview || mode!="LIVE" || IsMissionDebugActive || Time.unscaledTime<nextNotificationPoll)return;
            nextNotificationPoll=Time.unscaledTime+3;
            ConsumeWalkingAchievement();
            // A save may have failed after valid steps were persisted. Retrying that transaction
            // must not depend on another sensor sync or on notification permission.
            var retry=Service.Snapshot.Sessions.LastOrDefault(s=>WalkingEvidence.CanAutomaticallyComplete(s,DebugWalkEnabled));
            if(retry!=null)CompleteWalkingGoal(retry.SessionId);
            SyncDailyReminder();
            var openedNotification=ActivityNotificationBridge.ConsumeOpen();
            if(openedNotification.kind!="daily" && openedNotification.kind!="walking")return;
            transform.root.GetComponent<MockupNavigation>()?.ShowActivities();
            if(openedNotification.kind=="walking")
            {
                var saved=Service.Snapshot.Sessions.FirstOrDefault(s=>s.SessionId==openedNotification.sessionId && s.MissionId=="free-mission:M15");
                if(saved!=null)
                {
                    // Retained notifications open the preserved record, not a retired mission flow.
                    ShowRecord(saved.SessionId);
                    return;
                }
            }
            ShowHome();
        }

        void SyncDailyReminder()
        {
            var state=Service.Snapshot;
            string completed=ActivityNotificationLogic.CompletedCalendarDay(state,Service.CurrentUtc,Service.CurrentTimeZone);
            var current=state.Sessions.LastOrDefault(s=>FocusMissionPolicy.IsFocus(s) && FocusMissionPolicy.IsActive(s));
            string title=current==null?"":current.MissionTitleSnapshot ?? FocusMissionCatalog.Find(current.MissionId)?.Title ?? "";
            string signature=completed+"|"+title+"|"+(current!=null);
            // Store only a confirmed native write. JNI failure or a temporarily unavailable
            // platform bridge must leave the same payload eligible for the next poll.
            reminderSync.Sync(signature,()=>ActivityNotificationBridge.Sync(completed,title,current!=null));
        }

        bool ConsumeWalkingAchievement()
        {
            if(IsMissionDebugActive)return true;
            var receipt=ActivityNotificationBridge.Achievement();
            if(string.IsNullOrEmpty(receipt.sessionId))return true;
            var session=Service.Snapshot.Sessions.FirstOrDefault(s=>s.SessionId==receipt.sessionId && s.MissionId=="free-mission:M15");
            if(session!=null && session.Status==ParticipationState.RewardCommitted)
            { AndroidPlatformBridge.AcknowledgeMissionAchievement(receipt.sessionId);return true; }
            if(session==null || session.Status==ParticipationState.Ended)
            { AndroidPlatformBridge.CancelMissionRewardReminder(receipt.sessionId);return true; }
            if(!WalkingEvidence.AcceptsAchievement(session,receipt,DebugWalkEnabled,Service.CurrentUtc))return true;
            if (!(session.StepSource==receipt.source && session.RealStepHighWater>=receipt.steps)
                && !Apply(Service.ObserveMissionSteps(session.SessionId,receipt.steps,receipt.source))) return false;
            CompleteWalkingGoal(session.SessionId);
            return true;
        }

        // Query IDs alone cannot protect a day-total goal from an old debug/since-start query.
        // The caller supplies the immutable query parameters saved when the native read began.
        bool ApplyQueriedMissionSteps(string id,string requestId,long start,long end,bool aggregate,StepRangeSnapshot result)
        {
            var session=Service.GetActivitySession(id);
            bool debug = DebugWalkEnabled && !WalkingPersonalization.IsPracticeWalk(session);
            if (!WalkingEvidence.AcceptsMissionQuery(session,debug,requestId,start,end,aggregate,result,Service.CurrentUtc)
                || !Service.ObserveMissionSteps(id,result.count,result.source)) return false;
            RecordFocusWalkingRead(session, PlatformStatus.Available);
            return true;
        }

        void CompleteWalkingGoal(string id)
        {
            if(IsMissionDebugActive || presentingPracticeGrowthSession!=null)return;
            var beforeState=Service.Snapshot;
            var before=beforeState.Sessions.FirstOrDefault(s=>s.SessionId==id);
            // Focus missions finish through their own guidance transaction.
            // A step notification must not submit or discard the user's editable focus draft.
            if(FocusMissionPolicy.IsFocus(before))return;
            if(!WalkingEvidence.CanAutomaticallyComplete(before,DebugWalkEnabled))return;
            // A visible failure waits for an explicit retry. An older growth
            // receipt must not prevent the remaining completion from being saved.
            if(screen=="practice-complete-error" && sessionId==id && isActiveAndEnabled)return;
            bool showingParticipation=screen=="session" && sessionId==id && isActiveAndEnabled;
            if(showingParticipation)
            {
                HandlePracticeCompletion(id,()=>
                {
                    AndroidPlatformBridge.AcknowledgeMissionAchievement(id);
                    reminderSync.Invalidate();
                    sessionId=null;
                    ResetCompletedNavigation();
                    ShowCompletion(id);
                });
                return;
            }
            // Complete in the background without opening another page.
            if(!Service.CompletePracticeSession(id))return;
            AndroidPlatformBridge.AcknowledgeMissionAchievement(id);
            reminderSync.Invalidate();
            UpdateGarden();
            if(isActiveAndEnabled)
            {
                if(screen=="home")ShowHome();
                else if(screen=="focus-recommendation")ShowFocusRecommendation();
            }
        }
    }
}
