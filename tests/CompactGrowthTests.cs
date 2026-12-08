using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime.LocalState;

// Synthetic stores only: ten earned growth events, twenty-one visual samples.
static class CompactGrowthTests
{
    static readonly int[] Visual = { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 21 };
    static readonly PlantMemoryLeaf[] Memories = Enumerable.Range(0, 21)
        .Select(i => new PlantMemoryLeaf { OrganId = "synthetic-compact-memory-" + i, Slot = i, Linked = true }).ToArray();
    static int checks, paths, maximumTriangles, maximumTrianglesWithMemories;
    sealed class Clock : IClock
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-11-16T10:00:00Z");
        public DateTimeOffset UtcNow => Now;
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
    }
    sealed class Store : IStateStore
    {
        public GardenState State;
        public bool Fail;
        public int Saves;
        public GardenState Load() => State == null ? null : StateCodec.Clone(State);
        public void Save(GardenState candidate)
        {
            if (Fail) throw new IOException("Synthetic compact growth save failure.");
            State = StateCodec.Clone(candidate); Saves++;
        }
    }
    static void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
    static void Reject(Action action, string message)
    {
        bool rejected = false;
        try { action(); }
        catch (ArgumentException) { rejected = true; }
        catch (InvalidOperationException) { rejected = true; }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, message);
    }
    static GardenStateService Open(Store store, Clock clock)
    {
        var service = new GardenStateService(store, clock, new DemoBalanceConfig());
        Check(service.Open(), "Open compact fixture: " + service.LastError); return service;
    }
    static string Saved(GardenStateService service) => StateCodec.Encode(service.Snapshot);
    static PlantRecipe Seed(string species, int category)
    {
        var recipe = PlantGenerator.Create("synthetic-compact-owner", "synthetic-compact-" + species + "-" + category,
            21, PlantGrowthMode.MissionCompletions, species, 1);
        recipe.MeshVersion = PlantGeometry.CurrentMeshVersion; return recipe;
    }
    static void Geometry(PlantRecipe recipe, string context)
    {
        PlantGenerator.Validate(recipe); var mesh = PlantGeometry.Build(recipe);
        maximumTriangles = Math.Max(maximumTriangles, mesh.TriangleCount);
        Check(mesh.TriangleCount > 0 && mesh.TriangleCount <= 8000 && mesh.Vertices.All(v => PlantGenerator.InEnvelope(v)),
            "Mesh budget/envelope: " + context);
        Check(mesh.Normals.Count == mesh.Vertices.Count && mesh.Normals.All(n => Math.Abs(n.Length - 1) < 1e-8),
            "Invalid normals: " + context);
        var withMemories = PlantMemoryGeometry.Build(recipe, Memories);
        maximumTrianglesWithMemories = Math.Max(maximumTrianglesWithMemories, withMemories.TriangleCount);
        Check(withMemories.TriangleCount == mesh.TriangleCount && withMemories.Organs.Count <= mesh.NaturalLeaves.Count
            && withMemories.Organs.SelectMany(o=>o.MemoryIds).Count()==Math.Min(Memories.Length,mesh.NaturalLeaves.Count)
            && withMemories.Vertices.SequenceEqual(mesh.Vertices)&&withMemories.Normals.SequenceEqual(mesh.Normals)
            && withMemories.Colors.SequenceEqual(mesh.Colors),
            "Natural memory allocation violated leaf capacity or changed the growing plant geometry: " + context);
    }
    static void EverySpeciesAndProfile()
    {
        foreach (var species in PlantCatalog.All) for (int category = 0; category < 6; category++)
        {
            var recipe = Seed(species.Id, category); string context = species.Id + "/" + category;
            Check(recipe.GrowthScheduleVersion == 1 && PlantGrowthSchedule.MissionTarget(recipe) == 10
                && recipe.MaxGrowthSteps == 21 && recipe.GrowthStep == 0, "New schedule missing: " + context);
            Geometry(recipe, context + "/seed");
            for (int mission = 1; mission <= 10; mission++)
            {
                var before = PlantCodec.Clone(recipe);
                var candidate = PlantCodec.Clone(recipe); candidate.Counts[category]++;
                string originalCandidate = PlantCodec.Encode(candidate);
                recipe = PlantGenerator.AdvanceMission(candidate);
                Check(PlantCodec.Encode(candidate) == originalCandidate, "Mission advance mutated its input.");
                Check(recipe.GrowthStep == Visual[mission] && PlantGrowthSchedule.CompletedMissions(recipe) == mission
                    && PlantGrowthSchedule.VisualStepForMission(recipe, mission) == Visual[mission]
                    && PlantGrowthSchedule.IsStableStep(recipe), "Wrong endpoint: " + context + "/" + mission);
                Check(recipe.Counts.Sum() == mission && recipe.Counts[category] == mission && recipe.Mature == (mission == 10),
                    "Visual frames counted as activities or completed too soon: " + context + "/" + mission);
                Check(PlantGenerator.SpeciesFor(recipe) == species.Id, "Selected kind changed.");
                if (mission < 4) Check(recipe.SpeciesId == null, "Differentiation before fourth real activity.");
                if (mission == 4) Check(recipe.SpeciesId == species.Id && recipe.LockedProfile.SequenceEqual(PlantMath.Profile(recipe.Counts)),
                    "Four-activity differentiation failed or used inflated profile data.");
                string savedBefore = PlantCodec.Encode(before), savedAfter = PlantCodec.Encode(recipe);
                var frames = PlantGenerator.GrowthFrames(before, recipe).ToArray();
                Check(frames.Select(f => f.GrowthStep).SequenceEqual(Enumerable.Range(Visual[mission - 1] + 1, Visual[mission] - Visual[mission - 1])),
                    "Intermediate sample dropped/duplicated: " + context + "/" + mission);
                foreach (var frame in frames)
                {
                    Check(frame.InstanceId == recipe.InstanceId && frame.BaseSeed == recipe.BaseSeed && frame.SeedSpeciesId == species.Id
                        && frame.Counts.SequenceEqual(recipe.Counts), "Animation fabricated an individual or activity.");
                    Geometry(frame, context + "/frame-" + frame.GrowthStep);
                }
                Check(PlantCodec.Encode(frames.Last()) == savedAfter && PlantCodec.Encode(before) == savedBefore
                    && PlantCodec.Encode(recipe) == savedAfter, "Animation changed before/after data or produced a different endpoint.");
                frames.Last().Counts[category]++;
                Check(PlantCodec.Encode(recipe) == savedAfter, "Animation shares a mutable recipe with saved state.");
                var restored = PlantCodec.Decode<PlantRecipe>(savedAfter);
                Check(PlantCodec.Encode(restored) == savedAfter && PlantCodec.Encode(GardenPlantVisuals.CopyRecipe(recipe)) == savedAfter,
                    "Serialization/copy lost compact schedule.");
                recipe = restored;
            }
            Reject(() => PlantGenerator.AdvanceMission(recipe), "Eleventh growth accepted.");
            paths++;
        }
    }
    static void InvalidAndHistoricalRecipes()
    {
        Reject(() => PlantGenerator.Create("synthetic", "wrong-target", 12, PlantGrowthMode.MissionCompletions, null, 1), "Wrong visual target accepted.");
        Reject(() => PlantGenerator.Create("synthetic", "wrong-mode", 21, PlantGrowthMode.NutrientPurchases, null, 1), "Wrong mode accepted.");
        Reject(() => PlantGenerator.Create("synthetic", "wrong-version", 21, PlantGrowthMode.MissionCompletions, null, 2), "Unknown schedule accepted.");
        foreach (int maximum in new[] { 12, 21 })
        {
            var old = PlantGenerator.Create("synthetic-legacy", "synthetic-old-" + maximum, maximum, PlantGrowthMode.MissionCompletions);
            old.MeshVersion = PlantGeometry.CurrentMeshVersion;
            if (maximum == 12) old.Counts = new[] { 4, 0, 0, 0, 0, 2 };
            string oldXml = PlantCodec.Encode(old);
            Check(old.GrowthScheduleVersion == 0 && !oldXml.Contains("GrowthScheduleVersion")
                && PlantGrowthSchedule.MissionTarget(old) == maximum, "Historical XML or target changed.");
            for (int stage = 1; stage <= maximum; stage++)
            {
                old.Counts[0]++;
                var expected = PlantGenerator.Advance(old);
                var actual = PlantGenerator.AdvanceMission(PlantCodec.Decode<PlantRecipe>(PlantCodec.Encode(old)));
                Check(PlantCodec.Encode(expected) == PlantCodec.Encode(actual) && actual.GrowthStep == stage
                    && PlantGrowthSchedule.CompletedMissions(actual) == stage, "Historical continuation changed.");
                old = actual;
            }
        }
        var compact = Seed(PlantCatalog.All[0].Id, 0); compact.Counts[0]++;
        var endpoint = PlantGenerator.AdvanceMission(compact);
        var wrongPlant = PlantCodec.Clone(endpoint); wrongPlant.InstanceId = "synthetic-other-individual";
        Reject(() => PlantGenerator.GrowthFrames(compact, wrongPlant).ToArray(), "Animation accepted unrelated individuals.");
    }
    static void BeginAdditional(GardenStateService service, string id)
    {
        Check(service.RefreshCycle(null) && service.BeginSession(id, "free-mission:M17", 0) && service.StartSession(id),
            "Begin compact mission: " + service.LastError);
    }
    static void SavedTransactionsAndFinalRestart()
    {
        var store = new Store(); var clock = new Clock(); string finalSaved, sourceId;
        using (var service = Open(store, clock))
        {
            Check(service.Snapshot.PlantAppearance.Recipe.GrowthScheduleVersion == 1, "Fresh installation did not create new schedule.");
            sourceId = service.CurrentPlantInstanceId;
            for (int mission = 1; mission <= 10; mission++)
            {
                string id = "synthetic-compact-practice-" + mission; BeginAdditional(service, id);
                var before = service.Snapshot; string durable = StateCodec.Encode(store.State); int saves = store.Saves;
                if (mission == 4 || mission == 10)
                {
                    store.Fail = true;
                    Check(!service.CommitPracticeGrowth(id) && Saved(service) == StateCodec.Encode(before)
                        && StateCodec.Encode(store.State) == durable && store.Saves == saves, "Failed save changed durable/live growth.");
                    store.Fail = false;
                }
                Check(service.CommitPracticeGrowth(id), "Commit compact growth: " + service.LastError);
                var grown = service.Snapshot; var receipt = service.GetPracticeGrowth(id);
                Check(grown.PlantAppearance.Recipe.GrowthStep == Visual[mission] && grown.PlantAppearance.Recipe.Counts.Sum() == mission
                    && grown.PracticeGrowthRecords.Count == mission && grown.PlantCollection.Decisions.Count == mission
                    && receipt.BeforeStep == Visual[mission - 1] && receipt.AfterStep == Visual[mission], "Ledger/activity/visual samples diverged.");
                string committed = Saved(service); saves = store.Saves;
                var frames = PlantGenerator.GrowthFrames(before.PlantAppearance.Recipe, grown.PlantAppearance.Recipe).ToArray();
                Check(service.CommitPracticeGrowth(id) && Saved(service) == committed && store.Saves == saves, "Animation/retry saved a second event.");
                var transient = StateCodec.Clone(grown);
                transient.PlantAppearance.Recipe = GardenPlantVisuals.CopyRecipe(frames.First());
                WeeklyPlants.Active(transient).Recipe = GardenPlantVisuals.CopyRecipe(frames.First());
                Reject(() => StateCodec.Validate(transient), "A transient animation sample was accepted as a committed mission endpoint.");
                if (mission < 10)
                {
                    Check(service.CompleteSession(id) && service.CoinBalance == mission * 30, "Wrong mission coin reward.");
                    clock.Now = clock.Now.AddDays(1);
                }
            }
            var final = service.Snapshot;
            Check(final.PlantAppearance.IsCompleted && final.PlantPhotos.Count == 1 && final.PlantCollection.Plants.Count == 1
                && final.Coins == 270 && final.PlantStartCommands.Count == 0 && service.CanBuySeed, "Final archive/seed lifecycle failed.");
            Check(final.PlantCollection.Decisions.Sum(d => d.AwardedUnits) == 1000, "Visual samples inflated credited growth units.");
            Check(Math.Abs(WeeklyPlants.Active(final).RenderScale - 2.4224136f) < .0001f
                && final.PlantPhotos.Single().Scale == WeeklyPlants.Active(final).RenderScale,
                "Ten logical stages reduced the original twenty-one-sample mature physical scale or its archived scale.");
            finalSaved = Saved(service);
        }
        using (var restored = Open(store, clock))
        {
            Check(Saved(restored) == finalSaved && restored.Snapshot.PlantAppearance.Recipe.GrowthStep == 21
                && PlantGrowthSchedule.CompletedMissions(restored.Snapshot.PlantAppearance.Recipe) == 10, "Restart restored a transient frame.");
            Check(!restored.BeginSession("synthetic-blocked-successor", "free-mission:M17") && Saved(restored) == finalSaved, "Automatic successor remains.");
            store.Fail = true;
            Check(!restored.CompleteSession("synthetic-compact-practice-10") && Saved(restored) == finalSaved, "Failed finalization altered earned growth.");
            store.Fail = false;
            Check(restored.CompleteSession("synthetic-compact-practice-10") && restored.CoinBalance == 300, "Final receipt could not finish once.");
            string committed = Saved(restored); int saves = store.Saves;
            Check(restored.CompletePracticeSession("synthetic-compact-practice-10") && Saved(restored) == committed && store.Saves == saves, "Completion retry duplicated reward.");
            string archive = PlantCodec.Encode(restored.Snapshot.PlantPhotos);
            Check(restored.BuySeed("synthetic-compact-successor", sourceId, PlantCatalog.All[0].Id), restored.LastError);
            var seed = restored.Snapshot;
            Check(seed.PlantAppearance.Recipe.GrowthScheduleVersion == 1 && seed.PlantAppearance.Recipe.GrowthStep == 0
                && seed.PlantAppearance.Recipe.Counts.Sum() == 0 && seed.Coins == 300 && PlantCodec.Encode(seed.PlantPhotos) == archive,
                "Successor changed old archive/wallet or lost schedule.");
        }
    }
    static void ExistingTwentyOneStageSave()
    {
        var store = new Store(); var clock = new Clock();
        using (var seedService = Open(store, clock)) { }
        // Explicit pre-feature zero-growth schema-three save.
        store.State.PlantAppearance.Recipe.GrowthScheduleVersion = 0;
        store.State.PlantCollection.Plants.Single().Recipe.GrowthScheduleVersion = 0;
        StateCodec.Validate(store.State); string source;
        using (var service = Open(store, clock))
        {
            source = service.CurrentPlantInstanceId;
            for (int i = 1; i <= 10; i++)
            {
                BeginAdditional(service, "synthetic-old21-" + i);
                Check(service.CompleteSession("synthetic-old21-" + i), service.LastError); clock.Now = clock.Now.AddDays(1);
            }
            Check(service.Snapshot.PlantAppearance.Recipe.GrowthStep == 10 && !service.CanBuySeed
                && service.Snapshot.PlantPhotos.Count == 0 && service.CoinBalance == 300, "Saved21 plant silently shortened.");
        }
        string before = StateCodec.Encode(store.State);
        using (var reopened = Open(store, clock))
        {
            Check(Saved(reopened) == before && reopened.CurrentPlantInstanceId == source, "Old save changed on reopen.");
            BeginAdditional(reopened, "synthetic-old21-11");
            Check(reopened.CompleteSession("synthetic-old21-11") && reopened.Snapshot.PlantAppearance.Recipe.GrowthStep == 11
                && PlantGrowthSchedule.MissionTarget(reopened.Snapshot.PlantAppearance.Recipe) == 21, "Old continuation adopted compact schedule.");
        }
    }
    static int Main(string[] args)
    {
        try
        {
            if (!args.Contains("--service-only")) { EverySpeciesAndProfile(); InvalidAndHistoricalRecipes(); }
            SavedTransactionsAndFinalRestart(); ExistingTwentyOneStageSave();
            Console.WriteLine("Compact growth tests passed: " + checks + " checks, " + paths + " species/profile paths; maximum " + maximumTriangles + " bare / " + maximumTrianglesWithMemories + " with 21 memories triangles.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
