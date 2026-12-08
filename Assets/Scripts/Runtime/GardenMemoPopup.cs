using System;
using System.Collections.Generic;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    // View-owned memory. Opening never saves; editing/deletion are explicit actions.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class GardenMemoPopup : MonoBehaviour
    {
        static GardenMemoPopup active;
        Transform source;
        GardenModalContext modalContext;
        RectTransform design, card, viewport, content, closeRect, actionsRect;
        Text moodText, noteText, basicMissionText, additionalMissionText;
        float lastHeight = -1;
        float choicesHeight;
        GameObject lastSelectedChoice;
        public bool IsRecordChooser { get; private set; }
        public static bool IsOpen => active != null && active.isActiveAndEnabled;
        public string MemoId { get; private set; }

        public static GardenMemoPopup Show(Transform owner, GardenPlantMemo memo, string date)
        {
            if (owner == null || !owner.gameObject.activeInHierarchy || memo == null) return null;
            var canvas = owner.GetComponentInParent<Canvas>();
            if (canvas == null) return null;
            TryCloseOpen();
            GardenDetailSheet.TryCloseOpen();
            var context = GardenModalContext.Capture(canvas.rootCanvas.transform);
            var root = new GameObject("GardenMemoPopup", typeof(RectTransform));
            var rect = (RectTransform)root.transform;
            rect.SetParent(canvas.rootCanvas.transform, false);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            root.AddComponent<CanvasGroup>().ignoreParentGroups = true;
            var popup = root.AddComponent<GardenMemoPopup>();
            popup.source = owner; popup.MemoId = memo.Id;
            popup.modalContext = context;
            active = popup;
            popup.Build(memo.Copy(), date);
            return popup;
        }

        public static GardenMemoPopup ShowChoices(Transform owner,IReadOnlyList<GardenPlantMemo> records,
            Func<GardenPlantMemo,string> date,Action<string> selected)
        {
            if(records==null||records.Count==0||selected==null)return null;
            var popup=Show(owner,records[0],records.Count+"개의 기록");
            if(popup==null)return null;
            popup.IsRecordChooser=true;popup.MemoId=null;
            popup.card.Find("GardenMemoPopup.Title").GetComponent<Text>().text="이 잎에 담긴 기록";
            for(int i=popup.content.childCount-1;i>=0;i--)
            {
                var child=popup.content.GetChild(i);
                child.gameObject.SetActive(false);
                if(Application.isPlaying)Destroy(child.gameObject);else DestroyImmediate(child.gameObject);
            }
            float y=0;
            var choices=new List<Button>();
            foreach(var record in records)
            {
                string id=record.Id;
                string mood=string.IsNullOrWhiteSpace(record.Mood)?"감정 기록":record.Mood;
                if(mood.Length>24)mood=mood.Substring(0,24)+"…";
                var button=FigmaMissionUi.Button(popup.content,(date?.Invoke(record)??"")+"\n"+mood,0,y,278,64,()=>{
                    if(active!=popup||!IsOpen)return;
                    popup.Close();selected(id);
                },Color.white,FigmaMissionUi.Green,16);
                button.name="GardenMemoPopup.Choose."+id;
                choices.Add(button);
                y+=76;
            }
            var close=popup.closeRect.GetComponent<Button>();
            close.navigation=new Navigation {mode=Navigation.Mode.Explicit,selectOnDown=choices[0],selectOnUp=choices[choices.Count-1]};
            for(int i=0;i<choices.Count;i++)
                choices[i].navigation=new Navigation {mode=Navigation.Mode.Explicit,
                    selectOnUp=i==0?close:choices[i-1],selectOnDown=i==choices.Count-1?close:choices[i+1]};
            popup.choicesHeight=Mathf.Max(64,y-12);popup.Layout();
            return popup;
        }

        public void ConfigureActions(Action edit, Action delete)
        {
            if (actionsRect != null || (edit == null && delete == null)) return;
            actionsRect = FigmaMissionUi.Rect(card, "GardenMemoPopup.Actions", 24, 432, 294, 48);
            Button editButton = null, deleteButton = null;
            if (edit != null)
                editButton = FigmaMissionUi.Button(actionsRect, "수정", 0, 0, 143, 48, () => {
                    if (active != this || !IsOpen) return;
                    Close(); edit();
                }, Color.white, FigmaMissionUi.Green);
            if (delete != null)
                deleteButton = FigmaMissionUi.Button(actionsRect, "삭제", 151, 0, 143, 48, () => {
                    if (active != this || !IsOpen) return;
                    Close(); delete();
                }, Color.white, FigmaMissionUi.Brown);
            if(editButton!=null)editButton.name="GardenMemoPopup.Edit";
            if(deleteButton!=null)deleteButton.name="GardenMemoPopup.Delete";
            var close=closeRect.GetComponent<Button>();
            close.navigation=new Navigation {mode=Navigation.Mode.Explicit,selectOnDown=editButton??deleteButton,selectOnUp=editButton??deleteButton};
            if(editButton!=null)editButton.navigation=new Navigation {mode=Navigation.Mode.Explicit,selectOnUp=close,selectOnDown=close,selectOnRight=deleteButton};
            if(deleteButton!=null)deleteButton.navigation=new Navigation {mode=Navigation.Mode.Explicit,selectOnUp=close,selectOnDown=close,selectOnLeft=editButton};
            Layout();
        }

        void Build(GardenPlantMemo memo, string date)
        {
            var shade = new GameObject("GardenMemoPopup.Backdrop", typeof(RectTransform), typeof(Image), typeof(Button));
            var shadeRect = (RectTransform)shade.transform; shadeRect.SetParent(transform, false);
            shadeRect.anchorMin = Vector2.zero; shadeRect.anchorMax = Vector2.one;
            shadeRect.offsetMin = shadeRect.offsetMax = Vector2.zero;
            var shadeImage = shade.GetComponent<Image>(); shadeImage.color = new Color(.06f, .13f, .09f, .62f);
            var backdrop = shade.GetComponent<Button>(); backdrop.targetGraphic = shadeImage;
            backdrop.transition = Selectable.Transition.None;
            backdrop.navigation = new Navigation { mode = Navigation.Mode.None };
            backdrop.onClick.AddListener(Close);

            design = FigmaMissionUi.Rect(transform, "GardenMemoPopup.Design", 0, 0, 390, 844);
            design.gameObject.AddComponent<FigmaGardenThemeScope>();
            var fit = gameObject.AddComponent<FigmaMissionCanvasFit>(); fit.Design = design; fit.Fit();
            card = FigmaMissionUi.Box(design, "GardenMemoPopup.Card", 24, 100, 342, 560, CapstoneDesign.Prototype.GardenSagePalette.Paper, 20);
            CapstoneDesign.Prototype.GardenThemeSurface.UseSageAppearance(card.gameObject);
            card.GetComponent<Image>().raycastTarget = true;
            FigmaMissionUi.Label(card, "기억 잎 기록", 24, 22, 222, 34, 22, FigmaMissionUi.Ink, true).name = "GardenMemoPopup.Title";
            FigmaMissionUi.Label(card, date, 24, 60, 294, 24, 14, FigmaMissionUi.Muted).name = "GardenMemoPopup.Date";
            viewport = FigmaMissionUi.Box(card, "GardenMemoPopup.Viewport", 24, 100, 294, 360, Color.clear);
            viewport.GetComponent<Image>().raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            content = FigmaMissionUi.Rect(viewport, "GardenMemoPopup.Content", 0, 0, 278, 360);
            FigmaMissionUi.Label(content, "그때의 감정", 0, 0, 278, 24, 14, FigmaMissionUi.Muted);
            moodText = FigmaMissionUi.Label(content, string.IsNullOrWhiteSpace(memo.Mood) ? "선택한 감정이 없어요." : memo.Mood,
                0, 32, 278, 34, 21, FigmaMissionUi.Green, true);
            moodText.name = "GardenMemoPopup.Mood";
            FigmaMissionUi.Label(content, "남긴 메모", 0, 90, 278, 24, 14, FigmaMissionUi.Muted).name = "GardenMemoPopup.NoteHeading";
            noteText = FigmaMissionUi.Label(content, string.IsNullOrWhiteSpace(memo.Note) ? "남긴 메모가 없어요." : memo.Note,
                0, 122, 278, 100, 17, FigmaMissionUi.Ink);
            noteText.name = "GardenMemoPopup.Note";
            basicMissionText = FigmaMissionUi.Label(content, PlantAlbumHistory.MissionLine(memo, true), 0, 240, 278, 22, 14, FigmaMissionUi.Muted);
            basicMissionText.name = "GardenMemoPopup.BasicMission";
            additionalMissionText = FigmaMissionUi.Label(content, PlantAlbumHistory.MissionLine(memo, false), 0, 268, 278, 22, 14, FigmaMissionUi.Muted);
            additionalMissionText.name = "GardenMemoPopup.AdditionalMission";
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.name = "GardenMemoPopup.Scroll";
            scroll.viewport = viewport; scroll.content = content;
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 30;
            var track = FigmaMissionUi.Box(viewport, "GardenMemoPopup.Scrollbar", 288, 0, 4, 360, FigmaMissionUi.Border, 2);
            track.anchorMin = new Vector2(1, 0); track.anchorMax = Vector2.one;
            track.offsetMin = new Vector2(-4, 0); track.offsetMax = Vector2.zero;
            var handle = FigmaMissionUi.Box(track, "Handle", 0, 0, 4, 360, FigmaMissionUi.Muted, 2);
            handle.anchorMin = Vector2.zero; handle.anchorMax = Vector2.one; handle.offsetMin = handle.offsetMax = Vector2.zero;
            var scrollbar = track.gameObject.AddComponent<Scrollbar>(); scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handle; scrollbar.targetGraphic = handle.GetComponent<Image>();
            scrollbar.navigation = new Navigation { mode = Navigation.Mode.None };
            track.GetComponent<Image>().raycastTarget = handle.GetComponent<Image>().raycastTarget = true;
            scrollbar.SetValueWithoutNotify(1);
            scroll.verticalScrollbar = scrollbar; scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            var close = FigmaMissionUi.Button(card, "닫기", 266, 16, 60, 44, Close, Color.clear, FigmaMissionUi.Green, 15);
            close.name = "GardenMemoPopup.Close"; closeRect = (RectTransform)close.transform;
            close.navigation = new Navigation { mode = Navigation.Mode.Explicit,
                selectOnUp = close, selectOnDown = close, selectOnLeft = close, selectOnRight = close };
            Layout();
            EventSystem.current?.SetSelectedGameObject(close.gameObject);
        }

        public void Layout()
        {
            if (design == null || (!IsRecordChooser && noteText == null)) return;
            GetComponent<FigmaMissionCanvasFit>().Fit();
            if(IsRecordChooser)
            {
                float chooserHeight=Mathf.Min(Mathf.Min(560,Mathf.Max(240,design.rect.height-48)),choicesHeight+124);
                FigmaMissionUi.SetRect(card,24,Mathf.Max(24,(design.rect.height-chooserHeight)*.5f),342,chooserHeight);
                viewport.sizeDelta=new Vector2(294,Mathf.Max(64,chooserHeight-124));
                content.sizeDelta=new Vector2(278,Mathf.Max(viewport.rect.height,choicesHeight));
                lastHeight=design.rect.height;return;
            }
            float moodHeight = Mathf.Max(34, moodText.preferredHeight);
            moodText.rectTransform.sizeDelta = new Vector2(278, moodHeight);
            var heading = content.Find("GardenMemoPopup.NoteHeading") as RectTransform;
            FigmaMissionUi.SetRect(heading, 0, 32 + moodHeight + 24, 278, 24);
            float noteY = 32 + moodHeight + 56;
            float noteHeight = Mathf.Max(28, noteText.preferredHeight);
            FigmaMissionUi.SetRect(noteText.rectTransform, 0, noteY, 278, noteHeight);
            float missionY = noteY + noteHeight + 24;
            float basicHeight = Mathf.Max(22, basicMissionText.preferredHeight);
            float additionalHeight = Mathf.Max(22, additionalMissionText.preferredHeight);
            FigmaMissionUi.SetRect(basicMissionText.rectTransform, 0, missionY, 278, basicHeight);
            FigmaMissionUi.SetRect(additionalMissionText.rectTransform, 0, missionY + basicHeight + 6, 278, additionalHeight);
            float bodyHeight = missionY + basicHeight + 6 + additionalHeight;
            float maximum = Mathf.Min(560, Mathf.Max(240, design.rect.height - 48));
            float actionHeight = actionsRect == null ? 0 : 72;
            float height = Mathf.Min(maximum, Mathf.Max(280 + actionHeight, bodyHeight + 128 + actionHeight));
            FigmaMissionUi.SetRect(card, 24, Mathf.Max(24, (design.rect.height - height) * .5f), 342, height);
            viewport.sizeDelta = new Vector2(294, Mathf.Max(64, height - 124 - actionHeight));
            if (actionsRect != null) FigmaMissionUi.SetRect(actionsRect, 24, height - 64, 294, 48);
            FigmaMissionUi.SetRect(closeRect, 266, 16, 60, 44);
            content.sizeDelta = new Vector2(278, Mathf.Max(viewport.rect.height, bodyHeight + 12));
            lastHeight = design.rect.height;
        }

        void Update()
        {
            if (source == null || !source.gameObject.activeInHierarchy) { Close(); return; }
            if (design != null && !Mathf.Approximately(lastHeight, design.rect.height)) Layout();
            var selected=EventSystem.current?.currentSelectedGameObject;
            if(IsRecordChooser&&selected!=null&&selected!=lastSelectedChoice&&selected.transform.IsChildOf(content))
            {
                lastSelectedChoice=selected;
                var bounds=RectTransformUtility.CalculateRelativeRectTransformBounds(viewport,selected.transform);
                var position=content.anchoredPosition;
                if(bounds.max.y>viewport.rect.yMax)position.y-=bounds.max.y-viewport.rect.yMax;
                else if(bounds.min.y<viewport.rect.yMin)position.y+=viewport.rect.yMin-bounds.min.y;
                viewport.GetComponent<ScrollRect>().StopMovement();
                position.y=Mathf.Clamp(position.y,0,Mathf.Max(0,content.rect.height-viewport.rect.height));
                content.anchoredPosition=position;
            }
        }
        public static bool TryCloseOpen()
        {
            if (!IsOpen) return false;
            active.Close(); return true;
        }
        public void Close()
        {
            if (this == null) return;
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject); else DestroyImmediate(gameObject);
        }
        void OnDisable()
        {
            if (active != this) return;
            active = null;
            modalContext?.Restore(source != null && source.gameObject.activeInHierarchy);
        }
    }
}
