using System;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        const int MissionsPerDemoDay = 2;
        static readonly string[] DefaultDemoMissions = { "P22", "M03", "P08", "M14", "P24", "M11" };
        public static int DemoMissionCount => DefaultDemoMissions.Length;
        const string DemoMissionOrderKey = "capstone.debug.missionOrder.v2";
        string[] activeDemoMissionOrder;
        int demoMissionIndex;

        // Only the ordered catalog codes survive a restart. Each rehearsal starts
        // from the first slot and uses the existing disposable mission sandbox.
        public string[] ReadDemoMissionOrder()
        {
            if (!DebugAccess.Enabled) return Array.Empty<string>();
            return NormalizeDemoMissionOrder(PlayerPrefs.GetString(DemoMissionOrderKey, "").Split(','))
                ?? (string[])DefaultDemoMissions.Clone();
        }

        static string DemoDayLabel(int slot) => $"{slot / MissionsPerDemoDay + 1}일차";

        static string[] NormalizeDemoMissionOrder(string[] codes)
        {
            if (codes == null || codes.Length != DemoMissionCount) return null;
            var result = new string[DemoMissionCount];
            for (int i = 0; i < result.Length; i++)
            {
                string code = (codes[i] ?? "").Trim().ToUpperInvariant();
                if (FocusMissionCatalog.Find(code)?.Code != code) return null;
                result[i] = code;
            }
            return result;
        }

        public bool SaveDemoMissionOrder(string[] codes)
        {
            if (!DebugAccess.Enabled || IsMissionDebugActive) return false;
            var order = NormalizeDemoMissionOrder(codes);
            if (order == null) return false;
            PlayerPrefs.SetString(DemoMissionOrderKey, string.Join(",", order));
            PlayerPrefs.Save();
            return true;
        }

        public void ClearDemoMissionOrder()
        {
            if (!DebugAccess.Enabled || IsMissionDebugActive) return;
            PlayerPrefs.DeleteKey(DemoMissionOrderKey);
            PlayerPrefs.Save();
        }

        public void StartDemoMissionOrder()
        {
            if (!opened || HasPendingFullReset || IsMissionDebugActive) return;
            var order = ReadDemoMissionOrder();
            if (order.Length == DemoMissionCount) OpenMissionDebug(order[0], false, order, 0);
        }

        void AdvanceDemoMissionOrder(RectTransform page, string completedSessionId)
        {
            if (page == null || view != page.gameObject || !page.gameObject.activeInHierarchy
                || screen != "focus-complete" || activeDemoMissionOrder == null || !IsMissionDebugActive
                || sessionId != completedSessionId || ActiveSession()?.Status != ParticipationState.RewardCommitted) return;
            int next = demoMissionIndex + 1;
            if (!DebugAccess.Enabled || next >= activeDemoMissionOrder.Length) { ShowHome(); return; }
            OpenMissionDebug(activeDemoMissionOrder[next], false, activeDemoMissionOrder, next);
        }
    }
}
