using System;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        public void ShowMissionDemoSequenceEditor()
        {
            if (!DebugAccess.Enabled || !opened || HasPendingFullReset || presentingPracticeGrowthSession != null) return;
            RestoreMissionDebug();
            if (!SaveActivePracticeDraft()) return;
            DrawMissionOrder(ReadDemoMissionOrder());
        }

        bool MissionOrderPageCurrent(RectTransform root) =>
            DebugAccess.Enabled && opened && !HasPendingFullReset && root != null && view == root.gameObject && root.gameObject.activeInHierarchy;

        void DrawMissionOrder(string[] draft)
        {
            if (!DebugAccess.Enabled || !opened || HasPendingFullReset) return;
            var root = BeginFigmaPage("mission-demo-order", () => DrawMissionOrder(draft), FigmaMissionUi.Background);
            FigmaMissionUi.UseGardenShell(activityFrame);
            FigmaHeader(root, "첫 3일 시연 미션", "하루 두 미션씩 진행해요. 미션을 눌러 바꿀 수 있어요.");
            var body = FigmaScroll(root, 120, 530, 1);
            float y = 8;
            for (int i = 0; i < draft.Length; i++)
            {
                int slot = i;
                if (slot % MissionsPerDemoDay == 0)
                {
                    FigmaMissionUi.Label(body, DemoDayLabel(slot), 24, y, 342, 26, 16, FigmaMissionUi.Ink, true);
                    y += 30;
                }
                var mission = FocusMissionCatalog.Find(draft[slot]);
                string label = mission == null ? "미션 선택" : mission.Code + " · " + mission.Title;
                FigmaMissionUi.Button(body, (slot + 1) + "번   " + label, 24, y, 342, 54, () =>
                {
                    if (MissionOrderPageCurrent(root))
                        DrawMissionOrderChoices(draft, slot, mission?.Role == FocusMissionCatalog.AdditionalRole);
                }, Color.white, FigmaMissionUi.Ink).name = "MissionOrder.Slot." + (slot + 1);
                y += 60;
            }
            var status = FigmaMissionUi.Label(body, "", 24, y, 342, 46, 15, FigmaMissionUi.Muted);
            int count = draft.Count(code => !string.IsNullOrEmpty(code));
            status.text = count == draft.Length ? "시연은 1번 미션부터 시작해요." : count + " / " + draft.Length + "개 선택";

            bool Save()
            {
                if (!MissionOrderPageCurrent(root)) return false;
                bool saved = SaveDemoMissionOrder(draft);
                status.text = saved ? "시연 순서를 저장했어요." : "저장하지 못했어요. 미션을 확인하고 다시 시도해 주세요.";
                return saved;
            }
            var footer = FigmaMissionUi.Box(root, "MissionOrder.Actions", 0, 724, 390, 116, Color.clear);
            FigmaMissionUi.Button(footer, "P/M 목록", 24, 4, 162, 48, () =>
            {
                if (MissionOrderPageCurrent(root)) ShowMissionDebugPicker();
            }, Color.white, FigmaMissionUi.Ink).name = "MissionOrder.Close";
            var save = FigmaMissionUi.Button(footer, "순서 저장", 198, 4, 168, 48, () => Save(), Color.white, FigmaMissionUi.Ink);
            save.name = "MissionOrder.Save";
            save.interactable = count == draft.Length;
            var start = FigmaMissionUi.Button(footer, "저장하고 시연 시작", 24, 60, 342, 48, () =>
            {
                if (Save()) StartDemoMissionOrder();
            });
            start.name = "MissionOrder.Start";
            start.interactable = count == draft.Length;
            ConfigureGardenPage(root, body, y + 60, footer, 116, top: 120);
        }

        void DrawMissionOrderChoices(string[] draft, int slot, bool additional)
        {
            if (!DebugAccess.Enabled || !opened || HasPendingFullReset) return;
            var root = BeginFigmaPage("mission-demo-choice", () => DrawMissionOrderChoices(draft, slot, additional), FigmaMissionUi.Background);
            FigmaMissionUi.UseGardenShell(activityFrame);
            FigmaHeader(root, DemoDayLabel(slot) + " · " + (slot + 1) + "번 미션 선택", "");
            var body = FigmaScroll(root, 108, 530, 1);
            void ChooseGroup(bool optional)
            {
                if (MissionOrderPageCurrent(root)) DrawMissionOrderChoices(draft, slot, optional);
            }
            var basic = FigmaMissionUi.Button(body, "기본 미션", 24, 8, 162, 46, () => ChooseGroup(false), Color.white, FigmaMissionUi.Ink);
            var extra = FigmaMissionUi.Button(body, "추가 미션", 198, 8, 168, 46, () => ChooseGroup(true), Color.white, FigmaMissionUi.Ink);
            basic.name = "MissionOrder.Basic";
            extra.name = "MissionOrder.Additional";
            FigmaMissionUi.SetSelected(basic, !additional);
            FigmaMissionUi.SetSelected(extra, additional);
            float y = 68;
            var choices = additional ? FocusMissionCatalog.Additional : FocusMissionCatalog.Basic;
            foreach (var mission in choices.OrderBy(item => item.Code, StringComparer.Ordinal))
            {
                var button = FigmaMissionUi.Button(body, mission.Code + " · " + mission.Title, 24, y, 342, 50, () =>
                {
                    if (!MissionOrderPageCurrent(root)) return;
                    draft[slot] = mission.Code;
                    DrawMissionOrder(draft);
                }, Color.white, FigmaMissionUi.Ink);
                button.name = "MissionOrder.Choose." + mission.Code;
                if (draft[slot] == mission.Code) FigmaMissionUi.SetSelected(button, true);
                y += 58;
            }
            var footer = FigmaMissionUi.Box(root, "MissionOrder.ChoiceActions", 0, 730, 390, 60, Color.clear);
            FigmaMissionUi.Button(footer, "선택 취소", 24, 4, 342, 48, () =>
            {
                if (MissionOrderPageCurrent(root)) DrawMissionOrder(draft);
            }, Color.white, FigmaMissionUi.Ink).name = "MissionOrder.CancelChoice";
            ConfigureGardenPage(root, body, y + 4, footer, 60, top: 108);
        }
    }
}
