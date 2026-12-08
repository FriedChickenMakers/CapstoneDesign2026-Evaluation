using System;
using UnityEngine;
using UnityEngine.UI;
using CapstoneDesign.Prototype;

namespace CapstoneDesign.Runtime
{
    // One 390-point navigation design for the garden and mission pages.
    [ExecuteAlways]
    public sealed class MissionBottomNavigation : MonoBehaviour
    {
        // Preserve the inset shelf approved before integration. All page layouts
        // reserve its full height, including the space below the visible shelf.
        public const float SideInset=12, BottomInset=12, BarWidth=366, BarHeight=84;
        public const float ReservedHeight=BarHeight+BottomInset;
        const float ButtonWidth=108, ButtonGap=12, ButtonInset=9, IconSize=22;
        static readonly Color PendingBadgeColor=new Color32(156,67,22,255);
        static readonly Color CompletedBadgeColor=new Color32(30,91,166,255);
        public Button HomeButton, MissionButton, CourseButton;
        public Text MissionBadge;
        public string ActiveTab { get; private set; }
        public GardenNavigationBackdrop Backdrop { get; private set; }
        readonly string[] labels={"홈","미션","기록"};
        Button[] buttons;
        Text[] captions;
        RawImage[] icons;
        Image badge, badgeOutline;

        public static MissionBottomNavigation Create(Transform design,string active,Action home,Action missions,Action course,bool? hasPending,bool hasOptional=false)
        {
            var rect=FigmaMissionUi.Box(design,"하단 탐색",SideInset,844-ReservedHeight,BarWidth,BarHeight,Color.clear);
            rect.GetComponent<Image>().raycastTarget=true;
            GardenThemeSurface.Apply(rect.gameObject,GardenThemeSurface.Style.Shelf);
            var bar=rect.gameObject.AddComponent<MissionBottomNavigation>();
            bar.CreateBackdrop();
            bar.Build(home,missions,course);bar.Refresh(active,hasPending,hasOptional);
            return bar;
        }

        void CreateBackdrop()
        {
            // All tabs share the same full-width image coordinates. Only the
            // garden clips its perimeter to reveal the existing 3D camera.
            var old=transform.Find("Garden theme surface");
            if(old!=null)old.gameObject.SetActive(false);
            var go=new GameObject("Navigation shared backdrop",typeof(RectTransform),typeof(LayoutElement));
            var rect=(RectTransform)go.transform;rect.SetParent(transform,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
            rect.offsetMin=new Vector2(-SideInset,-BottomInset);rect.offsetMax=new Vector2(SideInset,0);
            go.GetComponent<LayoutElement>().ignoreLayout=true;
            Backdrop=go.AddComponent<GardenNavigationBackdrop>();Backdrop.raycastTarget=false;
            rect.SetAsFirstSibling();
        }

        void Build(Action home,Action missions,Action course)
        {
            var actions=new[]{home,missions,course};buttons=new Button[3];captions=new Text[3];icons=new RawImage[3];
            for(int i=0;i<3;i++)
            {
                var button=FigmaMissionUi.Button(transform,labels[i],ButtonInset+(ButtonWidth+ButtonGap)*i,8,ButtonWidth,64,actions[i],Color.white,FigmaMissionUi.Green,14);
                // The themed face owns the corners; avoid a white sprite beneath it.
                button.GetComponent<Image>().color=Color.clear;
                button.GetComponentInChildren<Text>().gameObject.SetActive(false);buttons[i]=button;
                icons[i]=FigmaMissionUi.Asset(button.transform,"FocusMissions/Main/"+new[]{"home","leaf-muted","book"}[i],(ButtonWidth-IconSize)/2,7,IconSize,IconSize);
                captions[i]=FigmaMissionUi.Label(button.transform,labels[i],8,33,ButtonWidth-16,24,14,FigmaMissionUi.Muted,true,TextAnchor.MiddleCenter);
            }
            HomeButton=buttons[0];MissionButton=buttons[1];CourseButton=buttons[2];
            // Preserve the original marker's footprint and position. Its inset
            // white rim improves contrast without enlarging the overlay.
            var rim=FigmaMissionUi.Box(MissionButton.transform,"미션 상태 테두리",60,0,16,16,Color.white,8);
            badgeOutline=rim.GetComponent<Image>();
            var marker=FigmaMissionUi.Box(rim,"미션 상태",1,1,14,14,PendingBadgeColor,7);
            badge=marker.GetComponent<Image>();
            MissionBadge=FigmaMissionUi.Label(marker,"!",0,0,14,14,11,Color.white,true,TextAnchor.MiddleCenter);
        }

        public void Refresh(string active,bool? hasPending,bool hasOptional=false)
        {
            if(buttons==null)return;ActiveTab=active;
            Backdrop?.SetGardenMask(active=="홈");
            string[] paths={"home-white","leaf-muted-white","book-white"};
            for(int i=0;i<3;i++)
            {
                bool selected=active==labels[i];
                bool selectedHome=selected&&i==0;
                buttons[i].GetComponent<Image>().color=Color.clear;
                var face=GardenThemeSurface.Apply(buttons[i].gameObject,selected?GardenThemeSurface.Style.Home:GardenThemeSurface.Style.NavigationLeaf);
                // Shared navigation must not inherit the page's flat Sage surface.
                if(!selected){face.SetSageAppearance(false);face.SetCombineAppearance(false);}
                else if(selectedHome)face.SetSageAppearance(true);
                Color selectedInk=selectedHome||GardenThemeSurface.IsSageScope(transform)?GardenSagePalette.Ink:new Color32(35,76,54,255);
                captions[i].color=selected?selectedInk:Color.white;
                icons[i].color=selected?selectedInk:Color.white;
                icons[i].texture=Resources.Load<Texture2D>("FocusMissions/Main/"+paths[i]);
            }
            badgeOutline.gameObject.SetActive(hasPending.HasValue);
            badge.gameObject.SetActive(hasPending.HasValue);
            if(hasPending.HasValue)
            {
                // Additional missions are daily activities too; never replace
                // their pending state with a neutral dot or a completion check.
                bool remaining=hasPending.Value||hasOptional;
                badge.color=remaining?PendingBadgeColor:CompletedBadgeColor;
                MissionBadge.color=Color.white;
                MissionBadge.text=remaining?"!":"✓";
            }
        }
        public void UseCombineAppearance()
        {
            GardenThemeSurface.UseCombineAppearance(transform);
            // Preserve the existing button faces. The shared backdrop owns its
            // texture independently of this older page-theme override.
            foreach (var button in new[] { HomeButton, MissionButton, CourseButton })
                button?.GetComponentInChildren<GardenThemeSurface>(true)?.SetCombineAppearance(false);
        }
        void OnEnable(){Canvas.preWillRenderCanvases+=Fit;Fit();}
        void OnDisable(){Canvas.preWillRenderCanvases-=Fit;}
        void Fit()
        {
            var parent=transform.parent as RectTransform;if(parent==null)return;
            FitRect((RectTransform)transform,parent.rect.height);
        }
        public static void FitRect(RectTransform rect,float parentHeight)
        {
            if(rect!=null)FigmaMissionUi.SetRect(rect,SideInset,parentHeight-ReservedHeight,BarWidth,BarHeight);
        }
    }
}
