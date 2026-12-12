using System;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        internal const string PlantDemoPage = "debug-plant";
        Func<bool> plantDemoBack;
        enum PlantDemoPanel { Controls, Species, FreshSpecies, History }

        public void ShowPlantDemoControls()
        {
            if (!DebugAccess.Enabled || !SeedActionReady || !SaveActivePracticeDraft()) return;
            DrawPlantDemo(DebugGardenPlant.For(Service.Snapshot).Archived ? PlantDemoPanel.FreshSpecies : PlantDemoPanel.Controls, "");
        }

        void DrawPlantDemo(PlantDemoPanel panel, string draft, string mood = "", bool refreshed = false)
        {
            if (!DebugAccess.Enabled || !SeedActionReady) return;
            var state = Service.Snapshot;
            var preview = DebugGardenPlant.For(state);
            if (preview.Archived && panel == PlantDemoPanel.Controls) panel = PlantDemoPanel.FreshSpecies;
            var recipe = preview.Recipe;
            var nav = transform.root.GetComponent<MockupNavigation>();
            InputField note = null;
            string Draft() => note != null ? note.text : draft;
            var root = BeginFigmaPage(PlantDemoPage, () => DrawPlantDemo(panel, Draft(), mood), FigmaMissionUi.Background);
            var frame = activityFrame;
            bool Current() => DebugAccess.Enabled && SeedActionReady && IsPlantPageCurrent(frame, PlantDemoPage);
            FigmaMissionUi.UseGardenShell(frame);
            FigmaHeader(root, "식물 시연", "실제 정원과 별도로 저장해요");
            var body = FigmaScroll(root, 120, 510, 1);
            float y = 4;
            Text status = FigmaMissionUi.Label(body, GardenPlantVisuals.SpeciesName(recipe) + "   ·   성장 " +
                PlantGrowthSchedule.CompletedMissions(recipe) + " / " + PlantGrowthSchedule.MissionTarget(recipe) + "단계",
                22, y, 346, 44, 20, FigmaMissionUi.Ink, true, TextAnchor.MiddleCenter);
            y += 50;

            void Go(PlantDemoPanel destination) { if (Current()) DrawPlantDemo(destination, Draft(), mood); }
            void Apply(Func<bool> operation, bool clearDraft = false)
            {
                if (!Current()) return;
                if (!operation())
                {
                    if (!preview.Matches(DebugGardenPlant.For(Service.Snapshot)))
                        DrawPlantDemo(PlantDemoPanel.Controls, Draft(), mood, refreshed: true);
                    else status.text = "저장하지 못했어요. 다시 시도해 주세요.";
                    return;
                }
                DrawPlantDemo(PlantDemoPanel.Controls, clearDraft ? "" : Draft(), clearDraft ? "" : mood);
            }
            Button Action(string id, string label, float x, float width, Action callback)
            {
                var button = FigmaMissionUi.Button(body, label, x, y, width, 48, callback);
                button.name = "PlantDemo." + id;
                return button;
            }
            void Hint(string text, float height = 42)
            {
                FigmaMissionUi.Label(body, text, 24, y, 342, height, 15, FigmaMissionUi.Ink, false, TextAnchor.MiddleLeft);
                y += height + 4;
            }
            if (refreshed) Hint("식물 상태가 바뀌었어요. 입력한 내용을 확인하고 다시 눌러 주세요.", 52);
            if (panel == PlantDemoPanel.Controls)
            {
                Action("Grow", "성장 단계 +1", 24, 165, () => Apply(() => Service.AdvanceDebugPlant(preview))).interactable = !recipe.Mature;
                Action("Species", "식물 선택", 201, 165, () => Go(PlantDemoPanel.Species));
                y += 62;
                Hint(preview.HasLeafAtCurrentStep ? (recipe.Mature ? "마지막 단계의 잎까지 기록했어요." : "이 단계에는 기록이 있어요. 한 단계 키우면 다시 적을 수 있어요.")
                    : "기분을 고르거나 잎에 남길 이야기를 적어 주세요.");
                if (!preview.HasLeafAtCurrentStep)
                {
                    for (int i = 0; i < DailyEmotionFirstChoices.Length; i++)
                    {
                        string choice = DailyEmotionFirstChoices[i];
                        var button = FigmaMissionUi.Button(body, choice, 24 + i % 4 * 87, y + i / 4 * 48, 80, 44, () => {
                            if (Current()) DrawPlantDemo(panel, Draft(), mood == choice ? "" : choice);
                        }, Color.white, FigmaMissionUi.Ink, 14);
                        button.name = "PlantDemo.Mood." + choice;
                        FigmaMissionUi.SetSelected(button, mood == choice);
                    }
                    y += 48 * ((DailyEmotionFirstChoices.Length + 3) / 4) + 4;
                    note = FigmaMissionUi.Input(body, "잎에 남길 이야기 (선택)", 24, y, 342, 78);
                    note.name = "PlantDemo.Note";
                    note.SetTextWithoutNotify(draft);
                    var keyboard = root.gameObject.AddComponent<FocusMissionKeyboardAvoidance>();
                    keyboard.Input = note; keyboard.Title = "잎 기록"; keyboard.Background = FigmaMissionUi.Background; keyboard.Accent = FigmaMissionUi.Green;
                    y += 87;
                    var add = Action("AddLeaf", "잎 기록 추가", 24, 342, () => Apply(() => Service.AddDebugPlantLeaf(preview, note.text, mood), true));
                    add.interactable = mood.Length > 0 || !string.IsNullOrWhiteSpace(note.text);
                    note.onValueChanged.AddListener(value => add.interactable = mood.Length > 0 || !string.IsNullOrWhiteSpace(value));
                    y += 58;
                }
                if (!preview.FromEmpty && !preview.FreshSeed && WeeklyPlants.Active(state).Memories.Any(m => m.Kind != MemoryRecordKind.None))
                    Hint("현재 정원의 잎 기록도 함께 보여요. 발표용 빈 식물은 ‘새 씨앗으로 시연’에서 시작하세요.", 55);
                Action("History", "잎 기록 보기", 24, 165, () => Go(PlantDemoPanel.History));
                Action("Restart", "새 씨앗으로 시연", 201, 165, () => Go(PlantDemoPanel.FreshSpecies));
                y += 58;
            }
            else if (panel == PlantDemoPanel.History)
            {
                var view = preview.Project(state);
                var plant = WeeklyPlants.Active(view);
                var records = plant.Memories.Select(m => PlantAlbumHistory.MemoryRecord(view, plant.Id, m.OrganId))
                    .Where(m => m != null).Reverse().ToList();
                if (records.Count == 0) Hint("아직 기록이 없어요.");
                foreach (var record in records)
                {
                    string text = string.Join("\n", new[]{record.Mood, record.Note}.Where(s => !string.IsNullOrWhiteSpace(s)));
                    var label = FigmaMissionUi.Label(body, text, 24, y, 342, 52, 16);
                    label.supportRichText = false;
                    float height = Mathf.Max(52, label.preferredHeight + 12);
                    label.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                    y += height + 8;
                }
            }
            else
            {
                bool fresh = panel == PlantDemoPanel.FreshSpecies;
                Hint(fresh ? "종을 선택하면 기존 시연을 지우고 씨앗부터 다시 시작해요. 실제 정원은 그대로예요."
                    : "종을 선택하면 바로 바뀌어요. 성장 단계와 잎 기록은 유지돼요.", 54);
                int index = 0;
                foreach (var species in PlantCatalog.All)
                {
                    string id = species.Id;
                    var button = Action("Pick." + id, species.Name, 24 + (index % 2) * 177, 165,
                        () => Apply(() => fresh ? Service.RestartDebugPlant(preview, id) : Service.SelectDebugPlant(preview, id), fresh));
                    if (!fresh && id == PlantGenerator.SpeciesFor(recipe)) FigmaMissionUi.SetSelected(button, true);
                    if (++index % 2 == 0) y += 56;
                }
                if (index % 2 != 0) y += 56;
            }
            var footer = FigmaMissionUi.Box(root, "PlantDemo.Actions", 0, 730, 390, 78, Color.clear);
            Func<bool> back = () => {
                if (!Current()) return false;
                if (panel == PlantDemoPanel.Controls || preview.Archived) nav.ShowSettings(); else Go(PlantDemoPanel.Controls);
                return true;
            };
            plantDemoBack = back;
            FigmaMissionUi.Button(footer, panel == PlantDemoPanel.Controls || preview.Archived ? "설정" : "돌아가기", 24, 10, 126, 54, () => back(),
                Color.white, FigmaMissionUi.Green).name = "PlantDemo.Back";
            FigmaMissionUi.Button(footer, "정원에서 보기", 164, 10, 202, 54, () => {
                if (!Current()) return;
                nav.ShowPlantDemoGarden();
            }).name = "PlantDemo.View";
            ConfigureGardenPage(root, body, y + 16, footer, 78, top:120);
        }
    }
}
