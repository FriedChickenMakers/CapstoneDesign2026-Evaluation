using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CapstoneDesign.Plants;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    // Read the scene asset into a disposable preview scene; never initialize a file-backed app service.
    [InitializeOnLoad]
    public static class GardenOverlayValidation
    {
        [Serializable] sealed class Request { public string runId; public bool capture = true; }
        [Serializable] sealed class CheckResult { public string name, status, detail; }
        [Serializable] sealed class Report
        {
            public string runId, utc, unityVersion;
            public string environment="Isolated scene-asset preview / synthetic memory state / no Play mode or user saves";
            public int passed, failed;
            public List<CheckResult> checks=new List<CheckResult>();
            public List<string> captures=new List<string>();
        }
        static bool running;
        static double nextPoll;
        static string outputOverride,reportOverride;
        static string OutputRoot=>outputOverride??Environment.GetEnvironmentVariable("CAPSTONE_GARDEN_OVERLAY_OUTPUT")
            ??Path.Combine(Directory.GetCurrentDirectory(),"artifacts","garden-overlay-validation");
        static string RequestPath=>Path.Combine(OutputRoot,"request.json");

        static GardenOverlayValidation(){EditorApplication.update+=Poll;}
        static void Poll()
        {
            if(running||EditorApplication.timeSinceStartup<nextPoll)return;
            nextPoll=EditorApplication.timeSinceStartup+1;
            if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode||!File.Exists(RequestPath))return;
            Request request;
            try{request=JsonUtility.FromJson<Request>(File.ReadAllText(RequestPath))??new Request();}
            catch{File.Delete(RequestPath);return;}
            File.Delete(RequestPath);Execute(request);
        }
        [MenuItem("Capstone Mockup/Validate Garden Overlay (Synthetic)")]
        public static void Run()=>Execute(new Request{runId="manual-"+DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss")});
        public static void RunBatch()
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-gardenOverlayReport");
            if(!Application.isBatchMode||Application.companyName!="CapstoneSyntheticValidation")
                throw new InvalidOperationException("Use a separately copied CapstoneSyntheticValidation batch project.");
            if(at>=0&&at+1<args.Length)
            {reportOverride=Path.GetFullPath(args[at+1]);outputOverride=Path.GetDirectoryName(reportOverride);}
            else if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CAPSTONE_GARDEN_OVERLAY_OUTPUT")))
                throw new InvalidOperationException("Supply -gardenOverlayReport or CAPSTONE_GARDEN_OVERLAY_OUTPUT for isolated evidence.");
            int failed=Execute(new Request{runId="batch-"+DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss"),capture=!args.Contains("-gardenOverlayNoCapture")});
            EditorApplication.Exit(failed==0?0:1);
        }
        static int Execute(Request request)
        {
            if(running||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling)return 1;
            running=true;Directory.CreateDirectory(OutputRoot);
            var report=new Report{runId=request.runId??"requested",utc=DateTimeOffset.UtcNow.ToString("O"),unityVersion=Application.unityVersion};
            try
            {
                if(GraphicsSettings.currentRenderPipeline!=null&&RenderPipelineManager.currentPipeline==null)Blitter.Cleanup();
                using(var scope=new DebugValidationScope(true))
                using(var fixture=new Fixture(new Vector2Int(390,844)))
                {
                    var originalHour=GardenVisualClock.OverrideHour;
                    try
                    {
                        GardenVisualClock.SetOverrideMinutes(12*60);
                        Check(report,"Filming garden keeps shop, controls and photo archive together",()=>FilmingGarden(fixture,report,request.capture));
                    }
                    finally
                    {
                        if(originalHour.HasValue)GardenVisualClock.SetOverrideMinutes((int)Math.Round(originalHour.Value*60));
                        else GardenVisualClock.UseSystemTime();
                    }
                }
                foreach(var size in new[]{new Vector2Int(320,568),new Vector2Int(390,844),new Vector2Int(1200,2000)})
                {
                    using(var fixture=new Fixture(size))
                    {
                        Check(report,"Top outline panel and centered bottom shop "+size,()=>Surfaces(fixture));
                        Check(report,"Coin icon stays close to short and large balances "+size,()=>CoinBalances(fixture));
                        Check(report,"Garden-only panel and shop visibility "+size,()=>Visibility(fixture));
                        Check(report,"Night/day overlay ink and effective date "+size,()=>DayAndNight(fixture,report,request.capture));
                        Check(report,"Wheel/pinch preserve state and orbit transition "+size,()=>Zoom(fixture,report,request.capture));
                        Check(report,"Bottom tabs, shop and panel intercept garden input "+size,()=>UiInterception(fixture));
                        Check(report,"Settings has neutral tabs and a hittable home return "+size,()=>SettingsNavigation(fixture));
                        Check(report,"Debug removal leaves real scene soil and camera, then accepts a seed "+size,()=>EmptyGarden(fixture,report,request.capture));
                        Check(report,"Completed plant reflection cancels, retries and archives without auto-planting "+size,()=>CompletedPlantAction(fixture,report,request.capture));
                    }
                    using(var fixture=new Fixture(size, fixedPlant:true))
                        Check(report,"Visible memory leaves, curved connectors, occlusion and collision-free labels "+size,()=>EmotionCallouts(fixture,report,request.capture));
                    using(var fixture=new Fixture(size,true))
                        Check(report,"Stored growth uses the same home action without planting twice "+size,()=>StoredGrowthAction(fixture,report,request.capture));
                }
            }
            catch(Exception error){report.failed++;report.checks.Add(new CheckResult{name="Isolated preview fixture",status="fail",detail=error.ToString()});}
            finally
            {
                running=false;string path=reportOverride??Path.Combine(OutputRoot,"report.json");File.WriteAllText(path,JsonUtility.ToJson(report,true));
                Debug.Log("GARDEN_OVERLAY_VALIDATION passed="+report.passed+" failed="+report.failed+" report="+path);
            }
            return report.failed;
        }
        static void Check(Report report,string name,Action check)
        {
            try{check();report.passed++;report.checks.Add(new CheckResult{name=name,status="pass",detail=""});}
            catch(Exception error){report.failed++;report.checks.Add(new CheckResult{name=name,status="fail",detail=error.ToString()});}
        }
        static void Require(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        static Rect RectIn(RectTransform owner,RectTransform child)
        {
            var corners=new Vector3[4];child.GetWorldCorners(corners);
            var a=owner.InverseTransformPoint(corners[0]);var b=owner.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(a.x,a.y,b.x,b.y);
        }
        static bool Contains(Rect outer,Rect inner)=>inner.xMin>=outer.xMin-.5f&&inner.xMax<=outer.xMax+.5f
            &&inner.yMin>=outer.yMin-.5f&&inner.yMax<=outer.yMax+.5f;
        static bool Overlap(Rect a,Rect b)=>Mathf.Min(a.xMax,b.xMax)>Mathf.Max(a.xMin,b.xMin)+.5f
            &&Mathf.Min(a.yMax,b.yMax)>Mathf.Max(a.yMin,b.yMin)+.5f;

        static void Surfaces(Fixture f)
        {
            var home=f.Home;var content=home.homeCanvas.transform.Find("SafePortraitFrame/MainContent");
            foreach(var name in new[]{"Brand","Home overview surface"})
            {var node=content.Find(name);Require(node==null||!node.gameObject.activeInHierarchy,"Removed upper element remains visible: "+name);}
            foreach(var name in new[]{"TodayMissionCard","TodayMissionCard_Edge","DailyStatus","MissionName","MissionEmblem","Garden view controls"})
            {var node=content.Find("GardenAndGrowth/"+name);Require(node==null||!node.gameObject.activeInHierarchy,"Removed lower element remains visible: "+name);}
            var growth=content.Find("GardenAndGrowth/Growth surface") as RectTransform;
            Require(growth!=null&&growth.gameObject.activeInHierarchy,"The upper plant information panel is missing.");
            var growthImage=growth.GetComponent<Image>();
            Require(growthImage!=null&&growthImage.color.a<.01f,"The upper panel must have a transparent fill.");
            var theme=growth.Find("Garden theme surface");
            Require(theme==null||!theme.gameObject.activeInHierarchy,"An opaque theme decoration remains behind the upper panel.");
            Require(growth.anchorMin==new Vector2(0,1)&&growth.anchorMax==new Vector2(0,1)
                &&Vector2.Distance(growth.anchoredPosition,new Vector2(24,-60))<.5f
                &&Vector2.Distance(growth.rect.size,new Vector2(672,244))<.5f,"The enlarged information panel must occupy the upper garden area.");
            Require(home.title!=null&&home.title.transform.parent==growth&&home.stage!=null
                &&home.stage.gameObject.activeInHierarchy&&home.stage.transform.parent==growth,"Plant name and growth text must share the top panel.");
            HollowOutline(growth);
            Require(home.progressDots!=null&&home.progressDots.Length==4,"The four original appearance markers are missing.");
            Require(home.shopButton!=null&&home.shopButton.IsActive()&&home.shopButton.IsInteractable()
                &&home.shopButton.transform.parent==growth.parent,"The garden shop must be a separate bottom action.");
            var walnutFaces=home.shopButton.GetComponentsInChildren<RawImage>(false).Where(image=>image.name=="Walnut shop face").ToArray();
            var walnut=Resources.Load<Texture2D>("UI/Textures/GardenShopWalnutUI");
            Require(walnut!=null&&walnutFaces.Length==1&&walnutFaces[0].texture==walnut
                &&walnutFaces[0].raycastTarget&&home.shopButton.targetGraphic==walnutFaces[0],
                "The shop must use exactly one approved walnut face as its complete button target.");
            Require(home.shopButton.GetComponentsInChildren<TMP_Text>(false).All(label=>label.color==Color.white),
                "The walnut shop caption must retain white ink.");
            var nameBounds=RectIn(growth,home.title.rectTransform);var stage=RectIn(growth,home.stage.rectTransform);
            Require(Contains(growth.rect,nameBounds)&&Contains(growth.rect,stage)&&!Overlap(nameBounds,stage),"Plant name and growth caption must fit on separate rows in the top panel.");
            Require(Mathf.Abs(nameBounds.center.x-growth.rect.center.x)<.5f&&Mathf.Abs(stage.center.x-growth.rect.center.x)<.5f,
                "Plant name and growth caption must be centered in their panel.");
            var occupied=new List<Rect>{nameBounds,stage};
            foreach(var dot in home.progressDots)
            {
                Require(dot!=null&&dot.gameObject.activeInHierarchy&&dot.transform.parent==growth&&dot.GetComponentInChildren<PrototypeUiIcon>()!=null,"Original appearance marker is not visible inside the card.");
                var bounds=RectIn(growth,(RectTransform)dot.transform);
                Require(Contains(growth.rect,bounds)&&occupied.All(other=>!Overlap(other,bounds)),"Appearance markers must fit beneath the caption without overlapping other information.");occupied.Add(bounds);
                var marker=dot.GetComponentInChildren<PrototypeUiIcon>().rectTransform;
                Require(Vector2.Distance(marker.rect.size,new Vector2(40,40))<.5f,"The enlarged panel must retain readable appearance markers.");
            }
            Require(!growth.GetComponentsInChildren<Transform>(false).Any(node=>node.name=="GardenHome.PlantStatusDetail"||node.name=="GardenHome.MemoryRecords"||node.name=="GardenHome.Album"),"Home-only record actions and detailed status were not removed.");
            var shopRect=(RectTransform)home.shopButton.transform;
            Require(f.Layout.upperBoundary==growth&&home.OverlayTopBoundary==growth&&f.Layout.lowerBoundary==shopRect,
                "Garden framing must use the top information panel and separate bottom shop.");
            var growthBounds=RectTransformUtility.CalculateRelativeRectTransformBounds(content,growth);
            Require(growthBounds.center.y>((RectTransform)content).rect.center.y,"The plant information panel is not in the upper garden area.");
            var owner=(RectTransform)content;var panelBounds=RectIn(owner,growth);var shop=RectIn(owner,shopRect);
            var navigation=RectIn(owner,(RectTransform)home.NavigationBar.transform);
            Require(Contains(owner.rect,panelBounds)&&Contains(owner.rect,shop)&&!Overlap(panelBounds,shop)
                &&!Overlap(shop,navigation)&&shop.yMin>=navigation.yMax-.5f,"Panel and bottom shop must fit without covering the shared tabs.");
            Require(Mathf.Abs(shop.center.x-owner.rect.center.x)<.5f&&shopRect.anchorMin==new Vector2(.5f,0)
                &&shopRect.anchorMax==new Vector2(.5f,0)&&shopRect.pivot==new Vector2(.5f,0)
                &&Vector2.Distance(shopRect.rect.size,new Vector2(300,96))<.5f,"The bottom shop must be centered with its original usable touch height.");
            Require(shop.yMax<panelBounds.yMin&&f.Layout.VisibleAreaInViewport.height>0,"Top and bottom boundaries leave a usable garden composition area.");
            Require(!home.homeCanvas.GetComponentsInChildren<Button>(false).Any(b=>b.GetComponentsInChildren<Text>(false).Any(t=>t.text=="보기 +"||t.text=="보기 −"||t.text=="가까이 보기"||t.text=="정원 전체")),"Retired view controls remain visible.");
            foreach(var label in new[]{home.title,home.date,home.guide,home.stage})
            {
                Require(label!=null&&label.gameObject.activeInHierarchy&&!string.IsNullOrWhiteSpace(label.text),"Plant information is missing.");
                Require(!label.raycastTarget,"Plant information blocks garden gestures.");
                for(var parent=label.transform.parent;parent!=null&&parent!=home.homeCanvas.transform;parent=parent.parent)
                {
                    var image=parent.GetComponent<Image>();
                    Require(image==null||!image.enabled||image.color.a<.01f,"Plant information has an opaque image backdrop.");
                    var surface=parent.GetComponent<PrototypeUiSurface>();
                    Require(surface==null||!surface.enabled||(surface.topColor.a<.01f&&surface.bottomColor.a<.01f),"Plant information has an opaque surface backdrop.");
                }
            }
            Require(home.title.text=="새싹" && home.title.text!=GardenHomePresenter.CurrentPlantName(home.RenderedRecipe),
                "The growing plant's main title is its growth stage and does not reveal the species.");
            var locked=PlantCodec.Clone(home.RenderedRecipe);
            while(locked.SpeciesId==null)locked=PlantGenerator.Advance(locked);
            Require(GardenHomePresenter.CurrentPlantName(locked)==PlantCatalog.Get(locked.SpeciesId).Name,"A known selected species does not display its actual name.");
            string expectedDate=TimeZoneInfo.ConvertTime(f.Service.CurrentUtc,f.Service.CurrentTimeZone).ToString("M월 d일",System.Globalization.CultureInfo.InvariantCulture);
            Require(home.date.text==expectedDate,"The restored date does not match the app's effective local date.");
            Require(home.title.fontSize>home.date.fontSize&&home.title.rectTransform.parent==growth,"The plant name is not the primary panel label.");
            Require(home.title.fontSize>=72&&home.date.fontSize>=40&&home.stage.fontSize>=36,
                "The upper plant name, date and growth caption must retain their enlarged sizes.");
            var settingsButton=home.TemporarySettingsButton;
            Require(settingsButton!=null,"The garden settings entry disappeared.");
            var settingsLabels=settingsButton.GetComponentsInChildren<Text>(false)
                .Where(label=>label.isActiveAndEnabled&&!string.IsNullOrWhiteSpace(label.text)).ToArray();
            Require(settingsLabels.Length==0,"The garden settings entry must not retain a visible settings label.");
            var settingsIcon=settingsButton.transform.Find("Settings gear icon")?.GetComponent<RawImage>();
            Require(settingsIcon!=null&&settingsIcon.isActiveAndEnabled&&settingsIcon.texture!=null&&!settingsIcon.raycastTarget
                &&!settingsButton.GetComponentsInChildren<PrototypeUiIcon>(false).Any(icon=>icon.symbol==PrototypeUiIcon.Symbol.Gear),
                "The settings entry must show its wood texture without retaining the old vector gear.");
            Require(settingsIcon.color.r<.7f&&settingsIcon.color.g<.7f&&settingsIcon.color.b<.7f
                &&settingsIcon.material.shader.name=="Capstone/UI/Garden Settings Gear",
                "The original wood texture must have a dark tint and a white silhouette rim.");
            var settingsRect=(RectTransform)settingsButton.transform;var gearRect=settingsIcon.rectTransform;
            var gearBounds=RectIn(settingsRect,gearRect);
            Require(Vector2.Distance(settingsRect.rect.size,new Vector2(184,104))<.5f
                &&Vector2.Distance(gearRect.rect.size,new Vector2(76.8f,76.8f))<.5f
                &&Contains(settingsRect.rect,gearBounds)
                &&Mathf.Abs(gearBounds.center.x-(settingsRect.rect.xMin+136))<.5f
                &&Mathf.Abs(gearBounds.center.y-settingsRect.rect.center.y)<.5f,
                "The wood gear must be 20% smaller around the same center inside the original touch target.");
            var widestName=PlantCatalog.All.Select(species=>species.Name).Concat(new[]{"새 식물을 기다려요","저장 상태 확인 필요"})
                .OrderByDescending(value=>home.title.GetPreferredValues(value).x).First();
            SingleLineFits(home.title,widestName);
            SingleLineFits(home.stage,"21 / 21단계 · 꽃이 피고 있어요");
            SingleLineFits(home.date,home.date.text);
            var coinIcon=content.GetComponentsInChildren<PrototypeUiIcon>(true).Single(icon=>icon.name=="Garden coin balance icon");
            Require(home.guide.text=="37"&&coinIcon.symbol==PrototypeUiIcon.Symbol.Coin&&coinIcon.gameObject.activeSelf,
                "The preserved balance must show the coin icon followed by its number without a currency label.");
            Require(home.guide.fontSize<home.title.fontSize,"The coin count is not visually secondary.");
            Require(Mathf.Abs(home.guide.fontSize-40)<.1f&&Mathf.Abs(home.date.fontSize-home.guide.fontSize)<.1f
                &&coinIcon.rectTransform.rect.width>=54&&coinIcon.rectTransform.rect.height>=54,
                "The date and normal coin count must share the requested text size beside the enlarged coin icon.");
            var dateBounds=RectIn(owner,home.date.rectTransform);var coinBounds=RectIn(owner,home.guide.rectTransform);
            var coinIconBounds=RectIn(owner,coinIcon.rectTransform);
            Require(Mathf.Abs(dateBounds.height-64)<.5f&&Mathf.Abs(coinBounds.height-64)<.5f
                &&Mathf.Abs(dateBounds.center.y-coinBounds.center.y)<.5f
                &&Mathf.Abs(coinIconBounds.center.y-dateBounds.center.y)<.5f,
                "Date, coin number and coin icon must share one top-row midline.");
            Require(home.stage.text==PlantGrowthSchedule.CompletedMissions(home.RenderedRecipe)+" / "+PlantGrowthSchedule.MissionTarget(home.RenderedRecipe)+"단계",
                "The restored caption shows only numerical progress because the sprout phase is now the main title.");
            Require(home.NavigationBar!=null&&home.TemporarySettingsButton!=null&&home.TemporarySettingsButton.gameObject.activeInHierarchy,"Home navigation or temporary settings entry disappeared.");
            Require(home.OverlayTopBoundary!=null,"Transparent camera-framing boundary is missing.");
        }
        static void SingleLineFits(TMP_Text label,string value)
        {
            string original=label.text;
            try
            {
                label.text=value;label.ForceMeshUpdate(false,true);
                Require(!label.isTextOverflowing&&label.textInfo.lineCount==1,"Enlarged upper text must fit on one line: "+value);
            }
            finally{label.text=original;label.ForceMeshUpdate(false,true);}
        }
        static void HollowOutline(RectTransform panel)
        {
            var frame=panel.Find("Garden outline frame")?.GetComponent<MaskableGraphic>();
            Require(frame!=null&&frame.isActiveAndEnabled&&!frame.raycastTarget,"The visible outline must be decorative and leave the panel click target intact.");
            var mesh=new Mesh();
            try
            {
                using(var vertices=new VertexHelper())
                {
                    frame.GetType().GetMethod("OnPopulateMesh",BindingFlags.NonPublic|BindingFlags.Instance,
                        null,new[]{typeof(VertexHelper)},null).Invoke(frame,new object[]{vertices});vertices.FillMesh(mesh);
                }
                var rect=frame.rectTransform.rect;
                foreach(var point in new[]{rect.center,new Vector2(rect.xMin+24,rect.center.y),new Vector2(rect.xMax-24,rect.center.y),
                    new Vector2(rect.center.x,rect.yMin+24),new Vector2(rect.center.x,rect.yMax-24)})
                    Require(!CoveredBy(mesh,point),"The outline emits opaque triangles over the panel's transparent reading area.");
                foreach(var point in new[]{new Vector2(rect.xMin+1,rect.center.y),new Vector2(rect.xMax-1,rect.center.y),
                    new Vector2(rect.center.x,rect.yMin+1),new Vector2(rect.center.x,rect.yMax-1)})
                    Require(CoveredBy(mesh,point),"A visible perimeter is missing from the border-only panel.");
            }
            finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }
        static bool CoveredBy(Mesh mesh,Vector2 point)
        {
            var vertices=mesh.vertices;var colors=mesh.colors32;var triangles=mesh.triangles;
            float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
            for(int i=0;i<triangles.Length;i+=3)
            {
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                if(colors[a].a==0||colors[b].a==0||colors[c].a==0)continue;
                Vector2 va=vertices[a],vb=vertices[b],vc=vertices[c];
                if(Mathf.Abs(Cross(vb-va,vc-va))<.0001f)continue;
                float ab=Cross(vb-va,point-va),bc=Cross(vc-vb,point-vb),ca=Cross(va-vc,point-vc);
                if((ab>=-.001f&&bc>=-.001f&&ca>=-.001f)||(ab<=.001f&&bc<=.001f&&ca<=.001f))return true;
            }
            return false;
        }
        static void CoinBalances(Fixture f)
        {
            var home=f.Home;var content=(RectTransform)home.homeCanvas.transform.Find("SafePortraitFrame/MainContent");
            var icon=content.GetComponentsInChildren<PrototypeUiIcon>(true).Single(item=>item.name=="Garden coin balance icon");
            string before=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            string widestDate=Enumerable.Range(0,366).Select(day=>new DateTime(2024,1,1).AddDays(day)
                .ToString("M월 d일",System.Globalization.CultureInfo.InvariantCulture))
                .OrderByDescending(value=>home.date.GetPreferredValues(value).x).First();
            try
            {
                foreach(int coins in new[]{0,37,1234,int.MaxValue})
                {
                    var state=StateCodec.Clone(f.Service.Snapshot);state.Coins=coins;home.RefreshFromState(state);
                    home.date.text=widestDate;f.Draw();SingleLineFits(home.date,widestDate);
                    var label=home.guide;label.ForceMeshUpdate(false,true);
                    Require(label.text==coins.ToString("N0")&&!label.isTextOverflowing,"The balance is truncated or replaced: "+coins);
                    Require(label.fontSize>=24&&label.fontSize<=40.01f,"The coin count must stay legible while fitting large balances.");
                    if(coins<=1234)Require(Mathf.Abs(label.fontSize-home.date.fontSize)<.1f&&label.fontSize>=39.9f,
                        "Normal balances must retain the same requested text size as the date.");
                    var number=RectIn(content,label.rectTransform);var iconBounds=RectIn(content,icon.rectTransform);
                    float gap=number.xMin-iconBounds.xMax;
                    Require(gap>=7.5f&&gap<=8.5f,"Coin icon and number must have a tight eight-unit gap: "+gap);
                    var ink=label.textBounds;float inkLeft=content.InverseTransformPoint(label.rectTransform.TransformPoint(ink.min)).x;
                    Require(inkLeft-iconBounds.xMax>=6&&inkLeft-iconBounds.xMax<=18,"Rendered coin digits leave an excessive or overlapping icon gap.");
                    Require(Contains(content.rect,iconBounds)&&Contains(content.rect,number)&&!Overlap(iconBounds,number),"Coin group leaves the safe home frame.");
                    var date=RectIn(content,home.date.rectTransform);var settings=RectIn(content,(RectTransform)home.TemporarySettingsButton.transform);
                    Require(Mathf.Abs(date.center.y-number.center.y)<.5f&&Mathf.Abs(date.center.y-iconBounds.center.y)<.5f,
                        "Changing the balance must not move its number or coin away from the date midline.");
                    Require(!Overlap(date,iconBounds)&&!Overlap(date,number)&&!Overlap(settings,iconBounds)&&!Overlap(settings,number),
                        "A large balance covers the date or settings touch target.");
                }
                home.RefreshFromState(null);f.Draw();
                SingleLineFits(home.title,home.title.text);
                Require(home.guide.transform.parent==home.OverlayTopBoundary&&!home.guide.isTextOverflowing
                    &&Contains(home.OverlayTopBoundary.rect,RectIn(home.OverlayTopBoundary,home.guide.rectTransform)),
                    "Unavailable saved state must display its readable explanation inside the information panel.");
                Require(!icon.gameObject.activeSelf&&home.progressDots.All(dot=>dot==null||!dot.gameObject.activeSelf),
                    "The unavailable-state explanation must not overlap wallet or growth icons.");
            }
            finally{home.RefreshFromState(f.Service.Snapshot);f.Draw();}
            Require(home.guide.transform.parent==content&&icon.gameObject.activeSelf
                &&home.progressDots.All(dot=>dot!=null&&dot.gameObject.activeSelf),"Restoring saved state must restore wallet placement and growth icons.");
            Require(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Rendering synthetic balances wrote wallet or plant state.");
        }
        static void Visibility(Fixture f)
        {
            var home=f.Home;var panel=home.OverlayTopBoundary;var shop=home.shopButton;
            var navigation=home.NavigationBar;string before=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            var angles=f.Layout.orbit.Angles;float zoom=f.Layout.Zoom;
            try
            {
                home.Show(false);
                Require(!panel.gameObject.activeInHierarchy&&!shop.gameObject.activeInHierarchy,"Garden panel or bottom shop leaks onto another page.");
                Require(home.NavigationBar==navigation,"Hiding the garden replaced the shared navigation.");
            }
            finally{home.Show(true);f.Draw();}
            Require(panel.gameObject.activeInHierarchy&&shop.IsActive()&&home.NavigationBar==navigation,"Returning home did not restore its panel and shop with the shared tabs.");
            Require(f.Layout.orbit.Angles==angles&&Mathf.Approximately(f.Layout.Zoom,zoom),"Leaving and returning home changed the garden view.");
            Require(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Garden visibility changed saved state.");
        }
        static void DayAndNight(Fixture f,Report report,bool capture)
        {
            var gear=f.Home.TemporarySettingsButton.transform.Find("Settings gear icon").GetComponent<RawImage>();
            var gearTint=gear.color;
            var gearMaterial=gear.material;
            var frame=f.Home.OverlayTopBoundary.Find("Garden outline frame").GetComponent<GardenOutlineFrame>();
            foreach(var hour in new[]{0d,12d})
            {
                f.Sky.SetTimeForPreview(hour);f.Home.RefreshOverlayTextColor();
                foreach(var label in new[]{f.Home.title,f.Home.date,f.Home.guide,f.Home.stage})
                    Require(label.color==Color.white&&Mathf.Approximately(label.outlineWidth,0),
                        "Overlay text must be plain white at hour "+hour);
                Require(frame.color==new Color(1,1,1,.42f),"The transparent panel has the same single white frame by day and night.");
                HollowOutline(f.Home.OverlayTopBoundary);
                Require(gear.color==gearTint&&gear.material==gearMaterial,
                    "The settings gear must retain its dark tint and white rim during day/night text recoloring.");
                Require(!f.Home.TemporarySettingsButton.GetComponentsInChildren<Text>(false)
                    .Any(label=>label.isActiveAndEnabled&&!string.IsNullOrWhiteSpace(label.text)),
                    "Day/night recoloring restored the retired settings text.");
                f.Capture(hour==0?"01-garden-night":"02-garden-day",report,capture);
            }
            Require(GardenHomePresenter.OverlayTextColor(.49f)==Color.white&&GardenHomePresenter.OverlayTextColor(.5f)==Color.black,"Day/night decoration threshold is inconsistent.");
            var before=f.Service.CurrentUtc;
            Require(f.Service.AdvancePreviewDay(),"Synthetic mission date advance failed.");
            f.Home.RefreshFromState(f.Service.Snapshot);f.Home.RefreshOverlayTextColor();
            string nextDate=TimeZoneInfo.ConvertTime(before.AddDays(1),f.Service.CurrentTimeZone).ToString("M월 d일",System.Globalization.CultureInfo.InvariantCulture);
            Require(f.Home.date.text==nextDate,"Advancing the app day did not update the restored garden date.");
            f.Capture("05-garden-next-date",report,capture);
        }
        static void Zoom(Fixture f,Report report,bool capture)
        {
            var orbit=f.Layout.orbit;orbit.zoomLayout=f.Layout;
            string stateBefore=StateCodec.Encode(f.Service.Snapshot);
            f.Layout.SetZoom(.85f);f.Layout.Apply();float initial=f.Home.gardenCamera.orthographicSize;var angles=orbit.Angles;
            var middle=new Vector2(f.Size.x*.5f,f.Size.y*.48f);
            orbit.OnScroll(f.Pointer(1,middle,new Vector2(0,1)));
            Require(f.Layout.Zoom>.85f&&f.Home.gardenCamera.orthographicSize<initial,"Mouse wheel up did not visibly zoom in.");
            orbit.OnScroll(f.Pointer(1,middle,new Vector2(0,-1)));
            Require(Mathf.Abs(f.Layout.Zoom-.85f)<.001f,"Opposite wheel movement did not restore zoom.");
            var first=f.Pointer(1,middle+Vector2.left*100);var second=f.Pointer(2,middle+Vector2.right*100);
            orbit.OnPointerDown(first);orbit.OnPointerDown(second);
            Require(orbit.IsPinching,"Two garden touches did not begin a pinch.");
            second.position=middle+Vector2.right*170;orbit.OnDrag(second);
            Require(f.Layout.Zoom>.85f&&f.Home.gardenCamera.orthographicSize<initial,"Spreading two fingers did not zoom in.");
            float spread=f.Layout.Zoom;second.position=middle+Vector2.right*40;orbit.OnDrag(second);
            Require(f.Layout.Zoom<spread,"Closing two fingers did not zoom out.");
            Require(orbit.Angles==angles,"Pinch unexpectedly rotated the garden.");
            orbit.OnPointerUp(second);first.position+=new Vector2(2,1);orbit.OnDrag(first);
            Require(orbit.Angles==angles,"Returning to one finger caused an orbit jump.");
            first.position+=new Vector2(20,4);orbit.OnDrag(first);
            Require((orbit.Angles-angles).sqrMagnitude>.0001f,"Single-finger orbit did not resume after a pinch.");
            orbit.OnPointerUp(first);
            Require(!orbit.IsPinching,"Pinch remained latched after touch release.");
            Require(PrototypeIslandDrag.ZoomFromWheel(1,999)==1&&PrototypeIslandDrag.ZoomFromWheel(0,-999)==0,"Wheel zoom is not bounded.");
            Require(PrototypeIslandDrag.ZoomFromPinch(.5f,0,100)==.5f,"A zero-distance pinch changed zoom.");

            var camera=f.Home.gardenCamera;
            f.Layout.SetZoom(.85f);
            float overviewSize=camera.orthographicSize;
            orbit.OnScroll(f.Pointer(1,middle,new Vector2(0,6)));
            Require(overviewSize/camera.orthographicSize>2.25f&&f.Layout.Zoom<1,
                "The wheel cannot make use of the expanded close-up range.");
            orbit.OnScroll(f.Pointer(1,middle,new Vector2(0,-6)));
            Require(Mathf.Abs(camera.orthographicSize/overviewSize-1)<.001f,"Zooming back lost the original garden framing.");

            first=f.Pointer(1,middle+Vector2.left*24);second=f.Pointer(2,middle+Vector2.right*24);
            orbit.OnPointerDown(first);orbit.OnPointerDown(second);
            second.position=middle+Vector2.right*150;orbit.OnDrag(second);
            Require(f.Layout.Zoom==1&&Mathf.Abs(overviewSize/camera.orthographicSize-3.5f)<.001f,
                "The pinch did not reach the new bounded 3.5x camera zoom.");
            orbit.OnPointerUp(second);orbit.OnPointerUp(first);
            Vector3 soil=camera.WorldToViewportPoint(f.Home.ProceduralPlant.transform.position);
            Require(soil.z>0&&f.Layout.VisibleAreaInViewport.Contains(new Vector2(soil.x,soil.y)),
                "At maximum zoom the plant's soil point should remain visible between the garden controls.");
            Require(StateCodec.Encode(f.Service.Snapshot)==stateBefore,"View gestures modified saved garden or mission state.");
            f.Layout.SetZoom(0);f.Capture("03-garden-wide",report,capture);
            f.Layout.SetZoom(1);f.Capture("04-garden-close",report,capture);
            f.Layout.SetZoom(.85f);
        }
        static void EmotionCallouts(Fixture f,Report report,bool capture)
        {
            void Complete(string id,string code,int order)
            {
                Require(f.Service.BeginFocusSession(id,code,order,program:order>0?"8w":null),f.Service.LastError);
                Require(f.Service.StartSession(id),f.Service.LastError);
                ActivitySession Current()=>f.Service.Snapshot.Sessions.Single(s=>s.SessionId==id);
                var definition=FocusMissionCatalog.FindForSession(Current());
                while(Current().InstructionStep<definition.Steps.Length)
                {
                    int step=Current().InstructionStep;var instruction=definition.Steps[step];
                    var answer=instruction.Options.FirstOrDefault()??(instruction.RequiredAnswer?"합성 검사":"");
                    Require(f.Service.ConfirmFocusStep(id,step,answer),f.Service.LastError);
                }
                Require(f.Service.CommitPracticeGrowth(id),f.Service.LastError);
                if(CameraMissionPolicy.Ready(Current()))Require(f.Service.SkipPhoto(id),f.Service.LastError);
                Require(f.Service.CompleteFocusSession(id),f.Service.LastError);
            }
            var home=f.Home;
            var header=home.OverlayTopBoundary.GetComponent<Button>();
            var layer=home.homeCanvas.transform.Find("Garden.MemoryDisplay");
            var preference=layer.GetComponents<MonoBehaviour>().Single().GetType().GetMethod("LateralBias",
                BindingFlags.NonPublic|BindingFlags.Static);
            int side=0;
            float Bias(float x)
            {
                object[] inputs={x,1,side};
                float result=(float)preference.Invoke(null,inputs);side=(int)inputs[2];return result;
            }
            float biasBefore=Bias(-.179f),biasAfter=Bias(-.181f);
            Require(side==1&&Mathf.Abs(biasAfter-biasBefore)<.03f,"A slow rotation should not flip a centered card across the plant.");
            biasBefore=Bias(-.359f);biasAfter=Bias(-.361f);
            Require(side==-1&&Mathf.Abs(biasAfter-biasBefore)<.03f,"Releasing the remembered side must not produce a jump.");
            void Render()
            {
                f.Draw();
                var overlay=layer.GetComponents<MonoBehaviour>().Single();
                overlay.GetType().GetMethod("RefreshLayout",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(overlay,null);
                f.Draw();
            }
            GameObject Hit(RectTransform target,bool click=false)
            {
                var point=RectTransformUtility.WorldToScreenPoint(f.Camera,target.TransformPoint(target.rect.center));
                var pointer=f.Pointer(1,point);var hits=new List<RaycastResult>();f.Raycast(pointer,hits);
                var hit=hits.FirstOrDefault();
                if(click&&hit.gameObject!=null)
                {
                    pointer.pointerCurrentRaycast=pointer.pointerPressRaycast=hit;
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.pointerClickHandler);
                }
                return hit.gameObject;
            }
            int Visible(string name)=>layer.GetComponentsInChildren<RectTransform>(false).Count(t=>t.name==name);
            bool HasVisibleText(TMP_Text label)
            {
                label.ForceMeshUpdate();
                return label.textInfo.characterInfo.Take(label.textInfo.characterCount).Any(character=>character.isVisible);
            }

            string[] emotions={"편안함","기쁨","무덤덤함","뿌듯함","편안함"};
            string[] notes={"잠깐 쉬고 나니 마음이 편해졌어요.","작은 일을 끝내 기뻤어요.","천천히 하루를 돌아봤어요.","창밖을 바라봤어요.","잠시 숨을 골랐어요."};
            void AddDay(int day)
            {
                if(day>0){f.TestClock.Now=f.TestClock.Now.AddDays(1);Require(f.Service.RefreshCycle(null),f.Service.LastError);}
                Complete("synthetic-callout-p-"+day,"P0"+(day+1),day+1);
                Complete("synthetic-callout-m-"+day,"M03",0);
                home.RefreshFromState();
                var before=home.ProceduralPlant.Geometry;
                var top=PlantMemoryGeometry.HighestLeaf(home.RenderedRecipe);
                Require(before.Organs.All(o=>o.NaturalLeafId!=top.LeafId),"Growth should leave the highest leaf free.");
                string cycle=f.Service.CurrentCycleId;
                Require(f.Service.BeginDailyEmotion(cycle)&&f.Service.CompleteDailyEmotion(DailyEmotionPolicy.RecordId(cycle),
                    emotions[day],notes[day]),f.Service.LastError);
                home.RefreshFromState();Render();
                var organs=home.ProceduralPlant.Geometry.Organs;
                Require(organs.Count==day+1&&organs.All(o=>o.MemoryIds.Length==1)
                    &&organs.Select(o=>o.NaturalLeafId).Distinct().Count()==organs.Count
                    &&organs.Last().NaturalLeafId==top.LeafId
                    &&organs.Select(o=>o.Center.Y).SequenceEqual(organs.Select(o=>o.Center.Y).OrderBy(y=>y)),
                    "Different diary dates belong to different leaves, from low to high.");
            }
            Require(f.Service.SelectMbctProgram("8w"),f.Service.LastError);
            for(int day=0;day<3;day++)
            {
                AddDay(day);
                if(day==0)
                {
                    typeof(GardenHomePresenter).GetMethod("BeginMemoryDisplayTutorial",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(home,null);
                    Render();
                    Require(home.IsMemorySpotlightActive&&home.navigation.TryNavigateBack(),"First-use spotlight should also block hardware Back.");
                    var blocker=Hit((RectTransform)home.shopButton.transform,true);
                    Require(blocker!=null&&blocker.name=="Garden.MemorySpotlight"&&home.IsGardenVisible&&Visible("Garden.MemoryCallout")==0,
                        "The spotlight should absorb shop input until the toggle is pressed.");
                    Require(HasVisibleText(header.transform.Find("Garden.MemoryToggleHint").GetComponent<TMP_Text>()),
                        "The spotlight should show the toggle's built-in hint.");
                    f.Capture("12-memory-first-use",report,capture);
                    Require(Hit((RectTransform)header.transform,true)?.GetComponentInParent<Button>()==header,
                        "The real toggle is reachable through the spotlight.");
                    Render();
                    Require(!home.IsMemorySpotlightActive&&Visible("Garden.MemoryCallout")==1,"One click should dismiss the shade and open the first record.");
                    Hit((RectTransform)header.transform,true);
                }
            }
            string VisibleRecords()
            {
                var panels=layer.GetComponentsInChildren<RectTransform>(false).Where(t=>t.name=="Garden.MemoryCallout").ToArray();
                var lines=layer.GetComponentsInChildren<Graphic>(false).Where(t=>t.name=="Garden.MemoryLine").ToArray();
                Require(lines.Length==panels.Length && panels.Length<=5 && home.IsGardenVisible,"Each visible card needs one curved connector.");
                var dates=panels.Select(p=>p.Find("Garden.MemoryDate").GetComponent<TMP_Text>().text).ToArray();
                Require(dates.Distinct().Count()==panels.Length,"Each visible record must have a distinct date.");
                for(int i=0;i<panels.Length;i++)
                {
                    var box=new Rect(panels[i].anchoredPosition-panels[i].rect.size*.5f,panels[i].rect.size);
                    float padding=panels[i].rect.width/138f*3.9f;
                    var clearBox=new Rect(box.min-Vector2.one*padding,box.size+Vector2.one*(2*padding));
                    for(int j=i+1;j<panels.Length;j++)
                        Require(!clearBox.Overlaps(new Rect(panels[j].anchoredPosition-panels[j].rect.size*.5f,panels[j].rect.size)),"The four-point inter-card gap disappeared.");
                    foreach(var line in lines)
                    {
                        var anchor=(Vector2)line.GetType().GetField("leaf",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(line);
                        Require(!clearBox.Contains(anchor),"One of the visible leaves is covered by a nearby card.");
                    }
                }
                var plant=home.ProceduralPlant;
                var picker=GardenMemoryPicker.Capture(plant,plant.transform.parent);
                var image=f.Layout.GetComponent<RawImage>();
                foreach(var line in lines)
                {
                    Require(!line.raycastTarget && line.GetType().Name=="GardenMemoryCurve","Connectors must allow touch-through.");
                    var start=(Vector2)line.GetType().GetField("leaf",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(line);
                    var end=(Vector2)line.GetType().GetField("edge",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(line);
                    var control=(Vector2)line.GetType().GetField("control",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(line);
                    var boxes=panels.Select(p=>new Rect(p.anchoredPosition-p.rect.size*.5f,p.rect.size)).ToArray();
                    var owner=boxes.OrderBy(r=>(Vector2.Max(r.min,Vector2.Min(r.max,end))-end).sqrMagnitude).First();
                    int Covered(Vector2 bend)
                    {
                        int covered=0;
                        for(int k=1;k<8;k++)
                        {
                            float t=k/8f,u=1-t;
                            var point=u*u*start+2*u*t*bend+t*t*end;
                            if(boxes.Any(r=>r!=owner&&r.Contains(point)))covered++;
                        }
                        return covered;
                    }
                    Require(Covered(control)<=Covered(start+end-control),"The alternate arc would keep more of the connector visible.");
                    Vector2 onImage=image.rectTransform.InverseTransformPoint(line.transform.TransformPoint(start));
                    var v=Rect.PointToNormalized(image.rectTransform.rect,onImage);
                    var ray=f.Layout.orbit.previewCamera.ViewportPointToRay(image.uvRect.min+Vector2.Scale(v,image.uvRect.size));
                    Require(picker.TryPick(ray,out _,out _),"A connector points through an occluder or off its record leaf.");
                }
                Require(layer.GetComponentsInChildren<TMP_Text>(false).All(HasVisibleText),"Visible cards must render date, mood and note.");
                return string.Join("|",dates.OrderBy(d=>d));
            }
            Hit((RectTransform)header.transform,true);Render();
            Require(VisibleRecords().Length>0,"No front-facing record at the initial camera pose.");
            f.Capture("13-memory-three-dates",report,capture);
            home.SetZoom(1);f.Layout.orbit.RestoreAngles(new Vector2(46,24));Render();
            VisibleRecords();
            f.Capture("14-memory-orbit-and-zoom",report,capture);
            Hit((RectTransform)header.transform,true);Render();
            home.ResetView();
            AddDay(3);
            string saved=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            Hit((RectTransform)header.transform,true);Render();
            var arrangements=new HashSet<string>();int shown=0;bool capturedFirst=false,capturedRotation=false;
            foreach(var yaw in new[]{0,45,90,135,180,225,270,315})
            {
                f.Layout.orbit.RestoreAngles(new Vector2(yaw,20));Render();
                string current=VisibleRecords();
                shown=Math.Max(shown,Visible("Garden.MemoryCallout"));
                if(current.Length==0)continue;
                if(arrangements.Add(current) && Visible("Garden.MemoryCallout")>=2)
                {
                    if(!capturedFirst)
                    {
                        if(f.Size.x==390)
                        {
                            var withLines=f.ReadPixels();
                            var lines=layer.GetComponentsInChildren<Graphic>(false).Where(g=>g.name=="Garden.MemoryLine").ToArray();
                            foreach(var line in lines)line.gameObject.SetActive(false);
                            f.Draw();var withoutLines=f.ReadPixels();int changed=0;
                            for(int i=0;i<withLines.Length;i++)
                                if(Math.Abs(withLines[i].r-withoutLines[i].r)+Math.Abs(withLines[i].g-withoutLines[i].g)
                                    +Math.Abs(withLines[i].b-withoutLines[i].b)>45)changed++;
                            foreach(var line in lines)line.gameObject.SetActive(true);
                            f.Draw();
                            Require(changed>=12,"The curved connectors must paint visible pixels on the rendered phone frame, changed="+changed);
                        }
                        f.Capture("15-memory-dense",report,capture);capturedFirst=true;
                    }
                    else if(!capturedRotation){f.Capture("16-memory-dense-rotated",report,capture);capturedRotation=true;}
                }
            }
            if(capturedFirst && !capturedRotation)
            {
                // All four leaves can remain visible on a sparse species. The blocker below
                // independently verifies that a hidden leaf never keeps its label.
                f.Layout.orbit.RestoreAngles(new Vector2(150,30));Render();VisibleRecords();
                f.Capture("16-memory-dense-rotated",report,capture);
            }
            Require(shown>=2 && capturedFirst,"The dense fixture should display at least two unobstructed memories.");
            if(f.Size.x==390)
            {
                var image=f.Layout.GetComponent<RawImage>();
                var oldUv=image.uvRect;
                var line=layer.GetComponentsInChildren<Graphic>(false).First(g=>g.name=="Garden.MemoryLine");
                var ink=line.color;
                line.color=new Color(ink.r,ink.g,ink.b,0);f.Draw();
                Require(line.canvasRenderer.GetMesh().colors32.All(c=>c.a==0),"Fully faded connectors retain a dark outline.");
                line.color=ink;f.Draw();
                Vector2 start=(Vector2)line.GetType().GetField("leaf",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(line);
                Vector2 onImage=image.rectTransform.InverseTransformPoint(line.transform.TransformPoint(start));
                Vector2 touch=oldUv.min+Vector2.Scale(Rect.PointToNormalized(image.rectTransform.rect,onImage),oldUv.size);
                var oracle=GardenMemoryPicker.Capture(home.ProceduralPlant,home.ProceduralPlant.transform.parent);
                var cameraForCrop=f.Layout.orbit.previewCamera;
                Require(oracle.TryPick(cameraForCrop.ViewportPointToRay(touch),out var organId,out _),"Visible leaf for edge-crop test.");
                var centre=home.ProceduralPlant.Geometry.Organs.Single(o=>o.OrganId==organId).Center;
                Vector2 centreUv=cameraForCrop.WorldToViewportPoint(home.ProceduralPlant.transform.TransformPoint(new Vector3((float)centre.X,(float)centre.Y,(float)centre.Z)));
                float width=Vector2.Distance(centreUv,touch)*.18f;
                Require(width>0,"Need an interior sample different from the arithmetic leaf centre.");
                image.uvRect=new Rect(touch-Vector2.one*(width*.5f),Vector2.one*width);
                Require(!image.uvRect.Contains(centreUv),"The organ centre should lie beyond the zoomed crop.");
                Render();Require(VisibleRecords().Length>0,"A leaf whose edge remains visible inside the crop loses its label.");
                image.uvRect=new Rect(0,0,0,0);Render();
                Require(Visible("Garden.MemoryCallout")==0 && Visible("Garden.MemoryLine")==0,"Invalid projections retain stale cards or lines.");
                image.uvRect=oldUv;Render();
                Require(VisibleRecords().Length>0,"Returning to the previous projection leaves the overlay blank.");
                // Put one opaque piece of decoration between the camera and every recorded leaf.
                f.Layout.orbit.RestoreAngles(new Vector2(0,20));Render();
                var plant=home.ProceduralPlant;
                var block=GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    var camera=f.Layout.orbit.previewCamera;
                    block.transform.SetParent(plant.transform.parent,true);
                    var world=GardenMemoryPicker.Capture(plant).WorldBounds;
                    block.transform.position=Vector3.Lerp(camera.transform.position,world.center,.5f);
                    block.transform.rotation=camera.transform.rotation;
                    block.transform.localScale=new Vector3(world.size.magnitude*2,world.size.magnitude*2,.05f);
                    var overlay=layer.GetComponents<MonoBehaviour>().Single();
                    var invalidate=overlay.GetType().GetMethod("InvalidateOcclusion",BindingFlags.Instance|BindingFlags.NonPublic);
                    invalidate.Invoke(overlay,null);Render();
                    Require(Visible("Garden.MemoryCallout")==0,"New garden decor should hide occluded record labels.");
                    block.SetActive(false);invalidate.Invoke(overlay,null);Render();
                    Require(Visible("Garden.MemoryCallout")>0,"Removing the blocker must restore the visible record labels.");
                }
                finally { UnityEngine.Object.DestroyImmediate(block); }
            }
            // A closed display can rotate freely; reopening must use the new pose without
            // the old view's front-depth preference or remembered card offsets.
            Hit((RectTransform)header.transform,true);Render();
            f.Layout.orbit.RestoreAngles(new Vector2(200,15));Render();
            var hiddenOverlay=layer.GetComponents<MonoBehaviour>().Single();
            var pool=(System.Collections.IEnumerable)hiddenOverlay.GetType().GetField("cards",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(hiddenOverlay);
            foreach(var card in pool)
                Require(!(bool)card.GetType().GetField("Placed").GetValue(card),"Closed overlay kept a stale front-depth preference.");
            Hit((RectTransform)header.transform,true);Render();VisibleRecords();
            Hit((RectTransform)header.transform,true);Render();
            Require(Visible("Garden.MemoryCallout")==0&&Visible("Garden.MemoryLine")==0
                &&StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,"Camera and display toggles must not change saved records.");
            home.ResetView();
        }

        static void UiInterception(Fixture f)
        {
            f.Draw();
            foreach(var button in new[]{f.Home.NavigationBar.MissionButton,f.Home.shopButton,f.Home.OverlayTopBoundary.GetComponent<Button>(),f.Home.TemporarySettingsButton})
            {
                var rect=(RectTransform)button.transform;
                Vector2 point=RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(rect.rect.center));
                var pointer=f.Pointer(1,point,new Vector2(0,1));var hits=new List<RaycastResult>();f.Raycaster.Raycast(pointer,hits);
                var hit=hits.OrderByDescending(h=>h.depth).FirstOrDefault();
                Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==button,
                    "Visible control did not receive the leading UI hit: "+button.name+"; "+RaycastDiagnostics(f,button,point,hits));
                float previous=f.Layout.Zoom;ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.scrollHandler);
                Require(f.Layout.Zoom==previous,"Scrolling over a garden UI control zoomed the scene: "+button.name);
            }
            string saved=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            var shop=f.Home.shopButton;var shopRect=(RectTransform)shop.transform;var shopBounds=shopRect.rect;
            var shopPoints=new[]{shopBounds.center,new Vector2(shopBounds.xMin+3,shopBounds.center.y),
                new Vector2(shopBounds.xMax-3,shopBounds.center.y),new Vector2(shopBounds.center.x,shopBounds.yMin+3),
                new Vector2(shopBounds.center.x,shopBounds.yMax-3),new Vector2(shopBounds.xMin+3,shopBounds.yMin+3)};
            foreach(var localPoint in shopPoints)
            {
                try
                {
                    f.Draw();
                    Vector2 point=RectTransformUtility.WorldToScreenPoint(f.Camera,shopRect.TransformPoint(localPoint));
                    var pointer=f.Pointer(1,point);var hits=new List<RaycastResult>();f.Raycast(pointer,hits);
                    var hit=hits.FirstOrDefault();
                    Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==shop,
                        "The walnut face must keep the centre, edges and transparent corner clickable: "+localPoint+"; "+RaycastDiagnostics(f,shop,point,hits));
                    pointer.pointerCurrentRaycast=pointer.pointerPressRaycast=hit;
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.pointerClickHandler);
                    Require(f.Home.activity.CurrentScreen=="shop"&&f.Home.navigation.activitiesPanel.activeInHierarchy,
                        "Clicking the walnut face did not open the real garden shop.");
                }
                finally{f.Home.navigation.ShowIsland();f.Draw();}
            }
            Require(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,
                "Shop appearance and navigation must not modify stored garden data.");
            var settingsButton=f.Home.TemporarySettingsButton;var settingsRect=(RectTransform)settingsButton.transform;
            var gearRect=settingsButton.transform.Find("Settings gear icon").GetComponent<RectTransform>();
            var gear=RectIn(settingsRect,gearRect);var bounds=settingsRect.rect;
            var touchPoints=new[]{gear.center,new Vector2(bounds.xMin+52,bounds.center.y),new Vector2(bounds.xMin+3,bounds.center.y),
                new Vector2(bounds.xMax-3,bounds.center.y),new Vector2(bounds.center.x,bounds.yMin+3),new Vector2(bounds.center.x,bounds.yMax-3)};
            foreach(var localPoint in touchPoints)
            {
                try
                {
                    f.Draw();
                    Vector2 point=RectTransformUtility.WorldToScreenPoint(f.Camera,settingsRect.TransformPoint(localPoint));
                    var pointer=f.Pointer(1,point);var hits=new List<RaycastResult>();f.Raycast(pointer,hits);
                    var hit=hits.FirstOrDefault();
                    Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==settingsButton,
                        "The moved settings icon, former icon position or padding is not clickable: "+localPoint+"; "+RaycastDiagnostics(f,settingsButton,point,hits));
                    pointer.pointerCurrentRaycast=pointer.pointerPressRaycast=hit;
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.pointerClickHandler);
                    Require(f.Home.navigation.settingsPanel.activeSelf,"Clicking the moved settings icon or preserved touch area did not open settings.");
                }
                finally{f.Home.navigation.ShowIsland();f.Draw();}
            }
            Require(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,"Settings hit testing modified stored garden data.");
        }
        static void SettingsNavigation(Fixture f)
        {
            var home=f.Home;var navigation=home.NavigationBar;
            var registered=new List<KeyValuePair<Canvas,Graphic>>();
            string saved=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            try
            {
                home.TemporarySettingsButton.onClick.Invoke();
                Require(home.navigation.settingsPanel.activeSelf,"The gear button did not open settings.");
                var settings=home.navigation.GetComponentInChildren<SensorRawDisplay>(true);
                Require(settings!=null,"Actual scene has no settings presenter.");
                settings.PrepareView();home.RefreshMissionStatus();f.Draw();
                Require(FigmaMissionUi.Find<Button>(settings.transform,"Settings.Back")==null,
                    "Settings still contains the redundant garden return button.");
                Require(navigation.ActiveTab==null&&!navigation.HomeButton.GetComponentInChildren<GardenThemeSurface>(false).SageAppearance,
                    "Home remains selected while settings is open.");
                foreach(var graphic in home.navigation.GetComponentsInChildren<Graphic>(false))
                {
                    GraphicRegistry.RegisterGraphicForCanvas(graphic.canvas,graphic);
                    registered.Add(new KeyValuePair<Canvas,Graphic>(graphic.canvas,graphic));
                    graphic.SetAllDirty();graphic.Rebuild(CanvasUpdate.PreRender);graphic.Rebuild(CanvasUpdate.LatePreRender);
                }
                Canvas.ForceUpdateCanvases();f.Camera.Render();
                var rect=(RectTransform)navigation.HomeButton.transform;
                Vector2 point=RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(rect.rect.center));
                var hits=new List<RaycastResult>();
                // MockupMain keeps IntegratedHomeCanvas as a separate scene
                // root from UiCanvas. Both participate in the same UI hit test.
                foreach(var caster in home.navigation.GetComponentsInChildren<GraphicRaycaster>(false)
                    .Concat(home.homeCanvas.GetComponentsInChildren<GraphicRaycaster>(false)).Distinct())
                    if(caster.IsActive())caster.Raycast(f.Pointer(1,point),hits);
                var compare=typeof(EventSystem).GetField("s_RaycastComparer",BindingFlags.Static|BindingFlags.NonPublic)?.GetValue(null) as Comparison<RaycastResult>;
                Require(compare!=null,"The installed uGUI raycast ordering is unavailable.");hits.Sort(compare);
                var hit=hits.FirstOrDefault();
                Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==navigation.HomeButton,
                    "Actual settings blocks the home tab; "+RaycastDiagnostics(f,navigation.HomeButton,point,hits));
                navigation.HomeButton.onClick.Invoke();f.Draw();
                Require(!home.navigation.settingsPanel.activeSelf&&navigation.ActiveTab=="홈"
                    &&navigation.HomeButton.GetComponentInChildren<GardenThemeSurface>(false).SageAppearance,
                    "Home tab did not restore the garden and its light selected surface.");
                Require(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,
                    "Settings navigation modified stored garden data.");
            }
            finally
            {
                foreach(var entry in registered)GraphicRegistry.UnregisterGraphicForCanvas(entry.Key,entry.Value);
                home.navigation.ShowIsland();f.Draw();
            }
        }
        static void EmptyGarden(Fixture f,Report report,bool capture)
        {
            var home=f.Home;var before=f.Service.Snapshot;
            Require(home.ProceduralPlant!=null&&home.RenderedRecipe!=null,"Removal fixture must first render a real plant.");
            string id=f.Service.CurrentPlantInstanceId,recipe=PlantCodec.Encode(home.RenderedRecipe);
            var camera=home.gardenCamera;var target=camera.targetTexture;var planter=home.Planter;
            var oldMesh=home.ProceduralPlant.GetComponent<MeshFilter>().sharedMesh;
            var oldMaterial=home.ProceduralPlant.GetComponent<MeshRenderer>().sharedMaterial;
            Require(f.Service.DebugClearPlant("synthetic-scene-clear",id),"Debug scene removal failed: "+f.Service.LastError);
            home.RefreshFromState();f.Draw();
            Require(home.ProceduralPlant==null&&home.RenderedRecipe==null&&home.ShownPlantId==null
                &&oldMesh==null&&oldMaterial==null,"Empty garden retained its plant or owned graphics resources.");
            Require(home.Planter==planter&&planter.gameObject.activeInHierarchy&&home.gardenCamera==camera&&camera.targetTexture==target,
                "Removal changed the existing soil or camera output.");
            Require(home.title.text=="새 식물을 기다려요"&&home.stage.text=="씨앗을 심어 주세요",
                "Empty garden still claims a seed or growth stage.");
            Require(f.Service.CanPlantRecommendedSeed&&f.Service.MissionPlantAvailability!=null
                &&f.Service.CoinBalance==before.Coins&&f.Service.Snapshot.PlantPhotos.Count==before.PlantPhotos.Count
                &&PlantCodec.Encode(CombinedPlants.Find(f.Service.Snapshot,id).Recipe)==recipe,
                "Removal lost retained state or failed to enable seed selection.");
            SeedActionLayoutAndHit(f,"씨앗 심기");
            f.Capture("06-debug-empty-garden",report,capture);
            ClickHomeAction(f);
            home.RefreshFromState();f.Draw();
            Require(home.RenderedRecipe!=null&&home.RenderedRecipe.InstanceId!=id&&home.RenderedRecipe.GrowthStep==0
                &&home.RenderedRecipe.GrowthScheduleVersion==PlantGrowthSchedule.CurrentVersion
                &&home.Planter==planter&&f.Service.MissionPlantAvailability==null,
                "New seed did not restore normal growth on the same planter.");
            Require(!home.PlantSeedButton.gameObject.activeSelf,"The ordinary growing seed retained an extra home action.");
            var shop=(RectTransform)home.shopButton.transform;
            Require(shop.pivot==new Vector2(.5f,0)&&shop.anchoredPosition==new Vector2(0,72)
                &&shop.rect.size==new Vector2(300,96),"Planting did not restore the original centered shop.");
            f.Capture("07-debug-new-seed",report,capture);
        }
        static void FilmingGarden(Fixture f,Report report,bool capture)
        {
            Require(DebugAccess.Enter(),"Synthetic debug entry failed");
            var home=f.Home; var ui=home.activity;
            Button Action(string id)=>ui.GetComponentsInChildren<Button>(false).Single(button=>button.name==id);
            DebugGardenPlant Preview()=>DebugGardenPlant.For(f.Service.Snapshot);
            void CheckPhotoFrame()
            {
                f.Draw();
                var view=ui.GetComponentsInChildren<GardenPlantPhotoView>(false).Single();
                // A batch preview scene has no player loop. Tick the same visibility-gated path as a device.
                view.SendMessage("LateUpdate");
                GardenPlantAlbumValidation.ImageSignature(view);
            }
            string source=f.Service.CurrentPlantInstanceId;
            Require(f.Service.AddDebugPlantLeaf(Preview(),"촬영용 잎"),f.Service.LastError);
            while(!Preview().Recipe.Mature)Require(f.Service.AdvanceDebugPlant(Preview()),f.Service.LastError);
            while(f.Service.CoinBalance<f.Service.EnvironmentPrice("environment:E01"))Require(f.Service.AddTestCoins(),f.Service.LastError);
            int coins=f.Service.CoinBalance;
            home.navigation.ShowPlantDemoGarden();f.Draw();
            var shortcut=home.shopButton.transform.parent.Find("Garden.PlantDemoControls").GetComponent<Button>();
            Require(shortcut.isActiveAndEnabled && home.shopButton.GetComponentInChildren<TMP_Text>().text=="정원 상점","A separate shortcut must keep the original shop label");
            SeedActionLayoutAndHit(f,"사진첩으로 보내기");
            f.Capture("filming-garden-actions",report,capture);
            if(capture)
            {
                f.Sky.SetTimeForPreview(0);home.RefreshOverlayTextColor();
                f.Capture("filming-night",report,true);
                f.Sky.SetTimeForPreview(null);home.RefreshOverlayTextColor();
            }
            shortcut.onClick.Invoke();Require(ui.CurrentScreen=="debug-plant","Shortcut opens plant controls");
            Action("PlantDemo.View").onClick.Invoke();
            home.shopButton.onClick.Invoke();Require(ui.CurrentScreen=="shop","Shop still opens from demo garden");
            Action("Shop.Product.E01").onClick.Invoke();Action("Shop.Purchase").onClick.Invoke();
            Require(home.IsGardenVisible && home.RenderedRecipe?.Mature==true && f.Service.Snapshot.Environments.Any(e=>e.EnvironmentId=="environment:E01"),"Purchase returns to the same mature preview");
            home.shopButton.onClick.Invoke();Action("Shop.Product.E01").onClick.Invoke();
            Require(Action("Shop.ViewOwned").interactable && Action("Shop.Sell").interactable,"Keep viewing and selling available together");
            f.Capture("filming-shop",report,capture);
            Action("Shop.Sell").onClick.Invoke();
            Require(f.Service.CoinBalance==coins && !f.Service.Snapshot.Environments.Any(e=>e.EnvironmentId=="environment:E01"),"Sale restores purchase price");
            home.navigation.ShowSettings();
            Require(home.navigation.TryNavigateBack() && home.IsGardenVisible && home.RenderedRecipe?.Mature==true
                && home.RenderedRecipe.InstanceId==Preview().Recipe.InstanceId,"Android Back after sale and Settings must restore the demo garden");
            home.RefreshFromState();f.Draw();
            ClickHomeAction(f);ReflectionButton(f,"Cancel").onClick.Invoke();
            Require(home.RenderedRecipe?.Mature==true && !Preview().Archived,"Cancel returns to the same preview");
            f.Draw();ClickHomeAction(f);ReflectionButton(f,"Emotion.편안함").onClick.Invoke();ReflectionButton(f,"Send").onClick.Invoke();
            var photo=f.Service.Snapshot.DebugPlantAlbum.Single();
            Require(ui.CurrentScreen=="plant-album" && f.Service.Snapshot.PlantPhotos.Count==0 && f.Service.CurrentPlantInstanceId==source,"Archive kept the original participant plant");
            CheckPhotoFrame();
            f.Capture("filming-album",report,capture);
            Action("PlantAlbum.Photo."+photo.Id).onClick.Invoke();
            Require(ui.CurrentScreen=="plant-photo:"+photo.Id,"Photo detail opens");
            Action("PlantAlbum.Record."+photo.Plant.Leaves.Single().Attachment.RecordId).onClick.Invoke();
            Require(GardenMemoPopup.IsOpen && ui.transform.root.GetComponentsInChildren<Text>(false).Any(t=>t.name=="GardenMemoPopup.Note" && t.text=="촬영용 잎"),"Photo leaf opens with its saved text");
            GardenMemoPopup.TryCloseOpen();
            f.TestClock.Now=f.TestClock.Now.AddDays(1);
            Require(f.Service.RefreshCycle(null),f.Service.LastError);
            ui.ShowDailyEmotionHistory();
            var day="ActivityJournal.Day."+photo.SavedCycleId;
            Action(day).onClick.Invoke();
            f.Capture("filming-calendar",report,capture);
            Action("ActivityJournal.PlantPhoto."+photo.Id).onClick.Invoke();
            CheckPhotoFrame();
            f.Capture("filming-plant-photo",report,capture);
            Require(ui.CurrentScreen=="plant-photo:"+photo.Id,"The calendar opens the exact archived demo plant");
            Action("PlantAlbum.DetailBack").onClick.Invoke();
            Require(ui.CurrentScreen=="daily-emotion-history" && Action("ActivityJournal.PlantPhoto."+photo.Id).interactable,"Photo back restores the selected journal date");
            Action("ActivityJournal.PlantPhoto."+photo.Id).onClick.Invoke();
            home.navigation.ShowIsland();f.Draw();
            Require(home.RenderedRecipe==null && home.PlantSeedButton.isActiveAndEnabled,"Album home returns to empty demo pot");
            ClickHomeAction(f);Action("PlantDemo.Pick.species:daisy").onClick.Invoke();Action("PlantDemo.View").onClick.Invoke();
            Require(home.RenderedRecipe?.GrowthStep==0 && home.RenderedRecipe.SeedSpeciesId=="species:daisy","A new demo seed can be planted without a full reset");
            while(f.Service.CoinBalance<f.Service.EnvironmentPrice("environment:E03"))Require(f.Service.AddTestCoins(),f.Service.LastError);
            Require(f.Service.PurchaseEnvironment("synthetic-occupied-slot","environment:E03","left"),f.Service.LastError);
            home.shopButton.onClick.Invoke();Action("Shop.Product.E01").onClick.Invoke();
            Require(!ui.GetComponentsInChildren<Button>(false).Any(b=>b.name=="Shop.Sell" || b.name=="Shop.Purchase")
                && Action("Shop.ViewOwned").interactable,"Different furniture in the same slot cannot be purchased or sold as this product");
            Action("Shop.ViewOwned").onClick.Invoke();
            DebugAccess.Exit();home.navigation.ShowIsland();f.Draw();
            Require(!shortcut.gameObject.activeInHierarchy && home.RenderedRecipe?.InstanceId==source,"Normal garden restored");
            home.navigation.ShowActivities();ui.ShowPlantAlbum();
            Require(!ui.GetComponentsInChildren<Button>(false).Any(b=>b.name=="PlantAlbum.Photo."+photo.Id),"Participant album excludes demo photos");
            ui.ShowDailyEmotionHistory();
            Action(day).onClick.Invoke();
            Require(!ui.GetComponentsInChildren<Button>(false).Any(b=>b.name=="ActivityJournal.PlantPhoto."+photo.Id),"Participant calendar excludes demo photos");
        }
        static void CompletedPlantAction(Fixture f,Report report,bool capture)
        {
            string source=f.Service.CurrentPlantInstanceId;
            Require(f.Service.SetPlantCompleted(source,true),"Could not prepare completed source: "+f.Service.LastError);
            f.Home.RefreshFromState();f.Draw();
            Require(f.Home.RenderedRecipe!=null&&f.Home.RenderedRecipe.InstanceId==source
                &&f.Home.title.text==f.Service.Snapshot.PlantPhotos.Single().DisplayName
                &&string.IsNullOrEmpty(f.Home.stage.text)&&!f.Home.stage.gameObject.activeInHierarchy
                &&f.Home.progressDots.All(dot=>!dot.gameObject.activeInHierarchy),
                "The completed plant shows its saved name alone and stays visible before the explicit album action.");
            SeedActionLayoutAndHit(f,"사진첩으로 보내기");
            f.Capture("08-completed-album-action",report,capture);
            var before=f.Service.Snapshot;string unsent=StateCodec.Encode(before);
            ClickHomeAction(f);
            Require(f.Home.activity.CurrentScreen=="plant-reflection" && !ReflectionButton(f,"Send").IsInteractable()
                && StateCodec.Encode(f.Service.Snapshot)==unsent, "Opening the reflection changed the garden before confirmation.");
            ReflectionButton(f,"Cancel").onClick.Invoke();f.Draw();
            Require(f.Home.IsGardenVisible && f.Home.RenderedRecipe?.InstanceId==source && StateCodec.Encode(f.Service.Snapshot)==unsent,
                "Cancel archived or modified the plant.");
            ClickHomeAction(f);
            ReflectionButton(f,"Emotion.편안함").onClick.Invoke();
            var note = f.Home.activity.GetComponentsInChildren<InputField>(false).Single(item => item.name=="PlantReflection.Note");
            note.text="함께 자란 시간";
            var confirm = ReflectionButton(f,"Send");
            var send = confirm.onClick;
            f.Store.Fail=true;
            try { send.Invoke(); }
            finally { f.Store.Fail=false; }
            Require(f.Home.activity.CurrentScreen=="plant-reflection" && confirm.IsInteractable() && note.text=="함께 자란 시간"
                && StateCodec.Encode(f.Service.Snapshot)==unsent && StateCodec.Encode(f.Store.Load())==unsent,
                "Save failure closed the form, erased its draft, or changed the garden.");
            send.Invoke();
            Require(f.Home.activity.CurrentScreen.StartsWith("plant-album",StringComparison.Ordinal)
                &&!GardenPlantVisuals.HasCurrentPlant(f.Service.Snapshot),"The completed action did not open the album and clear the garden.");
            Require(!f.Home.PlantSeedButton.gameObject.activeInHierarchy,"The home secondary action leaked into the album.");
            var saved=f.Service.Snapshot.PlantPhotos.Single();
            Require(saved.Id==before.PlantPhotos.Single().Id && saved.Reflection?.Mood=="편안함"
                && saved.Reflection.Note=="함께 자란 시간" && saved.Reflection.FlowerHead==-1 && saved.Reflection.FlowerFloret==-1,
                "An early plant did not retain its reflection or acquired a fake flower marker.");
            string photos=PlantCodec.Encode(f.Service.Snapshot.PlantPhotos);
            string empty=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            send.Invoke();
            Require(StateCodec.Encode(f.Service.Snapshot)==empty && f.Store.Writes==writes,
                "A stale form callback saved a second reflection.");
            f.Home.navigation.ShowIsland();f.Draw();
            Require(StateCodec.Encode(f.Service.Snapshot)==empty&&f.Store.Writes==writes
                &&f.Home.RenderedRecipe==null&&f.Service.CurrentPlantInstanceId==source
                &&PlantCodec.Encode(f.Service.Snapshot.PlantPhotos)==photos&&f.Service.CoinBalance==before.Coins,
                "Returning from the album planted automatically, duplicated a photo or changed the wallet.");
            SeedActionLayoutAndHit(f,"씨앗 심기");
            f.Capture("09-empty-after-album",report,capture);
            ClickHomeAction(f);f.Draw();
            Require(f.Home.RenderedRecipe!=null&&f.Home.RenderedRecipe.GrowthStep==0&&f.Home.RenderedRecipe.InstanceId!=source
                &&PlantCodec.Encode(f.Service.Snapshot.PlantPhotos)==photos&&f.Service.CoinBalance==before.Coins,
                "Explicit planting lost the archived plant or failed to create exactly one seed.");
        }
        static void StoredGrowthAction(Fixture f,Report report,bool capture)
        {
            string source=f.Service.CurrentPlantInstanceId;
            Require(f.Service.Snapshot.StoredGrowthSteps==2,"The isolated stored-growth source was not loaded.");
            SeedActionLayoutAndHit(f,"사진첩으로 보내기");ClickHomeAction(f);
            ReflectionButton(f,"Emotion.편안함").onClick.Invoke();
            ReflectionButton(f,"Send").onClick.Invoke();
            f.Home.navigation.ShowIsland();f.Draw();
            SeedActionLayoutAndHit(f,"씨앗 심기");ClickHomeAction(f);f.Draw();
            var before=f.Service.Snapshot;string plant=f.Service.CurrentPlantInstanceId;
            Require(plant!=source&&f.Home.RenderedRecipe.GrowthStep==0&&before.StoredGrowthSteps==2,
                "Planting consumed stored growth before its explicit action.");
            SeedActionLayoutAndHit(f,"성장 반영");
            f.Capture("10-stored-growth-action",report,capture);
            ClickHomeAction(f);f.Draw();
            var after=f.Service.Snapshot;
            Require(f.Service.CurrentPlantInstanceId==plant&&after.StoredGrowthSteps==0
                &&PlantGrowthSchedule.CompletedMissions(after.PlantAppearance.Recipe)==2
                &&after.PlantCollection.Plants.Count==before.PlantCollection.Plants.Count
                &&after.Coins==before.Coins&&!f.Home.PlantSeedButton.gameObject.activeSelf,
                "Applying stored growth did not consume exactly two credits on the same seed.");
            string saved=StateCodec.Encode(after);int writes=f.Store.Writes;
            f.Home.PlantSeedButton.onClick.Invoke();f.Draw();
            Require(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,
                "A retained secondary-button callback repeated stored growth or planted another seed.");
            f.Capture("11-stored-growth-applied",report,capture);
        }
        static Button ReflectionButton(Fixture f,string suffix) => f.Home.activity.GetComponentsInChildren<Button>(false)
            .Single(item => item.name=="PlantReflection."+suffix);

        static void SeedActionLayoutAndHit(Fixture f,string caption)
        {
            f.Home.SyncSeedActions();f.Draw();var action=f.Home.PlantSeedButton;var shop=f.Home.shopButton;
            Require(action!=null&&action.IsActive()&&action.IsInteractable()
                &&action.GetComponentInChildren<TMP_Text>().text==caption,"Missing expected home action: "+caption);
            var owner=shop.transform.parent as RectTransform;var a=(RectTransform)action.transform;var s=(RectTransform)shop.transform;
            var actionBounds=RectIn(owner,a);var shopBounds=RectIn(owner,s);
            Require(Contains(owner.rect,actionBounds)&&Contains(owner.rect,shopBounds)&&!Overlap(actionBounds,shopBounds)
                &&Mathf.Abs(actionBounds.width-shopBounds.width)<.5f&&Mathf.Abs(actionBounds.height-shopBounds.height)<.5f
                &&Mathf.Abs(actionBounds.yMin-shopBounds.yMin)<.5f
                &&Mathf.Abs(actionBounds.center.x+shopBounds.center.x-2*owner.rect.center.x)<.5f
                &&shopBounds.xMin-actionBounds.xMax>=23.5f,
                "Home actions must be equal, centered and aligned, with the shop separated on the right.");
            var nav=RectIn(owner,(RectTransform)f.Home.NavigationBar.transform);
            Require(!Overlap(actionBounds,nav)&&actionBounds.yMin>=nav.yMax-.5f,
                "The secondary action overlaps the shared bottom tabs.");
            Require(a.pivot==new Vector2(.5f,.5f)&&s.pivot==new Vector2(.5f,.5f),"Paired actions must scale from their centers.");
            var walnut=Resources.Load<Texture2D>("UI/Textures/GardenShopWalnutUI");
            foreach(var button in new[]{shop,action})
            {
                var rect=(RectTransform)button.transform;
                if(button==shop)
                {
                    var face=button.transform.Find("Walnut shop face")?.GetComponent<RawImage>();
                    Require(face!=null&&face.texture==walnut&&face.raycastTarget&&button.targetGraphic==face,
                        "The right-hand shop must retain its walnut face and hit target.");
                }
                else
                {
                    var surface=button.GetComponentInChildren<GardenThemeSurface>();
                    var hit=button.GetComponent<Image>();
                    var texture=Resources.Load<Texture2D>(caption=="씨앗 심기"?"UI/Textures/LeafSet017UI":"UI/Textures/LightWoodButtonUI");
                    bool correctFace=caption=="사진첩으로 보내기"
                        ? button.transform.Find("Garden.AlbumPolaroid").gameObject.activeSelf && surface==null
                        : surface!=null&&surface.mainTexture==texture&&!surface.raycastTarget
                            && !button.transform.Find("Garden.AlbumPolaroid").gameObject.activeSelf;
                    Require(correctFace&&hit!=null&&hit.raycastTarget&&button.targetGraphic==hit,
                        "The state action must show its leaf/wood face while preserving the full rectangular hit target.");
                }
                float height=Vector2.Distance(RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(new Vector3(0,rect.rect.yMin,0))),
                    RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(new Vector3(0,rect.rect.yMax,0))));
                Require(height>=43.5f,"Paired action is shorter than a 44-pixel touch target: "+height);
                var label=button.GetComponentInChildren<TMP_Text>();SingleLineFits(label,label.text);
                foreach(var local in new[]{rect.rect.center,new Vector2(rect.rect.xMin+3,rect.rect.yMin+3),
                    new Vector2(rect.rect.xMax-3,rect.rect.yMax-3)})
                {
                    var point=RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(local));
                    var pointer=f.Pointer(1,point,new Vector2(0,1));var hits=new List<RaycastResult>();f.Raycast(pointer,hits);var hit=hits.FirstOrDefault();
                    Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==button,
                        "A paired button lost its center or corner hit: "+caption+"; "+RaycastDiagnostics(f,button,point,hits));
                    pointer.pointerPressRaycast=pointer.pointerCurrentRaycast=hit;
                    float zoom=f.Layout.Zoom;var angles=f.Layout.orbit.Angles;
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.scrollHandler);
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.beginDragHandler);
                    pointer.position+=new Vector2(35,20);pointer.delta=new Vector2(35,20);
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.dragHandler);
                    ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.endDragHandler);
                    Require(f.Layout.Zoom==zoom&&f.Layout.orbit.Angles==angles,"A home action leaked drag or zoom to the island.");
                }
            }
        }
        static void ClickHomeAction(Fixture f)
        {
            var button=f.Home.PlantSeedButton;var rect=(RectTransform)button.transform;
            var point=RectTransformUtility.WorldToScreenPoint(f.Camera,rect.TransformPoint(rect.rect.center));
            var pointer=f.Pointer(1,point);var hits=new List<RaycastResult>();f.Raycast(pointer,hits);var hit=hits.FirstOrDefault();
            Require(hit.gameObject!=null&&hit.gameObject.GetComponentInParent<Button>()==button,
                "Home secondary action is not the leading click target: "+RaycastDiagnostics(f,button,point,hits));
            pointer.pointerPressRaycast=pointer.pointerCurrentRaycast=hit;
            ExecuteEvents.ExecuteHierarchy(hit.gameObject,pointer,ExecuteEvents.pointerClickHandler);
        }
        static string RaycastDiagnostics(Fixture f,Button expected,Vector2 point,List<RaycastResult> hits)
        {
            string PathOf(Transform node)=>node==null?"<none>":string.Join("/",node.GetComponentsInParent<Transform>(true).Reverse().Select(item=>item.name));
            string CameraOf(Camera camera)=>camera==null?"<none>":camera.name+" pixelRect="+camera.pixelRect
                +" target="+(camera.targetTexture==null?"screen":camera.targetTexture.width+"x"+camera.targetTexture.height)
                +" enabled="+camera.enabled+" scene="+camera.scene.name;
            string CanvasOf(Canvas canvas)=>canvas==null?"<none>":PathOf(canvas.transform)+" mode="+canvas.renderMode
                +" enabled="+canvas.enabled+" active="+canvas.gameObject.activeInHierarchy+" order="+canvas.sortingOrder
                +" display="+canvas.targetDisplay+" camera="+CameraOf(canvas.worldCamera);
            var registered=GraphicRegistry.GetRaycastableGraphicsForCanvas(f.Home.homeCanvas);
            string graphics=string.Join(" | ",expected.GetComponentsInChildren<Graphic>(true).Select(graphic=>
                PathOf(graphic.transform)+" active="+graphic.isActiveAndEnabled+" raycast="+graphic.raycastTarget
                +" depth="+graphic.depth+" culled="+graphic.canvasRenderer.cull+" registered="+registered.Contains(graphic)
                +" ownsHomeCanvas="+(graphic.canvas==f.Home.homeCanvas)
                +" contains="+RectTransformUtility.RectangleContainsScreenPoint(graphic.rectTransform,point,f.Raycaster.eventCamera)
                +" filtersAccept="+graphic.Raycast(point,f.Raycaster.eventCamera)));
            string result=string.Join(" | ",hits.Take(12).Select(hit=>PathOf(hit.gameObject==null?null:hit.gameObject.transform)
                +" depth="+hit.depth+" distance="+hit.distance+" sorting="+hit.sortingOrder
                +" module="+(hit.module==null?"<none>":PathOf(hit.module.transform))));
            return "point="+point+" targetSize="+f.Size+" screen="+Screen.width+"x"+Screen.height
                +" hitCount="+hits.Count+" hits=["+result+"] expectedGraphics=["+graphics+"] registeredCount="+registered.Count
                +" raycaster="+PathOf(f.Raycaster.transform)+" enabled="+f.Raycaster.isActiveAndEnabled
                +" eventCamera="+CameraOf(f.Raycaster.eventCamera)+" homeCanvas="+CanvasOf(f.Home.homeCanvas);
        }

        sealed class Clock:IClock
        {
            public DateTimeOffset Now=DateTimeOffset.Parse("2026-10-29T03:00:00Z");
            public DateTimeOffset UtcNow=>Now;
            public TimeZoneInfo TimeZone=>TimeZoneInfo.Utc;
        }
        sealed class Store:IStateStore
        {
            GardenState value;
            public int Writes {get;private set;}
            public bool Fail;
            public GardenState Load()=>value==null?null:StateCodec.Clone(value);
            public void Save(GardenState state)
            {
                if(Fail)throw new IOException("Synthetic reflection save failure.");
                value=StateCodec.Clone(state);Writes++;
            }
        }
        sealed class Fixture:IDisposable
        {
            public readonly GardenHomePresenter Home;
            public readonly GardenStateService Service;
            public readonly Clock TestClock=new Clock();
            public readonly Store Store=new Store();
            public readonly GardenState State;
            public readonly GardenSkyEnvironment Sky;
            public readonly PrototypeGardenPreviewLayout Layout;
            public readonly Camera Camera;
            public readonly GraphicRaycaster Raycaster;
            public readonly Vector2Int Size;
            readonly Scene scene;
            readonly Scene originalScene;
            readonly EventSystem pointerContext;
            readonly RenderTexture target;
            readonly Texture2D texture;
            readonly AmbientMode ambientMode;
            readonly Color ambientLight,ambientSky,ambientEquator,ambientGround;
            readonly float reflection;
            readonly Material skybox;
            public Fixture(Vector2Int size,bool storedGrowth=false,bool fixedPlant=false)
            {
                Size=size;
                originalScene=SceneManager.GetActiveScene();ambientMode=RenderSettings.ambientMode;ambientLight=RenderSettings.ambientLight;
                ambientSky=RenderSettings.ambientSkyColor;ambientEquator=RenderSettings.ambientEquatorColor;ambientGround=RenderSettings.ambientGroundColor;
                reflection=RenderSettings.reflectionIntensity;skybox=RenderSettings.skybox;
                scene=EditorSceneManager.OpenPreviewScene("Assets/Scenes/MockupMain.unity");
                try
                {
                    Home=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<GardenHomePresenter>(true)).Single();
                    Require(Home.activity.Service==null,"Preview scene unexpectedly initialized a persistent app service.");
                    if(fixedPlant)
                    {
                        var seed=new GardenState{InstallationId="12345678901234567890123456789012",MigrationCompleted=true,
                            MbctProgramSelectionVersion=1,MbctProgramChosen=false,Nutrient=37};
                        GardenPlantVisuals.Sync(seed);Store.Save(seed);
                    }
                    if(storedGrowth)
                    {
                        var historical=new GardenState{MigrationCompleted=true,Nutrient=37,LegacyGrowth=.3f};
                        GardenPlantVisuals.Sync(historical);
                        for(int i=0;i<2;i++)
                        {
                            var at=DateTimeOffset.Parse("2026-10-01T10:00:00Z").AddDays(i);string cycle=at.ToString("yyyy-MM-dd");
                            historical.LastCycleId=cycle;
                            historical.DailyDecisions.Add(new DailyDecision{CycleId=cycle,AppliedUtc=at.ToString("O"),TimeZoneId="UTC",VisitorId=""});
                            historical.PracticeGrowthRecords.Add(new PracticeGrowthRecord{SessionId="synthetic-overlay-stored-"+i,
                                EligibilityKey=cycle+"|free-mission:M17",CycleId=cycle,MissionId="free-mission:M17",
                                CommittedUtc=at.ToString("O"),Outcome=PracticeGrowthOutcome.Stored});
                        }
                        historical.StoredGrowthSteps=2;Store.Save(historical);
                    }
                    Service=new GardenStateService(Store,TestClock,new DemoBalanceConfig{VisitorChancePercent=0},new LegacySnapshot{Nutrient=37,Growth=.1f});
                    Require(Service.Open(),"Synthetic memory state did not open.");
                    SetField(Home.activity,"<Service>k__BackingField",Service);SetField(Home.activity,"opened",true);SetField(Home.activity,"preview",true);SetField(Home.activity,"mode","MOCK");
                    Camera=Home.oldCamera;Camera.enabled=false;Camera.scene=scene;Camera.clearFlags=CameraClearFlags.SolidColor;Camera.backgroundColor=Color.black;
                    target=new RenderTexture(Size.x,Size.y,24);texture=new Texture2D(Size.x,Size.y,TextureFormat.RGBA32,false);
                    target.Create();Camera.targetTexture=target;Camera.aspect=(float)Size.x/Size.y;
                    var canvas=Home.GetComponent<Canvas>();canvas.renderMode=Home.homeCanvas.renderMode=RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera=Home.homeCanvas.worldCamera=Camera;canvas.planeDistance=1;Home.homeCanvas.planeDistance=.75f;
                    Home.gardenCamera.scene=scene;
                    // Preview scenes retain the serialized root Canvas's zero scale
                    // until a camera rebuild. Runtime buttons preserve their centre
                    // in world space, so create them only after that transform exists.
                    // A later Fit cannot recover coordinates lost under a zero matrix.
                    for(int pass=0;pass<3;pass++)
                    {
                        Canvas.ForceUpdateCanvases();Camera.Render();
                        foreach(var fit in Home.homeCanvas.GetComponentsInChildren<PrototypePortraitLayout>(true))fit.Apply();
                    }
                    var canvasRect=(RectTransform)Home.homeCanvas.transform;
                    Require(canvasRect.rect.width>0&&canvasRect.rect.height>0&&Mathf.Abs(canvasRect.lossyScale.x)>1e-7f
                        &&Mathf.Abs(canvasRect.lossyScale.y)>1e-7f,"Preview canvas must have a usable world transform before runtime controls are constructed.");
                    // Edit-mode preview scenes do not run the Awake-owned shop
                    // listener. Bind the real lifecycle once after the synthetic
                    // service and usable canvas transform are ready.
                    if(!Home.didAwake)typeof(GardenHomePresenter).GetMethod("Awake",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(Home,null);
                    Home.navigation.ShowIsland();State=Service.Snapshot;Home.RefreshFromState(State);
                    Layout=Home.homeCanvas.GetComponentInChildren<PrototypeGardenPreviewLayout>(true);
                    Require(Layout!=null&&Layout.orbit!=null,"Actual scene is missing its garden input surface.");
                    Sky=GardenSkyEnvironment.Ensure(Home.gardenCamera,Home.gardenVisuals.transform);
                    Raycaster=Home.homeCanvas.GetComponent<GraphicRaycaster>()??Home.homeCanvas.gameObject.AddComponent<GraphicRaycaster>();
                    var pointer=new GameObject("Isolated overlay pointer");pointer.SetActive(false);SceneManager.MoveGameObjectToScene(pointer,scene);
                    pointerContext=pointer.AddComponent<EventSystem>();pointerContext.enabled=false;
                    Draw();
                }
                catch{Dispose();throw;}
            }
            static void SetField(object owner,string name,object value)=>owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(owner,value);
            public PointerEventData Pointer(int id,Vector2 point,Vector2 scroll=default)
            {
                return new PointerEventData(pointerContext){pointerId=id,button=PointerEventData.InputButton.Left,position=point,pressPosition=point,scrollDelta=scroll,
                    pointerPressRaycast=new RaycastResult{gameObject=Layout.orbit.gameObject,module=Raycaster,screenPosition=point},
                    pointerCurrentRaycast=new RaycastResult{gameObject=Layout.orbit.gameObject,module=Raycaster,screenPosition=point}};
            }
            public void Raycast(PointerEventData pointer,List<RaycastResult> hits)
            {
                // Preview scenes can skip the normal raycaster OnEnable registration.
                // Register only this fixture's missing casters for the real EventSystem
                // query, then restore the registry exactly to its prior membership.
                var registry=RaycasterManager.GetRaycasters();
                var added=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<GraphicRaycaster>(false))
                    .Where(caster=>caster.IsActive()&&!registry.Contains(caster)).Distinct().ToArray();
                try
                {
                    foreach(var caster in added)registry.Add(caster);
                    pointerContext.RaycastAll(pointer,hits);
                    // Preserve EventSystem sorting while excluding unrelated editor scenes.
                    hits.RemoveAll(hit=>hit.gameObject==null||hit.gameObject.scene!=scene);
                }
                finally{foreach(var caster in added)registry.Remove(caster);}
            }
            public void Draw()
            {
                // Resolve safe-area and Figma frames before rebuilding child meshes,
                // matching the settling passes used by the actual-scene fixture.
                for(int pass=0;pass<3;pass++)
                {
                    Canvas.ForceUpdateCanvases();
                    foreach(var fit in Home.homeCanvas.GetComponentsInChildren<PrototypePortraitLayout>(true))fit.Apply();
                    foreach(var fit in Home.homeCanvas.GetComponentsInChildren<FigmaMissionCanvasFit>(true))fit.Fit();
                    Home.SyncSeedActions();
                    Canvas.ForceUpdateCanvases();
                    foreach(var graphic in Home.homeCanvas.GetComponentsInChildren<Graphic>(false))
                    {
                        GraphicRegistry.RegisterGraphicForCanvas(graphic.canvas,graphic);
                        graphic.SetAllDirty();graphic.Rebuild(CanvasUpdate.PreRender);graphic.Rebuild(CanvasUpdate.LatePreRender);
                    }
                    foreach(var label in Home.homeCanvas.GetComponentsInChildren<TMP_Text>(false))label.ForceMeshUpdate(false,true);
                    Canvas.ForceUpdateCanvases();
                }
                Layout.Apply();Sky.UpdateClouds(0);Home.gardenCamera.Render();Canvas.ForceUpdateCanvases();Camera.Render();
            }
            public Color32[] ReadPixels()
            {
                var previous=RenderTexture.active;
                try{RenderTexture.active=target;texture.ReadPixels(new Rect(0,0,Size.x,Size.y),0,0);texture.Apply();}
                finally{RenderTexture.active=previous;}
                return texture.GetPixels32();
            }
            public void Capture(string name,Report report,bool enabled)
            {
                if(!enabled)return;
                for(int pass=0;pass<4;pass++)Draw();
                var pixels=ReadPixels();int min=765,max=0;
                foreach(var pixel in pixels){int value=pixel.r+pixel.g+pixel.b;min=Math.Min(min,value);max=Math.Max(max,value);}
                Require(max-min>=90,"Actual garden preview is blank or a solid frame: "+name);
                string path=Path.Combine(OutputRoot,name+"-"+Size.x+"x"+Size.y+".png");File.WriteAllBytes(path,texture.EncodeToPNG());report.captures.Add(path);
            }
            public void Dispose()
            {
                if(Home!=null&&Home.homeCanvas!=null)
                    foreach(var graphic in Home.homeCanvas.GetComponentsInChildren<Graphic>(true))GraphicRegistry.UnregisterGraphicForCanvas(graphic.canvas,graphic);
                if(Camera!=null)Camera.targetTexture=null;
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
                if(texture!=null)UnityEngine.Object.DestroyImmediate(texture);
                if(scene.IsValid())EditorSceneManager.ClosePreviewScene(scene);
                Service?.Dispose();
                if(originalScene.IsValid()&&originalScene.isLoaded)SceneManager.SetActiveScene(originalScene);
                RenderSettings.ambientMode=ambientMode;RenderSettings.ambientLight=ambientLight;RenderSettings.ambientSkyColor=ambientSky;
                RenderSettings.ambientEquatorColor=ambientEquator;RenderSettings.ambientGroundColor=ambientGround;
                RenderSettings.reflectionIntensity=reflection;RenderSettings.skybox=skybox;
            }
        }
    }
}
