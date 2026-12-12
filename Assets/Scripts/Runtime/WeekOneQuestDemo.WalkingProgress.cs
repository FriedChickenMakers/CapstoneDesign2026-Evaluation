using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        enum FocusWalkingMeasurementState { Pending, Available, Restricted }

        readonly struct FocusWalkingProgress
        {
            public readonly FocusWalkingMeasurementState State;
            public readonly PlatformStatus Status;
            public readonly int Steps, Target;

            public FocusWalkingProgress(FocusWalkingMeasurementState state, PlatformStatus status, int steps, int target)
            {
                State = state; Status = status; Steps = steps; Target = target;
            }
        }

        // Reading a walking test is independent of its in-memory mission/reward store.
        // Replay, mock providers and Editor previews must never access personal device data.
        bool UsesLiveWalkingInput => (!IsMissionDebugActive || missionDebugUsesLiveWalking)
            && CanUseLiveWalkingInput(Application.platform == RuntimePlatform.Android,
            AndroidPlatformBridge.InputMode, IsMissionDebugActive,
            IsMissionDebugActive ? missionDebugOriginalPreview : preview,
            IsMissionDebugActive ? missionDebugOriginalMode : mode,
            IsMissionDebugActive ? Service?.GetActivitySession(sessionId)?.MissionId : null);

        static bool CanUseLiveWalkingInput(bool android, PlatformInputMode inputMode, bool debug,
            bool sourcePreview, string sourceMode, string missionId)
            => android && inputMode == PlatformInputMode.Live && !sourcePreview && sourceMode == "LIVE"
                && (!debug || missionId == "free-mission:M15" || missionId == "course:P22");

        readonly Dictionary<string, (string Start, PlatformStatus Status)> focusWalkingReads =
            new Dictionary<string, (string, PlatformStatus)>();
        GardenStateService walkingReadOwner;

        static bool IsFocusWalkingStep(ActivitySession session, FocusMissionStep step)
            => step != null && (session?.MissionId == "free-mission:M15" && step.Kind == "walk"
                || (step.Key == "contact" || step.Key == "move") && WalkingPersonalization.HasConfirmedPracticeWalk(session));

        FocusWalkingProgress ReadFocusWalkingProgress(string id)
        {
            var session = Service?.GetActivitySession(id);
            bool practiceWalk = WalkingPersonalization.IsPracticeWalk(session);
            int target = session?.WalkingGoalSteps > 0 ? session.WalkingGoalSteps
                : practiceWalk ? WalkingPersonalization.PracticeGoal : WalkingPersonalization.DefaultGoal;
            int steps = (int)Math.Min(Math.Max(0L, session?.RealStepHighWater ?? 0), int.MaxValue);
            var state = ReadFocusWalkingMeasurement(session, out var status);
            return new FocusWalkingProgress(state, status, steps, target);
        }

        FocusWalkingMeasurementState ReadFocusWalkingMeasurement(ActivitySession session, out PlatformStatus status)
        {
            if (TryReadPracticeWalkSensor(session, out status))
                return IsStepReadRestricted(status) ? FocusWalkingMeasurementState.Restricted
                    : status == PlatformStatus.Available ? FocusWalkingMeasurementState.Available : FocusWalkingMeasurementState.Pending;
            bool live = UsesLiveWalkingInput;
            var injected = !live && preview ? PreviewHealth?.healthConnect : null;
            status = PlatformStatus.NoData;
            if (!live && injected == null)
            {
                status = PlatformStatus.Unsupported;
                return FocusWalkingMeasurementState.Restricted;
            }
            // A range response is authoritative for this mission's exact window. A
            // stale full-health snapshot (or unrelated missing permission) must not hide it.
            if (session != null && ReferenceEquals(walkingReadOwner, Service)
                && focusWalkingReads.TryGetValue(session.SessionId, out var read) && read.Start == session.WalkingQueryStartUtc)
            {
                status = read.Status;
                if (IsStepReadRestricted(read.Status)) return FocusWalkingMeasurementState.Restricted;
                if (read.Status == PlatformStatus.Available) return FocusWalkingMeasurementState.Available;
                // A refresh can be pending even after this window has a saved total.
            }
            else if (injected != null)
            {
                status = injected.steps?.ParsedStatus ?? PlatformStatusParser.Parse(injected.status);
                var serviceStatus = PlatformStatusParser.Parse(injected.status);
                if (status == PlatformStatus.NoData && IsStepReadRestricted(serviceStatus)) status = serviceStatus;
                if (IsStepReadRestricted(status)) return FocusWalkingMeasurementState.Restricted;
                if (status == PlatformStatus.Error) return FocusWalkingMeasurementState.Pending;
            }
            return !string.IsNullOrEmpty(session?.StepSource) && session.StepSource != "DEBUG_VIRTUAL"
                ? FocusWalkingMeasurementState.Available : FocusWalkingMeasurementState.Pending;
        }

        static bool IsStepReadRestricted(PlatformStatus status) => status == PlatformStatus.Unsupported
            || status == PlatformStatus.PermissionRequired || status == PlatformStatus.PermissionDenied
            || status == PlatformStatus.ServiceUnavailable || status == PlatformStatus.Disconnected;

        string WalkingStatusMessage(FocusWalkingProgress data)
        {
            if (UsesPracticeWalkSensor(Service?.GetActivitySession(sessionId)))
            {
                if (data.State == FocusWalkingMeasurementState.Available)
                {
                    if (data.Steps >= data.Target) return "목표에 도착했어요.";
#if CAPSTONE_PLAY_DISTRIBUTION
                    return "앱 화면을 켠 채 휴대폰을 들고 걸어요.";
#else
                    return "휴대폰을 들고 걸으면 자동으로 올라가요.";
#endif
                }
                switch (data.Status)
                {
                    case PlatformStatus.PermissionRequired:
                    case PlatformStatus.PermissionDenied: return "활동 권한 필요 · 시간으로 안내";
                    case PlatformStatus.Unsupported: return "걸음 센서 미지원 · 시간으로 안내";
                    case PlatformStatus.ServiceUnavailable:
                    case PlatformStatus.Disconnected: return "걸음 센서 연결 불가 · 시간으로 안내";
                    case PlatformStatus.Error: return practiceWalkReading?.message == "걸음 저장을 다시 시도하고 있어요."
                        ? practiceWalkReading.message : "걸음 센서를 다시 확인하고 있어요.";
                    default: return "걸음 센서 준비 중 · 잠시만 기다려 주세요.";
                }
            }
            if (data.State == FocusWalkingMeasurementState.Available) return "";
            if (!UsesLiveWalkingInput && (!preview || PreviewHealth?.healthConnect == null))
                return "예시 모드 · 실제 걸음 측정 안 함";
            switch (data.Status)
            {
                case PlatformStatus.PermissionRequired:
                case PlatformStatus.PermissionDenied: return "걸음 권한 필요 · 시간으로 안내";
                case PlatformStatus.ServiceUnavailable: return "Health Connect 확인 필요 · 시간으로 안내";
                case PlatformStatus.Unsupported: return "걸음 측정 미지원 · 시간으로 안내";
                case PlatformStatus.Disconnected: return "걸음 연결이 끊겼어요 · 시간으로 안내";
                case PlatformStatus.Error: return "조회 지연 · 다시 확인 중";
                default: return "걸음 동기화를 기다리고 있어요.";
            }
        }

        void RecordFocusWalkingRead(ActivitySession session, PlatformStatus status)
        {
            if (!FocusMissionPolicy.IsFocus(session) || !WalkingPersonalization.HasStepWindow(session)) return;
            if (!ReferenceEquals(walkingReadOwner, Service))
            {
                focusWalkingReads.Clear();
                walkingReadOwner = Service;
            }
            // Keep pending results too: they supersede previous denial or stale totals.
            focusWalkingReads[session.SessionId] = (session.WalkingQueryStartUtc, status);
        }

        void RecordFocusWalkingRead(StepQuery query, PlatformStatus status)
        {
            if (query?.SessionId == null || !ReferenceEquals(Service, query.Owner)) return;
            var session = Service.GetActivitySession(query.SessionId);
            if (!WalkingPersonalization.HasStepWindow(session)) return;
            var now = Service.CurrentUtc;
            bool debug = DebugWalkEnabled && !WalkingPersonalization.IsPracticeWalk(session);
            if (debug || WalkingPersonalization.QueryStartFor(session).ToUnixTimeMilliseconds() != query.StartMs
                || query.EndMs > WalkingPersonalization.QueryEndFor(session, now).ToUnixTimeMilliseconds()) return;
            RecordFocusWalkingRead(session, status);
        }

        void QueueMissionStepRead(ActivitySession mission, DateTimeOffset now)
        {
            // P22 uses its own sensor total. Late Health Connect uploads must not
            // replace it or count the same steps a second time. M15 remains a day total.
            if (UsesPracticeWalkSensor(mission)) return;
            bool debug = DebugWalkEnabled && !WalkingPersonalization.IsPracticeWalk(mission);
            var start = WalkingPersonalization.QueryStartFor(mission);
            if (debug && !DateTimeOffset.TryParse(mission.StartedUtc, out start)) return;
            long startMs = start.ToUnixTimeMilliseconds();
            long endMs = (debug ? now : WalkingPersonalization.QueryEndFor(mission, now)).ToUnixTimeMilliseconds();
            if (endMs <= startMs) return;
            stepQueries.Enqueue(new StepQuery {
                Id = Guid.NewGuid().ToString("N"), Owner = Service, SessionId = mission.SessionId,
                StartMs = startMs, EndMs = endMs, Aggregate = !debug && mission.WalkingGoalSteps > 0
            });
        }
    }
}
