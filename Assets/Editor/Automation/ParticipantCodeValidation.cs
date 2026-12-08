using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
using CapstoneDesign.Prototype;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    public static class ParticipantCodeValidation
    {
        sealed class Clock : IClock
        {
            public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-11-16T12:00:00+09:00");
            public TimeZoneInfo TimeZone => TimeZoneInfo.CreateCustomTimeZone("Synthetic-KST",TimeSpan.FromHours(9),"KST","KST");
        }
        sealed class Store : IStateStore
        {
            string data;
            public GardenState Load()=>data==null?null:StateCodec.Decode(data);
            public void Save(GardenState state)=>data=StateCodec.Encode(state);
        }
        static Vector2 ScreenPoint(RectTransform rect,Vector3 point)
        {
            var canvas=rect.GetComponentInParent<Canvas>().rootCanvas;
            return RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,point);
        }
        static void Check(bool value, string name)
        { if (!value) throw new InvalidOperationException(name); Debug.Log("PARTICIPANT_CODE_PASS " + name); }
        public static void RunBatch()
        {
            string root = Environment.GetEnvironmentVariable("CAPSTONE_ARTIFACTS");
            if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("Explicit isolated artifacts required.");
            string directory = Path.Combine(root, "store-test");
            Directory.CreateDirectory(directory);
            try
            {
                Check(ParticipantCodeStore.Read(directory,"synthetic-first")==null,"offline-first-install-has-no-invented-code");
                ParticipantCodeStore.Save(directory,"synthetic-first","AB7K");
                Check(ParticipantCodeStore.Read(directory,"synthetic-first")=="AB7K","offline-code-roundtrip");
                Check(ParticipantCodeStore.Read(directory,"synthetic-other")==null,"different-identity-cannot-inherit-code");
                Check(!ParticipantCodeStore.Valid("A01I")&&!ParticipantCodeStore.Valid("ab7k")&&!ParticipantCodeStore.Valid("AB7KX"),"ambiguous-and-malformed-codes-rejected");
                File.WriteAllText(Path.Combine(directory,ParticipantCodeStore.FileName),"truncated");
                Check(ParticipantCodeStore.Read(directory,"synthetic-first")==null,"corrupt-cache-does-not-invent-code");
                ParticipantCodeStore.Save(directory,"synthetic-first","AB7K");
                Directory.CreateDirectory(Path.Combine(directory,ParticipantCodeStore.FileName)+".tmp");
                bool rejected=false;
                try{ParticipantCodeStore.Save(directory,"synthetic-first","CD8M");}catch(IOException){rejected=true;}catch(UnauthorizedAccessException){rejected=true;}
                Check(rejected&&ParticipantCodeStore.Read(directory,"synthetic-first")=="AB7K","failed-write-preserves-previous-code");
            }
            finally { Directory.Delete(directory,true); }
            EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity");
            var nav=UnityEngine.Object.FindFirstObjectByType<MockupNavigation>(FindObjectsInactive.Include);
            AndroidPlatformBridge.UseMockProvider();
            GardenVisualClock.SetOverrideMinutes(720);
            var ui=nav.activitiesPanel.GetComponent<WeekOneQuestDemo>();
            var balance=new DemoBalanceConfig{VisitorChancePercent=0};
            using var service=new GardenStateService(new Store(),new Clock(),balance,new LegacySnapshot{Nutrient=50});
            ui.Balance=balance;ui.Initialize(service,true);
            Check(service.SelectMbctProgram("8w"),"synthetic-capture-program-prepared");
            nav.PreparePresentation();
            var badge=nav.GetComponent<ParticipantCodeBadge>();
            Check(badge!=null,"badge-installed-on-shared-shell");
            badge.Preview("AB7K");
            foreach(var size in new[]{new Vector2Int(900,1950),new Vector2Int(900,1600),new Vector2Int(1200,2000)})
            {
                nav.ShowIsland();
                LocalLoopPreview.Render(size,Path.Combine(root,"code-home-"+size.x+"x"+size.y+".png"));
                Canvas.ForceUpdateCanvases();
                var row=(RectTransform)nav.transform.Find("Participant code footer");
                var label=row.GetComponentInChildren<Text>();
                Check(label.text=="참여코드 · AB7K"&&!label.raycastTarget&&row.GetComponentsInChildren<Graphic>().All(g=>!g.raycastTarget),"readable-nonblocking-code-"+size);
                var band=new Vector3[4];row.GetWorldCorners(band);
                foreach(var layout in UnityEngine.Object.FindObjectsByType<PrototypePortraitLayout>(FindObjectsSortMode.None))
                {
                    if(layout.designFrame==null||!layout.designFrame.gameObject.activeInHierarchy)continue;
                    var page=new Vector3[4];layout.designFrame.GetWorldCorners(page);
                    float gap=ScreenPoint(layout.designFrame,page[0]).y-ScreenPoint(row,band[1]).y;
                    Check(gap>=-1f,"page-excludes-code-band-"+layout.name+"-"+size);
                    if(layout.fitByWidth)Check(Mathf.Abs(gap)<1f,"no-extra-gap-above-code-band-"+layout.name+"-"+size+" gap="+gap);
                }
            }
            nav.ShowSettings();
            var settings=nav.GetComponentInChildren<SensorRawDisplay>(true);
            settings.PrepareView();
            typeof(SensorRawDisplay).GetMethod("RefreshParticipantCode",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(settings,null);
            var code=settings.GetComponentsInChildren<Text>(true).Single(t=>t.name=="Settings.ParticipantCode.Value");
            var copy=settings.GetComponentsInChildren<Button>(true).Single(t=>t.name=="Settings.ParticipantCode.Copy");
            Check(code.text=="AB7K"&&code.fontSize>=40&&copy.interactable,"settings-large-code-matches-footer");
            var section=code.transform.parent;
            Check(section.GetSiblingIndex()==section.parent.childCount-1,"participant-section-is-last-in-settings");
            foreach(var size in new[]{new Vector2Int(900,1950),new Vector2Int(900,1600),new Vector2Int(1200,2000)})
            {
                LocalLoopPreview.Render(size,Path.Combine(root,"code-settings-"+size.x+"x"+size.y+".png"));
                settings.PrimaryScroll.verticalNormalizedPosition=0;
                LocalLoopPreview.Render(size,Path.Combine(root,"code-settings-"+size.x+"x"+size.y+".png"));
                var bounds=new Vector3[4];var viewportBounds=new Vector3[4];
                code.rectTransform.GetWorldCorners(bounds);settings.PrimaryScroll.viewport.GetWorldCorners(viewportBounds);
                Check(ScreenPoint(code.rectTransform,bounds[0]).y>=ScreenPoint(settings.PrimaryScroll.viewport,viewportBounds[0]).y-1
                    &&ScreenPoint(code.rectTransform,bounds[1]).y<=ScreenPoint(settings.PrimaryScroll.viewport,viewportBounds[1]).y+1,
                    "large-code-visible-at-settings-bottom-"+size);
            }
            string clipboard=GUIUtility.systemCopyBuffer;
            try { copy.onClick.Invoke();Check(GUIUtility.systemCopyBuffer=="AB7K","copy-button-copies-display-code"); }
            finally { GUIUtility.systemCopyBuffer=clipboard; }
            badge.Preview(null);
            typeof(SensorRawDisplay).GetMethod("RefreshParticipantCode",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(settings,null);
            Check(code.text=="연결 대기"&&!copy.interactable,"unissued-code-not-copyable");
            LocalLoopPreview.Render(new Vector2Int(900,1950),Path.Combine(root,"code-pending.png"));
            Debug.Log("PARTICIPANT_CODE_VALIDATION_PASS");
        }
    }
}
