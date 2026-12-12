using System;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        GardenStateService practiceWalkOwner;
        string practiceWalkSession;
        long practiceWalkStart;
        float nextPracticeWalkPoll, nextPracticeWalkStart;
        PracticeWalkSensorSnapshot practiceWalkReading;
        bool practiceWalkGoalApplied;
        bool demoPreservesWalkSensor;

        bool UsesPracticeWalkSensor(ActivitySession session)
            => UsesLiveWalkingInput && WalkingPersonalization.IsPracticeWalk(session);

        // Main application ticks this even when the mission panel is hidden.
        // Counting outside Unity requires the native service used by non-Play builds.
        void TickPracticeWalkSensor()
        {
            if (stepSyncPaused || demoPreservesWalkSensor) return;
#if CAPSTONE_PLAY_DISTRIBUTION
            if (!Application.isFocused) { StopPracticeWalkSensor(); return; }
#endif
            if (!opened || !UsesLiveWalkingInput || HasPendingFullReset)
            { StopPracticeWalkSensor(); return; }
            if (Time.unscaledTime < nextPracticeWalkPoll) return;
            nextPracticeWalkPoll = Time.unscaledTime + .25f;
            var target = IsMissionDebugActive ? Service.GetActivitySession(sessionId) : Service.GetActivePracticeWalk();
            if (target != null && (!WalkingPersonalization.IsPracticeWalk(target)
                || !WalkingPersonalization.HasStepWindow(target) || !string.IsNullOrEmpty(target.WalkingQueryEndUtc))) target = null;
            if (target == null) { StopPracticeWalkSensor(); nextPracticeWalkPoll = Time.unscaledTime + 1f; return; }
            long start = WalkingPersonalization.QueryStartFor(target).ToUnixTimeMilliseconds();
            if (!ReferenceEquals(practiceWalkOwner, Service) || practiceWalkSession != target.SessionId || practiceWalkStart != start)
            {
                StopPracticeWalkSensor();
                practiceWalkOwner = Service; practiceWalkSession = target.SessionId; practiceWalkStart = start;
                nextPracticeWalkPoll = Time.unscaledTime + .25f;
            }
            if (practiceWalkGoalApplied) return;
            var status = practiceWalkReading?.ParsedStatus;
            if (status == PlatformStatus.PermissionRequired || status == PlatformStatus.PermissionDenied
                || status == PlatformStatus.Unsupported) return;

            bool needsStart = practiceWalkReading == null || !practiceWalkReading.tracking;
            if (needsStart && Time.unscaledTime >= nextPracticeWalkStart)
            {
                nextPracticeWalkStart = Time.unscaledTime + 3f;
                practiceWalkReading = AndroidPlatformBridge.StartPracticeWalk(target.SessionId, start,
                    target.RealStepHighWater, IsMissionDebugActive);
            }
            else practiceWalkReading = AndroidPlatformBridge.GetPracticeWalkSnapshot(target.SessionId, start);
            if (ApplyPracticeWalkReading(target, practiceWalkReading)
                && practiceWalkReading.count >= WalkingPersonalization.PracticeGoal)
                practiceWalkGoalApplied = true;
        }

        bool ApplyPracticeWalkReading(ActivitySession target, PracticeWalkSensorSnapshot reading)
        {
            if (!ReferenceEquals(practiceWalkOwner, Service) || target == null || reading == null || practiceWalkSession != target.SessionId
                || reading.sessionId != target.SessionId || reading.queryStartEpochMs != practiceWalkStart
                || reading.ParsedStatus != PlatformStatus.Available || reading.source != WalkingPersonalization.StepSensorSource
                || reading.count < 0 || reading.count > WalkingPersonalization.PracticeGoal) return false;
            // The domain persists the total, never a delta. Repeated polls and failed
            // saves can retry without another step or another reward transaction.
            if (Service.ObservePracticeWalkSteps(target.SessionId, practiceWalkStart, reading.count)) return true;
            reading.status = "ERROR";
            reading.message = "걸음 저장을 다시 시도하고 있어요.";
            return false;
        }

        bool TryReadPracticeWalkSensor(ActivitySession session, out PlatformStatus status)
        {
            status = PlatformStatus.NoData;
            if (!UsesPracticeWalkSensor(session)) return false;
            if (!DateTimeOffset.TryParse(session.WalkingQueryStartUtc, out var windowStart)) return true;
            if (!string.IsNullOrEmpty(session.WalkingQueryEndUtc) && !string.IsNullOrEmpty(session.StepSource))
            { status = PlatformStatus.Available; return true; }
            if (ReferenceEquals(practiceWalkOwner, Service) && practiceWalkSession == session.SessionId
                && practiceWalkStart == windowStart.ToUnixTimeMilliseconds()
                && practiceWalkReading?.sessionId == session.SessionId
                && practiceWalkReading.queryStartEpochMs == practiceWalkStart)
                status = practiceWalkReading.ParsedStatus;
            return true;
        }

        void RetryPracticeWalkSensor()
        {
            if (practiceWalkGoalApplied) return;
            nextPracticeWalkPoll = nextPracticeWalkStart = 0;
            practiceWalkReading = null;
            TickPracticeWalkSensor();
        }

        void StopPracticeWalkSensor()
        {
            if (practiceWalkSession != null)
                AndroidPlatformBridge.StopPracticeWalk(practiceWalkSession, practiceWalkStart);
            practiceWalkOwner = null; practiceWalkSession = null; practiceWalkStart = 0;
            practiceWalkGoalApplied = false;
            practiceWalkReading = null;
            nextPracticeWalkPoll = nextPracticeWalkStart = 0;
        }
    }
}
