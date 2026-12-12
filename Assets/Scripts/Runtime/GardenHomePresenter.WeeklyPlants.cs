using System;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime.LocalState;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class GardenHomePresenter
    {
        PlantInstanceState shownPlant;
        public string ShownPlantId => shownPlant?.Id;
        public int MemoryPage { get; private set; }
        public int MemoryPageCount => 1;
        PlantMemoryLeaf[] VisibleMemoryInputs = Array.Empty<PlantMemoryLeaf>();
        const string MemoryTutorialKey = "capstone.garden.memory-display-seen.v1";
        GardenMemoryOverlay memoryOverlay;
        Button memoryToggle;
        TMP_Text memoryToggleHint;
        Navigation memoryToggleNavigation;
        string memoryInstallation;

        public bool IsMemorySpotlightActive => memoryOverlay != null && memoryOverlay.Teaching && IsGardenVisible;

        void BindCurrentPlant(GardenState state)
        {
            var current = GardenPlantVisuals.HasCurrentPlant(state) ? WeeklyPlants.Active(state) : null;
            var nextLeaves=PlantAlbumHistory.Leaves(state,current?.Id);
            MemoryPage=0;
            shownPlant = current;
            MemoryPage = Mathf.Clamp(MemoryPage, 0, MemoryPageCount - 1);
            VisibleMemoryInputs = nextLeaves;
        }

        void SetUpMemoryDisplay(Button button)
        {
            memoryToggle=button;
            memoryToggleNavigation=button.navigation;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(ToggleMemoryDisplay);
            var panel=(RectTransform)button.transform;
            memoryToggleHint=new GameObject("Garden.MemoryToggleHint",typeof(RectTransform),typeof(TextMeshProUGUI)).GetComponent<TMP_Text>();
            GardenTypography.ApplyBody(memoryToggleHint);
            PlaceOverlayText(memoryToggleHint,panel,24,212,624,30,23,false);
            memoryToggleHint.alignment=TextAlignmentOptions.Midline;
            memoryToggleHint.overflowMode=TextOverflowModes.Overflow;
            memoryToggleHint.color=Color.white;
            var layer=(RectTransform)new GameObject("Garden.MemoryDisplay",typeof(RectTransform)).transform;
            layer.SetParent(homeCanvas.transform,false);
            layer.anchorMin=Vector2.zero;layer.anchorMax=Vector2.one;
            layer.offsetMin=layer.offsetMax=Vector2.zero;
            memoryOverlay=layer.gameObject.AddComponent<GardenMemoryOverlay>();
            memoryOverlay.Initialize(backgroundPreview,panel);
            UpdateMemoryToggle();
        }

        void BindMemoryDisplay(GardenState state)
        {
            if(memoryOverlay==null)return;
            memoryInstallation=state?.InstallationId;
            var cards = ProceduralPlant?.Geometry?.Organs.Select(organ => (Organ:organ,
                Memo:PlantAlbumHistory.MemoryRecord(state,ShownPlantId,organ.OrganId)))
                .Where(pair=>pair.Memo!=null).Select(pair=>new GardenMemoryOverlay.Entry(pair.Organ,
                    PlantAlbumHistory.Date(pair.Memo,activity.Service.CurrentTimeZone),pair.Memo.Mood,pair.Memo.Note)).ToArray();
            memoryOverlay.Bind(ProceduralPlant!=null?ProceduralPlant.transform:null,cards??Array.Empty<GardenMemoryOverlay.Entry>());
            UpdateMemoryToggle();
            if(IsGardenVisible&&homeCanvas.enabled&&GetComponent<GardenMissionGrowthSequence>()?.IsPlaying!=true
                &&ShouldTeachMemoryDisplay(state))BeginMemoryDisplayTutorial();
        }

        internal bool ShouldTeachMemoryDisplay(GardenState state) => !showingPlantDemo && Application.isPlaying && memoryOverlay!=null
            && memoryOverlay.HasEntries && state!=null && !string.IsNullOrEmpty(state.InstallationId)
            && state.DailyEmotionRecords.Count(record=>record.IsCompleted)==1
            && PlayerPrefs.GetString(MemoryTutorialKey,"")!=state.InstallationId;

        internal void BeginMemoryDisplayTutorial()
        {
            if(!IsGardenVisible||memoryOverlay==null||!memoryOverlay.HasEntries||memoryOverlay.Teaching)return;
            memoryOverlay.transform.SetAsLastSibling();
            memoryOverlay.SetShowing(false);
            memoryOverlay.SetTeaching(true);
            memoryToggle.navigation=new Navigation{mode=Navigation.Mode.None};
            EventSystem.current?.SetSelectedGameObject(memoryToggle.gameObject);
            UpdateMemoryToggle();
        }

        void ToggleMemoryDisplay()
        {
            if(!IsGardenVisible||memoryOverlay==null||!memoryOverlay.HasEntries||GardenMemoPopup.IsOpen)return;
            if(memoryOverlay.Teaching)
            {
                if(Application.isPlaying&&!string.IsNullOrEmpty(memoryInstallation))
                {
                    PlayerPrefs.SetString(MemoryTutorialKey,memoryInstallation);
                    PlayerPrefs.Save();
                }
                memoryOverlay.SetTeaching(false);
                memoryToggle.navigation=memoryToggleNavigation;
            }
            memoryOverlay.SetShowing(!memoryOverlay.Showing);
            UpdateMemoryToggle();
        }

        void HideMemoryDisplay()
        {
            if(memoryOverlay==null)return;
            memoryOverlay.SetShowing(false);
            memoryOverlay.SetTeaching(false);
            memoryToggle.navigation=memoryToggleNavigation;
            UpdateMemoryToggle();
        }

        void UpdateMemoryToggle()
        {
            memoryToggle.interactable=memoryOverlay.HasEntries;
            memoryToggleHint.text=memoryOverlay.Showing?"눌러 감정 기록 끄기":"눌러 감정 기록 켜기";
            memoryToggleHint.gameObject.SetActive(memoryOverlay.HasEntries);
        }

#if UNITY_EDITOR
        public void RefreshMemoryLayoutForCapture() => memoryOverlay?.RefreshLayout();
#endif

        public void SetMemoryPage(int page)
        {
            MemoryPage = Mathf.Clamp(page, 0, MemoryPageCount - 1);
            RefreshFromState();
        }

        // Cinematics may display the new individual's seed before its first committed
        // growth. This never changes the active individual, records, or saved recipe.
        public void RenderGrowthAppearance(PlantRecipe recipe, float scale)
        {
            if (recipe == null || float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0) return;
            var memories = recipe.InstanceId == shownPlant?.Id ? VisibleMemoryInputs : null;
            RenderPlant(recipe, 0, scale, memories, memories == null ? 0 : MemoryPage);
            if (Application.isPlaying && gardenCamera != null && IsGardenVisible && GardenSkyEnvironment.CanRenderGarden)
                gardenCamera.Render();
        }
    }
}
