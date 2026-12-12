using CapstoneDesign.Prototype;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class GardenHomePresenter
    {
        public Button PlantSeedButton { get; private set; }
        Button plantDemoShortcut;
        TMP_Text seedActionLabel, seedActionNotice;
        GardenThemeSurface seedActionSurface;
        RectTransform albumActionFace;
        const float GardenActionBottom=72, GardenActionWidth=300, GardenActionHeight=96, GardenActionGap=24;
        static readonly Color GrowthActionTint=new Color32(255,230,140,255);
        static readonly Color GrowthActionInk=new Color32(70,49,18,255);
        static readonly Color AlbumActionInk=new Color32(32,65,77,255);

        bool SeedActionsOnHome => isActiveAndEnabled && IsGardenVisible && homeCanvas!=null
            && homeCanvas.enabled && homeCanvas.gameObject.activeInHierarchy;

        void EnsureSeedActions()
        {
            if(PlantSeedButton!=null || shopButton==null || shopButton.transform.parent==null)return;
            var parent=shopButton.transform.parent;
            var node=new GameObject("PlantSeedButton",typeof(RectTransform),typeof(Image),typeof(Button));
            node.transform.SetParent(parent,false);
            var hit=node.GetComponent<Image>();hit.color=Color.clear;hit.raycastTarget=true;
            PlantSeedButton=node.GetComponent<Button>();
            PlantSeedButton.navigation=new Navigation {mode=Navigation.Mode.Automatic};
            PlantSeedButton.onClick.AddListener(OnSeedActionClicked);
            PlantSeedButton.targetGraphic=hit;
            seedActionSurface=GardenThemeSurface.Apply(node,GardenThemeSurface.Style.Primary);
            // Restore the former garden shop's leaf crop; the root keeps the full hit rectangle.
            seedActionSurface.textureZoom=2f;
            albumActionFace=CreateAlbumActionFace(node.transform);
            albumActionFace.gameObject.SetActive(false);
            seedActionLabel=CreateSeedActionLabel(node.transform,"PlantSeedButton.Label",32);
            seedActionLabel.text="씨앗 심기";
            seedActionLabel.textWrappingMode=TextWrappingModes.NoWrap;
            seedActionLabel.overflowMode=TextOverflowModes.Ellipsis;
            seedActionLabel.rectTransform.offsetMin=new Vector2(18,0);
            seedActionLabel.rectTransform.offsetMax=new Vector2(-18,0);
            node.AddComponent<FocusControlFeedback>().Control=PlantSeedButton;
            GardenSfxButton.Attach(PlantSeedButton);
            node.SetActive(false);

            var shortcut=new GameObject("Garden.PlantDemoControls",typeof(RectTransform),typeof(Image),typeof(Button));
            shortcut.transform.SetParent(parent,false);
            GardenUi.Round(shortcut.GetComponent<Image>(),new Color32(56,78,53,235));
            plantDemoShortcut=shortcut.GetComponent<Button>();
            plantDemoShortcut.targetGraphic=shortcut.GetComponent<Image>();
            CreateSeedActionLabel(shortcut.transform,"PlantDemoShortcut.Label",26).text="식물 시연 조작";
            plantDemoShortcut.onClick.AddListener(()=>{
                if(DebugAccess.Enabled && SeedActionsOnHome && !GardenMemoPopup.IsOpen)navigation?.ShowPlantDemoControls();
            });
            GardenSfxButton.Attach(plantDemoShortcut);
            shortcut.SetActive(false);

            var error=new GameObject("Seed action notice",typeof(RectTransform),typeof(Image));
            error.transform.SetParent(parent,false);
            var background=error.GetComponent<Image>();
            GardenUi.Round(background,new Color(.08f,.14f,.10f,.82f));background.raycastTarget=false;
            seedActionNotice=CreateSeedActionLabel(error.transform,"Seed action notice.Label",30);
            seedActionNotice.textWrappingMode=TextWrappingModes.Normal;
            seedActionNotice.rectTransform.offsetMin=new Vector2(12,4);
            seedActionNotice.rectTransform.offsetMax=new Vector2(-12,-4);
            error.SetActive(false);
        }

        static RectTransform CreateAlbumActionFace(Transform parent)
        {
            var group = FigmaMissionUi.Rect(parent, "Garden.AlbumPolaroid", 0, 0, 300, 96);
            group.anchorMin=Vector2.zero; group.anchorMax=Vector2.one;
            group.offsetMin=group.offsetMax=Vector2.zero;
            var shadow = FigmaMissionUi.Box(group, "Photo button shadow", 0, 0, 300, 96, new Color32(29,58,68,88), 22);
            shadow.anchorMin=Vector2.zero; shadow.anchorMax=Vector2.one;
            shadow.offsetMin=Vector2.zero; shadow.offsetMax=new Vector2(0,-5);
            var rim = FigmaMissionUi.Box(group, "Cream rim", 0, 0, 300, 96, new Color32(244,245,236,255), 22);
            rim.anchorMin=Vector2.zero; rim.anchorMax=Vector2.one;
            rim.offsetMin=new Vector2(0,3); rim.offsetMax=Vector2.zero;
            var face = FigmaMissionUi.Box(rim, "Sky blue", 2, 2, 296, 92, new Color32(226,237,241,255), 21);
            face.anchorMin=Vector2.zero; face.anchorMax=Vector2.one;
            face.offsetMin=new Vector2(2,3); face.offsetMax=new Vector2(-2,-2);
            var photos = FigmaMissionUi.Rect(face, "Instant photos", 0, 0, 89, 91);
            photos.anchorMin=photos.anchorMax=photos.pivot=new Vector2(0,.5f);
            photos.anchoredPosition=Vector2.zero;

            RectTransform Photo(string name, float x, float y, float angle, Color field)
            {
                var frame = FigmaMissionUi.Box(photos, name, x, y, 41, 49, new Color32(255,252,238,255), 3);
                FigmaMissionUi.CenterPivot(frame);
                frame.localRotation=Quaternion.Euler(0,0,angle);
                var picture = FigmaMissionUi.Box(frame, "Print", 4, 4, 33, 33, field, 2);
                return picture;
            }
            Photo("Rear instant photo", 23, 19, 12, new Color32(172,202,176,255));
            var print = Photo("Front instant photo", 41, 30, -12, new Color32(190,218,228,255));
            var flower = FigmaMissionUi.Rect(print, "Printed flower", 4, 2, 25, 29).gameObject.AddComponent<PrototypeUiIcon>();
            flower.symbol = PrototypeUiIcon.Symbol.Flower; flower.raycastTarget = false;
            return group;
        }

        TMP_Text CreateSeedActionLabel(Transform parent,string name,int size)
        {
            var node=new GameObject(name,typeof(RectTransform),typeof(TextMeshProUGUI));
            var rect=(RectTransform)node.transform;rect.SetParent(parent,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            var label=node.GetComponent<TextMeshProUGUI>();
            GardenTypography.ApplyBody(label);
            var source=shopButton.GetComponentInChildren<TMP_Text>(true);
            if(source!=null && source.font!=null)label.font=source.font;
            label.fontSize=size;label.enableAutoSizing=false;label.fontStyle=FontStyles.Bold;
            label.color=Color.white;label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;
            return label;
        }

        void OnSeedActionClicked()
        {
            if(!SeedActionsOnHome || GardenMemoPopup.IsOpen || activity==null || !activity.HasOpenState
                || activity.SeedPlantingInProgress)return;
            if(showingPlantDemo)
            {
                if(!DebugAccess.Enabled)return;
                if(RenderedRecipe?.Mature==true)activity.MoveDemoPlantToAlbum();
                else if(RenderedRecipe==null)navigation?.ShowPlantDemoControls();
            }
            else if(activity.CanMoveCurrentPlantToAlbum)activity.MoveCurrentPlantToAlbum();
            else if(activity.CanPlantRecommendedSeed)activity.PlantRecommendedSeed();
            else if(activity.CanApplyStoredPlantGrowth)activity.ApplyStoredPlantGrowth();
            // The controller owns persistence, navigation and the reveal timing.
            SyncSeedActions();
        }

        public void SyncSeedActions()
        {
            if(shopButton==null || backgroundPreview==null)return;
            EnsureSeedActions();
            if(PlantSeedButton==null)return;
            bool ready=activity!=null && activity.HasOpenState;
            bool busy=ready && activity.SeedPlantingInProgress;
            bool move=ready && !busy && (showingPlantDemo ? DebugAccess.Enabled && RenderedRecipe?.Mature==true : activity.CanMoveCurrentPlantToAlbum);
            bool plant=ready && !busy && !move && (showingPlantDemo ? DebugAccess.Enabled && RenderedRecipe==null : activity.CanPlantRecommendedSeed);
            bool apply=ready && !busy && !move && !plant && !showingPlantDemo && activity.CanApplyStoredPlantGrowth;
            bool paired=SeedActionsOnHome && (move || plant || apply);
            PlantSeedButton.gameObject.SetActive(paired);
            PlantSeedButton.interactable=paired && !GardenMemoPopup.IsOpen;
            shopButton.interactable=!busy;
            seedActionLabel.text=move?"사진첩으로 보내기":apply?"성장 반영":"씨앗 심기";
            RefreshSeedActionAppearance(move,apply);

            var parent=shopButton.transform.parent as RectTransform;
            float available=parent!=null && parent.rect.width>0?parent.rect.width:720;
            float width=Mathf.Min(GardenActionWidth,Mathf.Max(0,(available-96-GardenActionGap)*.5f));
            float height=paired?Mathf.Max(GardenActionHeight,MinimumActionHeight(parent)):GardenActionHeight;
            if(paired)
            {
                float offset=(width+GardenActionGap)*.5f;
                PlaceGardenAction((RectTransform)shopButton.transform,offset,width,height);
                PlaceGardenAction((RectTransform)PlantSeedButton.transform,-offset,width,height);
            }
            else
            {
                var rect=(RectTransform)shopButton.transform;
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,0);
                rect.anchoredPosition=new Vector2(0,GardenActionBottom);
                rect.sizeDelta=new Vector2(GardenActionWidth,GardenActionHeight);
            }

            bool shortcutVisible=SeedActionsOnHome && ready && DebugAccess.Enabled;
            plantDemoShortcut.gameObject.SetActive(shortcutVisible);
            plantDemoShortcut.interactable=!busy && !GardenMemoPopup.IsOpen;
            var shortcutRect=(RectTransform)plantDemoShortcut.transform;
            shortcutRect.anchorMin=shortcutRect.anchorMax=shortcutRect.pivot=new Vector2(.5f,0);
            shortcutRect.sizeDelta=new Vector2(width,Mathf.Max(72,MinimumActionHeight(parent)));
            shortcutRect.anchoredPosition=new Vector2(0,GardenActionBottom+height+12);
            bool showError=paired && !string.IsNullOrWhiteSpace(activity.SeedPlantingError);
            var noticeRect=(RectTransform)seedActionNotice.transform.parent;
            noticeRect.gameObject.SetActive(showError);
            if(showError)
            {
                seedActionNotice.text=move?"사진첩으로 옮기지 못했어요.\n다시 눌러 주세요.":apply
                    ?"성장을 반영하지 못했어요.\n다시 눌러 주세요.":"씨앗을 심지 못했어요.\n다시 눌러 주세요.";
                noticeRect.anchorMin=noticeRect.anchorMax=noticeRect.pivot=new Vector2(.5f,0);
                noticeRect.anchoredPosition=new Vector2(0,GardenActionBottom+height+12+(shortcutVisible?shortcutRect.sizeDelta.y+8:0));
                noticeRect.sizeDelta=new Vector2(Mathf.Min(624,Mathf.Max(0,available-96)),84);
            }
            backgroundPreview.lowerBoundary=showError?noticeRect:shortcutVisible?shortcutRect:(RectTransform)shopButton.transform;
        }

        void RefreshSeedActionAppearance(bool move,bool apply)
        {
            var style=apply?GardenThemeSurface.Style.TabWood:GardenThemeSurface.Style.Primary;
            var tint=apply?GrowthActionTint:Color.white;
            albumActionFace.gameObject.SetActive(move);
            seedActionSurface.gameObject.SetActive(!move);
            if(!move && (seedActionSurface.style!=style || seedActionSurface.color!=tint))
            {
                // Share the existing wood atlas, without extra ivy or new materials/textures.
                seedActionSurface.style=style;
                seedActionSurface.color=tint;
                seedActionSurface.SetAllDirty();
            }
            seedActionLabel.color=move?AlbumActionInk:apply?GrowthActionInk:Color.white;
            seedActionLabel.rectTransform.offsetMin=new Vector2(move?89:18,0);
            seedActionLabel.rectTransform.offsetMax=new Vector2(move?-12:-18,0);
            seedActionLabel.fontSize=move?27:32;
            seedActionLabel.fontSizeMin=20;
            seedActionLabel.fontSizeMax=27;
            seedActionLabel.enableAutoSizing=move;
        }

        float MinimumActionHeight(RectTransform parent)
        {
            if(parent==null || homeCanvas==null)return GardenActionHeight;
            var camera=homeCanvas.renderMode==RenderMode.ScreenSpaceOverlay?null:homeCanvas.worldCamera;
            var bottom=RectTransformUtility.WorldToScreenPoint(camera,parent.TransformPoint(Vector3.zero));
            var top=RectTransformUtility.WorldToScreenPoint(camera,parent.TransformPoint(Vector3.up));
            float pixelsPerUnit=Vector2.Distance(bottom,top);
            return pixelsPerUnit>.01f?44f/pixelsPerUnit:GardenActionHeight;
        }

        static void PlaceGardenAction(RectTransform rect,float x,float width,float height)
        {
            rect.anchorMin=rect.anchorMax=new Vector2(.5f,0);rect.pivot=new Vector2(.5f,.5f);
            rect.anchoredPosition=new Vector2(x,GardenActionBottom+height*.5f);
            rect.sizeDelta=new Vector2(width,height);
        }
    }
}
