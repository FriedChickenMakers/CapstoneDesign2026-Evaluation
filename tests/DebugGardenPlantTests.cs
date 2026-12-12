using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.LocalState;

class DebugGardenPlantTests
{
    sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
    }
    sealed class Store : IStateStore
    {
        public string Xml;
        public bool Fail;
        public GardenState Load() => Xml == null ? null : StateCodec.Decode(Xml);
        public void Save(GardenState value)
        {
            if (Fail) throw new IOException("Synthetic write failure");
            Xml = StateCodec.Encode(value);
        }
    }
    static int checks;
    static void Check(bool value, string description)
    {
        if (!value) throw new Exception(description);
        checks++;
    }
    static void Main()
    {
        var store = new Store();
        using (var service = new GardenStateService(store, new Clock(), new DemoBalanceConfig()))
        {
            Check(service.Open(), "Open");
            Check(service.RefreshCycle(null), "Cycle");
            Check(service.SaveDebugDailyLeaf(service.CurrentCycleId, "편안함", "source memory"), service.LastError);
            string canonical = StateCodec.Encode(service.Snapshot);
            Func<DebugGardenPlant> current = () => DebugGardenPlant.For(service.Snapshot);
            var seed = current();
            Check(service.AddDebugPlantLeaf(seed, "first"), service.LastError);
            Check(!service.AddDebugPlantLeaf(seed, "double tap"), "Reject stale save");
            Check(!service.AddDebugPlantLeaf(current(), "duplicate"), "One record per stage");
            Check(service.AdvanceDebugPlant(current()), service.LastError);
            Check(service.AddDebugPlantLeaf(current(), "second"), service.LastError);
            string beforeFailure = store.Xml;
            store.Fail = true;
            Check(!service.AdvanceDebugPlant(current()), "Fail write");
            store.Fail = false;
            Check(StateCodec.Encode(service.Snapshot) == beforeFailure, "Failed write rolls back");
            while (PlantGrowthSchedule.CompletedMissions(current().Recipe) < 5)
                Check(service.AdvanceDebugPlant(current()), service.LastError);
            var differentiated = current();
            var originalGeometry = PlantCodec.Encode(differentiated.Recipe);
            Check(service.SelectDebugPlant(differentiated, differentiated.Recipe.SpeciesId), service.LastError);
            Check(PlantCodec.Encode(current().Recipe) == originalGeometry, "Reselecting the current species preserves its exact geometry");
            var historical = service.Snapshot;
            historical.DebugPlant = null;
            WeeklyPlants.Active(historical).RenderScale = 2.5f;
            Check(Math.Abs(WeeklyPlants.Active(DebugGardenPlant.For(historical).Project(historical)).RenderScale - 2.5f) < .0001f,
                "Keep historical scale at the original stage");
            var beforeSwap = current();
            foreach (var species in PlantCatalog.All)
            {
                Check(service.SelectDebugPlant(current(), species.Id), service.LastError);
                var p = current();
                Check(p.Recipe.BaseSeed == beforeSwap.Recipe.BaseSeed && p.Recipe.GrowthStep == beforeSwap.Recipe.GrowthStep
                    && p.Recipe.SpeciesId == species.Id && p.Leaves.Count == 2, "Preserve seed, stage and records");
                var view = p.Project(service.Snapshot);
                var records = WeeklyPlants.Active(view).Memories.Select(m => PlantAlbumHistory.MemoryRecord(view,p.SourceId,m.OrganId).Note).ToArray();
                Check(records.SequenceEqual(new[]{"source memory","first","second"}), "Preserve source and both new records");
                Check(PlantMemoryGeometry.Build(p.Recipe,PlantAlbumHistory.Leaves(view,p.SourceId)).Organs.Any(), "Pickable leaf geometry");
            }
            while (!current().Recipe.Mature) Check(service.AdvanceDebugPlant(current()), service.LastError);
            Check(!service.AdvanceDebugPlant(current()), "Final stage cannot overflow");
            Check(service.SelectDebugPlant(current(), "species:sunflower"), service.LastError);
            Check(current().Recipe.Mature && current().Leaves.Count == 2, "Mature swap");
            var normal = service.Snapshot;
            normal.DebugPlant = null;
            Check(StateCodec.Encode(normal) == canonical, "Actual garden, missions and wallet are unchanged");
        }
        using (var reopened = new GardenStateService(store, new Clock(), new DemoBalanceConfig()))
        {
            Check(reopened.Open(), reopened.LastError);
            var restored = DebugGardenPlant.For(reopened.Snapshot);
            Check(restored.Recipe.Mature && restored.Recipe.SpeciesId == "species:sunflower" && restored.Leaves.Last().Note == "second", "XML restart");
            Check(!reopened.SelectDebugPlant(restored, "invalid"), "Unknown species cannot replace current preview");
            store.Fail=true;
            Check(!reopened.ArchiveDebugPlant(restored,"기쁨","demo"),"Archive failure is retryable");
            store.Fail=false;
            Check(reopened.ArchiveDebugPlant(restored,"기쁨","demo"),reopened.LastError);
            Check(!reopened.ArchiveDebugPlant(restored,"기쁨","duplicate"),"Stale send cannot duplicate a photo");
            var albumView=StateCodec.Decode(store.Xml);
            Check(albumView.PlantPhotos.Count==0 && albumView.DebugPlantAlbum.Count==1 && !albumView.PlantAppearance.IsArchived,"Only demo is archived after reload");
            var archived=albumView.DebugPlantAlbum.Single();
            archived.AppendToAlbumView(albumView);
            var photo=albumView.PlantPhotos.Single();
            var records=PlantAlbumHistory.Records(albumView,photo);
            Check(photo.Reflection.Note=="demo" && records.Length==3 && records.Any(m=>m.Note=="second") && records.Any(m=>m.Note=="source memory"),"Album retains reflection, source and demo leaves");
            restored=DebugGardenPlant.For(reopened.Snapshot);
            Check(restored.Archived && !reopened.AddDebugPlantLeaf(restored,"late") && !GardenPlantVisuals.HasCurrentPlant(restored.Project(reopened.Snapshot)),"Archived preview leaves an empty demo planter");
            Check(reopened.RestartDebugPlant(restored, "species:lavender"), reopened.LastError);
            var fresh = DebugGardenPlant.For(reopened.Snapshot);
            Check(fresh.Recipe.GrowthStep == 0 && fresh.Recipe.SeedSpeciesId == "species:lavender" && WeeklyPlants.Active(fresh.Project(reopened.Snapshot)).Memories.Count == 0, "Fresh seed");
            Check(WeeklyPlants.Active(reopened.Snapshot).Memories.Count == 1, "Real leaf retained on preview restart");
            Check(reopened.AddDebugPlantLeaf(fresh, "", "기쁨"), "Mood-only leaf");
            var mood = DebugGardenPlant.For(reopened.Snapshot);
            var roundTrip = DebugGardenPlant.For(StateCodec.Decode(store.Xml));
            Check(roundTrip.Matches(mood) && roundTrip.Leaves.Single().Mood == "기쁨", "XML preserves mood and preview revision");
            roundTrip.Generation = Guid.NewGuid().ToString("N");
            Check(!reopened.AdvanceDebugPlant(roundTrip), "Identical step and revision from a different preview are rejected");
            Check(WeeklyPlants.Active(mood.Project(reopened.Snapshot)).Memos.Single().Mood == "기쁨", "Mood preserved for leaf display");
            Func<DebugGardenPlant> nextPreview=()=>DebugGardenPlant.For(reopened.Snapshot);
            while (!nextPreview().Recipe.Mature) Check(reopened.AdvanceDebugPlant(nextPreview()),reopened.LastError);
            Check(reopened.ArchiveDebugPlant(nextPreview(),"기쁨","second photo"),reopened.LastError);
            var both=StateCodec.Decode(store.Xml);
            foreach (var item in both.DebugPlantAlbum) item.AppendToAlbumView(both);
            Check(both.PlantPhotos.Count==2 && both.PlantPhotos[0].Id!=both.PlantPhotos[1].Id,"Distinct photos after a repeated rehearsal");
            Check(PlantAlbumHistory.Records(both,both.PlantPhotos[0]).Length==3
                && PlantAlbumHistory.Records(both,both.PlantPhotos[1]).Single().Mood=="기쁨","Each photo retains only its own leaves across restarts");
            Check(reopened.DebugClearPlant("synthetic-archive", reopened.CurrentPlantInstanceId), reopened.LastError);
            Check(reopened.Snapshot.DebugPlant == null, "Archived source retires its private preview");
            var empty = DebugGardenPlant.For(reopened.Snapshot);
            Check(empty.FromEmpty && empty.Leaves.Count == 0 && empty.Recipe.GrowthStep == 0, "Empty planter starts an independent preview");
            Check(!reopened.AdvanceDebugPlant(mood), "Old command cannot grow the replacement");
            Check(reopened.SelectDebugPlant(empty, "species:daisy"), reopened.LastError);
            Check(!GardenPlantVisuals.HasCurrentPlant(reopened.Snapshot), "Preview cannot plant in real empty pot");
        }
        using (var shop = new GardenStateService(new Store(),new Clock(),new DemoBalanceConfig()))
        {
            Check(shop.Open() && shop.AddTestCoins(),"Fund synthetic garden");
            const string bed="environment:E01", rest="environment:E02";
            while(shop.CoinBalance < shop.EnvironmentPrice(bed)+shop.EnvironmentPrice(rest)) Check(shop.AddTestCoins(),shop.LastError);
            int start=shop.CoinBalance;
            Check(shop.PurchaseEnvironment("buy-a",bed,"left") && shop.SellDebugFurniture("sale-a",bed),shop.LastError);
            Check(shop.CoinBalance==start && !shop.Snapshot.Environments.Any(),"Exactly one refund");
            Check(shop.PurchaseEnvironment("buy-b",bed,"left") && shop.SellDebugFurniture("sale-a",bed) && shop.Snapshot.Environments.Count==1,"A stale sale cannot remove the repurchase");
            Check(shop.PurchaseEnvironment("buy-c",rest,"right"),shop.LastError);
            while(shop.CoinBalance < shop.EnvironmentPrice("environment:E04")) Check(shop.AddTestCoins(),shop.LastError);
            Check(shop.PurchaseEnvironment("buy-legacy","environment:E04","legacy-slot"),shop.LastError);
            var before=shop.Snapshot;
            Check(shop.ClearDebugFurniture() && shop.ClearDebugFurniture(),shop.LastError);
            before.Environments.Clear();
            Check(StateCodec.Encode(before)==StateCodec.Encode(shop.Snapshot),"Reset changes only furniture placements");
        }
        CheckFileRecoveryAndDeletion();
        CheckHistoricalLavender();
        Console.WriteLine("Debug garden plant checks passed: " + checks);
    }
    static void CheckFileRecoveryAndDeletion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "plant-demo-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "garden.xml");
            using (var file = new FileStateStore(path))
            using (var service = new GardenStateService(file, new Clock(), new DemoBalanceConfig()))
            {
                Check(service.Open(), service.LastError);
                Func<DebugGardenPlant> current = () => DebugGardenPlant.For(service.Snapshot);
                Check(service.AddDebugPlantLeaf(current(), "synthetic-private-demo"), service.LastError);
                Check(service.AdvanceDebugPlant(current()), service.LastError);
                var ordinary = service.Snapshot;
                ordinary.DebugPlant = null;
                string normal = StateCodec.Encode(ordinary);
                foreach (var field in new[]{"Recipe", "Revision", "Attachment"})
                {
                    var doc = new System.Xml.XmlDocument();
                    doc.LoadXml(StateCodec.Encode(service.Snapshot));
                    var element = doc.SelectSingleNode("//DebugPlant//" + field);
                    if (field == "Revision") element.InnerText = "bad integer";
                    else element.ParentNode.RemoveChild(element);
                    Check(StateCodec.Encode(StateCodec.Decode(doc.OuterXml)) == normal, "Corrupt preview " + field + " is isolated");
                }
                Check(File.ReadAllText(path + ".bak").Contains("synthetic-private-demo"), "Previous file contains the synthetic leaf");
                Check(service.RestartDebugPlant(current(), "species:lavender"), service.LastError);
                Check(!File.Exists(path+".bak") && !File.ReadAllText(path).Contains("synthetic-private-demo"), "Restart removes preview text from primary and backup");
                Check(current().Recipe.MeshVersion == PlantGeometry.CurrentMeshVersion, "New preview uses current geometry");
                Check(service.AdvanceDebugPlant(current()) && service.AddDebugPlantLeaf(current(), "sprout"), service.LastError);
                var view = current().Project(service.Snapshot);
                Check(PlantMemoryGeometry.Build(current().Recipe, PlantAlbumHistory.Leaves(view,current().SourceId)).Organs.Count == 1,
                    "First new growth has a renderable memory");
            }
        }
        finally { Directory.Delete(directory,true); }
    }

    static void CheckHistoricalLavender()
    {
        // A historical 21-step schedule with a dense flower profile has the highest mesh cost.
        var historical = PlantGenerator.Create("synthetic-dense-2", "legacy-plant", 21, PlantGrowthMode.MissionCompletions);
        historical.MeshVersion = PlantGeometry.CurrentMeshVersion;
        historical.Counts = new[]{0,0,0,20,0,20};
        var preview = new DebugGardenPlant { SourceId = historical.InstanceId, Recipe = historical };
        preview.SelectSpecies("synthetic-dense-2", "species:lavender");
        while (!preview.Recipe.Mature) preview.Grow();
        Check(preview.Recipe.GrowthScheduleVersion == 0 && preview.Recipe.GrowthStep == 21, "Complete historical schedule");
        Check(preview.Recipe.Heads.Sum(h => h.Florets) <= 25 && PlantGeometry.Build(preview.Recipe).TriangleCount <= 8000,
            "Historical preview lavender stays within renderer budget");
    }

}
