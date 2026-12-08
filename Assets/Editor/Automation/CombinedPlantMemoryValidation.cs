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
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    // Run only in a separately copied, synthetic batch project. This fixture never
    // creates a file-backed state store, reads preferences, or sends physical input.
    public static class CombinedPlantMemoryValidation
    {
        [Serializable] sealed class Check { public string name, status, detail; }
        [Serializable] sealed class CompositionSample
        {
            public string name;
            public int width,height,growthStep,maxGrowthSteps,plantPixels,islandVertices;
            public Vector4 visibleBounds,plantBounds,islandBounds;
        }
        [Serializable] sealed class Report
        {
            public string utc, unityVersion, scope;
            public int passed, failed, assertions, clicks, raycasts;
            public List<Check> checks = new List<Check>();
            public List<string> captures = new List<string>(), errors = new List<string>();
            public List<CompositionSample> compositions = new List<CompositionSample>();
        }
        static Report report;
        static string output;
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        public static void RunBatch()
        {
            var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "-combinedMemoryReport");
            if (!Application.isBatchMode || Application.companyName != "CapstoneSyntheticValidation"
                || !Application.productName.StartsWith("CombinedMemory-", StringComparison.Ordinal) || at < 0 || at + 1 >= args.Length)
                throw new InvalidOperationException("Use a copied CombinedMemory-* synthetic batch project and -combinedMemoryReport path.");
            string path = Path.GetFullPath(args[at + 1]); output = Path.GetDirectoryName(path); Directory.CreateDirectory(output);
            report = new Report { utc = DateTimeOffset.UtcNow.ToString("O"), unityVersion = Application.unityVersion,
                scope = "Copied MockupMain; synthetic in-memory saves; real RT rendering and EventSystem handlers; no original Editor, user save, device or OS input" };
            Application.logMessageReceived += Observe; GardenVisualClock.SetOverrideMinutes(720);
            try
            {
                Run("Presentation-only island geometry, source preservation and lamp lifecycle", SolidIslandValidation.ValidatePresentationOnly);
                foreach(var size in new[]{new Vector2Int(360,640),new Vector2Int(390,844)})
                    foreach(bool mature in new[]{false,true})
                        foreach(int minute in new[]{720,1260})
                            Run("Garden composition "+(mature?"mature":"seed")+" "+(minute==720?"day":"night")+" "+size,
                                ()=>HomeComposition(size.x,size.y,mature,minute));
                if(!args.Contains("-gardenCompositionOnly"))
                {
                Run("Restored home layout and preserved individual growth 360x640",()=>HomeStatusFlow(360,640));
                Run("Restored home layout and preserved individual growth 390x844",()=>HomeStatusFlow(390,844));
                Run("Locked plant names stay hidden in the garden, album and memories until completion", PlantNameSurpriseFlow);
                Run("Existing album route, latest-first record list and transactional actions 360x640",()=>HomeRecordsFlow(360,640));
                Run("Existing album route, latest-first record list and transactional actions 390x844",()=>HomeRecordsFlow(390,844));
                Run("Precise, nearby, blocked and ambiguous memory picking",MemoryPickingContract);
                Run("Scaled text layout, atlas callbacks and input metrics", ScreenDensityTextValidation.Run);
                Run("Garden/album leaf input and atomic record lifecycle 360x640", () => MobileFlow(360, 640));
                Run("Garden/album leaf input and atomic record lifecycle 390x844", () => MobileFlow(390, 844));
                foreach(var size in new[]{new Vector2Int(320,568),new Vector2Int(390,844)})
                    Run("Distinct natural leaf bindings and bounded glow "+size,()=>NaturalMemoryBindingFlow(size.x,size.y));
                foreach(var size in new[]{new Vector2Int(320,568),new Vector2Int(390,844)})
                    foreach(int mode in new[]{0,1,2,3})
                    {
                        var portrait=size;int playbackMode=mode;
                        Run("Saved emotion memory reveal "+new[]{"complete","interrupt-fall","interrupt-glow","reduced-motion"}[mode]+" "+size,
                            ()=>MemoryRevealFlow(portrait.x,portrait.y,playbackMode));
                    }
                foreach(var size in new[]{new Vector2Int(320,568),new Vector2Int(390,844),new Vector2Int(1200,2000)})
                    Run("Album fixed context, bounded paging and independent detail regions "+size,()=>AlbumCollectionFlow(size.x,size.y));
                foreach (var size in new[] { new Vector2Int(320, 568), new Vector2Int(390, 844) })
                    Run("Representative mood and note are readable in the album list " + size, () => PlantReflectionFlow(size.x, size.y));
                Run("Album view pose and record position survive editing, failure and deletion",AlbumMemoryReturnFlow);
                Run("21-stage v6 species bounds, 60 records on natural leaves, deterministic nature and low angles", StressRender);
                }
                Run("All shared studio resources released", () => {
                    Assert(!GardenMemoPopup.IsOpen, "Popup owner survived fixture disposal.");
                    Assert(GardenPlantPhotoView.ActiveViewCount == 0 && GardenPlantPhotoView.SharedCameraCount == 0
                        && GardenPlantPhotoView.OwnedTextureCount == 0 && GardenPlantPhotoView.OwnedEnvironmentMeshCount == 0,
                        "Photo textures, camera or nature meshes survived their last view.");
                });
            }
            finally
            {
                GardenMemoPopup.TryCloseOpen(); GardenVisualClock.UseSystemTime();
                Application.logMessageReceived -= Observe;
                File.WriteAllText(path, JsonUtility.ToJson(report, true));
            }
            EditorApplication.Exit(report.failed == 0 && report.errors.Count == 0 ? 0 : 1);
        }
        static void Observe(string text, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) report.errors.Add(type + ": " + text + "\n" + stack); }
        static void Assert(bool value, string message) { report.assertions++; if (!value) throw new InvalidOperationException(message); }
        static void Run(string name, Action action)
        {
            try { action(); report.passed++; report.checks.Add(new Check { name = name, status = "pass" }); }
            catch (Exception error) { report.failed++; report.checks.Add(new Check { name = name, status = "fail", detail = error.ToString() }); GardenMemoPopup.TryCloseOpen(); }
        }
        static T Find<T>(string name) where T : Component => Resources.FindObjectsOfTypeAll<T>()
            .FirstOrDefault(item => item != null && item.name == name && item.gameObject.activeInHierarchy);
        static string Screen(WeekOneQuestDemo ui) => (string)typeof(WeekOneQuestDemo).GetField("screen", Private).GetValue(ui);
        static void Complete(GardenStateService service, string id, string mission)
        {
            Assert(service.RefreshCycle(null) && service.BeginSession(id, mission, mission.StartsWith("course:") ? 1 : 0), service.LastError);
            Assert(service.StartSession(id) && service.CompleteSession(id, null, null), service.LastError);
        }
        sealed class Clock : IClock
        {
            public DateTimeOffset Now = DateTimeOffset.Parse("2026-11-09T10:00:00Z");
            public DateTimeOffset UtcNow => Now;
            public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
        }
        sealed class Store : IStateStore
        {
            string value; public bool Fail; public int Writes;
            public GardenState Load() => value == null ? null : StateCodec.Decode(value);
            public void Save(GardenState state)
            { if (Fail) throw new IOException("Synthetic write failure"); value = StateCodec.Encode(state); Writes++; }
        }

        static bool Contains(Rect outer,Rect inner,float tolerance=.75f) => inner.xMin>=outer.xMin-tolerance
            &&inner.xMax<=outer.xMax+tolerance&&inner.yMin>=outer.yMin-tolerance&&inner.yMax<=outer.yMax+tolerance;
        static bool Overlap(Rect a,Rect b) => Mathf.Min(a.xMax,b.xMax)>Mathf.Max(a.xMin,b.xMin)+.5f
            &&Mathf.Min(a.yMax,b.yMax)>Mathf.Max(a.yMin,b.yMin)+.5f;
        static Vector4 Coordinates(Rect rect)=>new Vector4(rect.xMin,rect.yMin,rect.xMax,rect.yMax);
        static void HomeComposition(int width,int height,bool mature,int minute)
        {
            GardenVisualClock.SetOverrideMinutes(minute);
            using(var f=new Fixture(width,height,mature?2:1))
            {
                string name="garden-composition-"+(mature?"mature":"seed")+"-"+(minute==720?"day":"night");
                f.Render();f.Capture(name); // Preserve visual evidence even if a subsequent geometry assertion fails.
                var home=f.Home;var state=f.Service.Snapshot;var active=WeeklyPlants.Active(state);
                string saved=StateCodec.Encode(state);int writes=f.Store.Writes;
                Assert(home.IsGardenVisible&&home.IsOverview&&Mathf.Approximately(home.Zoom,.85f),"Default garden composition keeps the overview and existing zoom rule.");
                Assert(home.RenderedRecipe.InstanceId==active.Id&&home.RenderedRecipe.GrowthStep==(mature?active.Recipe.MaxGrowthSteps:0),
                    "Composition renders the actual seed or fully grown individual's stored recipe.");
                var image=f.Preview.GetComponent<RawImage>();var camera=home.gardenCamera;var target=camera.targetTexture;
                Assert(target!=null&&target.IsCreated()&&image.texture==target,"Home uses its existing garden camera through the live RawImage target.");
                int cameras=Resources.FindObjectsOfTypeAll<Camera>().Length;
                var screen=new Rect(0,0,width,height);var display=f.Bounds((RectTransform)image.transform);
                var upper=f.Bounds(f.Preview.upperBoundary);var lower=f.Bounds(f.Preview.lowerBoundary);
                var visible=Rect.MinMaxRect(display.xMin,lower.yMax,display.xMax,upper.yMin);
                Assert(visible.height>0&&Contains(screen,visible),"Composition area stays between the actual information and footer bounds.");
                var plantPoints=home.ProceduralPlant.Geometry.Vertices.Select(vertex=>home.ProceduralPlant.transform.TransformPoint(
                    new Vector3((float)vertex.X,(float)vertex.Y,(float)vertex.Z))).ToArray();
                var plant=f.ProjectBounds(image,camera,plantPoints);
                var islandPoints=new List<Vector3>();
                foreach(var filter in home.gardenRoot.GetComponentsInChildren<MeshFilter>(false))
                {
                    if(filter.sharedMesh==null||filter.transform.IsChildOf(home.ProceduralPlant.transform))continue;
                    if(f.Preview.excludedBoundsRoot!=null&&filter.transform.IsChildOf(f.Preview.excludedBoundsRoot))continue;
                    var renderer=filter.GetComponent<Renderer>();if(renderer==null||!renderer.enabled)continue;
                    islandPoints.AddRange(filter.sharedMesh.vertices.Select(filter.transform.TransformPoint));
                }
                Assert(islandPoints.Count>0,"The visible island contains actual scene mesh geometry.");
                var island=f.ProjectBounds(image,camera,islandPoints);
                var sample=new CompositionSample{name=name,width=width,height=height,growthStep=active.Recipe.GrowthStep,
                    maxGrowthSteps=active.Recipe.MaxGrowthSteps,visibleBounds=Coordinates(visible),plantBounds=Coordinates(plant),
                    islandBounds=Coordinates(island),islandVertices=islandPoints.Count};report.compositions.Add(sample);
                Assert(Contains(visible,plant),"Plant geometry stays inside the visible composition area: "+plant+" / "+visible);
                Assert(Contains(visible,island),"The island, pot and visible decorations fit above the footer: "+island+" / "+visible);
                var labels=mature?new[]{home.title,home.date,home.guide}:new[]{home.title,home.date,home.guide,home.stage};
                var nav=f.Bounds((RectTransform)home.NavigationBar.transform);var footer=f.Bounds(f.Preview.lowerBoundary);
                Assert(Contains(screen,nav)&&Contains(screen,footer)&&!Overlap(nav,footer),"Information footer and bottom tabs fit and do not overlap.");
                for(int i=0;i<labels.Length;i++)
                {
                    var label=labels[i];Assert(label!=null&&label.gameObject.activeInHierarchy&&!string.IsNullOrWhiteSpace(label.text),"Each home information label is visible.");
                    label.ForceMeshUpdate(false,true);var bounds=f.Bounds(label.rectTransform);
                    Assert(Contains(screen,bounds)&&!label.isTextOverflowing,"Home information is complete and inside the screen: "+label.name);
                    Assert(!Overlap(bounds,plant)&&!Overlap(bounds,nav),"Information avoids plant geometry and bottom tabs: "+label.name);
                    for(int j=0;j<i;j++)Assert(!Overlap(bounds,f.Bounds(labels[j].rectTransform)),"Information labels do not cover each other.");
                }
                var shop=f.Bounds((RectTransform)home.shopButton.transform);
                Assert(Contains(footer,shop)&&!Overlap(shop,f.Bounds(home.title.rectTransform)),"The separate bottom garden action stays below the upper plant title.");
                AssertHomeInformation(f);
                var buttons=new[]{home.TemporarySettingsButton,home.shopButton,home.NavigationBar.HomeButton,home.NavigationBar.MissionButton,home.NavigationBar.CourseButton};
                foreach(var button in buttons)
                {
                    Assert(button!=null&&button.IsActive()&&button.IsInteractable(),"Home action is enabled.");
                    var bounds=f.Bounds((RectTransform)button.transform);Assert(Contains(screen,bounds),"Home action is wholly visible: "+button.name);
                    f.AssertButtonHit(button);
                    foreach(var label in labels)Assert(!Overlap(bounds,f.Bounds(label.rectTransform)),"Button does not cover home information: "+button.name+" / "+label.name);
                }
                sample.plantPixels=f.VisiblePlantPixels();
                Assert(sample.plantPixels>=4,"The actual plant contributes visible GPU pixels in "+(minute==720?"daylight":"night lighting")+"; changed="+sample.plantPixels);
                if(minute==720)
                {
                    f.ClickButton(home.TemporarySettingsButton);Assert(home.navigation.settingsPanel.activeInHierarchy,"Settings button reaches the actual settings panel.");
                    f.ClickButton(home.NavigationBar.HomeButton);f.Render();f.ClickButton(home.shopButton);
                    Assert(Screen(f.Ui)=="shop","Footer garden action reaches the real garden shop.");
                    f.Click("Shop.Back");
                    f.ClickButton(home.NavigationBar.HomeButton);f.Render();
                    Assert(home.IsGardenVisible,"The bottom home tab returns from garden actions.");
                }
                Assert(camera==home.gardenCamera&&target==camera.targetTexture&&Resources.FindObjectsOfTypeAll<Camera>().Length==cameras,
                    "Composition, theme and home actions retain one existing garden camera and its render target.");
                Assert(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,"Framing, time-of-day, information and navigation do not alter saved plants or rewards.");
            }
        }

        static void AssertHomeInformation(Fixture f)
        {
            var home=f.Home;var plant=WeeklyPlants.Active(f.Service.Snapshot);
            string progress = PlantGrowthSchedule.CompletedMissions(plant.Recipe) + " / " + PlantGrowthSchedule.MissionTarget(plant.Recipe) + "단계";
            Assert(home.title.text == GardenHomePresenter.VisiblePlantName(plant.Recipe, plant.Completed, plant.LegacyGrowth)
                && (plant.Completed ? string.IsNullOrEmpty(home.stage.text) && !home.stage.gameObject.activeInHierarchy
                    : home.stage.text == progress && home.stage.gameObject.activeInHierarchy),
                "The upper panel shows the growth title and logical progress until completion, then shows the revealed name alone.");
            Assert(Find<Text>("GardenHome.PlantStatusDetail")==null&&Find<Button>("GardenHome.MemoryRecords")==null&&Find<Button>("GardenHome.Album")==null,
                "Home-only status detail and added record/album actions have been removed.");
            var panel=home.OverlayTopBoundary;var shopRect=(RectTransform)home.shopButton.transform;
            Assert(panel!=null&&panel==f.Preview.upperBoundary&&f.Preview.lowerBoundary==shopRect,
                "Garden framing reserves the upper plant information and separate bottom shop.");
            Assert(panel.parent.name=="GardenAndGrowth"&&panel.anchorMin==new Vector2(0,1)&&panel.anchorMax==new Vector2(0,1)
                &&Vector2.Distance(panel.anchoredPosition,new Vector2(24,-60))<.5f
                &&Vector2.Distance(panel.rect.size,new Vector2(672,244))<.5f,"The enlarged plant information occupies its upper panel.");
            var backdrop=panel.GetComponent<Image>();var decoration=panel.Find("Garden theme surface");
            Assert(backdrop!=null&&backdrop.color.a<.01f&&(decoration==null||!decoration.gameObject.activeInHierarchy),
                "The plant information panel keeps its transparent fill.");
            var frame=panel.Find("Garden outline frame")?.GetComponent<MaskableGraphic>();
            Assert(frame!=null&&frame.isActiveAndEnabled&&!frame.raycastTarget,"The upper panel has a visible decorative border.");
            Assert(home.title.transform.parent==panel&&home.stage.transform.parent==panel&&home.shopButton.transform.parent==panel.parent,
                "Plant name and growth share the top panel while the shop remains a separate bottom action.");
            var surface=f.Bounds(panel);var name=f.Bounds(home.title.rectTransform);
            var stage=f.Bounds(home.stage.rectTransform);var shop=f.Bounds(shopRect);
            Assert(Contains(surface,name)&&!Overlap(surface,shop)
                &&(plant.Completed||Contains(surface,stage)&&!Overlap(name,stage)),
                "The visible plant information fits above the independent shop.");
            var navigation=f.Bounds((RectTransform)home.NavigationBar.transform);
            bool paired=home.PlantSeedButton!=null&&home.PlantSeedButton.gameObject.activeInHierarchy;
            if(paired)
            {
                var seed=f.Bounds((RectTransform)home.PlantSeedButton.transform);
                Assert(!Overlap(shop,seed)&&Mathf.Abs((shop.center.x+seed.center.x)*.5f-surface.center.x)<.75f,
                    "Completed or empty garden actions form one balanced nonoverlapping pair.");
                f.AssertButtonHit(home.PlantSeedButton);
            }
            else Assert(Mathf.Abs(shop.center.x-surface.center.x)<.75f,"The unpaired bottom shop remains centered.");
            Assert(shop.yMin>=navigation.yMax-.75f&&shop.yMax<surface.yMin,"Garden actions stay above the unchanged shared tabs.");
            Assert(home.progressDots!=null&&home.progressDots.Length==4,"Four original growth icons remain available.");
            var occupied=new List<Rect>{name};
            if(!plant.Completed)occupied.Add(stage);
            foreach(var dot in home.progressDots)
            {
                Assert(dot!=null&&dot.gameObject.activeInHierarchy==!plant.Completed&&dot.transform.parent==panel
                    &&dot.GetComponentInChildren<PrototypeUiIcon>(true)!=null,"Stage icons are mounted in the top panel and hidden at completion.");
                if(plant.Completed)continue;
                var bounds=f.Bounds((RectTransform)dot.transform);
                Assert(Contains(surface,bounds)&&occupied.All(other=>!Overlap(bounds,other)),"Original icons occupy their own row without covering the plant name or caption.");occupied.Add(bounds);
            }
            Assert(home.shopButton.IsInteractable(),"Original garden action remains enabled.");f.AssertButtonHit(home.shopButton);
            var toggle=panel.GetComponent<Button>();Assert(toggle!=null,"The information panel owns the memory toggle.");
            string before=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
            if(toggle.IsInteractable())
            {
                f.ClickButton(toggle);
                Assert(Find<TMP_Text>("Garden.MemoryNote")!=null&&home.IsGardenVisible,"The information panel opens callouts in the garden.");
                f.ClickButton(toggle);
                Assert(Find<TMP_Text>("Garden.MemoryNote")==null,"Pressing the information panel again hides callouts.");
            }
            else Assert(Find<TMP_Text>("Garden.MemoryNote")==null,"A plant without a record does not open a blank callout.");
            Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"The garden memory toggle never changes saved plants or rewards.");
        }
        static void OpenAlbumFromHome(Fixture f)
        {
            f.ClickButton(f.Home.NavigationBar.CourseButton);Assert(Screen(f.Ui)=="course","Home record tab opens the existing records screen.");
            f.Click("PlantAlbum.Open");Assert(Screen(f.Ui)=="plant-album","Records screen opens the existing plant album.");
        }
        static GardenState LegacyHomeState(float growth)
        {
            var state=new GardenState{MigrationCompleted=true,InstallationId="synthetic-home-legacy-owner",Nutrient=137,LegacyGrowth=growth};
            var recipe=PlantGenerator.Create(state.InstallationId,"synthetic-home-legacy");
            recipe.Counts=new[]{4,0,0,0,0,2}; // Historical adapter's explicit baseline, before any practice credit.
            state.PlantAppearance=new GardenPlantAppearance{Recipe=recipe};
            GardenPlantVisuals.Sync(state);StateCodec.Validate(state);return state;
        }
        static void HomeStatusFlow(int width,int height)
        {
            foreach(float growth in new[]{.2f,.3f})
                using(var f=new Fixture(width,height,1,LegacyHomeState(growth)))
                {
                    var active=WeeklyPlants.Active(f.Service.Snapshot);
                    Assert(active.Recipe.MaxGrowthSteps==12&&active.Recipe.GrowthStep==(growth<.3f?4:12),"Real schema-1 migration retains the original twelve-stage recipe.");
                    Assert(active.Completed==(growth>=.3f)&&f.Service.Snapshot.PlantPhotos.Any(photo=>photo.Id==active.PhotoId&&photo.SourcePlantInstanceId==active.Id)==(growth>=.3f),
                        "Restoring home presentation preserves actual completion and automatic collection.");
                    AssertHomeInformation(f);f.Capture("home-status-legacy-"+active.Recipe.GrowthStep);
                    string before=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
                    OpenAlbumFromHome(f);
                    if(active.Completed){f.Click("PlantAlbum.Photo."+active.PhotoId);Assert(Screen(f.Ui)=="plant-photo:"+active.PhotoId,"Existing album tile opens the correct collected individual.");f.Ui.ShowPlantAlbum();f.Render();}
                    f.Click("PlantAlbum.CurrentMemories");
                    Assert(Screen(f.Ui)=="plant-memories:"+active.Id&&Find<Text>("PlantMemory.Empty")!=null,"Record-free migrated plant opens useful empty list guidance.");
                    Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Opening migration records and album never adds photos or rewards.");
                }
            using(var f=new Fixture(width,height))
            {
                var state=f.Service.Snapshot;var plant=WeeklyPlants.Active(state);
                Assert(plant.Completed&&PlantGrowthSchedule.CompletedMissions(plant.Recipe)==2&&plant.Recipe.MaxGrowthSteps==21
                    &&state.PlantPhotos.Any(photo=>photo.Id==plant.PhotoId&&photo.SourcePlantInstanceId==plant.Id),"Restored home preserves explicit low-step completion without changing the recipe to maximum growth.");
                AssertHomeInformation(f);f.Capture("home-status-early-completed");
                string before=StateCodec.Encode(state);int writes=f.Store.Writes;
                for(int repeat=0;repeat<2;repeat++)
                {
                    OpenAlbumFromHome(f);f.Click("PlantAlbum.Photo."+plant.PhotoId);Assert(Screen(f.Ui)=="plant-photo:"+plant.PhotoId,"Existing album route opens the completed individual's correct photo.");
                    f.Home.navigation.ShowIsland();f.Render();
                }
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Repeated completed-plant viewing is entirely read-only.");
            }
        }
        static void PlantNameSurpriseFlow()
        {
            using(var f=new Fixture(390,844,1))
            {
                for(int step=0;step<4;step++)
                {
                    f.Clock.Now=f.Clock.Now.AddDays(1);
                    Complete(f.Service,"surprise-growth-"+step,"free-mission:M17");
                }
                var before=f.Service.Snapshot;var plant=WeeklyPlants.Active(before);
                Assert(!plant.Completed&&!string.IsNullOrEmpty(plant.Recipe.SpeciesId),"The surprise fixture has already locked its species but is still growing.");
                string name=PlantCatalog.Get(plant.Recipe.SpeciesId).Name;
                string stage=GardenHomePresenter.GrowthStageName(plant.Recipe);
                string saved=StateCodec.Encode(before);int writes=f.Store.Writes;
                f.Home.RefreshFromState();f.Render();
                Assert(f.Home.title.text==stage&&f.Home.title.text!=name,"The garden title shows the growth stage without exposing the locked species.");
                OpenAlbumFromHome(f);
                Assert(Find<Text>("PlantAlbum.CurrentName").text==stage&&Find<Text>("PlantAlbum.CurrentName").text!=name,
                    "The current plant card in the album keeps the species name hidden.");
                f.Click("PlantAlbum.CurrentMemories");
                Assert(f.Ui.GetComponentsInChildren<Text>(false).Any(label=>label.text==stage+" · 0개")
                    &&!f.Ui.GetComponentsInChildren<Text>(false).Any(label=>label.text.Contains(name)),
                    "The memory-leaf header also keeps the species name hidden.");
                Assert(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,
                    "Viewing the unfinished plant never changes its saved growth or species.");

                Assert(f.Service.SetPlantCompleted(plant.Id,true),f.Service.LastError);
                f.Home.navigation.ShowIsland();f.Render();
                Assert(f.Home.title.text==name,"Completion reveals the same plant's locked species in the garden.");
                OpenAlbumFromHome(f);
                Assert(Find<Text>("PlantAlbum.CurrentName").text==name,"The album's current card may show the completed plant's species name.");
                f.Click("PlantAlbum.CurrentMemories");
                Assert(f.Ui.GetComponentsInChildren<Text>(false).Any(label=>label.text==name+" · 0개"),
                    "The completed plant's memory-leaf header now shows its species name.");
            }
        }
        static void HomeRecordsFlow(int width,int height)
        {
            using(var f=new Fixture(width,height))
            {
                var initial=WeeklyPlants.Active(f.Service.Snapshot);string plantId=initial.Id,photoId=initial.PhotoId;
                string dailyOrgan=initial.Memories.Single().OrganId;
                for(int i=0;i<45;i++)
                {
                    f.Clock.Now=f.Clock.Now.AddHours(6);
                    Assert(f.Service.SaveExperience("synthetic-list-"+i,"즐거움","합성 경험 "+i,"차분한 느낌","편안함","합성 생각"),f.Service.LastError);
                }
                Assert(f.Service.RefreshCycle(null),f.Service.LastError);f.Home.RefreshFromState();f.Render();
                var state=f.Service.Snapshot;var memories=WeeklyPlants.Active(state).Memories.OrderByDescending(item=>item.CreatedUtc,StringComparer.Ordinal).ToArray();
                string before=StateCodec.Encode(state);int writes=f.Store.Writes;
                Assert(memories.Length==46&&memories.All(memory=>PlantAlbumHistory.MemoryRecord(state,plantId,memory.OrganId)!=null),"All forty-six linked records remain available beyond the first rendered leaf page.");
                Assert(f.Home.ProceduralPlant.Geometry.Organs.Any(organ=>organ.MemoryIds.Contains(memories[0].OrganId)&&organ.Selectable),"The latest memory is included in its existing natural leaf's group.");
                f.Home.RefreshFromState();f.Render();
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes
                    &&f.Home.ProceduralPlant.Geometry.Organs.Any(organ=>organ.MemoryIds.Contains(memories[0].OrganId)&&organ.Selectable),"Unchanged reentry retains every grouped record without writing or paying rewards.");
                OpenAlbumFromHome(f);f.Click("PlantAlbum.CurrentMemories");Assert(Screen(f.Ui)=="plant-memories:"+plantId,"Existing album entry reaches that individual's complete record list.");
                var rows=f.Ui.GetComponentsInChildren<Button>(false).Where(button=>button.name.StartsWith("PlantMemory.Record.",StringComparison.Ordinal)).OrderBy(button=>button.transform.GetSiblingIndex()).ToArray();
                Assert(rows.Length==46&&rows[0].name=="PlantMemory.Record."+memories[0].OrganId,"All linked records appear, with the latest first.");
                Assert(Find<Button>("PlantMemory.Previous")==null&&Find<Button>("PlantMemory.Next")==null,"Record list does not hide later dates behind the 3D leaf-page limit.");
                f.Capture("home-records-many-latest");var scroll=Find<ScrollRect>("PlantMemory.Scroll");
                Assert(scroll!=null&&scroll.vertical&&scroll.content.rect.height>scroll.viewport.rect.height,"Many records have a working independent vertical list.");
                scroll.verticalNormalizedPosition=0;f.Layout();f.Capture("home-records-many-last");
                f.Click("PlantMemory.Record."+dailyOrgan);
                Assert(GardenMemoPopup.IsOpen&&Find<Text>("GardenMemoPopup.Note").text=="합성 기억","Dated record button opens its own saved text.");
                f.Capture("home-records-selected-popup");f.Click("GardenMemoPopup.Edit");
                Find<InputField>("PlantMemory.EditField.0").text="고마움";Find<InputField>("PlantMemory.EditField.1").text="목록에서 수정한 합성 기억";
                f.Store.Fail=true;f.Click("PlantMemory.Save");f.Store.Fail=false;
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes&&Find<InputField>("PlantMemory.EditField.1").text=="목록에서 수정한 합성 기억","List edit failure preserves both durable data and unsaved input.");
                f.Click("PlantMemory.Save");Assert(Screen(f.Ui)=="plant-memories:"+plantId,"Edit retry returns to the originating list.");
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot,plantId,dailyOrgan).Note=="목록에서 수정한 합성 기억","Retried list edit updates the selected record only.");
                scroll=Find<ScrollRect>("PlantMemory.Scroll");Assert(scroll.verticalNormalizedPosition<.15f,"Edit return restores the scrolled part of the list.");
                before=StateCodec.Encode(f.Service.Snapshot);writes=f.Store.Writes;
                f.Click("PlantMemory.Record."+dailyOrgan);f.Click("GardenMemoPopup.Delete");
                f.Store.Fail=true;f.Click("PlantMemory.DeleteConfirm");f.Store.Fail=false;
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Delete failure preserves the linked record and reward state.");
                f.Click("PlantMemory.DeleteConfirm");f.Render();
                Assert(Screen(f.Ui)=="plant-memories:"+plantId&&Find<Button>("PlantMemory.Record."+dailyOrgan)==null,"Successful deletion returns to the same list without the deleted row.");
                Assert(!f.Ui.OpenPlantMemo(plantId,dailyOrgan,photoId,f.Ui.transform),"Deleted record cannot be reopened by a retained organ identity.");
                Assert(f.Service.Snapshot.Coins==state.Coins&&f.Service.Snapshot.PlantPhotos.Count==state.PlantPhotos.Count
                    &&PlantCodec.Encode(WeeklyPlants.Active(f.Service.Snapshot).Recipe)==PlantCodec.Encode(initial.Recipe),"List edits and deletion do not award coins, grow the plant or create photos.");
                f.Click("PlantMemory.ViewPlant");f.Render();Assert(f.Home.IsGardenVisible,"Record-list return reaches the actual garden.");
                Assert(!f.Home.ProceduralPlant.Geometry.Organs.Any(organ=>organ.OrganId==dailyOrgan&&organ.Selectable),"Deleted memory is not selectable in the restored garden.");
                f.Capture("home-records-deleted-return");
            }
        }

        static void MemoryPickingContract()
        {
            var root=new GameObject("Synthetic nearby-memory geometry");
            var plantNode=new GameObject("Synthetic linked plant");plantNode.transform.SetParent(root.transform,false);
            var view=plantNode.AddComponent<ProceduralPlantView>();Material opaque=null;
            bool RayAt(Vector2 point,out Ray ray){ray=new Ray(new Vector3(point.x,point.y,-10),Vector3.forward);return true;}
            bool Project(Vector3 point,out Vector2 screen){screen=new Vector2(point.x,point.y);return true;}
            PlantMeshData Data(bool second=false,bool stem=false)
            {
                var data=new PlantMeshData();
                void Quad(float left,float right,float bottom,float top,float z,string id)
                {
                    int start=data.TriangleCount;var color=new PlantColor(.2,.7,.3);
                    data.Triangle(new PlantVector(left,bottom,z),new PlantVector(right,bottom,z),new PlantVector(right,top,z),color);
                    data.Triangle(new PlantVector(left,bottom,z),new PlantVector(right,top,z),new PlantVector(left,top,z),color);
                    if(id!=null)data.Organs.Add(new PlantOrganGeometry{OrganId=id,FirstTriangle=start,TriangleCount=2,Selectable=true,Center=new PlantVector((left+right)/2,(bottom+top)/2,z)});
                }
                Quad(0,10,0,10,0,"leaf-a");if(second)Quad(20,30,0,10,0,"leaf-b");if(stem)Quad(17,19,4,6,-1,null);return data;
            }
            GardenMemoryPicker.Snapshot Capture(PlantMeshData data)
            {typeof(ProceduralPlantView).GetProperty("Geometry").SetValue(view,data);return GardenMemoryPicker.Capture(view,root.transform);}
            try
            {
                var one=Capture(Data());RayAt(new Vector2(5,5),out var exact);
                Assert(one.TryPick(exact,out var id,out _)&&id=="leaf-a","Controlled linked triangle accepts its exact ray.");
                Assert(one.TryPickNearby(new Vector2(5,5),RayAt,Project,16,out id,out _)&&id=="leaf-a","Exact memory wins before nearby resolution.");
                Assert(one.TryPickNearby(new Vector2(18,5),RayAt,Project,16,out id,out _)&&id=="leaf-a","Eight-pixel miss resolves the sole visible linked leaf.");
                Assert(!one.TryPickNearby(new Vector2(27,5),RayAt,Project,16,out _,out _),"Seventeen-pixel miss remains outside the sixteen-pixel allowance.");
                var blocker=GameObject.CreatePrimitive(PrimitiveType.Cube);blocker.name="Synthetic opaque pot blocker";blocker.transform.SetParent(root.transform,false);
                blocker.transform.localPosition=new Vector3(5,5,-1);blocker.transform.localScale=new Vector3(12,12,.5f);
                opaque=new Material(Shader.Find("Universal Render Pipeline/Lit")){renderQueue=2000};blocker.GetComponent<Renderer>().sharedMaterial=opaque;
                var blocked=Capture(Data());
                Assert(!blocked.TryPickNearby(new Vector2(5,5),RayAt,Project,16,out _,out _)
                    &&!blocked.TryPickNearby(new Vector2(18,5),RayAt,Project,16,out _,out _),"Exact and nearby picking cannot open an opaque-occluded memory.");
                UnityEngine.Object.DestroyImmediate(blocker);
                var stem=Capture(Data(stem:true));
                Assert(!stem.TryPickNearby(new Vector2(18,5),RayAt,Project,16,out _,out _),"A direct hit on non-memory plant geometry is not redirected to a nearby leaf.");
                var two=Capture(Data(second:true));
                Assert(!two.TryPickNearby(new Vector2(15,5),RayAt,Project,16,out _,out _),"Equidistant linked leaves are ambiguous and do not open either record.");
                Assert(two.TryPickNearby(new Vector2(17,5),RayAt,Project,16,out id,out _)&&id=="leaf-b","A clearly nearer linked leaf resolves to its own identity.");
                Assert(two.TryPickNearby(new Vector2(5,5),RayAt,Project,16,out id,out _)&&id=="leaf-a","An exact hit is preserved even when a second candidate is within tolerance.");
                var removed=Data(second:true);removed.Organs[1].Selectable=false;var deleted=Capture(removed);
                Assert(!deleted.TryPickNearby(new Vector2(25,5),RayAt,Project,16,out _,out _),"A retained but unlinked leaf cannot be selected.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);if(opaque!=null)UnityEngine.Object.DestroyImmediate(opaque);}
        }

        static void MobileFlow(int width, int height)
        {
            using (var f = new Fixture(width, height))
            {
                GardenVisualClock.SetOverrideMinutes(720);f.Render();
                var state = f.Service.Snapshot; var original = WeeklyPlants.Active(state); string plantId = original.Id;
                var memory = original.Memories.Single(); string organId = memory.OrganId, memoId = memory.RecordId;
                string recipe = PlantCodec.Encode(original.Recipe), photoId = original.PhotoId;
                Assert(original.Completed && state.PlantPhotos.Count == 1 && !state.PlantAppearance.IsArchived,
                    "Completed plant must be auto-collected while remaining in its garden.");
                Assert(f.Home.ShownPlantId == plantId && f.Home.ProceduralPlant.Geometry.Organs.Any(o => o.OrganId == organId && o.Selectable),
                    "Garden did not bind the active individual's linked leaf.");
                int writes = f.Store.Writes; string before = StateCodec.Encode(state);
                f.Capture("garden-memory");
                var homeImage = f.Preview.GetComponent<RawImage>();
                Vector2 homePoint = f.LeafPoint(f.Home.ProceduralPlant, f.Home.gardenCamera, homeImage, _ => true);
                f.Tap(homeImage, homePoint);
                Assert(!GardenMemoPopup.IsOpen && Find<TMP_Text>("Garden.MemoryNote")==null,"A tap on the garden plant does not open a record.");
                f.ClickButton(f.Home.OverlayTopBoundary.GetComponent<Button>());
                Assert(Find<TMP_Text>("Garden.MemoryNote")?.text=="합성 기억", "The title toggle opens this plant's note.");
                f.Capture("garden-memory-popup");
                f.ClickButton(f.Home.OverlayTopBoundary.GetComponent<Button>());
                f.Drag(homeImage, homePoint); Assert(!GardenMemoPopup.IsOpen, "Orbit drag opens no popup.");
                f.Home.ResetView(); f.Render();
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Garden display and orbit never save state.");

                // The album's dated record list still owns edit, failure and retry.
                f.Home.navigation.ShowCourse();f.Ui.ShowPlantPhoto(photoId);f.Render();
                f.Click("PlantAlbum.Record."+memoId);f.Click("GardenMemoPopup.Edit");
                Assert(Screen(f.Ui) == "plant-memory-edit:" + organId, "Edit action did not open this leaf's editor.");
                Find<InputField>("PlantMemory.EditField.0").text = "고마움";
                Find<InputField>("PlantMemory.EditField.1").text = "수정한 합성 기억";
                var staleSave = Find<Button>("PlantMemory.Save").onClick;
                f.Store.Fail = true; f.Click("PlantMemory.Save");
                Assert(Find<InputField>("PlantMemory.EditField.1").text == "수정한 합성 기억"
                    && !string.IsNullOrEmpty(Find<Text>("PlantMemory.Error").text), "Failed save discarded the edit or gave no retry feedback.");
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot, plantId, organId).Note == "합성 기억", "Failed edit escaped its transaction.");
                f.Store.Fail = false; f.Click("PlantMemory.Save");
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot, plantId, organId).Note == "수정한 합성 기억", "Retry did not commit the edit.");
                writes = f.Store.Writes; staleSave.Invoke();
                Assert(f.Store.Writes == writes, "A stale editor callback wrote again after navigation.");

                f.Home.navigation.ShowCourse(); f.Ui.ShowPlantPhoto(photoId); f.Render();
                var view = Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");
                var image = view.GetComponent<RawImage>();
                Assert(!view.TryPickMemo(f.Bounds((RectTransform)image.transform).max+Vector2.one*8,f.Camera,out _),"Photo picking rejects points outside the actual RawImage.");
                Assert(view.RenderedMemoIds.Contains(organId) && view.MemoRepresentationKey == GardenMemoryPicker.RepresentationKey,
                    "Album photo did not render canonical memory geometry.");
                Assert(Find<Text>("PlantAlbum.DetailPeriod").text == PlantAlbumHistory.Period(f.Service.Snapshot.PlantPhotos.Single(), f.Service.CurrentTimeZone),
                    "The photo period differs from its stored business dates.");
                var savedMemo = PlantAlbumHistory.MemoryRecord(f.Service.Snapshot, plantId, organId);
                Assert(savedMemo.BasicMissionId == "course:P01" && savedMemo.AdditionalMissionId == "free-mission:M17"
                    && string.IsNullOrEmpty(savedMemo.BasicMissionTitle) && string.IsNullOrEmpty(savedMemo.AdditionalMissionTitle)
                    && Find<Text>("PlantAlbum.RecordBasic." + memoId).text == "기본 · 미션명 기록 없음"
                    && Find<Text>("PlantAlbum.RecordAdditional." + memoId).text == "추가 · 미션명 기록 없음",
                    "Legacy ID-only memories must keep their saved IDs while showing code-free missing-title labels.");
                var camera = Studio<Camera>("camera"); var plant = Studio<ProceduralPlantView>("plant");
                Vector2 pointOnPhoto = f.LeafPoint(plant, camera, image, point => view.TryPickMemo(point, f.Camera, out var id) && id == organId);
                // A second thumbnail replaces the shared studio. The first view must
                // retain its own immutable ray basis and geometry for input.
                var node = new GameObject("Synthetic other thumbnail", typeof(RectTransform), typeof(RawImage));
                node.transform.SetParent(image.transform.parent, false);
                FigmaMissionUi.SetRect((RectTransform)node.transform, -2000, 0, 80, 80);
                var other = node.AddComponent<GardenPlantPhotoView>();
                var alternate = PlantGenerator.Create("synthetic", "other-photo", 21, PlantGrowthMode.MissionCompletions);
                alternate.MeshVersion = PlantGeometry.CurrentMeshVersion;
                other.Initialize(alternate, 1.9f, false); Assert(other.RenderNow(), "Second photo did not render.");
                Assert(view.TryPickMemo(pointOnPhoto, f.Camera, out var held) && held == organId, "Shared studio reuse changed the first photo's picker.");
                UnityEngine.Object.DestroyImmediate(node);
                f.Tap(image, pointOnPhoto); Assert(!GardenMemoPopup.IsOpen,"Photo leaf tap no longer opens a record.");
                f.Click("PlantAlbum.Record."+memoId);
                Assert(Find<Text>("GardenMemoPopup.Note")?.text=="수정한 합성 기억","The album row opens its exact edited record.");
                f.Click("GardenMemoPopup.Close"); f.Drag(image, pointOnPhoto);
                Assert(!GardenMemoPopup.IsOpen, "Photo orbit drag opened a record.");
                view.ResetView(); f.Render(); f.Capture("album-memory-records");
                var previewRect = f.Bounds((RectTransform)view.transform);
                var records = Find<ScrollRect>("PlantAlbum.RecordsViewport"); records.verticalNormalizedPosition = 0; f.Layout();
                Assert(f.Bounds((RectTransform)view.transform) == previewRect, "Record scrolling moved the 3D preview.");

                Assert(f.Service.MoveCurrentPlantToAlbum("synthetic-next-archive",plantId)&&f.Service.PlantRecommendedSeed("synthetic-next-seed",plantId),f.Service.LastError);
                f.Clock.Now = f.Clock.Now.AddDays(1); Complete(f.Service, "synthetic-next", "free-mission:M17");
                state = f.Service.Snapshot; string nextId = WeeklyPlants.Active(state).Id; int coins = state.Coins;
                Assert(nextId != plantId && WeeklyPlants.Active(state).Memories.Count == 0, "Next growth did not create an independent plant.");
                f.Home.navigation.ShowIsland(); f.Home.RefreshFromState(); f.Render();
                Assert(f.Home.ShownPlantId == nextId && !f.Home.ProceduralPlant.Geometry.Organs.Any(o => o.Selectable), "Archived leaves leaked into the next garden plant.");
                f.Capture("next-individual");
                f.Home.navigation.ShowCourse(); f.Ui.ShowPlantPhoto(photoId); f.Render();
                f.Click("PlantAlbum.Record." + memoId); f.Click("GardenMemoPopup.Delete");
                f.Store.Fail = true; f.Click("PlantMemory.DeleteConfirm");
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot, plantId, organId) != null, "Failed delete lost the record.");
                f.Store.Fail = false; f.Click("PlantMemory.DeleteConfirm"); f.Render();
                state = f.Service.Snapshot;
                Assert(PlantAlbumHistory.MemoryRecord(state, plantId, organId) == null
                    && PlantAlbumHistory.Records(state, state.PlantPhotos.Single()).Length == 0, "Deleted text reappeared through album fallback.");
                var retainedLeaf = PlantAlbumHistory.Leaves(state, plantId).Single();
                Assert(retainedLeaf.OrganId == organId && retainedLeaf.Slot == 0 && !retainedLeaf.Linked, "Deletion removed or moved the retained leaf geometry.");
                Assert(PlantCodec.Encode(state.PlantCollection.Plants.Single(p => p.Id == plantId).Recipe) == recipe
                    && WeeklyPlants.Active(state).Id == nextId && state.Coins == coins, "Record deletion changed appearance, active growth target or coins.");
                Assert(!Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview").RenderedMemoIds.Contains(organId), "Deleted leaf remained clickable.");
                f.Capture("album-deleted-memory");
                using (var reopened = new GardenStateService(f.Store, f.Clock, new DemoBalanceConfig()))
                { Assert(reopened.Open(), reopened.LastError); Assert(StateCodec.Encode(reopened.Snapshot) == StateCodec.Encode(state), "Reopening changed the committed plant collection."); }
            }
        }

        static void AssertBareGeometry(PlantRecipe recipe,PlantMeshData actual)
        {
            var bare=PlantGeometry.Build(recipe,taperBasalStem:true);
            Assert(actual.TriangleCount==bare.TriangleCount&&actual.Vertices.SequenceEqual(bare.Vertices)
                &&actual.Normals.SequenceEqual(bare.Normals)&&actual.Colors.SequenceEqual(bare.Colors),
                "Memory bindings preserve every original botanical vertex, normal, color and triangle.");
        }
        static bool SameAttachment(MemoryOrganState a,MemoryOrganState b) => a.AttachmentVersion==b.AttachmentVersion
            &&a.CapturedGrowthStep==b.CapturedGrowthStep&&a.NaturalLeafId==b.NaturalLeafId
            &&a.CaptureX==b.CaptureX&&a.CaptureY==b.CaptureY&&a.CaptureZ==b.CaptureZ&&a.AttachmentInferred==b.AttachmentInferred;
        static int MemoryRevealResourceCount() => Resources.FindObjectsOfTypeAll<Mesh>().Cast<UnityEngine.Object>()
            .Concat(Resources.FindObjectsOfTypeAll<Material>()).Count(item=>item!=null
                &&item.name.StartsWith("Memory leaf reveal ",StringComparison.Ordinal)&&item.name.EndsWith(" (owned)",StringComparison.Ordinal));

        static void MemoryRevealFlow(int width,int height,int mode)
        {
            bool originalReduced=FigmaMissionUi.ReducedMotion;bool reduced=mode==3;
            FigmaMissionUi.ReducedMotion=reduced;
            try
            {
                using(var f=new Fixture(width,height,1))
                {
                    var service=f.Service;var home=f.Home;
                    Complete(service,"reveal-basic","course:P01");Complete(service,"reveal-additional","free-mission:M17");
                    for(int i=0;i<3;i++)
                    {
                        f.Clock.Now=f.Clock.Now.AddMinutes(1);
                        Assert(service.SaveExperience("reveal-experience-"+i,"즐거움","먼저 담긴 합성 기억 "+i,"차분함","편안함","합성 생각"),service.LastError);
                    }
                    Assert(service.BeginDailyEmotion(service.CurrentCycleId),service.LastError);
                    var before=service.Snapshot;
                    Assert(service.CompleteDailyEmotion(DailyEmotionPolicy.RecordId(service.CurrentCycleId),"편안함","새로 빛나는 합성 기억"),service.LastError);
                    var after=service.Snapshot;var plant=WeeklyPlants.Active(after);
                    var memory=plant.Memories.Single(item=>item.Kind==MemoryRecordKind.DailyEmotion);
                    var highest=PlantMemoryGeometry.HighestLeaf(plant.Recipe);
                    Assert(WeeklyPlants.Active(before).Memories.Count==3&&plant.Memories.Count==4
                        &&plant.Memories.All(item=>item.NaturalLeafId==highest.LeafId)
                        &&memory.SlotIndex>plant.Memories.Min(item=>item.SlotIndex),
                        "The fourth saved record captures the highest leaf at its recording stage.");
                    Assert(PlantCodec.Encode(before.PlantAppearance.Recipe)==PlantCodec.Encode(after.PlantAppearance.Recipe)
                        &&after.Coins==before.Coins+GardenEconomyPolicy.EmotionRecordCoins,
                        "Daily emotion commits its one coin reward without advancing or regenerating the plant.");
                    home.RefreshFromState(before);f.Render();
                    var camera=home.gardenCamera;var target=camera.targetTexture;var active=RenderTexture.active;
                    var position=camera.transform.position;var rotation=camera.transform.rotation;float viewSize=camera.orthographicSize;
                    int cameras=Resources.FindObjectsOfTypeAll<Camera>().Count(item=>item.gameObject.scene.IsValid());
                    var canvases=Resources.FindObjectsOfTypeAll<Canvas>().Where(item=>item.gameObject.scene.IsValid())
                        .ToDictionary(item=>item,item=>item.enabled);
                    bool homeEnabled=home.enabled,activityEnabled=home.activity.enabled,navigationEnabled=home.navigation.enabled;
                    string saved=StateCodec.Encode(after);int writes=f.Store.Writes,callbacks=0;
                    int resources=MemoryRevealResourceCount();
                    var sequence=home.GetComponent<GardenMissionGrowthSequence>()??home.gameObject.AddComponent<GardenMissionGrowthSequence>();
                    var begin=typeof(GardenMissionGrowthSequence).GetMethod("BeginMemory",Private);
                    var frame=typeof(GardenMissionGrowthSequence).GetMethod("RenderFrame",Private);
                    Assert(begin!=null&&frame!=null,"The memory path preserves the shared sampled presentation seam.");
                    try
                    {
                        // Only this guarded synthetic EditMode fixture bypasses the
                        // public Play-only admission gate. The domain save is real.
                        begin.Invoke(sequence,new object[]{home,before,after,memory.OrganId,(Action)(()=>callbacks++)});
                        float aspect=width/(float)height;
                        var framing=(Bounds)typeof(GardenMissionGrowthSequence).GetMethod("PlantBounds",Private).Invoke(sequence,null);
                        typeof(GardenMissionGrowthSequence).GetField("initialSize",Private).SetValue(sequence,
                            Mathf.Max(.72f,framing.extents.magnitude*1.45f/Mathf.Min(1,aspect)));
                        camera.aspect=aspect;
                        var image=Find<RawImage>("Unobstructed garden");
                        Assert(image!=null&&image.texture==target,"The cinematic presents the existing garden RenderTexture.");
                        f.PrepareCinematicCanvas(image);
                        Assert(sequence.IsPlaying&&sequence.IsMemoryReveal&&sequence.MemoryOrganId==memory.OrganId
                            &&sequence.UsesReducedMotion==reduced
                            &&Mathf.Approximately(sequence.PlaybackDuration,reduced?1.2f:4.6f),
                            "The emotion uses the selected memory path and the correct normal/quiet duration.");
                        var rendered=home.ProceduralPlant;var targetLeaf=rendered.Geometry.Organs.Single(o=>o.OrganId==memory.OrganId);
                        Assert(targetLeaf.MemoryIds.SequenceEqual(new[]{memory.OrganId})&&targetLeaf.NaturalLeafId==highest.LeafId
                            &&rendered.Geometry.Organs.All(o=>o.MemoryIds.Length==1),
                            "The newly committed record owns the highest leaf independently of earlier records.");
                        AssertBareGeometry(plant.Recipe,rendered.Geometry);
                        var botanical=rendered.GetComponent<MeshFilter>().sharedMesh;var vertices=botanical.vertices;
                        var botanicalMaterial=rendered.GetComponent<MeshRenderer>().sharedMaterial;
                        var ambient=rendered.MemoryGlow;
                        var effect=home.gardenVisuals.GetComponentInChildren<GardenMemoryLeafRevealEffect>(true);
                        var expectedTarget=rendered.transform.TransformPoint(new Vector3((float)targetLeaf.Center.X,(float)targetLeaf.Center.Y,(float)targetLeaf.Center.Z));
                        if(reduced)
                            Assert(effect==null&&MemoryRevealResourceCount()==resources,"Quiet memory reveal allocates no cinematic light meshes, particles or materials.");
                        else
                        {
                            Assert(effect!=null&&effect.BoundLeafId==highest.LeafId&&Vector3.Distance(effect.WorldTarget,expectedTarget)<.0001f,
                                "Falling light targets exactly the newly saved memory's existing natural leaf.");
                            var highlight=Find<MeshFilter>("Memory leaf reveal highlight").sharedMesh;
                            Assert(highlight.vertices.SequenceEqual(vertices.Skip(targetLeaf.FirstTriangle*3).Take(targetLeaf.TriangleCount*3))
                                &&highlight.triangles.Length==targetLeaf.TriangleCount*3,
                                "The glow overlays only the selected leaf's exact existing triangles, without extruding its silhouette.");
                            Assert(MemoryRevealResourceCount()==resources+3&&ambient!=null&&ambient.IsSuspended&&ambient.ParticleCount==0,
                                "The memory reveal owns three bounded resources and suspends the ordinary memory shimmer.");
                        }
                        float earlyHeight=0,earlyDistance=0;
                        float[] samples=mode==1?new[]{.18f,.35f}:mode==2?new[]{.18f,.35f,.58f,.68f}:new[]{.18f,.35f,.58f,.86f,1f};
                        foreach(float progress in samples)
                        {
                            frame.Invoke(sequence,new object[]{progress});
                            Assert(sequence.OrdinaryUiHidden&&!home.enabled&&!home.activity.enabled&&!home.navigation.enabled
                                &&canvases.All(item=>!item.Key.enabled)&&camera.targetTexture==target,
                                "The cinematic hides ordinary canvases and suspends navigation while keeping the same garden camera target.");
                            Assert(StateCodec.Encode(service.Snapshot)==saved&&f.Store.Writes==writes&&callbacks==0,
                                "Every sampled memory frame preserves the committed wallet, records, recipe and single pending continuation.");
                            Assert(rendered.GetComponent<MeshFilter>().sharedMesh==botanical&&botanical.vertices.SequenceEqual(vertices)
                                &&rendered.GetComponent<MeshRenderer>().sharedMaterial==botanicalMaterial,
                                "Emotion light never changes botanical vertices or replaces the plant's appearance material.");
                            Assert(Resources.FindObjectsOfTypeAll<Camera>().Count(item=>item.gameObject.scene.IsValid())==cameras,
                                "Emotion presentation reuses the garden camera and adds no rendering camera.");
                            f.AssertCinematicShield(image);
                            if(reduced)
                            {
                                Assert(sequence.Phase=="quiet-memory"&&sequence.PeakParticleCount==0
                                    &&Vector3.Distance(position,camera.transform.position)<.001f&&Quaternion.Angle(rotation,camera.transform.rotation)<.01f
                                    &&Mathf.Approximately(viewSize,camera.orthographicSize)&&image.color.r>=.92f,
                                    "Reduced motion keeps the original camera and gentle dimming with no cinematic particles or orbit.");
                            }
                            else
                            {
                                Assert(sequence.Phase==(progress<.5f?"memory-fall":progress<.78f?"memory-glow":"memory-fade")
                                    &&effect.BoundLeafId==highest.LeafId&&Vector3.Distance(effect.WorldTarget,expectedTarget)<.0001f
                                    &&ambient.IsSuspended&&ambient.ParticleCount==0,
                                    "The light phase and exact leaf target remain stable while ordinary memory accents are suspended.");
                                if(progress<.4f)
                                {
                                    Assert(effect.ParticleCount>0&&effect.ParticleCount<=48,"The sky uses at most 48 visible falling motes.");
                                    var system=effect.GetComponentInChildren<ParticleSystem>(true);var particles=new ParticleSystem.Particle[48];
                                    int count=system.GetParticles(particles);float meanY=0,meanDistance=0;
                                    for(int i=0;i<count;i++)
                                    {
                                        var world=system.main.simulationSpace==ParticleSystemSimulationSpace.World?particles[i].position:system.transform.TransformPoint(particles[i].position);
                                        Assert(world.y>=expectedTarget.y-.001f,"Sky particles approach the selected leaf from above.");
                                        meanY+=world.y;meanDistance+=Vector3.Distance(world,expectedTarget);
                                    }
                                    Assert(count>0,"The rendered particle system contains the reported falling motes.");
                                    meanY/=count;meanDistance/=count;
                                    if(progress<.2f){earlyHeight=meanY;earlyDistance=meanDistance;}
                                    else Assert(meanY<earlyHeight-.03f&&meanDistance<earlyDistance-.03f,"The same sky particles visibly descend and converge toward the leaf.");
                                }
                                if(Mathf.Approximately(progress,.58f))
                                    Assert(effect.HighlightStrength>.5f,"The saved leaf receives a visible focused glow after the falling light arrives.");
                                if(Mathf.Approximately(progress,1))
                                    Assert(effect.ParticleCount==0&&effect.HighlightStrength==0,"The final sample fades both sky particles and leaf glow to zero.");
                                if(mode==0&&(Mathf.Approximately(progress,.18f)||Mathf.Approximately(progress,.58f)))
                                    Assert(f.VisibleMemoryRevealPixels()>0,"The falling/glowing phase changes actual garden camera pixels.");
                            }
                            if((mode==0||reduced)&&(Mathf.Approximately(progress,.18f)||Mathf.Approximately(progress,.58f)||Mathf.Approximately(progress,.86f)))
                                f.Capture("emotion-memory-"+(reduced?"quiet-":"")+sequence.Phase+"-"+Mathf.RoundToInt(progress*100));
                        }
                        if(mode==1)typeof(GardenMissionGrowthSequence).GetMethod("OnApplicationPause",Private).Invoke(sequence,new object[]{true});
                        else if(mode==2)typeof(GardenMissionGrowthSequence).GetMethod("OnApplicationFocus",Private).Invoke(sequence,new object[]{false});
                        else typeof(GardenMissionGrowthSequence).GetMethod("Restore",Private).Invoke(sequence,new object[]{true});
                        sequence.Interrupt();sequence.Interrupt();
                        Assert(callbacks==1&&!sequence.IsPlaying&&!sequence.IsMemoryReveal&&sequence.Phase=="idle",
                            "Completion, focus loss or pause resumes its caller exactly once, including repeated interruption.");
                        Assert(StateCodec.Encode(service.Snapshot)==saved&&f.Store.Writes==writes
                            &&StateCodec.Encode(f.Store.Load())==saved,"Memory playback and cleanup never write or lose the committed reward and record.");
                        Assert(camera.targetTexture==target&&RenderTexture.active==active
                            &&Vector3.Distance(position,camera.transform.position)<.001f&&Quaternion.Angle(rotation,camera.transform.rotation)<.01f
                            &&Mathf.Approximately(viewSize,camera.orthographicSize)&&canvases.All(item=>item.Key.enabled==item.Value)
                            &&home.enabled==homeEnabled&&home.activity.enabled==activityEnabled&&home.navigation.enabled==navigationEnabled,
                            "Every exit restores the exact camera, RenderTexture and prior UI/navigation enable states.");
                        Assert(home.ProceduralPlant.MemoryGlow!=null&&!home.ProceduralPlant.MemoryGlow.IsSuspended
                            &&MemoryRevealResourceCount()==resources&&Find<RawImage>("Unobstructed garden")==null
                            &&Find<GardenMemoryLeafRevealEffect>("Mission growth effects (temporary)")==null,
                            "Every exit restores ambient memory accents and releases the full-screen blocker and all cinematic resources.");
                        AssertBareGeometry(plant.Recipe,home.ProceduralPlant.Geometry);
                        f.Render();if(mode==0)f.Capture("emotion-memory-restored-garden");
                    }
                    finally{sequence.Interrupt();}
                }
            }
            finally{FigmaMissionUi.ReducedMotion=originalReduced;}
        }

        static void NaturalMemoryBindingFlow(int width,int height)
        {
            using(var f=new Fixture(width,height,1))
            {
                var service=f.Service;var home=f.Home;var initial=WeeklyPlants.Active(service.Snapshot);
                Assert(initial.Recipe.GrowthStep==0&&home.ProceduralPlant.Geometry.NaturalLeaves.Count==0
                    &&home.ProceduralPlant.Geometry.Organs.Count==0&&home.ProceduralPlant.MemoryGlow==null,
                    "The actual initial seed has no invented natural or memory leaves.");
                Complete(service,"natural-basic","course:P01");Complete(service,"natural-additional","free-mission:M17");
                Assert(service.BeginDailyEmotion(service.CurrentCycleId)&&service.CompleteDailyEmotion(
                    DailyEmotionPolicy.RecordId(service.CurrentCycleId),"편안함","자연 잎에 담긴 합성 기록"),service.LastError);
                for(int i=0;i<2;i++)
                {
                    f.Clock.Now=f.Clock.Now.AddMinutes(1);
                    Assert(service.SaveExperience("natural-experience-"+i,"즐거움","합성 경험 "+i,"차분함","편안함","합성 생각"),service.LastError);
                }
                home.RefreshFromState();f.Render();
                var state=service.Snapshot;var plant=WeeklyPlants.Active(state);string plantId=plant.Id;
                var attachments=plant.Memories.ToArray();var daily=attachments.Single(memory=>memory.Kind==MemoryRecordKind.DailyEmotion);
                var highest=PlantMemoryGeometry.HighestLeaf(plant.Recipe);
                Assert(attachments.Length==3&&attachments.All(memory=>memory.AttachmentVersion==1
                    &&memory.NaturalLeafId==highest.LeafId&&memory.CapturedGrowthStep==plant.Recipe.GrowthStep),
                    "All three records capture the highest existing natural leaf at their unchanged growth step.");
                var rendered=home.ProceduralPlant;AssertBareGeometry(plant.Recipe,rendered.Geometry);
                Assert(rendered.Geometry.Organs.Count==3&&rendered.Geometry.Organs.All(o=>o.MemoryIds.Length==1)
                    &&rendered.Geometry.Organs.Last().NaturalLeafId==highest.LeafId
                    &&rendered.Geometry.Organs.Select(o=>o.NaturalLeafId).Distinct().Count()==3,
                    "Three records with the same captured leaf resolve onto separate natural leaves.");
                string saved=StateCodec.Encode(state);int writes=f.Store.Writes;var baseMesh=rendered.GetComponent<MeshFilter>().sharedMesh;
                var vertices=baseMesh.vertices;var baseMaterial=rendered.GetComponent<MeshRenderer>().sharedMaterial;
                var picker=GardenMemoryPicker.Capture(rendered,home.gardenRoot);var glow=rendered.MemoryGlow;
                Assert(glow!=null&&glow.BoundLeafCount==3&&glow.PerimeterMesh!=null&&glow.PerimeterMesh.vertexCount>0
                    &&glow.GetComponentsInChildren<Renderer>().Length==2&&glow.GetComponentsInChildren<Camera>().Length==0
                    &&glow.GetComponentsInChildren<Light>().Length==0&&glow.GetComponentsInChildren<Collider>().Length==0,
                    "A bound leaf adds only one combined perimeter and one bounded particle renderer.");
                var rim=glow.GetComponent<MeshRenderer>();var effectMaterial=rim.sharedMaterial;
                glow.Sample(0);float first=effectMaterial.GetFloat("_Opacity");glow.Sample(.95f);
                Assert(effectMaterial.GetColor("_Tint").a<=.4f&&effectMaterial.GetFloat("_Opacity")>first
                    &&glow.ParticleCount>0&&glow.ParticleCount<=12,"A low-alpha slow shimmer and at most twelve tiny motes accent linked leaves. "
                    +"tint="+effectMaterial.GetColor("_Tint").a+", opacity="+first+"->"+effectMaterial.GetFloat("_Opacity")
                    +", particles="+glow.ParticleCount+", reduced="+glow.ReducedMotion+", suspended="+glow.IsSuspended
                    +", active="+glow.gameObject.activeInHierarchy+", playing="+glow.GetComponentInChildren<ParticleSystem>(true).isPlaying
                    +", paused="+glow.GetComponentInChildren<ParticleSystem>(true).isPaused);
                Assert(rendered.GetComponent<MeshFilter>().sharedMesh==baseMesh&&baseMesh.vertices.SequenceEqual(vertices)
                    &&GardenMemoryPicker.Capture(rendered,home.gardenRoot).MemoryIds.SequenceEqual(picker.MemoryIds)
                    &&StateCodec.Encode(service.Snapshot)==saved&&f.Store.Writes==writes,
                    "Sampling glow changes neither the botanical mesh, picking identities nor durable state.");
                bool oldReduced=FigmaMissionUi.ReducedMotion;
                try
                {
                    FigmaMissionUi.ReducedMotion=true;glow.ReducedMotion=true;glow.Sample(1);first=effectMaterial.GetFloat("_Opacity");glow.Sample(2);
                    Assert(glow.ParticleCount==0&&rim.enabled&&effectMaterial.GetFloat("_Opacity")==first,
                        "Reduced motion retains a quiet static leaf edge with no moving motes.");
                }
                finally{FigmaMissionUi.ReducedMotion=oldReduced;glow.ReducedMotion=oldReduced;}
                var evolutionNode=new GameObject("Synthetic natural-memory growth accent check");
                var evolution=evolutionNode.AddComponent<GardenPlantEvolutionEffect>();
                try
                {
                    evolution.Begin(rendered.transform);evolution.Sample(.4f);
                    Assert(glow.IsSuspended&&!rim.enabled&&glow.ParticleCount==0&&rim.sharedMaterial==effectMaterial,
                        "The growth white silhouette suspends memory accents without replacing their materials.");
                    evolution.Finish();evolution.Finish();
                    Assert(!glow.IsSuspended&&rim.enabled&&rendered.GetComponent<MeshRenderer>().sharedMaterial==baseMaterial,
                        "Repeated growth cleanup restores original plant and memory presentation once.");
                }
                finally{evolution.Finish();UnityEngine.Object.DestroyImmediate(evolutionNode);}
                foreach(int minute in new[]{720,1260})
                {
                    GardenVisualClock.SetOverrideMinutes(minute);
                    // This fixture runs outside Play, so runtime OnEnable/clock
                    // subscriptions have not run. Drive the existing preview API.
                    var sky=home.gardenVisuals.GetComponent<GardenSkyEnvironment>();sky.SetTimeForPreview(minute/60d);
                    Assert(minute==720?sky.Daylight>.8f:sky.Daylight<.1f,"The requested day/night lighting is actually applied.");
                    f.Render();glow.Sample(.95f);home.gardenCamera.Render();
                    Assert(f.VisibleGlowPixels(glow)>0,"The quiet natural-leaf accent changes real garden render pixels.");
                    f.Capture("natural-memory-"+(minute==720?"day":"night"));
                }
                var image=f.Preview.GetComponent<RawImage>();
                Vector2 point=f.LeafPoint(rendered,home.gardenCamera,image,_=>true);
                f.Tap(image,point);Assert(!GardenMemoPopup.IsOpen,"Direct garden leaf taps no longer open records.");
                f.ClickButton(home.OverlayTopBoundary.GetComponent<Button>());
                Assert(Find<TMP_Text>("Garden.MemoryNote")!=null,"The title toggle opens individual notes.");
                f.ClickButton(home.OverlayTopBoundary.GetComponent<Button>());
                f.Drag(image,point);Assert(!GardenMemoPopup.IsOpen,"Plant drag still orbits without opening records.");
                home.navigation.ShowCourse();f.Ui.ShowPlantMemories(plantId);f.Render();
                f.Click("PlantMemory.Record."+daily.OrganId);f.Click("GardenMemoPopup.Delete");f.Click("PlantMemory.DeleteConfirm");f.Render();
                home.navigation.ShowIsland();f.Render();
                Assert(PlantAlbumHistory.MemoryRecord(service.Snapshot,plantId,daily.OrganId)==null
                    &&home.ProceduralPlant.Geometry.Organs.Count==2&&home.ProceduralPlant.Geometry.Organs.All(o=>o.MemoryIds.Length==1),
                    "Deleting a dated record leaves the other two on separate leaves.");
                for(int i=0;i<2;i++){f.Clock.Now=f.Clock.Now.AddDays(1);Complete(service,"natural-next-"+i,"free-mission:M17");}
                home.RefreshFromState();f.Render();plant=WeeklyPlants.Active(service.Snapshot);
                Assert(plant.Recipe.GrowthStep>=7&&plant.Memories.All(memory=>SameAttachment(memory,attachments.Single(old=>old.OrganId==memory.OrganId))),
                    "Captured attachment data remains immutable as growth crosses botanical differentiation.");
                AssertBareGeometry(plant.Recipe,home.ProceduralPlant.Geometry);
                Assert(home.ProceduralPlant.Geometry.Organs.SelectMany(organ=>organ.MemoryIds).Count()==2,
                    "Both retained records resolve to available natural leaves after growth.");
                Assert(service.SetPlantCompleted(plantId,true),service.LastError);home.RefreshFromState();
                var photo=service.Snapshot.PlantPhotos.Single(item=>item.SourcePlantInstanceId==plantId);
                home.navigation.ShowCourse();f.Ui.ShowPlantPhoto(photo.Id);f.Render();
                var view=Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");var studioPlant=Studio<ProceduralPlantView>("plant");
                var studioGlow=studioPlant.MemoryGlow;var effectMesh=studioGlow.PerimeterMesh;
                Assert(view.MemoryPageCount==1&&view.RenderedMemoIds.Count==2&&studioGlow.BoundLeafCount>0&&studioGlow.ParticleCount<=12,
                    "The shared album studio uses the same natural bindings and bounded glow.");
                AssertBareGeometry(photo.Recipe,studioPlant.Geometry);
                view.SetZoom(1.65f);f.Render();f.Capture("natural-memory-photo");
                var photoImage=view.GetComponent<RawImage>();
                point=f.LeafPoint(studioPlant,Studio<Camera>("camera"),photoImage,_=>true);
                f.Tap(photoImage,point);Assert(!GardenMemoPopup.IsOpen,"Photo leaf selection is replaced by its dated record list.");
                f.Drag(photoImage,point);Assert(!GardenMemoPopup.IsOpen,"Photo orbit still works without opening a record.");
                saved=StateCodec.Encode(service.Snapshot);writes=f.Store.Writes;f.Ui.ShowFocusCourse();f.Render();
                Assert(effectMesh==null&&GardenPlantPhotoView.ActiveViewCount==0&&GardenPlantPhotoView.SharedCameraCount==0
                    &&GardenPlantPhotoView.OwnedTextureCount==0,"Closing the final album view releases its owned perimeter and shared graphics resources.");
                Assert(StateCodec.Encode(service.Snapshot)==saved&&f.Store.Writes==writes,"Leaving animated photos performs no save or duplicate command.");
            }
        }

        static GardenState albumSeed;
        static DateTimeOffset albumSeedTime;
        static GardenState AlbumCollectionSeed()
        {
            if(albumSeed!=null)return albumSeed;
            var store=new Store();var clock=new Clock();
            using(var service=new GardenStateService(store,clock,new DemoBalanceConfig{VisitorChancePercent=0}))
            {
                Assert(service.Open(),service.LastError);
                Complete(service,"album-seed-basic","course:P01");Complete(service,"album-seed-additional","free-mission:M17");
                Assert(service.BeginDailyEmotion(service.CurrentCycleId)
                    &&service.CompleteDailyEmotion(DailyEmotionPolicy.RecordId(service.CurrentCycleId),"편안함","합성 첫 식물 기록")
                    &&service.SetPlantCompleted(WeeklyPlants.Active(service.Snapshot).Id,true),service.LastError);
                for(int i=1;i<25;i++)
                {
                    string previous=WeeklyPlants.Active(service.Snapshot).Id;
                    Assert(service.MoveCurrentPlantToAlbum("album-seed-archive-"+i,previous)&&service.PlantRecommendedSeed("album-seed-plant-"+i,previous),service.LastError);
                    clock.Now=clock.Now.AddDays(1);Complete(service,"album-seed-growth-"+i,"free-mission:M17");
                    if(i==1)for(int record=0;record<45;record++)
                    {
                        clock.Now=clock.Now.AddMinutes(1);
                        Assert(service.SaveExperience("album-experience-"+record,"즐거움","사진첩 합성 경험 "+record,"차분한 느낌","편안함","합성 생각"),service.LastError);
                    }
                    Assert(service.SetPlantCompleted(WeeklyPlants.Active(service.Snapshot).Id,true),service.LastError);
                }
                albumSeed=service.Snapshot;albumSeedTime=clock.Now;
                Assert(albumSeed.PlantPhotos.Count==25&&albumSeed.PlantCollection.Plants.Count==25,
                    "Collection fixture uses twenty-five independently created and completed individuals.");
                StateCodec.Validate(albumSeed);
            }
            return albumSeed;
        }
        static GardenPlantPhoto[] OrderedPhotos(GardenState state) => state.PlantPhotos.OrderByDescending(photo=>photo.SavedUtc,StringComparer.Ordinal).ToArray();
        static Vector4 PhotoPose(GardenPlantPhotoView view) => new Vector4(view.Yaw,view.Pitch,view.Zoom,view.MemoryPage);
        static bool SameBounds(Rect a,Rect b) => Mathf.Abs(a.x-b.x)<.5f&&Mathf.Abs(a.y-b.y)<.5f
            &&Mathf.Abs(a.width-b.width)<.5f&&Mathf.Abs(a.height-b.height)<.5f;
        static void AssertPhotoResources(int maximum)
        {
            Assert(GardenPlantPhotoView.ActiveViewCount<=maximum&&GardenPlantPhotoView.OwnedTextureCount<=maximum
                &&GardenPlantPhotoView.SharedCameraCount==1,"Visible album views bound texture ownership and share one rendering camera.");
        }
        static void AlbumCollectionFlow(int width,int height)
        {
            var seed=AlbumCollectionSeed();
            using(var f=new Fixture(width,height,1,seed,albumSeedTime))
            {
                GardenVisualClock.SetOverrideMinutes(720);f.Render();
                string saved=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
                var photos=OrderedPhotos(f.Service.Snapshot);OpenAlbumFromHome(f);f.Render();
                var title=f.Ui.GetComponentsInChildren<Text>(false).Single(text=>text.text=="식물 사진첩").rectTransform;
                var current=Find<RectTransform>("PlantAlbum.Current");var count=Find<Text>("PlantAlbum.SavedCount").rectTransform;
                var pager=Find<RectTransform>("PlantAlbum.Pager");var grid=Find<ScrollRect>("PlantAlbum.Scroll");
                var navigation=f.Ui.GetComponentInChildren<MissionBottomNavigation>(false);var nav=(RectTransform)navigation.transform;
                Assert(grid!=null&&f.Ui.GetComponentsInChildren<ScrollRect>(false).Length==1,
                    "Only the saved-plant grid scrolls; current plant and paging stay fixed.");
                var screen=new Rect(0,0,width,height);
                foreach(var node in new[]{title,current,count,pager,nav})
                    Assert(node!=null&&node.GetComponentInParent<ScrollRect>()==null&&Contains(screen,f.Bounds(node)),"Album context and paging remain visible without scrolling.");
                Assert(Find<Text>("PlantAlbum.SavedCount").text.Contains("25")&&Find<Text>("PlantAlbum.PageNumber").text=="1 / 3",
                    "Saved count includes all photos while the page indicator reports the visible slice.");
                Assert(!Overlap(f.Bounds(current),f.Bounds(grid.viewport))&&!Overlap(f.Bounds(pager),f.Bounds(grid.viewport))
                    &&!Overlap(f.Bounds(pager),f.Bounds(nav)),"Current summary, grid, pager and navigation occupy separate regions.");
                var tiles=f.Ui.GetComponentsInChildren<Button>(false).Where(button=>button.name.StartsWith("PlantAlbum.Photo.",StringComparison.Ordinal)).ToArray();
                Assert(tiles.Length==12&&tiles.Select(tile=>tile.name).SequenceEqual(photos.Take(12).Select(photo=>"PlantAlbum.Photo."+photo.Id)),
                    "The first page contains exactly the newest twelve saved individuals.");
                Assert(f.Ui.GetComponentsInChildren<GardenPlantPhotoView>(false).Count(view=>view.name.StartsWith("PlantAlbum.Thumbnail.",StringComparison.Ordinal))==12,
                    "The album never instantiates hidden thumbnails beyond its twelve-item page.");
                if(width==320&&height==568)
                    foreach(var firstRowTile in tiles.Take(2))
                        Assert(Contains(f.Bounds(grid.viewport),f.Bounds((RectTransform)firstRowTile.transform)),
                            "The initial pair of saved plants, including their names and periods, fits fully on the short phone before scrolling.");
                AssertPhotoResources(13); // Twelve saved previews plus the one current-plant preview.
                AssertAlbumBack(f, Find<Button>("PlantAlbum.Back"));
                f.Capture("album-collection-top");
                var fixedBounds=new[]{f.Bounds(title),f.Bounds(current),f.Bounds(count),f.Bounds(pager)};
                grid.verticalNormalizedPosition=0;f.Layout();
                Assert(SameBounds(fixedBounds[0],f.Bounds(title))&&SameBounds(fixedBounds[1],f.Bounds(current))
                    &&SameBounds(fixedBounds[2],f.Bounds(count))&&SameBounds(fixedBounds[3],f.Bounds(pager)),"Grid scrolling leaves every context label and paging action fixed.");
                f.AssertButtonHit(Find<Button>("PlantAlbum.NextPage"));f.Capture("album-fixed-first-page");
                var oldNext=Find<Button>("PlantAlbum.NextPage").onClick;f.Click("PlantAlbum.NextPage");f.Render();
                Assert(Find<Text>("PlantAlbum.PageNumber").text=="2 / 3"&&Find<ScrollRect>("PlantAlbum.Scroll").content.anchoredPosition.y<.5f,
                    "Page change shows the correct collection slice from its top.");
                oldNext.Invoke();f.Layout();Assert(Find<Text>("PlantAlbum.PageNumber").text=="2 / 3","A stale page callback cannot advance the rebuilt album twice.");
                AssertPhotoResources(13);
                grid=Find<ScrollRect>("PlantAlbum.Scroll");grid.verticalNormalizedPosition=0;f.Layout();
                string photoId=photos[23].Id;var tile=Find<Button>("PlantAlbum.Photo."+photoId);
                f.AssertButtonHit(tile);float offset=grid.content.anchoredPosition.y;Assert(offset>20,"Detail entry comes from a genuinely scrolled second page.");
                f.ClickButton(tile);f.Render();AssertAlbumDetailRegions(f,photos[23],width,height);
                Find<ScrollRect>("PlantAlbum.RecordsViewport").verticalNormalizedPosition=1;f.Render();
                var firstRecord=f.Ui.GetComponentsInChildren<Button>(false).First(button=>button.name.StartsWith("PlantAlbum.Record.",StringComparison.Ordinal));
                Assert(Contains(f.Bounds(Find<ScrollRect>("PlantAlbum.RecordsViewport").viewport),f.Bounds((RectTransform)firstRecord.transform)),
                    "The first memory record, including both mission lines, is visible with the leaf pager on short displays.");
                AssertPhotoResources(1);f.Capture("album-detail-fixed-regions");
                f.Click("PlantAlbum.DetailBack");f.Render();
                AssertAlbumReturn(f,photoId,offset);
                f.ClickButton(Find<Button>("PlantAlbum.Photo."+photoId));f.Render();
                Assert(f.Ui.TryNavigateBack(),"System Back handles the saved-plant detail.");f.Render();AssertAlbumReturn(f,photoId,offset);
                f.Click("PlantAlbum.NextPage");f.Render();
                Assert(Find<Text>("PlantAlbum.PageNumber").text=="3 / 3"
                    &&f.Ui.GetComponentsInChildren<Button>(false).Count(button=>button.name.StartsWith("PlantAlbum.Photo.",StringComparison.Ordinal))==1
                    &&!Find<Button>("PlantAlbum.NextPage").interactable,"The final partial page remains reachable without duplicates or an enabled next page.");
                AssertPhotoResources(2);
                var finalGrid=Find<ScrollRect>("PlantAlbum.Scroll");
                Assert(finalGrid.verticalScrollbar.gameObject.activeSelf==(finalGrid.content.rect.height>finalGrid.viewport.rect.height+.5f),
                    "The final short page shows a scrollbar only when it actually overflows its viewport.");
                f.Capture("album-final-page");
                f.Ui.ShowFocusCourse();f.Render();
                Assert(GardenPlantPhotoView.ActiveViewCount==0&&GardenPlantPhotoView.OwnedTextureCount==0&&GardenPlantPhotoView.SharedCameraCount==0,
                    "Leaving the album releases its previews and the temporary shared camera.");
                Assert(StateCodec.Encode(f.Service.Snapshot)==saved&&f.Store.Writes==writes,"Collection paging, detail viewing and returns never change saved records, recipes, growth or coins.");
            }
        }
        static void AssertAlbumReturn(Fixture f,string photoId,float offset)
        {
            Assert(Screen(f.Ui)=="plant-album"&&Find<Text>("PlantAlbum.PageNumber").text=="2 / 3"
                &&Mathf.Abs(Find<ScrollRect>("PlantAlbum.Scroll").content.anchoredPosition.y-offset)<.5f,
                "Returning to the album restores its exact page and grid reading position.");
            Assert(EventSystem.current.currentSelectedGameObject==Find<Button>("PlantAlbum.Photo."+photoId).gameObject,
                "Album return restores the selected saved-plant tile for keyboard navigation.");
        }
        static void AssertAlbumDetailRegions(Fixture f,GardenPlantPhoto photo,int width,int height)
        {
            var view=Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");var list=Find<ScrollRect>("PlantAlbum.RecordsViewport");
            var name=Find<Text>("PlantAlbum.DetailName");var period=Find<Text>("PlantAlbum.DetailPeriod");
            var heading=Find<Text>("PlantAlbum.RecordHeading");var back=Find<Button>("PlantAlbum.DetailBack");
            var nav=(RectTransform)f.Ui.GetComponentInChildren<MissionBottomNavigation>(false).transform;
            Assert(name.text==photo.DisplayName&&period.text==PlantAlbumHistory.Period(photo,f.Service.CurrentTimeZone),"Detail identifies the exact saved individual and its original growing period.");
            Assert(name.preferredHeight<=name.rectTransform.rect.height+.5f&&period.preferredHeight<=period.rectTransform.rect.height+.5f,
                "Plant identity and dates have enough measured space for their complete wrapped text.");
            var screen=new Rect(0,0,width,height);var picture=(RectTransform)view.transform;
            foreach(var node in new[]{name.rectTransform,period.rectTransform,picture,heading.rectTransform,list.viewport,(RectTransform)back.transform,nav})
                Assert(Contains(screen,f.Bounds(node)),"Each saved-plant detail region stays inside the actual rendered display.");
            Assert(!Overlap(f.Bounds(name.rectTransform),f.Bounds(period.rectTransform))&&!Overlap(f.Bounds(period.rectTransform),f.Bounds(picture))
                &&!Overlap(f.Bounds(picture),f.Bounds(heading.rectTransform))&&!Overlap(f.Bounds(picture),f.Bounds(list.viewport))
                &&!Overlap(f.Bounds(list.viewport),f.Bounds(nav)),"Identity, 3D plant, records and navigation never overlap.");
            Assert(picture.GetComponentInParent<ScrollRect>()==null&&f.Ui.GetComponentsInChildren<ScrollRect>(false).Length==1,
                "Only saved records scroll; orbit gestures target an independent 3D region.");
            var pictureBounds=f.Bounds(picture);var before=PhotoPose(view);list.verticalNormalizedPosition=0;f.Layout();
            Assert(SameBounds(pictureBounds,f.Bounds(picture))&&PhotoPose(view)==before,"Scrolling records cannot move or rotate the displayed plant.");
            float offset=list.content.anchoredPosition.y;f.Drag(view.GetComponent<RawImage>(),pictureBounds.center);
            Assert(!GardenMemoPopup.IsOpen&&Mathf.Abs(list.content.anchoredPosition.y-offset)<.5f,
                "Orbit drag neither opens a memory nor scrolls the record list.");
            AssertAlbumBack(f, back);
        }

        static void AssertAlbumBack(Fixture f, Button back)
        {
            var target = (RectTransform)back.transform;
            var label = back.GetComponentInChildren<Text>();
            float labelStart = FigmaMissionUi.TopLeftPosition(target).x + FigmaMissionUi.TopLeftPosition(label.rectTransform).x;
            Assert(label.alignment == TextAnchor.MiddleLeft
                && Mathf.Abs(labelStart - FigmaMissionUi.PageHeaderPlaqueX) < .5f
                && target.rect.width >= 110 && target.rect.height >= 38,
                "The back label aligns with the left of the title frame while retaining a broad hit rectangle.");
            var bounds = f.Bounds(label.rectTransform);
            f.AssertButtonHit(back, new Vector2(bounds.xMin + 2, bounds.center.y));
        }

        static void AssertAlbumPhotoReturn(Fixture f,string photoId,Vector4 pose,float position)
        {
            f.Render();var view=Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");var scroll=Find<ScrollRect>("PlantAlbum.RecordsViewport");
            float expected=Mathf.Clamp(position,0,Mathf.Max(0,scroll.content.rect.height-scroll.viewport.rect.height));
            Assert(Screen(f.Ui)=="plant-photo:"+photoId&&view!=null&&Vector4.Distance(PhotoPose(view),pose)<.001f,
                "Returning from memory actions preserves this individual's rotation, elevation, zoom and leaf page.");
            Assert(Mathf.Abs(scroll.content.anchoredPosition.y-expected)<.5f,"Memory return restores the exact record reading offset, clamped only when a row was deleted.");
            AssertPhotoResources(1);
        }
        static void AlbumMemoryReturnFlow()
        {
            var seed=AlbumCollectionSeed();
            using(var f=new Fixture(320,568,1,seed,albumSeedTime))
            {
                var photo=OrderedPhotos(f.Service.Snapshot)[23];string photoId=photo.Id,plantId=photo.SourcePlantInstanceId;
                var records=PlantAlbumHistory.Records(f.Service.Snapshot,photo);string memoId=records.Last().Id;
                var memory=PlantAlbumHistory.Memory(f.Service.Snapshot,plantId,memoId);
                Assert(records.Length==45&&memory.Kind==MemoryRecordKind.Experience,"Memo return fixture has many independently saved records on existing natural leaves.");
                string recipe=PlantCodec.Encode(photo.Recipe),active=WeeklyPlants.Active(f.Service.Snapshot).Id;
                string growth=PlantCodec.Encode(f.Service.Snapshot.PracticeGrowthRecords);int coins=f.Service.CoinBalance;
                OpenAlbumFromHome(f);f.Click("PlantAlbum.NextPage");
                var grid=Find<ScrollRect>("PlantAlbum.Scroll");grid.verticalNormalizedPosition=0;f.Layout();
                f.ClickButton(Find<Button>("PlantAlbum.Photo."+photoId));f.Render();
                var view=Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");view.Rotate(67);view.SetZoom(.82f);SetPitch(view,-12);view.SetMemoryPage(2);f.Render();
                Vector4 pose=PhotoPose(view);Assert(view.MemoryPage==0&&view.MemoryPageCount==1,"Natural leaves keep every linked record in one view while preserving orbit and zoom.");
                var list=Find<ScrollRect>("PlantAlbum.RecordsViewport");list.verticalNormalizedPosition=0;f.Layout();
                float position=list.content.anchoredPosition.y;Assert(position>500,"Memory actions begin near the end of a long record list.");
                string before=StateCodec.Encode(f.Service.Snapshot);int writes=f.Store.Writes;
                f.ClickButton(Find<Button>("PlantAlbum.Record."+memoId));f.Click("GardenMemoPopup.Edit");
                Find<InputField>("PlantMemory.EditField.0").text="취소할 합성 변경";
                f.Click("PlantMemory.Cancel");AssertAlbumPhotoReturn(f,photoId,pose,position);
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Cancelling a memory edit preserves all source records and rewards.");

                f.ClickButton(Find<Button>("PlantAlbum.Record."+memoId));f.Click("GardenMemoPopup.Edit");
                Find<InputField>("PlantMemory.EditField.0").text="사진첩에서 수정한 합성 경험";
                var staleSave=Find<Button>("PlantMemory.Save").onClick;
                f.Store.Fail=true;f.Click("PlantMemory.Save");f.Store.Fail=false;
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes
                    &&Find<InputField>("PlantMemory.EditField.0").text=="사진첩에서 수정한 합성 경험"
                    &&!string.IsNullOrEmpty(Find<Text>("PlantMemory.Error").text),"Failed memory edit keeps unsaved input, saved data and reward state available for retry.");
                f.Click("PlantMemory.Save");AssertAlbumPhotoReturn(f,photoId,pose,position);
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot,plantId,memoId).Note.Contains("사진첩에서 수정한 합성 경험")
                    &&f.Store.Writes==writes+1,"Memory retry commits exactly one update to the chosen historical record.");
                before=StateCodec.Encode(f.Service.Snapshot);writes=f.Store.Writes;staleSave.Invoke();
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"A former memory-editor callback cannot save again after returning to the photo.");
                f.Capture("album-memo-edit-pose-restored");

                f.ClickButton(Find<Button>("PlantAlbum.Record."+memoId));f.Click("GardenMemoPopup.Delete");
                f.Click("PlantMemory.Cancel");AssertAlbumPhotoReturn(f,photoId,pose,position);
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"Cancelling deletion preserves the record and the exact view context.");
                f.ClickButton(Find<Button>("PlantAlbum.Record."+memoId));f.Click("GardenMemoPopup.Delete");
                var staleDelete=Find<Button>("PlantMemory.DeleteConfirm").onClick;
                f.Store.Fail=true;f.Click("PlantMemory.DeleteConfirm");f.Store.Fail=false;
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes
                    &&PlantAlbumHistory.MemoryRecord(f.Service.Snapshot,plantId,memoId)!=null,"Failed memory deletion loses neither text nor its linked historical plant.");
                f.Click("PlantMemory.DeleteConfirm");AssertAlbumPhotoReturn(f,photoId,pose,position);
                Assert(PlantAlbumHistory.MemoryRecord(f.Service.Snapshot,plantId,memoId)==null&&Find<Button>("PlantAlbum.Record."+memoId)==null
                    &&f.Store.Writes==writes+1,"Successful deletion removes precisely the selected record and its reading row.");
                before=StateCodec.Encode(f.Service.Snapshot);writes=f.Store.Writes;staleDelete.Invoke();
                Assert(StateCodec.Encode(f.Service.Snapshot)==before&&f.Store.Writes==writes,"A delayed delete callback cannot duplicate mutation after the viewer was rebuilt.");
                var state=f.Service.Snapshot;var retained=state.PlantCollection.Plants.Single(plant=>plant.Id==plantId).Memories.Single(item=>item.OrganId==memory.OrganId);
                Assert(retained.Kind==MemoryRecordKind.None&&retained.SlotIndex==memory.SlotIndex
                    &&PlantCodec.Encode(state.PlantPhotos.Single(item=>item.Id==photoId).Recipe)==recipe
                    &&WeeklyPlants.Active(state).Id==active&&state.Coins==coins&&PlantCodec.Encode(state.PracticeGrowthRecords)==growth,
                    "Editing and deleting preserve leaf geometry, exact plant appearance, active growth target, coins and growth receipts.");
                f.Capture("album-memo-delete-pose-restored");
                f.Click("PlantAlbum.DetailBack");f.Render();
                Assert(Find<Text>("PlantAlbum.PageNumber").text=="2 / 3"&&Find<ScrollRect>("PlantAlbum.Scroll").content.anchoredPosition.y>20,
                    "After memory mutations, album return still identifies the original scrolled collection page.");
                f.Ui.ShowFocusCourse();f.Render();
                Assert(GardenPlantPhotoView.ActiveViewCount==0&&GardenPlantPhotoView.OwnedTextureCount==0
                    &&GardenPlantPhotoView.SharedCameraCount==0&&GardenPlantPhotoView.OwnedEnvironmentMeshCount==0,
                    "The last photo/list exit releases all owned preview textures and studio geometry.");
            }
        }

        static T Studio<T>(string name) where T : class
        {
            var studio = typeof(GardenPlantPhotoView).GetField("studio", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            return (T)studio.GetType().GetField(name, Private).GetValue(studio);
        }
        static void SetPitch(GardenPlantPhotoView view, float angle)
        { typeof(GardenPlantPhotoView).GetField("pitch", Private).SetValue(view, angle); Assert(view.RenderNow(), "Render changed elevation."); }
        static PlantRecipe Mature(string identity, int primary, int secondary)
        {
            var recipe = PlantGenerator.Create("synthetic-memory-bounds", identity, 21, PlantGrowthMode.MissionCompletions);
            recipe.MeshVersion = PlantGeometry.CurrentMeshVersion; recipe.Counts[primary] = 14; recipe.Counts[secondary] += 7;
            for (int i = 0; i < 21; i++) recipe = PlantGenerator.Advance(recipe);
            return recipe;
        }
        static void PlantReflectionFlow(int width, int height)
        {
            using (var f = new Fixture(width, height, 2))
            {
                var photo = f.Service.Snapshot.PlantPhotos.Single();
                Assert(PlantGeometry.Build(photo.Recipe).Flowers.Count > 0, "The completed plant should have flowers.");
                f.ClickButton(f.Home.PlantSeedButton);
                f.Click("PlantReflection.Emotion.뿌듯함");
                Find<InputField>("PlantReflection.Note").text = "함께 자란 시간";
                f.Click("PlantReflection.Send");
                string saved = StateCodec.Encode(f.Service.Snapshot);
                f.Ui.ShowPlantPhoto(photo.Id); f.Render();
                var view = Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");
                Assert(view.GetComponentsInChildren<PrototypeMoodFace>(true).Length == 0
                    && view.transform.Find("PlantAlbum.FlowerReflection") == null, "The album preview must not add a flower badge or stem.");
                var note = Find<Text>("PlantAlbum.RecordNote.representative");
                var card = (RectTransform)note.transform.parent;
                var viewport = Find<ScrollRect>("PlantAlbum.RecordsViewport").viewport;
                Assert(card.GetComponent<Button>() == null && !GardenDetailSheet.IsOpen
                    && Find<Text>("PlantAlbum.RecordOpen.representative").text == "대표 감정"
                    && Find<Text>("PlantAlbum.RecordDate.representative").text == f.Clock.Now.ToString("yyyy.MM.dd")
                    && Find<Text>("PlantAlbum.RecordMood.representative").text == "뿌듯함" && note.text == "함께 자란 시간"
                    && Contains(f.Bounds(viewport), f.Bounds(card)),
                    "The original date, representative mood, and note should be visible without opening a separate detail.");
                var daily = f.Ui.GetComponentsInChildren<Button>(false).Single(b => b.name.StartsWith("PlantAlbum.Record.", StringComparison.Ordinal));
                Assert(!Overlap(f.Bounds(card), f.Bounds((RectTransform)daily.transform)), "The inline representative record overlaps the daily record.");
                Assert(StateCodec.Encode(f.Service.Snapshot) == saved, "Opening the album must not rewrite the reflection.");
                f.Capture("album-representative-record");
            }
        }

        static void StressRender()
        {
            using (var f = new Fixture(390, 844))
            {
                f.Home.navigation.ShowCourse(); f.Ui.ShowPlantPhoto(f.Service.Snapshot.PlantPhotos.Single().Id); f.Render();
                var view = Find<GardenPlantPhotoView>("PlantAlbum.DetailPreview");
                var leaves = Enumerable.Range(0, 60).Select(i => new PlantMemoryLeaf { OrganId = "stress/memory/" + i, Slot = i, Linked = i % 11 != 0 }).ToArray();
                int speciesIndex = 0;
                foreach (var species in PlantCatalog.All)
                {
                    var recipe = Mature("mature-" + species.Id, species.Primary, species.Secondary);
                    Assert(recipe.Mature && recipe.GrowthStep == 21 && recipe.MeshVersion == 6, "Stress fixture must use new 21-step v6 geometry.");
                    for (int page = 0; page < 3; page++)
                    {
                        view.Initialize(recipe, 1.9f, true, null, leaves, page); Assert(view.RenderNow(), "Render mature memory page.");
                        var geometry = Studio<ProceduralPlantView>("plant").Geometry;
                        AssertBareGeometry(recipe,geometry);
                        Assert(geometry.Organs.Count<=geometry.NaturalLeaves.Count&&geometry.Organs.All(organ=>organ.MemoryIds.Length==1),
                            "Each existing natural organ has one record without creating extra leaves.");
                        Assert(view.MemoryPage==0&&view.MemoryPageCount==1&&view.RenderedMemoIds.OrderBy(id=>id).SequenceEqual(
                            leaves.Where(l=>l.Linked).Reverse().Take(geometry.NaturalLeaves.Count).Select(l=>l.OrganId).OrderBy(id=>id)), "The most recent records occupy the available leaves regardless of old page arguments.");
                        AssertFrame(Studio<ProceduralPlantView>("plant"), Studio<Camera>("camera"));
                        if (speciesIndex == 0) f.Capture("mature-page-" + page);
                    }
                    speciesIndex++;
                }
                Assert(speciesIndex >= 6, "Species matrix was unexpectedly empty.");
                view.SetMemoryPage(99); Assert(view.MemoryPage == 0&&view.MemoryPageCount==1, "Natural leaves no longer hide records behind an upper page.");
                view.SetMemoryPage(-1); Assert(view.MemoryPage == 0, "Lower page bound was not clamped.");
                var sample = Mature("nature-repeatable", 0, 1);
                // Freeze the deliberately animated accent while comparing exact
                // environment/recipe pixels. Its changing frames are tested separately.
                bool previousReduced=FigmaMissionUi.ReducedMotion;FigmaMissionUi.ReducedMotion=true;
                try
                {
                view.Initialize(sample, 1.9f, true, null, leaves); view.RenderNow();
                string nature = view.EnvironmentKey; byte[] pixels = f.PhotoBytes(view);
                view.Rotate(87); view.SetZoom(.75f); view.RenderNow();
                Assert(view.EnvironmentKey == nature, "Orbit/zoom changed the saved environment identity.");
                view.ResetView(); view.RenderNow();
                Assert(pixels.SequenceEqual(f.PhotoBytes(view)), "Returning to the same recipe, time and angles changed the actual rendered photo.");
                }
                finally{FigmaMissionUi.ReducedMotion=previousReduced;}
                foreach (float angle in new[] { 0f, -15f, -30f, -85f })
                {
                    SetPitch(view, angle); Assert(Mathf.Abs(view.LastRenderedEnvironmentOpacity - GardenPlantPhotoView.EnvironmentOpacity(angle)) < .00001f,
                        "Low-angle environment did not apply its uniform fade.");
                    AssertFrame(Studio<ProceduralPlantView>("plant"), Studio<Camera>("camera"));
                    f.Capture("memory-low-angle-" + Math.Abs(angle));
                }
                Assert(GardenPlantPhotoView.SharedCameraCount == 1 && GardenPlantPhotoView.OwnedEnvironmentMeshCount <= 4,
                    "Memory pages created extra cameras or unbounded environment meshes.");
            }
        }
        static void AssertFrame(ProceduralPlantView plant, Camera camera)
        {
            foreach (var vertex in plant.Geometry.Vertices)
            {
                var viewport = camera.WorldToViewportPoint(plant.transform.TransformPoint(new Vector3((float)vertex.X, (float)vertex.Y, (float)vertex.Z)));
                Assert(viewport.z > 0 && viewport.x >= 0 && viewport.x <= 1 && viewport.y >= 0 && viewport.y <= 1,
                    "Plant or memory vertex is clipped at the default photo zoom: " + viewport);
            }
        }

        sealed class Fixture : IDisposable
        {
            public readonly GardenHomePresenter Home; public readonly WeekOneQuestDemo Ui;
            public readonly GardenStateService Service; public readonly Store Store = new Store(); public readonly Clock Clock = new Clock();
            public readonly Camera Camera; public readonly PrototypeGardenPreviewLayout Preview;
            readonly EventSystem events; readonly RenderTexture target; readonly int width, height;
            public Fixture(int width, int height, int compositionStage = 0, GardenState initialState = null, DateTimeOffset? instant = null)
            {
                this.width = width; this.height = height;
                if(instant.HasValue)Clock.Now=instant.Value;
                EditorSceneManager.OpenScene("Assets/Scenes/MockupMain.unity", OpenSceneMode.Single); AndroidPlatformBridge.UseMockProvider();
                if(initialState!=null)Store.Save(initialState);
                Service = new GardenStateService(Store, Clock, new DemoBalanceConfig { VisitorChancePercent = 0 }); Assert(Service.Open(), Service.LastError);
                if(compositionStage!=1)
                {
                    Complete(Service, "synthetic-basic", "course:P01"); Complete(Service, "synthetic-additional", "free-mission:M17");
                    Assert(Service.BeginDailyEmotion(Service.Snapshot.LastCycleId), Service.LastError);
                    Assert(Service.CompleteDailyEmotion(DailyEmotionPolicy.RecordId(Service.Snapshot.LastCycleId), "편안함", "합성 기억"), Service.LastError);
                    if(compositionStage==2)
                    {
                        var recipe=WeeklyPlants.Active(Service.Snapshot).Recipe;
                        int remaining=PlantGrowthSchedule.MissionTarget(recipe)-PlantGrowthSchedule.CompletedMissions(recipe);
                        for(int step=0;step<remaining;step++){Clock.Now=Clock.Now.AddDays(1);Complete(Service,"composition-growth-"+step,"free-mission:M17");}
                    }
                    else Assert(Service.SetPlantCompleted(WeeklyPlants.Active(Service.Snapshot).Id, true), Service.LastError);
                }
                Home = UnityEngine.Object.FindFirstObjectByType<GardenHomePresenter>(FindObjectsInactive.Include); Ui = Home.activity;
                Ui.Initialize(Service, true);
                // GardenHomePresenter is not ExecuteAlways: opening this scene
                // in edit mode never wires its real Awake-owned button listeners.
                // Refuse an already-awakened instance, then invoke that lifecycle
                // once; do not fabricate listeners or invoke it from Render.
                var didAwake=typeof(MonoBehaviour).GetProperty("didAwake",BindingFlags.Instance|BindingFlags.Public);
                Assert(!Application.isPlaying&&didAwake!=null&&!(bool)didAwake.GetValue(Home),
                    "Copied edit-mode presenter has not already received Unity Awake.");
                typeof(GardenHomePresenter).GetMethod("Awake",Private).Invoke(Home,null);
                Home.navigation.ShowIsland(); Home.RefreshFromState(); Home.ResetView();
                Camera = GameObject.Find("MockupCamera").GetComponent<Camera>(); Camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                foreach (var canvas in Resources.FindObjectsOfTypeAll<Canvas>().Where(c => c.gameObject.scene.IsValid() && c.isRootCanvas))
                { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = Camera; canvas.planeDistance = canvas == Home.homeCanvas ? .75f : 1; }
                target = new RenderTexture(width, height, 24); target.Create(); Camera.targetTexture = target; Camera.aspect = width / (float)height;
                Preview = Home.homeCanvas.GetComponentInChildren<PrototypeGardenPreviewLayout>(true);
                events = UnityEngine.Object.FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
                if (events == null) events = new GameObject("Synthetic memory event system", typeof(EventSystem)).GetComponent<EventSystem>();
                events.gameObject.SetActive(true);
                if (EventSystem.current == null) typeof(EventSystem).GetMethod("OnEnable", Private).Invoke(events, null);
                EventSystem.current = events; Render();
            }
            public void Layout()
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    foreach (var caster in Resources.FindObjectsOfTypeAll<GraphicRaycaster>().Where(c => c.isActiveAndEnabled))
                        if (!RaycasterManager.GetRaycasters().Contains(caster)) typeof(BaseRaycaster).GetMethod("OnEnable", Private).Invoke(caster, null);
                    foreach (var text in Resources.FindObjectsOfTypeAll<TMP_Text>().Where(t => t.gameObject.activeInHierarchy)) text.ForceMeshUpdate(false, true);
                    Canvas.ForceUpdateCanvases();
                    foreach (var fit in Resources.FindObjectsOfTypeAll<FigmaMissionCanvasFit>().Where(x => x.isActiveAndEnabled)) fit.Fit();
                    foreach (var page in Resources.FindObjectsOfTypeAll<FocusMobilePageLayout>().Where(x => x.isActiveAndEnabled)) page.Refresh();
                    foreach (var album in Resources.FindObjectsOfTypeAll<GardenPlantAlbumLayout>().Where(x => x.isActiveAndEnabled)) album.Refresh();
                    foreach (var detail in Resources.FindObjectsOfTypeAll<GardenPlantAlbumDetailLayout>().Where(x => x.isActiveAndEnabled)) detail.Refresh();
                    foreach (var popup in Resources.FindObjectsOfTypeAll<GardenMemoPopup>().Where(x => x.isActiveAndEnabled)) popup.Layout();
                    Canvas.ForceUpdateCanvases();
                }
                Camera.Render();
            }
            public void Render()
            {
                Layout(); Preview.Apply(); Home.gardenCamera.Render();
                foreach (var view in Resources.FindObjectsOfTypeAll<GardenPlantPhotoView>().Where(v => v.isActiveAndEnabled)) Assert(view.RenderNow(), "Visible photo render failed.");
                Layout();
            }
            public void PrepareCinematicCanvas(RawImage image)
            {
                // The production overlay uses the physical Screen. Batch mode has
                // no phone display, so render that same canvas through the fixture's
                // existing UI camera into the explicit portrait target. Do not call
                // Preview.Apply while the cinematic owns the garden camera pose.
                var canvas=image.GetComponentInParent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=Camera;canvas.planeDistance=.5f;
                Layout();
            }
            public void AssertCinematicShield(RawImage image)
            {
                Layout();var bounds=Bounds((RectTransform)image.transform);
                Assert(Mathf.Abs(bounds.xMin)<1&&Mathf.Abs(bounds.yMin)<1&&Mathf.Abs(bounds.width-width)<1&&Mathf.Abs(bounds.height-height)<1,
                    "The actual cinematic RawImage fills the explicit portrait canvas without uncovered edges.");
                foreach(var point in new[]{new Vector2(2,2),new Vector2(width-2,2),new Vector2(2,height-2),new Vector2(width-2,height-2),new Vector2(width*.5f,height*.5f)})
                    Assert(Pointer(point).pointerPressRaycast.gameObject==image.gameObject,
                        "The full-screen garden image consumes corner and center input before ordinary UI can receive it.");
            }
            public int VisibleMemoryRevealPixels()
            {
                var texture=Home.gardenCamera.targetTexture;
                var renderers=Home.gardenVisuals.GetComponentsInChildren<Renderer>(true).Where(item=>
                    item.name=="Memory leaf reveal highlight"||item.name=="Memory leaf reveal falling light")
                    .ToDictionary(item=>item,item=>item.enabled);
                Assert(renderers.Count==2,"The sampled reveal owns only its leaf overlay and sky particle renderer.");
                Home.gardenCamera.Render();var withLight=ReadPixels(texture);Color32[] withoutLight;
                try{foreach(var renderer in renderers.Keys)renderer.enabled=false;Home.gardenCamera.Render();withoutLight=ReadPixels(texture);}
                finally{foreach(var renderer in renderers)renderer.Key.enabled=renderer.Value;Home.gardenCamera.Render();}
                int changed=0;
                for(int i=0;i<withLight.Length;i++)if(Math.Abs(withLight[i].r-withoutLight[i].r)>1
                    ||Math.Abs(withLight[i].g-withoutLight[i].g)>1||Math.Abs(withLight[i].b-withoutLight[i].b)>1)changed++;
                return changed;
            }
            public Rect Bounds(RectTransform rect)
            {
                var corners = new Vector3[4]; rect.GetWorldCorners(corners);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(Camera, corners[0]), b = RectTransformUtility.WorldToScreenPoint(Camera, corners[2]);
                return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
            }
            Vector2 Center(RectTransform rect) => RectTransformUtility.WorldToScreenPoint(Camera, rect.TransformPoint(rect.rect.center));
            public Rect ProjectBounds(RawImage image,Camera view,IEnumerable<Vector3> vertices)
            {
                var rect=(RectTransform)image.transform;var uv=image.uvRect;
                var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);var max=new Vector2(float.NegativeInfinity,float.NegativeInfinity);int count=0;
                foreach(var world in vertices)
                {
                    var viewport=view.WorldToViewportPoint(world);Assert(viewport.z>0,"Visible mesh is in front of the garden camera.");
                    var local=rect.rect.min+Vector2.Scale(new Vector2((viewport.x-uv.x)/uv.width,(viewport.y-uv.y)/uv.height),rect.rect.size);
                    var point=RectTransformUtility.WorldToScreenPoint(Camera,rect.TransformPoint(local));min=Vector2.Min(min,point);max=Vector2.Max(max,point);count++;
                }
                Assert(count>0,"Projected geometry has vertices.");return Rect.MinMaxRect(min.x,min.y,max.x,max.y);
            }
            public void AssertButtonHit(Button button, Vector2? point = null)
            {
                var data=Pointer(point ?? Center((RectTransform)button.transform));
                Assert(data.pointerPressRaycast.gameObject.GetComponentInParent<Button>()==button,"Actual pointer target is unobscured: "+button.name);
            }
            public void ClickButton(Button button)
            {
                Assert(button!=null&&button.IsActive()&&button.IsInteractable(),"Actual home button is enabled.");Layout();
                var data=Pointer(Center((RectTransform)button.transform));
                Assert(data.pointerPressRaycast.gameObject.GetComponentInParent<Button>()==button,"Actual home click is unobscured: "+button.name);
                ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerDownHandler);ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerClickHandler);report.clicks++;Layout();
            }
            static Color32[] ReadPixels(RenderTexture source)
            {
                var prior=RenderTexture.active;var image=new Texture2D(source.width,source.height,TextureFormat.RGB24,false);
                try{RenderTexture.active=source;image.ReadPixels(new Rect(0,0,source.width,source.height),0,0);image.Apply();return image.GetPixels32();}
                finally{RenderTexture.active=prior;UnityEngine.Object.DestroyImmediate(image);}
            }
            public int VisiblePlantPixels()
            {
                var target=Home.gardenCamera.targetTexture;var renderers=Home.ProceduralPlant.GetComponentsInChildren<Renderer>(false).Where(item=>item.enabled).ToArray();
                Assert(renderers.Length>0,"Actual plant has an enabled renderer.");var withPlant=ReadPixels(target);Color32[] withoutPlant;
                try{foreach(var item in renderers)item.enabled=false;Home.gardenCamera.Render();withoutPlant=ReadPixels(target);}
                finally{foreach(var item in renderers)item.enabled=true;Home.gardenCamera.Render();}
                int changed=0;
                for(int i=0;i<withPlant.Length;i++)if(Math.Abs(withPlant[i].r-withoutPlant[i].r)>8||Math.Abs(withPlant[i].g-withoutPlant[i].g)>8||Math.Abs(withPlant[i].b-withoutPlant[i].b)>8)changed++;
                return changed;
            }
            public int VisibleGlowPixels(NaturalMemoryLeafGlow glow)
            {
                var texture=Home.gardenCamera.targetTexture;
                glow.Sample(.95f);Home.gardenCamera.Render();var withGlow=ReadPixels(texture);Color32[] withoutGlow;
                try{glow.SetSuspended(true);Home.gardenCamera.Render();withoutGlow=ReadPixels(texture);}
                finally{glow.SetSuspended(false);glow.Sample(.95f);Home.gardenCamera.Render();}
                int changed=0;
                for(int i=0;i<withGlow.Length;i++)if(Math.Abs(withGlow[i].r-withoutGlow[i].r)>1
                    ||Math.Abs(withGlow[i].g-withoutGlow[i].g)>1||Math.Abs(withGlow[i].b-withoutGlow[i].b)>1)changed++;
                return changed;
            }
            public Vector2 LeafPoint(ProceduralPlantView plant, Camera camera, RawImage image, Func<Vector2, bool> picker)
            {
                var data = plant.Geometry; var rect = (RectTransform)image.transform; var uv = image.uvRect;
                foreach (var organ in data.Organs.Where(o => o.Selectable))
                    for (int triangle = organ.FirstTriangle; triangle < organ.FirstTriangle + organ.TriangleCount; triangle++)
                    {
                        var a = data.Vertices[triangle * 3]; var b = data.Vertices[triangle * 3 + 1]; var c = data.Vertices[triangle * 3 + 2];
                        var localCenter = new Vector3((float)(a.X + b.X + c.X) / 3, (float)(a.Y + b.Y + c.Y) / 3, (float)(a.Z + b.Z + c.Z) / 3);
                        var viewport = camera.WorldToViewportPoint(plant.transform.TransformPoint(localCenter));
                        if (viewport.z <= 0 || viewport.x < 0 || viewport.x > 1 || viewport.y < 0 || viewport.y > 1) continue;
                        var local = rect.rect.min + Vector2.Scale(new Vector2((viewport.x - uv.x) / uv.width, (viewport.y - uv.y) / uv.height), rect.rect.size);
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(Camera, rect.TransformPoint(local));
                        if (!picker(point)) continue;
                        var hits = Hits(point); if (hits.Count > 0 && hits[0].gameObject == image.gameObject) return point;
                    }
                throw new InvalidOperationException("No actually visible linked leaf point reaches the RawImage and picker: " + image.name);
            }
            List<RaycastResult> Hits(Vector2 point)
            { var hits = new List<RaycastResult>(); events.RaycastAll(new PointerEventData(events) { position = point }, hits); report.raycasts++; return hits; }
            PointerEventData Pointer(Vector2 point)
            {
                var hits = Hits(point); Assert(hits.Count > 0, "No actual canvas raycast at " + point);
                return new PointerEventData(events) { pointerId = -1, position = point, pressPosition = point,
                    button = PointerEventData.InputButton.Left, pointerPressRaycast = hits[0], pointerCurrentRaycast = hits[0], eligibleForClick = true, useDragThreshold = true };
            }
            public void Tap(RawImage image, Vector2 point)
            {
                var data = Pointer(point); Assert(data.pointerPressRaycast.gameObject == image.gameObject, "Memory surface is not the top UI hit.");
                ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.pointerDownHandler); ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.pointerUpHandler);
                report.clicks++; Layout();
            }
            public void Drag(RawImage image, Vector2 point)
            {
                var data = Pointer(point); ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.pointerDownHandler);
                data.dragging = true; data.eligibleForClick = false; ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.beginDragHandler);
                data.position = point + new Vector2(34, 13); data.delta = new Vector2(34, 13); ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.dragHandler);
                data.position = point; data.delta = new Vector2(-34, -13); ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.pointerUpHandler); ExecuteEvents.Execute(image.gameObject, data, ExecuteEvents.endDragHandler); Layout();
            }
            public void Click(string name)
            {
                Layout(); var button = Find<Button>(name); Assert(button != null && button.IsInteractable(), "Missing interactive button: " + name);
                var scroll = button.GetComponentInParent<ScrollRect>();
                if (scroll != null)
                {
                    // Reveal through the actual scroll viewport, without moving controls.
                    for (int i = 0; i <= 20; i++)
                    {
                        scroll.verticalNormalizedPosition = 1 - i / 20f; Layout();
                        var hits = Hits(Center((RectTransform)button.transform));
                        if (hits.Count > 0 && (hits[0].gameObject == button.gameObject || hits[0].gameObject.transform.IsChildOf(button.transform))) break;
                    }
                }
                var data = Pointer(Center((RectTransform)button.transform));
                Assert(data.pointerPressRaycast.gameObject == button.gameObject || data.pointerPressRaycast.gameObject.transform.IsChildOf(button.transform), "Button is obscured: " + name);
                ExecuteEvents.Execute(button.gameObject, data, ExecuteEvents.pointerDownHandler); ExecuteEvents.Execute(button.gameObject, data, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(button.gameObject, data, ExecuteEvents.pointerClickHandler); report.clicks++; Layout();
            }
            public byte[] PhotoBytes(GardenPlantPhotoView view) => Pixels((RenderTexture)view.GetComponent<RawImage>().texture);
            static byte[] Pixels(RenderTexture source)
            {
                var prior = RenderTexture.active; var image = new Texture2D(source.width, source.height, TextureFormat.RGB24, false);
                try { RenderTexture.active = source; image.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0); image.Apply(); return image.EncodeToPNG(); }
                finally { RenderTexture.active = prior; UnityEngine.Object.DestroyImmediate(image); }
            }
            public void Capture(string name)
            { Layout(); string file = name + "-" + width + "x" + height + ".png"; File.WriteAllBytes(Path.Combine(output, file), Pixels(target)); report.captures.Add(file); }
            public void Dispose()
            {
                GardenMemoPopup.TryCloseOpen(); Camera.targetTexture = null; target.Release(); UnityEngine.Object.DestroyImmediate(target);
                // Runtime-only components do not receive OnDestroy in EditMode; this
                // is fixture cleanup, not a substitute for the photo lifecycle test.
                if (Home.ProceduralPlant != null) typeof(ProceduralPlantView).GetMethod("OnDestroy", Private).Invoke(Home.ProceduralPlant, null);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); Service.Dispose();
            }
        }
    }
}
