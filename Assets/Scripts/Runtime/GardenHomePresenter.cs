using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime.LocalState;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // The imported prototype is only a view. The existing activity component
    // remains the sole owner of GardenStateService and its persisted purchases.
    [DefaultExecutionOrder(-50)]
    public sealed partial class GardenHomePresenter : MonoBehaviour
    {
        public Canvas homeCanvas;
        public GameObject gardenVisuals;
        public Camera oldCamera;
        public Light oldLight;
        public Camera gardenCamera;
        public WeekOneQuestDemo activity;
        public MockupNavigation navigation;
        public PrototypePlantView plant;
        public Transform gardenRoot;
        public TMP_Text date;
        public TMP_Text title;
        public TMP_Text guide;
        public TMP_Text stage;
        public TMP_Text dailyStatus;
        public TMP_Text missionName;
        public TMP_Text missionActionLabel;
        public TMP_Text homeTabLabel;
        public TMP_Text activityTabLabel;
        public TMP_Text settingsTabLabel;
        public Button missionButton;
        public Button shopButton;
        public Button homeTab;
        public Button activityTab;
        public Button settingsTab;
        // Keep the serialized third-tab reference; its destination is now My Course.
        public Button TemporarySettingsButton { get; private set; }
        public MissionBottomNavigation NavigationBar { get; private set; }
        public PrototypeUiSurface[] progressDots;
        public bool IsGardenVisible => title!=null && title.gameObject.activeInHierarchy;
        public ProceduralPlantView ProceduralPlant { get; private set; }
        public PlantRecipe RenderedRecipe { get; private set; }
        public GardenPlantPlanter Planter { get; private set; }
        public GardenPlantMemoView MemoView { get; private set; }
        public float PlantingHeight { get; private set; }
        public bool IsOverview => backgroundPreview != null && !backgroundPreview.IsSubjectFocused;
        public float Zoom => backgroundPreview != null ? backgroundPreview.Zoom : .85f;
        public bool ViewControlsExpanded { get; private set; }
        public RectTransform OverlayTopBoundary { get; private set; }
        string growthConfirmation;
        float growthConfirmationUntil;

        Transform additions;
        string additionsSignature;
        string plantSignature;
        PrototypeUiIcon coinBalanceIcon;
        GardenOutlineFrame plantInformationFrame;
        PrototypeGardenPreviewLayout backgroundPreview;
        static readonly Color Green = new Color(.31f, .47f, .37f);
        static readonly Color Pale = new Color(.88f, .92f, .86f);
        static readonly string[] LegacyStageNames = { "작은 씨앗", "새싹", "봉오리", "꽃이 피었어요" };
        static readonly string[] StageNames = { "작은 씨앗", "새싹", "꽃봉오리", "꽃이 피고 있어요" };
        // Date and balance share a type scale and vertical centre across refreshes.
        const int TopStatusFontSize=40;
        const float TopStatusTextY=40, TopStatusTextHeight=64, CoinIconSize=54;
        const float PlantTitleTop = 16, CompletedPlantTitleTop = 74;

        private void Awake()
        {
            missionButton?.onClick.AddListener(OpenActivity);
            shopButton?.onClick.AddListener(OpenShop);
            foreach(var button in new[]{missionButton,shopButton,homeTab,activityTab,settingsTab})GardenSfxButton.Attach(button);
            ConfigureNavigation();
            GardenSkyEnvironment.Ensure(gardenCamera, gardenVisuals != null ? gardenVisuals.transform : null);
            RefreshFromState();
        }

        private void OnEnable()
        {
            Canvas.preWillRenderCanvases += SyncSeedActions;
            SyncSeedActions();
        }

        private void OnDisable()
        {
            Canvas.preWillRenderCanvases -= SyncSeedActions;
            HideMemoryDisplay();
            if(PlantSeedButton!=null)PlantSeedButton.gameObject.SetActive(false);
            if(seedActionNotice!=null)seedActionNotice.transform.parent.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            Canvas.preWillRenderCanvases -= SyncSeedActions;
            PlantSeedButton?.onClick.RemoveListener(OnSeedActionClicked);
            if(backgroundPreview!=null)
            {
                backgroundPreview.InputBlocked=null;
                if(backgroundPreview.orbit!=null)backgroundPreview.orbit.InputBlocked=null;
            }
            MemoView?.DisposeOwnedResources();
            missionButton?.onClick.RemoveListener(OpenActivity);
            shopButton?.onClick.RemoveListener(OpenShop);
            homeTab?.onClick.RemoveListener(OpenHome);
            activityTab?.onClick.RemoveListener(OpenActivity);
            settingsTab?.onClick.RemoveListener(OpenCourse);
            TemporarySettingsButton?.onClick.RemoveListener(OpenSettings);
        }

        Vector2? rememberedAngles;

        private void Update()
        {
            if(IsGardenVisible)RefreshOverlayTextColor();
            if (growthConfirmation != null && Time.unscaledTime >= growthConfirmationUntil)
            {
                growthConfirmation = null;
                if (IsGardenVisible) RefreshFromState();
            }
        }

        public static int StageForGrowth(float growth) => GardenPlantVisuals.StageForGrowth(growth);

        bool showingPlantDemo;
        internal bool ShowingPlantDemo => showingPlantDemo;
        public void Show(bool visible) => Show(visible, false);

        internal void Show(bool visible, bool plantDemo)
        {
            bool nextDemo = visible && plantDemo && DebugAccess.Enabled;
            if (!visible || showingPlantDemo != nextDemo) HideMemoryDisplay();
            if (showingPlantDemo != nextDemo) showingPlantDemo = nextDemo;
            if(!visible && backgroundPreview!=null && backgroundPreview.gameObject.activeInHierarchy)
                rememberedAngles=backgroundPreview.orbit?.Angles;
            ConfigureNavigation();
            if(TemporarySettingsButton!=null)TemporarySettingsButton.gameObject.SetActive(visible);
            // Disable renderers before the drag target's OnDisable resets its view.
            if (gardenVisuals != null) gardenVisuals.SetActive(visible);
            if (homeCanvas != null)
            {
                EnsureHomeBackground();
                // Keep the actual home navigation mounted across all three tabs.
                // Mission pages own the Figma header and tabs, including the
                // distraction-free practice view. The garden canvas is restored on return.
                bool missionSurface=navigation!=null && navigation.activitiesPanel!=null && navigation.activitiesPanel.activeSelf;
                homeCanvas.gameObject.SetActive(!missionSurface);
                var background=homeCanvas.transform.Find("Background");
                if(background!=null)background.gameObject.SetActive(visible);
                var content=homeCanvas.transform.Find("SafePortraitFrame/MainContent");
                if(content!=null)
                {
                    // One actual TMP brand stays mounted in the same canvas on
                    // every tab, so font metrics and safe-area placement cannot drift.
                    EnsureSharedHeader(content);
                    var sharedHeader=content.Find("Shared header background");
                    // The settings page builds its own title in Awake/PrepareView.
                    // Recognize the owner before that first build as navigation
                    // can hide the garden before the settings canvas awakens.
                    bool settingsSurface = navigation != null && navigation.settingsPanel != null && navigation.settingsPanel.activeSelf
                        && navigation.GetComponentInChildren<SensorRawDisplay>(true) != null;
                    sharedHeader.gameObject.SetActive(!visible && !settingsSurface);
                    var brand=content.Find("Brand");
                    if(brand!=null)
                    {
                        brand.gameObject.SetActive(!visible && !settingsSurface);
                        var label=brand.GetComponent<TMP_Text>();
                        if(label!=null)label.color=sharedHeader.gameObject.activeInHierarchy
                            ?GardenThemeSurface.WoodInk:GardenUi.Green;
                    }
                    if(content.Find("GardenAndGrowth")!=null)content.Find("GardenAndGrowth").gameObject.SetActive(visible);
                    foreach(var label in new[]{title,date,stage,guide})if(label!=null)label.gameObject.SetActive(visible);
                    if(coinBalanceIcon!=null)coinBalanceIcon.gameObject.SetActive(visible);
                }
                RefreshMissionStatus();
                if (backgroundPreview != null) backgroundPreview.gameObject.SetActive(visible);
            }
            // Integrated tabs are opaque overlay canvases; rendering the legacy
            // scene behind them adds a needless camera/light pass on every frame.
            bool legacySceneVisible = homeCanvas == null && !visible;
            if (oldCamera != null) oldCamera.enabled = legacySceneVisible;
            if (oldLight != null) oldLight.enabled = legacySceneVisible;
            if (visible)
            {
                RefreshFromState();
                if(rememberedAngles.HasValue)backgroundPreview?.orbit?.RestoreAngles(rememberedAngles.Value);
            }
            SyncSeedActions();
        }

        public void ConfigureNavigation()
        {
            var content=homeCanvas==null?null:homeCanvas.transform.Find("SafePortraitFrame/MainContent");
            if(content==null)return;
            foreach(var name in new[]{"BottomNavigation","HomeTab","ActivityTab","SettingsTab"})
                if(content.Find(name)!=null)content.Find(name).gameObject.SetActive(false);
            var garden=content.Find("GardenAndGrowth");
            if(garden!=null)
                foreach(var name in new[]{"TodayMissionCard","TodayMissionCard_Edge","DailyStatus","MissionName","MissionEmblem"})
                    if(garden.Find(name)!=null)garden.Find(name).gameObject.SetActive(false);
            if(NavigationBar==null)
            {
                // Navigation uses the same width-based safe area as the mission pages.
                // Keep the garden's height-fitted scene composition independent.
                var navigationCanvas=GardenUi.Box(homeCanvas.transform,"Navigation safe area",0,0,1,1);
                var frame=GardenUi.Box(navigationCanvas.transform,"Shared mission navigation",0,0,1,1);
                var safeLayout=navigationCanvas.AddComponent<PrototypePortraitLayout>();
                safeLayout.designFrame=(RectTransform)frame.transform;
                safeLayout.fitByWidth=true;
                safeLayout.Apply();
                var design=FigmaMissionUi.Rect(frame.transform,"Figma 390 x 844",0,0,390,844);
                var fit=frame.AddComponent<FigmaMissionCanvasFit>();fit.Design=design;fit.Fit();
                NavigationBar=MissionBottomNavigation.Create(design,"홈",OpenHome,OpenActivity,OpenCourse,null);
                homeTab=NavigationBar.HomeButton;activityTab=NavigationBar.MissionButton;settingsTab=NavigationBar.CourseButton;
            }
            RefreshMissionStatus();
            if(TemporarySettingsButton!=null)return;
            TemporarySettingsButton=FigmaMissionUi.Button(content,"",512,20,184,104,OpenSettings,GardenUi.Pale,GardenUi.Green,32);
            TemporarySettingsButton.name="TemporarySettingsButton";
            // The artwork stays centered at the old label, with room around
            // the original texture for its white outline.
            TemporarySettingsButton.GetComponent<Image>().color=Color.clear;
            var decoration=TemporarySettingsButton.transform.Find("Garden theme surface");
            if(decoration!=null)decoration.gameObject.SetActive(false);
            TemporarySettingsButton.GetComponentInChildren<Text>().gameObject.SetActive(false);
            var settingsIcon=GardenUi.Box(TemporarySettingsButton.transform,"Settings gear icon",0,.5f,0,0).AddComponent<RawImage>();
            settingsIcon.rectTransform.pivot=new Vector2(0,.5f);
            const float gearSize = 88f, outlinePadding = 4f, iconScale = .8f;
            float paddingUv = outlinePadding / gearSize;
            float iconSize = (gearSize + 2 * outlinePadding) * iconScale;
            settingsIcon.rectTransform.anchoredPosition=new Vector2(136-iconSize*.5f,0);
            settingsIcon.rectTransform.sizeDelta=new Vector2(iconSize,iconSize);
            settingsIcon.uvRect=new Rect(-paddingUv,-paddingUv,1+2*paddingUv,1+2*paddingUv);
            settingsIcon.texture=Resources.Load<Texture2D>("UI/Textures/GardenSettingsGear");
            settingsIcon.material=Resources.Load<Material>("UI/GardenSettingsGearOutline");
            settingsIcon.color=new Color32(162, 155, 151, 255);
            settingsIcon.raycastTarget=false;
            TemporarySettingsButton.targetGraphic=settingsIcon;
            var rect=(RectTransform)TemporarySettingsButton.transform;
            rect.anchorMin=rect.anchorMax=new Vector2(1,1);rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=new Vector2(-116,-72);
            if(date!=null && backgroundPreview==null)
            {
                var dateRect=date.rectTransform;
                dateRect.anchorMin=dateRect.anchorMax=new Vector2(1,1);dateRect.pivot=new Vector2(1,1);
                dateRect.anchoredPosition=new Vector2(-232,-32);dateRect.sizeDelta=new Vector2(160,48);
            }
        }

        public void RefreshMissionStatus()
        {
            if(NavigationBar==null)return;
            var loop=activity!=null?activity:navigation==null||navigation.activitiesPanel==null?null:navigation.activitiesPanel.GetComponent<WeekOneQuestDemo>();
            var snapshot = loop != null && loop.HasOpenState ? loop.Service.Snapshot : null;
            // Settings borrows the home canvas's tabs, but is not a selected
            // Home page. Keep that distinction during badge/state refreshes too.
            bool settingsVisible=navigation!=null && navigation.settingsPanel!=null && navigation.settingsPanel.activeSelf;
            NavigationBar.Refresh(settingsVisible?null:"홈",snapshot == null ? (bool?)null : FocusNavigationStatus.NeedsAttention(snapshot),
                snapshot != null && FocusNavigationStatus.HasOptional(snapshot));
        }

        static void EnsureSharedHeader(Transform content)
        {
            if(content.Find("Shared header background")!=null)return;
            var background=GardenUi.Box(content,"Shared header background",0,1,1,0,GardenUi.Background);
            GardenThemeSurface.Apply(background,GardenThemeSurface.Style.Header);
            GardenUi.FromTop(background.transform,0,96);
            // This canvas is above the scrolling tab bodies. An opaque band
            // also prevents hidden controls from receiving taps behind the header.
            background.transform.SetAsFirstSibling();
        }

        void EnsureHomeBackground()
        {
            if (homeCanvas == null || backgroundPreview != null) return;
            foreach (var label in homeCanvas.GetComponentsInChildren<TMP_Text>(true)) GardenTypography.ApplyBody(label);
            GardenTypography.ApplyDisplay(title);
            GardenTypography.ApplyDisplay(stage);
            var brand = homeCanvas.transform.Find("SafePortraitFrame/MainContent/Brand")?.GetComponent<TMP_Text>();
            GardenTypography.ApplyDisplay(brand);
            if(brand!=null)brand.color=GardenUi.Green;
            if(date!=null)date.color=GardenUi.Muted;
            if(title!=null)title.color=GardenUi.Ink;
            if(guide!=null)guide.color=GardenUi.Muted;
            if(dailyStatus!=null)dailyStatus.color=GardenUi.Muted;
            if(missionName!=null)missionName.color=GardenUi.Ink;
            ApplyShopButtonAppearance();
            if(shopButton!=null)foreach(var label in shopButton.GetComponentsInChildren<TMP_Text>(true))
            { label.text="정원 상점";label.color=Color.white; }
            backgroundPreview = homeCanvas.GetComponentInChildren<PrototypeGardenPreviewLayout>(true);
            if (backgroundPreview == null) return;
            backgroundPreview.InputBlocked=()=>GardenMemoPopup.IsOpen || IsMemorySpotlightActive || activity?.SeedPlantingInProgress==true;
            if(backgroundPreview.orbit!=null)
            {
                backgroundPreview.orbit.InputBlocked=backgroundPreview.InputBlocked;
                backgroundPreview.orbit.SmoothUserOrbit=true;
            }
            backgroundPreview.excludedBoundsRoot = plant != null ? plant.transform : null;
            backgroundPreview.UseFullScreenBackground(homeCanvas);
            // Keep the whole island in view, with the plant nearer the visual centre
            // and spare sky above it rather than a large gap above the information.
            backgroundPreview.horizontalPadding=32;
            backgroundPreview.compositionAnchorY=.24f;
            if(backgroundPreview.orbit!=null)
            {
                backgroundPreview.orbit.defaultAngles=new Vector2(-18,36);
                backgroundPreview.orbit.SetFocus(new Vector3(0,.26f,0));
                backgroundPreview.orbit.ResetView();
            }
            var content = homeCanvas.transform.Find("SafePortraitFrame/MainContent");
            var home = content.Find("GardenAndGrowth");
            PlaceOverlayText(date,content,48,TopStatusTextY,184,TopStatusTextHeight,TopStatusFontSize,false);
            PlaceOverlayText(guide,content,232,TopStatusTextY,184,TopStatusTextHeight,TopStatusFontSize,true);
            EnsureCoinBalanceIcon(content);
            var growth=home.Find("Growth surface") as RectTransform;
            if(growth==null)growth=(RectTransform)GardenUi.Box(home,"Growth surface",0,0,1,0,Color.clear).transform;
            growth.gameObject.SetActive(true);GardenUi.Round(growth.GetComponent<Image>(),Color.clear);
            var oldSurface=growth.Find("Garden theme surface");
            if(oldSurface!=null)oldSurface.gameObject.SetActive(false);
            growth.GetComponent<Image>().raycastTarget=true;
            var plantButton=growth.GetComponent<Button>()??growth.gameObject.AddComponent<Button>();
            plantButton.transition=Selectable.Transition.None;
            growth.anchorMin=growth.anchorMax=growth.pivot=new Vector2(0,1);
            growth.anchoredPosition=new Vector2(24,-60);growth.sizeDelta=new Vector2(672,244);growth.SetAsFirstSibling();
            SetUpMemoryDisplay(plantButton);
            GardenSfxButton.Attach(plantButton);
            var frameObject=new GameObject("Garden outline frame",typeof(RectTransform));
            var frameRect=(RectTransform)frameObject.transform;frameRect.SetParent(growth,false);
            frameRect.anchorMin=Vector2.zero;frameRect.anchorMax=Vector2.one;frameRect.offsetMin=frameRect.offsetMax=Vector2.zero;
            plantInformationFrame=frameObject.AddComponent<GardenOutlineFrame>();
            plantInformationFrame.raycastTarget=false;
            PlaceOverlayText(title,growth,24,PlantTitleTop,624,96,72,false);
            if(title!=null)title.alignment=TextAlignmentOptions.Midline;
            if(stage!=null)
            {
                PlaceOverlayText(stage,growth,24,119,624,48,36,false);
                stage.alignment=TextAlignmentOptions.Midline;
                stage.raycastTarget=false;stage.gameObject.SetActive(true);
            }
            if(progressDots!=null)for(int i=0;i<progressDots.Length;i++)if(progressDots[i]!=null)
            {
                var rect=(RectTransform)progressDots[i].transform;rect.SetParent(growth,false);
                rect.anchorMin=rect.anchorMax=new Vector2(0,1);rect.pivot=new Vector2(0,1);
                rect.anchoredPosition=new Vector2(212+64*i,-170);rect.sizeDelta=new Vector2(56,40);progressDots[i].gameObject.SetActive(true);
                progressDots[i].topColor=progressDots[i].bottomColor=Color.clear;progressDots[i].borderWidth=0;
                progressDots[i].raycastTarget=false;
                var decoration=rect.Find("Garden theme surface");
                if(decoration!=null)decoration.gameObject.SetActive(false);
                var symbol=i==0?PrototypeUiIcon.Symbol.Seed:i==1?PrototypeUiIcon.Symbol.Leaf:
                    i==2?PrototypeUiIcon.Symbol.Pot:PrototypeUiIcon.Symbol.Flower;
                var icon=GardenUi.Icon(rect,symbol,.5f,.5f,0,0);
                icon.rectTransform.sizeDelta=new Vector2(40,40);
            }
            if(shopButton!=null)
            {
                var rect=(RectTransform)shopButton.transform;
                rect.SetParent(home,false);
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,0);
                rect.anchoredPosition=new Vector2(0,72);rect.sizeDelta=new Vector2(300,96);
                foreach(var label in shopButton.GetComponentsInChildren<TMP_Text>(true))label.fontSize=32;
            }
            EnsureSeedActions();
            foreach(var name in new[]{"Home overview surface","Brand"})
                if(content.Find(name)!=null)content.Find(name).gameObject.SetActive(false);
            if(home!=null)foreach(var name in new[]{"Garden view controls","보기 +","보기 −"})
                if(home.Find(name)!=null)home.Find(name).gameObject.SetActive(false);
            // Frame the camera between the actual top information and bottom
            // shop control. Moving the panel must also move its framing boundary.
            OverlayTopBoundary=growth;
            backgroundPreview.upperBoundary=OverlayTopBoundary;
            backgroundPreview.lowerBoundary=shopButton!=null?(RectTransform)shopButton.transform:null;
            backgroundPreview.SetSubjectFocus(false);
            RefreshOverlayTextColor();
            var sky = GardenSkyEnvironment.Ensure(gardenCamera, gardenVisuals != null ? gardenVisuals.transform : null);
            if (sky != null) sky.PreviewLayout = backgroundPreview;
        }

        void ApplyShopButtonAppearance() => ApplyGardenActionAppearance(shopButton);

        static void ApplyGardenActionAppearance(Button button)
        {
            if(button==null)return;
            var texture=Resources.Load<Texture2D>("UI/Textures/GardenShopWalnutUI");
            if(texture==null){GardenButtonBotanicals.Apply(button,true);return;}
            GardenButtonBotanicals.Apply(button,false);
            foreach(var oldFace in button.GetComponentsInChildren<GardenThemeSurface>(true))
                oldFace.gameObject.SetActive(false);
            // The approved face includes transparent rounded corners. Hide the
            // old green fill and transfer full-rectangle hit testing to this face.
            var oldSurface=button.GetComponent<PrototypeUiSurface>();
            if(oldSurface!=null)oldSurface.enabled=false;
            var rect=button.transform.Find("Walnut shop face") as RectTransform;
            if(rect==null)
            {
                rect=(RectTransform)new GameObject("Walnut shop face",typeof(RectTransform),typeof(RawImage)).transform;
                rect.SetParent(button.transform,false);
            }
            rect.SetAsFirstSibling();rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=rect.offsetMax=Vector2.zero;
            var face=rect.GetComponent<RawImage>();
            face.texture=texture;face.color=Color.white;face.raycastTarget=true;
            button.targetGraphic=face;
            var colors=button.colors;
            colors.normalColor=colors.highlightedColor=colors.selectedColor=Color.white;
            colors.pressedColor=new Color(.78f,.78f,.78f,1);
            colors.disabledColor=new Color(.65f,.65f,.65f,1);
            button.colors=colors;
        }

        static void PlaceOverlayText(TMP_Text label,Transform parent,float x,float y,float width,float height,int size,bool right)
        {
            if(label==null)return;var rect=label.rectTransform;rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(right?1:0,1);
            rect.anchoredPosition=new Vector2(right?-x:x,-y);rect.sizeDelta=new Vector2(width,height);
            label.fontSize=size;label.enableAutoSizing=false;label.textWrappingMode=TextWrappingModes.NoWrap;
            label.overflowMode=TextOverflowModes.Ellipsis;label.alignment=right?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft;
            label.raycastTarget=false;
        }

        void EnsureCoinBalanceIcon(Transform parent)
        {
            var existing=parent.Find("Garden coin balance icon");
            if(existing!=null)coinBalanceIcon=existing.GetComponent<PrototypeUiIcon>();
            if(coinBalanceIcon==null)
            {
                var iconObject=new GameObject("Garden coin balance icon",typeof(RectTransform));
                var rect=(RectTransform)iconObject.transform;
                rect.SetParent(parent,false);
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(1,1);
                rect.sizeDelta=Vector2.one*CoinIconSize;
                coinBalanceIcon=iconObject.AddComponent<PrototypeUiIcon>();
            }
            coinBalanceIcon.symbol=PrototypeUiIcon.Symbol.Coin;
            coinBalanceIcon.color=Color.white;
            coinBalanceIcon.raycastTarget=false;
        }

        void LayoutCoinBalance()
        {
            if(guide==null || coinBalanceIcon==null)return;
            // Measure the number instead of reserving an empty text box between
            // the coin and a right-aligned short balance. Large balances can fit
            // without colliding with the date or settings touch area.
            PlaceOverlayText(guide,coinBalanceIcon.transform.parent,232,TopStatusTextY,184,TopStatusTextHeight,TopStatusFontSize,true);
            float width=Mathf.Clamp(guide.GetPreferredValues(guide.text).x+2,24,184);
            guide.rectTransform.sizeDelta=new Vector2(width,TopStatusTextHeight);
            guide.alignment=TextAlignmentOptions.MidlineLeft;
            guide.enableAutoSizing=true;guide.fontSizeMin=24;guide.fontSizeMax=TopStatusFontSize;
            var iconRect=coinBalanceIcon.rectTransform;
            iconRect.anchoredPosition=new Vector2(-232-width-8,-(TopStatusTextY+(TopStatusTextHeight-CoinIconSize)*.5f));
            iconRect.sizeDelta=Vector2.one*CoinIconSize;
        }

        public static Color OverlayTextColor(float daylight)=>daylight>=.5f?Color.black:Color.white;
        public static string CurrentPlantName(PlantRecipe recipe) => GardenPlantVisuals.SpeciesName(recipe);

        public static string GrowthStageName(PlantRecipe recipe, float? legacyGrowth = null)
        {
            if (recipe == null) return "식물";
            var names = recipe.GrowthScheduleVersion == 0 ? LegacyStageNames : StageNames;
            return names[PlantStageIndex(recipe, legacyGrowth)];
        }

        public static string VisiblePlantName(PlantRecipe recipe, bool completed, float? legacyGrowth = null)
            => completed ? CurrentPlantName(recipe) : GrowthStageName(recipe, legacyGrowth);

        static int PlantStageIndex(PlantRecipe recipe, float? legacyGrowth = null)
        {
            if (recipe == null) return 0;
            if (recipe.GrowthScheduleVersion != 0)
            {
                int step = PlantGrowthSchedule.CompletedMissions(recipe);
                return step == 0 ? 0 : step < 4 ? 1 : step < 6 ? 2 : 3;
            }
            if (legacyGrowth.HasValue) return StageForGrowth(legacyGrowth.Value);
            if (recipe.GrowthMode == PlantGrowthMode.NutrientPurchases)
                return recipe.GrowthStep < 3 ? 0 : recipe.GrowthStep < 4 ? 1 : recipe.Mature ? 3 : 2;
            return StageForGrowth((float)recipe.Growth * .3f);
        }

        void SetPlantTitle(string text, bool completed)
        {
            if (title == null) return;
            title.text = text;
            var position = title.rectTransform.anchoredPosition;
            position.y = -(completed ? CompletedPlantTitleTop : PlantTitleTop);
            title.rectTransform.anchoredPosition = position;
        }

        public void RefreshOverlayTextColor()
        {
            var sky=gardenVisuals==null?null:gardenVisuals.GetComponent<GardenSkyEnvironment>();
            double hour=GardenVisualClock.CurrentHour;
            Color decorationInk=OverlayTextColor(sky!=null?sky.Daylight:hour>=6&&hour<18?1:0);
            if(title!=null)title.color=Color.white;
            if(date!=null)date.color=Color.white;
            if(guide!=null)guide.color=Color.white;
            if(stage!=null)stage.color=Color.white;
            if(plantInformationFrame!=null)plantInformationFrame.color=new Color(1,1,1,.42f);
            if(progressDots!=null)foreach(var dot in progressDots)if(dot!=null)
            {
                var icon=dot.GetComponentInChildren<PrototypeUiIcon>();
                if(icon!=null)icon.color=new Color(decorationInk.r,decorationInk.g,decorationInk.b,dot.color==Green?.9f:.28f);
            }
        }

        public void SetViewControlsExpanded(bool expanded)
        {
            ViewControlsExpanded=false;
        }

        // A presentation preset changes only the view, never the saved garden.
        public void ResetView()
        {
            EnsureHomeBackground();
            backgroundPreview?.SetSubjectFocus(false);
            backgroundPreview?.SetZoom(.85f);
            backgroundPreview?.orbit?.ResetView();
            SetViewControlsExpanded(false);
            RenderView();
        }

        public void ShowGrowthConfirmation(int nutrientCost)
        {
            growthConfirmation = "미션을 마쳐 식물이 자랐어요";
            growthConfirmationUntil = Time.unscaledTime + 3.5f;
            RefreshFromState();
        }

        public void SetOverview(bool overview)
        {
            backgroundPreview?.SetSubjectFocus(!overview);
            RenderView();
        }

        public void SetZoom(float zoom)
        {
            backgroundPreview?.SetZoom(zoom);
            RenderView();
        }

        void RenderView()
        {
            if (!Application.isPlaying || gardenVisuals == null || !gardenVisuals.activeInHierarchy || gardenCamera == null) return;
            // A growth sequence can temporarily own the camera with the scheduler disabled.
            // Its own presentation draws until OnEnable requests the restored garden frame.
            GardenSkyEnvironment.RequestViewRender(gardenCamera);
        }

        static void CenterInGrowthSurface(RectTransform item, RectTransform surface)
        {
            float x = item.anchoredPosition.x - surface.anchoredPosition.x;
            item.SetParent(surface, false);
            item.anchorMin = item.anchorMax = new Vector2(0, .5f);
            item.pivot = new Vector2(item.pivot.x, .5f);
            item.anchoredPosition = new Vector2(x, 0);
        }

        static void StyleTab(Button button,TMP_Text label,bool selected)
        {
            if(button==null)return;
            var surface=button.GetComponent<PrototypeUiSurface>();
            if(surface!=null)
            {
                surface.topColor=surface.bottomColor=selected?GardenUi.Pale:Color.clear;
                surface.color=Color.white;surface.SetAllDirty();
            }
            if(label!=null){label.color=selected?GardenUi.Green:GardenUi.Muted;label.fontStyle=selected?FontStyles.Bold:FontStyles.Normal;}
            var icon=button.GetComponentInChildren<PrototypeUiIcon>();
            if(icon!=null)icon.color=selected?GardenUi.Green:GardenUi.Muted;
            CenterTabContents(button,label,icon);
            GardenThemeSurface.Apply(button.gameObject,selected?GardenThemeSurface.Style.Selected:GardenThemeSurface.Style.Paper);
        }

        static void CenterTabContents(Button button,TMP_Text label,PrototypeUiIcon icon)
        {
            if(label==null || icon==null)return;
            // Center the icon and its actual text width together, including
            // the wider bold label when this tab becomes selected.
            var layout=button.GetComponent<HorizontalLayoutGroup>() ?? button.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment=TextAnchor.MiddleCenter;
            layout.padding=new RectOffset(8,8,0,0);
            layout.spacing=8;
            layout.childControlWidth=layout.childControlHeight=true;
            layout.childForceExpandWidth=layout.childForceExpandHeight=false;
            icon.transform.SetAsFirstSibling();
            var iconSize=icon.GetComponent<LayoutElement>() ?? icon.gameObject.AddComponent<LayoutElement>();
            iconSize.minWidth=iconSize.preferredWidth=32;
            iconSize.minHeight=iconSize.preferredHeight=32;
            iconSize.flexibleWidth=iconSize.flexibleHeight=0;
            label.margin=Vector4.zero;
            label.textWrappingMode=TextWrappingModes.NoWrap;
            label.alignment=TextAlignmentOptions.MidlineLeft;
        }

        public void RefreshFromState()
        {
            if(activity?.SeedPlantingInProgress==true && !activity.SeedPlantingRevealed)
            { SyncSeedActions(); return; }
            // The shop and plant detail temporarily own this camera's scene.
            // Their close handler restores the saved garden after releasing it.
            if (activity != null && activity.HasIntegratedGardenPreview) return;
            RefreshFromState(activity != null && activity.HasOpenState ? activity.Service.Snapshot : null);
        }

        public void RefreshFromState(GardenState saved)
        {
            // The committed seed becomes visible at the planting flash. Timed
            // refreshes must not reveal it before the sequence requests that point.
            if(activity?.SeedPlantingInProgress==true && !activity.SeedPlantingRevealed)
            { SyncSeedActions(); return; }
            using var timing = UiPerformanceProbe.Measure("Home.RefreshFromState");
            RefreshMissionStatus();
            EnsureHomeBackground();
            GardenSkyEnvironment.Ensure(gardenCamera, gardenVisuals != null ? gardenVisuals.transform : null);
            if (activity == null || !activity.HasOpenState || saved == null)
            {
                HideMemoryDisplay();
                memoryOverlay?.Bind(null,Array.Empty<GardenMemoryOverlay.Entry>());
                if(memoryOverlay!=null)UpdateMemoryToggle();
                if (gardenVisuals != null) gardenVisuals.SetActive(false);
                SetPlantTitle("저장 상태 확인 필요", false);
                if (guide != null) guide.text = "기존 데이터를 보존했습니다. 저장 공간을 확인해 주세요.";
                if(coinBalanceIcon!=null)coinBalanceIcon.gameObject.SetActive(false);
                if(progressDots!=null)foreach(var dot in progressDots)if(dot!=null)dot.gameObject.SetActive(false);
                if(guide!=null && OverlayTopBoundary!=null)
                {
                    PlaceOverlayText(guide,OverlayTopBoundary,24,126,624,102,30,false);
                    guide.alignment=TextAlignmentOptions.Midline;guide.textWrappingMode=TextWrappingModes.Normal;
                }
                if (stage != null)
                {
                    stage.text = "";
                    stage.gameObject.SetActive(false);
                }
                if (dailyStatus != null) dailyStatus.text = "정원을 표시할 수 없어요";
                if (missionName != null) missionName.text = "활동 화면에서 자세한 안내를 확인해 주세요";
                SyncSeedActions();
                return;
            }
            // The service owns persistence. This detached snapshot also supports
            // unpaid previews without changing the saved recipe or wallet.
            if (showingPlantDemo && !DebugAccess.Enabled) { HideMemoryDisplay(); showingPlantDemo = false; }
            if (showingPlantDemo) saved = DebugGardenPlant.For(saved).Project(saved);
            else GardenPlantVisuals.Sync(saved);
            BindCurrentPlant(saved);
            bool hasCurrent=GardenPlantVisuals.HasCurrentPlant(saved);
            bool plantCompleted = hasCurrent && GardenPlantVisuals.IsCompleted(saved);
            float growth = GardenPlantVisuals.TotalGrowth(saved);
            RenderPlant(hasCurrent?saved.PlantAppearance.Recipe:null, growth, shownPlant?.RenderScale, VisibleMemoryInputs, MemoryPage);
            BindMemoryDisplay(saved);
            RetirePaperMemos();
            if (date != null) date.text = CurrentDateText();
            SetPlantTitle(showingPlantDemo && hasCurrent ? "시연 · " + GardenPlantVisuals.SpeciesName(RenderedRecipe) : hasCurrent ? VisiblePlantName(RenderedRecipe, plantCompleted, growth) : "새 식물을 기다려요", plantCompleted);
            if (guide != null) guide.text = saved.Coins.ToString("N0");
            if(coinBalanceIcon!=null)coinBalanceIcon.gameObject.SetActive(IsGardenVisible);
            LayoutCoinBalance();
            if (stage != null)
            {
                stage.text = plantCompleted ? "" : hasCurrent
                    ? PlantGrowthSchedule.CompletedMissions(RenderedRecipe) + " / " + PlantGrowthSchedule.MissionTarget(RenderedRecipe) + "단계"
                    : "씨앗을 심어 주세요";
                stage.gameObject.SetActive(!plantCompleted && IsGardenVisible);
            }
            if (progressDots != null)
            {
                bool showProgress = hasCurrent && !plantCompleted;
                int visualStage = showProgress ? PlantStageIndex(RenderedRecipe, growth) : 0;
                for (int i = 0; i < progressDots.Length; i++)
                    if (progressDots[i] != null)
                    {
                        progressDots[i].gameObject.SetActive(showProgress);
                        progressDots[i].color = i <= visualStage ? Green : Pale;
                    }
            }
            var active = saved.Sessions.LastOrDefault(s => FocusMissionPolicy.IsFocus(s) && FocusMissionPolicy.IsActive(s));
            var completed = saved.Sessions.LastOrDefault(s => FocusMissionPolicy.IsFocus(s) && s.InstanceId == saved.LastCycleId && s.Status == ParticipationState.RewardCommitted);
            if (dailyStatus != null) dailyStatus.text = active != null ? "이어서 하기"
                : completed != null ? "오늘 완료한 활동" : "오늘의 활동";
            if (missionName != null) missionName.text = active != null ? (active.MissionTitleSnapshot ?? FocusMissionCatalog.Find(active.MissionId)?.Title ?? "활동 이어가기")
                : completed != null ? (completed.MissionTitleSnapshot ?? FocusMissionCatalog.Find(completed.MissionId)?.Title ?? "참여 기록 보기") : "활동 선택하기";
            if (missionActionLabel != null) missionActionLabel.text = active != null ? "활동 이어가기" : "오늘의 활동";
            if (homeTabLabel != null) homeTabLabel.text = "홈";
            if (activityTabLabel != null) activityTabLabel.text = "미션";
            if (settingsTabLabel != null) settingsTabLabel.text = "기록";
            RefreshAdditions(saved);
            RefreshOverlayTextColor();
            SyncSeedActions();
            if (homeCanvas != null && homeCanvas.gameObject.activeInHierarchy) RenderView();
        }

        void RenderPlant(PlantRecipe recipe, float growth, float? savedScale=null,
            IReadOnlyList<PlantMemoryLeaf> memories=null, int memoryPage=0)
        {
            if (gardenRoot == null) return;
            // Keep serialized prototype assets for the standalone scene and a
            // clean revert; only the integrated home replaces its visible model.
            if (plant != null)
            {
                plant.seed.SetActive(false);
                plant.sprout.SetActive(false);
                plant.bud.gameObject.SetActive(false);
                plant.blossomAnchor.gameObject.SetActive(false);
            }
            var footprint = new Vector2(0, .12f);
            float ground = GardenSceneModels.GroundHeight(gardenRoot, footprint);
            if (Planter == null) Planter = GardenPlantPlanter.Create(gardenRoot);
            Planter.transform.localPosition = new Vector3(footprint.x, ground + .002f, footprint.y);
            PlantingHeight = ground + .002f + GardenPlantPlanter.SoilHeight + .002f;
            if(recipe==null)
            {
                // Retire only the live model. Its owned mesh/material are released
                // by ProceduralPlantView while the soil and island remain in place.
                backgroundPreview?.SetSubjectFocus(false);
                bool removed=ProceduralPlant!=null;
                if(ProceduralPlant!=null)
                {
                    var retired=ProceduralPlant.gameObject;
                    ProceduralPlant.DisposeOwnedResources();
                    retired.SetActive(false);
                    ProceduralPlant=null;
                    if(Application.isPlaying)Destroy(retired);
                    else DestroyImmediate(retired);
                }
                RenderedRecipe=null;plantSignature=null;
                backgroundPreview?.SetSubject(null,Planter.transform);
                if(removed)backgroundPreview?.RecalculateBounds();
                return;
            }
            if (ProceduralPlant == null)
            {
                var model = new GameObject("Saved procedural garden plant");
                model.transform.SetParent(gardenRoot, false);
                ProceduralPlant = model.AddComponent<ProceduralPlantView>();
                GardenSceneModels.ConfigureRenderers(model);
            }
            string signature = PlantCodec.Encode(recipe)+"|"+GardenMemoryPicker.Signature(memories,memoryPage);
            bool meshChanged = signature != plantSignature;
            if (meshChanged)
            {
                ProceduralPlant.Render(recipe,memories,memoryPage);
                plantSignature = signature;
            }
            if (ProceduralPlant.MemoryGlow != null)
            {
                ProceduralPlant.MemoryGlow.ReducedMotion = FigmaMissionUi.ReducedMotion;
                ProceduralPlant.MemoryGlow.Sample(Time.unscaledTime);
            }
            RenderedRecipe = recipe;
            // The generated plant is the garden's main subject, while each
            // species keeps its own proportions and exact saved mesh.
            float scale = savedScale??GardenPlantVisuals.ScaleForGrowth(growth);
            bool scaleChanged = ProceduralPlant.transform.localScale != Vector3.one * scale;
            ProceduralPlant.transform.localScale = Vector3.one * scale;
            // A growing branch changes the bounds, never the stem's soil point.
            ProceduralPlant.transform.localPosition = new Vector3(footprint.x, PlantingHeight, footprint.y);
            backgroundPreview?.SetSubject(ProceduralPlant.transform, Planter.transform);
            if (meshChanged || scaleChanged)
                homeCanvas?.GetComponentInChildren<PrototypeGardenPreviewLayout>(true)?.RecalculateBounds();
        }

        void RetirePaperMemos()
        {
            if(MemoView==null)return;
            var retired=MemoView.gameObject;MemoView.DisposeOwnedResources();MemoView=null;
            if(Application.isPlaying)Destroy(retired);else DestroyImmediate(retired);
        }

        public void RefreshDate()
        {
            if (date == null || homeCanvas == null || !homeCanvas.gameObject.activeInHierarchy) return;
            var today = CurrentDateText();
            if (date.text != today) date.text = today;
        }

        string CurrentDateText()=>activity!=null&&activity.HasOpenState
            ?TimeZoneInfo.ConvertTime(activity.Service.CurrentUtc,activity.Service.CurrentTimeZone).ToString("M월 d일")
            :DateTime.Now.ToString("M월 d일");

        void OpenHome() => navigation?.ShowIsland();
        void OpenActivity() => navigation?.ShowActivities();
        void OpenCourse() => navigation?.ShowCourse();
        void OpenSettings() => navigation?.ShowSettings();
        void OpenShop()
        {
            bool fromDemo = showingPlantDemo && DebugAccess.Enabled;
            navigation?.OpenActivityPanel(rememberTab: !fromDemo);
            activity?.ShowShop(fromDemo);
        }

        void RefreshAdditions(GardenState saved)
        {
            if (gardenRoot == null) return;
            var signature=string.Join("|",saved.Environments.Select(e=>e.EnvironmentId+":"+e.Slot))+"/"+saved.DailyDecisions.LastOrDefault()?.VisitorId;
            if(additions!=null && signature==additionsSignature)return;additionsSignature=signature;
            memoryOverlay?.InvalidateOcclusion();
            if (additions != null)
            {
                additions.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(additions.gameObject);
                else DestroyImmediate(additions.gameObject);
            }
            additions = new GameObject("Saved garden additions").transform;
            additions.SetParent(gardenRoot, false);
            foreach (var item in saved.Environments)
                GardenSceneModels.CreateEnvironment(item.EnvironmentId, additions);
            var visitor = saved.DailyDecisions.LastOrDefault()?.VisitorId;
            if (!string.IsNullOrEmpty(visitor)) GardenSceneModels.CreateVisitor(visitor, additions);
            homeCanvas.GetComponentInChildren<PrototypeGardenPreviewLayout>(true)?.RecalculateBounds();
        }

    }
}
