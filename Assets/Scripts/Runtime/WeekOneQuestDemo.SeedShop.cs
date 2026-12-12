using System;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        string seedActionRequest, seedActionSource, seedActionKind;
        public bool SeedPlantingInProgress { get; private set; }
        public bool SeedPlantingRevealed { get; private set; }
        public string SeedPlantingError { get; private set; }
        bool SeedActionReady => opened && !HasPendingFullReset && !IsMissionDebugActive && !SeedPlantingInProgress
            && !(transform.root.GetComponentInChildren<GardenMissionGrowthSequence>(true)?.IsPlaying ?? false);
        public bool CanPlantRecommendedSeed => SeedActionReady && Service.CanPlantRecommendedSeed;
        public bool CanMoveCurrentPlantToAlbum => SeedActionReady && Service.CanMoveCurrentPlantToAlbum;
        public bool CanApplyStoredPlantGrowth => SeedActionReady && Service.CanApplyStoredPlantGrowth;

        void PrepareSeedAction(string kind)
        {
            string source=Service.CurrentPlantInstanceId;
            if(seedActionSource==source && seedActionKind==kind && seedActionRequest!=null)return;
            seedActionSource=source;seedActionKind=kind;seedActionRequest=Guid.NewGuid().ToString("N");
            SeedPlantingError=null;
        }
        void SeedActionFailed(string text)
        {
            SeedPlantingError=text;
            GardenSfxPlayer.Play(GardenSfxCue.Error);
            UpdateGarden();
        }
        public bool MoveCurrentPlantToAlbum()
        {
            if(!CanMoveCurrentPlantToAlbum)return false;
            var navigation=transform.root.GetComponent<MockupNavigation>();
            if(navigation==null || !(navigation.home?.IsGardenVisible ?? false) || !SaveActivePracticeDraft())return false;
            PrepareSeedAction("album");
            string installation=Service.Snapshot.InstallationId;
            string plantId=seedActionSource, request=seedActionRequest;
            navigation.ShowActivities();
            ShowPlantReflection(installation, plantId, request);
            return true;
        }

        public void MoveDemoPlantToAlbum()
        {
            var navigation=transform.root.GetComponent<MockupNavigation>();
            if (!DebugAccess.Enabled || !SeedActionReady || navigation?.home?.ShowingPlantDemo != true || !SaveActivePracticeDraft()) return;
            var state=Service.Snapshot;
            var preview=DebugGardenPlant.For(state);
            if (preview.Archived || !preview.Recipe.Mature) return;
            navigation.OpenActivityPanel(rememberTab: false);
            ShowPlantReflection(state.InstallationId, preview.SourceId, null, preview);
        }

        bool reflectionFromDemo;
        void ShowPlantReflection(string installation, string plantId, string request, DebugGardenPlant preview = null)
        {
            const string page = "plant-reflection";
            reflectionFromDemo = preview != null;
            bool SamePlant()
            {
                var state=Service.Snapshot;
                if (state.InstallationId!=installation) return false;
                return preview==null ? CanMoveCurrentPlantToAlbum && Service.CurrentPlantInstanceId==plantId
                    : DebugAccess.Enabled && SeedActionReady && preview.Matches(DebugGardenPlant.For(state));
            }
            if (!SamePlant()) { ClosePlantReflection(); return; }
            var root = BeginFigmaPage(page, () => ShowPlantReflection(installation, plantId, request, preview), FigmaMissionUi.Background);
            var frame = activityFrame;
            FigmaMissionUi.UseGardenShell(frame);
            FigmaHeader(root, "추억으로 남겨요", "");
            var body = FigmaScroll(root, 116, 400, 314);
            FigmaMissionUi.Label(body, "이 식물을 키우며 가장 마음에 남은 감정을 골라요.", 24, 14, 342, 52,
                17, null, false, TextAnchor.MiddleCenter);

            string selectedMood = null;
            var choices = new Button[DailyEmotionFirstChoices.Length];
            var footer = FigmaMissionUi.Box(root, "PlantReflection.Actions", 0, 730, 390, 78, Color.clear);
            var save = FigmaMissionUi.Button(footer, "사진첩으로 보내기", 114, 10, 252, 56, null);
            save.name = "PlantReflection.Send";
            save.interactable = false;
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                string mood = DailyEmotionFirstChoices[i];
                choices[i] = FigmaMissionUi.Button(body, mood, 24 + i % 4 * 88, 80 + i / 4 * 58, 78, 50, () =>
                {
                    if (!IsPlantPageCurrent(frame, page)) return;
                    int previous = Array.IndexOf(DailyEmotionFirstChoices, selectedMood);
                    if (previous == index) return;
                    if (previous >= 0) FigmaMissionUi.SetSelected(choices[previous], false);
                    FigmaMissionUi.SetSelected(choices[index], true);
                    selectedMood = mood;
                    save.interactable = true;
                }, Color.white, FigmaMissionUi.Ink, 14);
                choices[i].name = "PlantReflection.Emotion." + mood;
            }
            var note = FigmaMissionUi.Input(body, "남기고 싶은 이야기 (선택)", 24, 212, 342, 96);
            note.name = "PlantReflection.Note";
            var keyboard = root.gameObject.AddComponent<FocusMissionKeyboardAvoidance>();
            keyboard.Input = note; keyboard.Title = "메모"; keyboard.Background = FigmaMissionUi.Background; keyboard.Accent = FigmaMissionUi.Green;
            FigmaMissionUi.Button(footer, "취소", 24, 10, 78, 56,
                () => { if (IsPlantPageCurrent(frame, page)) ClosePlantReflection(); }, Color.white, FigmaMissionUi.Green)
                .name = "PlantReflection.Cancel";
            var message = notice;
            message.gameObject.SetActive(false);
            message.alignment = TextAnchor.MiddleCenter;
            ConfigureGardenPage(root, body, 324, footer, 78, top:116);
            save.onClick.AddListener(Save);

            void Save()
            {
                if (!IsPlantPageCurrent(frame, page) || string.IsNullOrEmpty(selectedMood) || !save.interactable) return;
                if (!SamePlant()) { ClosePlantReflection(); return; }
                save.interactable = false;
                bool saved = preview==null ? Service.MoveCurrentPlantToAlbum(request, plantId, selectedMood, note.text)
                    : Service.ArchiveDebugPlant(preview, selectedMood, note.text);
                if (!saved)
                {
                    message.text = "저장하지 못했어요. 다시 시도해 주세요.";
                    message.gameObject.SetActive(true);
                    GardenSfxPlayer.Play(GardenSfxCue.Error);
                    save.interactable = true;
                    return;
                }
                SeedPlantingError = null; seedActionRequest = null;
                UpdateGarden();
                ResetCompletedNavigation();
                plantAlbumPage=0;
                ShowPlantAlbum();
            }
        }

        void ClosePlantReflection()
        {
            ResetCompletedNavigation();
            bool demo=reflectionFromDemo && DebugAccess.Enabled;
            ShowHome();
            if (demo) transform.root.GetComponent<MockupNavigation>()?.ShowPlantDemoGarden();
            else GoGarden();
        }

        public bool ApplyStoredPlantGrowth()
        {
            if(!CanApplyStoredPlantGrowth)return false;
            var home=transform.root.GetComponent<GardenHomePresenter>();
            if(home==null||!home.IsGardenVisible)return false;
            PrepareSeedAction("stored-growth");
            var before=Service.Snapshot;
            if(!Service.ApplyStoredPlantGrowth(seedActionRequest,seedActionSource))
            {
                SeedActionFailed("성장을 반영하지 못했어요. 다시 눌러 주세요.");return false;
            }
            var after=Service.Snapshot;
            SeedPlantingError=null;seedActionRequest=null;
            SeedPlantingInProgress=true;SeedPlantingRevealed=true;
            bool done=false;
            void Finish()
            {
                if(done)return;done=true;SeedPlantingInProgress=false;
                if(this!=null&&opened&&!HasPendingFullReset&&Service.Snapshot.InstallationId==after.InstallationId)UpdateGarden();
            }
            if(!GardenMissionGrowthSequence.TryPlay(home,before,after,Finish))Finish();
            return true;
        }
        public bool PlantRecommendedSeed()
        {
            if(!CanPlantRecommendedSeed)return false;
            var home=transform.root.GetComponent<GardenHomePresenter>();
            if(home==null || !home.IsGardenVisible)return false;
            PrepareSeedAction("plant");
            string generation=Service.Snapshot.InstallationId;
            if(!Service.PlantRecommendedSeed(seedActionRequest,seedActionSource))
            {
                SeedActionFailed("씨앗을 심지 못했어요. 다시 눌러 주세요.");return false;
            }
            string planted=Service.CurrentPlantInstanceId;
            SeedPlantingError=null;seedActionRequest=null;
            SeedPlantingInProgress=true;SeedPlantingRevealed=false;
            bool done=false;
            bool StillCurrent()=>this!=null && opened && !HasPendingFullReset
                && Service.Snapshot.InstallationId==generation && Service.CurrentPlantInstanceId==planted;
            void Reveal()
            {
                if(SeedPlantingRevealed)return;
                SeedPlantingRevealed=true;
                if(StillCurrent())UpdateGarden();
            }
            void Finish()
            {
                if(done)return;done=true;
                Reveal();SeedPlantingInProgress=false;
                if(StillCurrent())UpdateGarden();
            }
            // Persistence precedes effects. Interrupted/repeated playback never
            // creates another seed or charges/awards currency.
            if(!GardenSeedPlantingSequence.TryPlay(home,Reveal,Finish))Finish();
            return true;
        }

        // Old links guide to the garden without reopening the retired catalog
        // or planting merely because a screen was entered.
        public void ShowSeedShop() { if(opened)GoGarden(); }
        bool CloseSeedShop(bool restoreSelection=true) => false;
    }
}
