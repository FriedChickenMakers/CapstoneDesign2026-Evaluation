using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime.LocalState;

// Synthetic seed-selection contracts. No Unity, device, or saved user data.
static class GardenSeedTests
{
    static int checks, grownProfiles, maximumTriangles;

    sealed class Clock : IClock
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-11-16T10:00:00Z");
        public DateTimeOffset UtcNow => Now;
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;
    }

    sealed class Store : IStateStore
    {
        public GardenState State, LastAttempt;
        public bool Fail;
        public int Saves;
        public GardenState Load() => State == null ? null : StateCodec.Clone(State);
        public void Save(GardenState candidate)
        {
            LastAttempt = StateCodec.Clone(candidate);
            if (Fail) throw new IOException("Synthetic seed save failure.");
            State = StateCodec.Clone(candidate);
            Saves++;
        }
    }

    static GardenStateService Open(Store store, Clock clock)
    {
        var service = new GardenStateService(store, clock, new DemoBalanceConfig());
        Check(service.Open(), "Seed state open failed: " + service.LastError);
        return service;
    }

    static void InvalidState(GardenState state, string message)
    {
        bool rejected = false;
        try { StateCodec.Validate(state); }
        catch (InvalidDataException) { rejected = true; }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, message);
    }

    static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception(message);
    }

    static void Reject(Action action, string message)
    {
        bool rejected = false;
        try { action(); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, message);
    }

    static string Fingerprint(PlantMeshData mesh)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(mesh.TriangleCount);
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                var vertex = mesh.Vertices[i];
                var normal = mesh.Normals[i];
                var color = mesh.Colors[i];
                foreach (double value in new[] { vertex.X, vertex.Y, vertex.Z, normal.X, normal.Y, normal.Z, color.R, color.G, color.B })
                    writer.Write(value);
            }
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }

    static PlantRecipe Selected(string instance, string species)
    {
        var recipe = PlantGenerator.Create("synthetic-seed-owner", instance, WeeklyPlants.Target, PlantGrowthMode.MissionCompletions, species);
        recipe.MeshVersion = PlantGeometry.CurrentMeshVersion;
        return recipe;
    }

    static void SelectionAndGrowth()
    {
        Check(PlantCatalog.All.Count == 12, "The shop seed contract requires all twelve catalog species.");
        foreach (var species in PlantCatalog.All)
        for (int category = 0; category < 6; category++)
        {
            string context = species.Id + ", category " + category;
            var recipe = Selected("synthetic-seed-" + species.Id + "-" + category, species.Id);
            var common = PlantGenerator.Create("synthetic-seed-owner", recipe.InstanceId, WeeklyPlants.Target, PlantGrowthMode.MissionCompletions);
            common.MeshVersion = recipe.MeshVersion;
            Check(recipe.GeneratorVersion == 3 && recipe.SeedSpeciesId == species.Id, "Purchased species was not retained: " + context);
            Check(recipe.GrowthStep == 0 && recipe.Counts.Sum() == 0 && recipe.Growth == 0 && !recipe.Mature,
                "Purchasing advanced the plant or inherited recommendation history: " + context);
            Check(recipe.DifferentiationStep == 7, "The seed must differentiate at the seventh mission: " + context);

            for (int step = 0; step <= WeeklyPlants.Target; step++)
            {
                if (step > 0)
                {
                    recipe.Counts[category]++;
                    string beforeAdvance = PlantCodec.Encode(recipe);
                    var advanced = PlantGenerator.Advance(recipe);
                    Check(PlantCodec.Encode(recipe) == beforeAdvance, "Growth mutated its input recipe: " + context + ", step " + step);
                    recipe = advanced;
                    if (step < recipe.DifferentiationStep)
                    {
                        common.Counts[category]++;
                        common = PlantGenerator.Advance(common);
                    }
                }

                string saved = PlantCodec.Encode(recipe);
                Check(PlantGenerator.SpeciesFor(recipe) == species.Id, "Activity profile replaced the purchased species: " + context + ", step " + step);
                PlantGenerator.Validate(recipe);
                var mesh = PlantGeometry.Build(recipe);
                maximumTriangles = Math.Max(maximumTriangles, mesh.TriangleCount);
                Check(mesh.TriangleCount > 0 && mesh.TriangleCount <= 8000 && mesh.Vertices.All(v => PlantGenerator.InEnvelope(v)),
                    "Selected species/profile exceeded geometry bounds or triangle budget: " + context + ", step " + step);
                Check(mesh.Normals.Count == mesh.Vertices.Count && mesh.Normals.All(n => Math.Abs(n.Length - 1) < 1e-8),
                    "Selected species/profile produced invalid normals: " + context + ", step " + step);
                if (step < recipe.DifferentiationStep)
                {
                    Check(recipe.SpeciesId == null && recipe.LockedProfile == null
                        && recipe.Axes.Count + recipe.Leaves.Count + recipe.Heads.Count + recipe.Fruits.Count == 0,
                        "Seed selection created differentiated organs early: " + context + ", step " + step);
                    Check(Fingerprint(mesh) == Fingerprint(PlantGeometry.Build(common)),
                        "Selected seed changed the common seed/sprout appearance: " + context + ", step " + step);
                }
                else
                    Check(recipe.SpeciesId == species.Id && recipe.LockedProfile != null && recipe.Axes.Count > 0,
                        "The purchased species was not differentiated: " + context + ", step " + step);

                var restored = PlantCodec.Decode<PlantRecipe>(saved);
                PlantGenerator.Validate(restored);
                Check(PlantCodec.Encode(restored) == saved && Fingerprint(PlantGeometry.Build(restored)) == Fingerprint(mesh),
                    "Save/reload changed selected seed or geometry: " + context + ", step " + step);
                Check(PlantCodec.Encode(GardenPlantVisuals.CopyRecipe(recipe)) == saved,
                    "Garden/album recipe copy lost seed selection: " + context + ", step " + step);
                Check(PlantCodec.Encode(recipe) == saved, "Preview, rendering, or copying mutated the selected recipe: " + context + ", step " + step);
                recipe = restored;
            }
            Check(recipe.Mature && recipe.GrowthStep == WeeklyPlants.Target && recipe.Counts[category] == WeeklyPlants.Target,
                "Purchased seed could not finish its mission growth path: " + context);
            grownProfiles++;
        }
    }

    static void InvalidSelections()
    {
        string first = PlantCatalog.All[0].Id, second = PlantCatalog.All[1].Id;
        Reject(() => Selected("synthetic-invalid-id", "species:absent"), "Unknown seed species was accepted.");
        Reject(() => Selected("synthetic-empty-id", ""), "Empty seed species was accepted.");
        Reject(() => PlantGenerator.Create("synthetic-owner", "synthetic-wrong-mode", 21, PlantGrowthMode.NutrientPurchases, first),
            "Selected species was accepted in the historical nutrient growth mode.");

        var selected = Selected("synthetic-invalid-selection", first);
        var invalid = PlantCodec.Clone(selected); invalid.SeedSpeciesId = "species:absent";
        Reject(() => PlantGenerator.Validate(invalid), "A saved unknown selected species was accepted.");
        invalid = PlantCodec.Clone(selected); invalid.SeedSpeciesId = null;
        Reject(() => PlantGenerator.Validate(invalid), "A selected-seed version without its selection was accepted.");
        invalid = PlantCodec.Clone(selected); invalid.GrowthMode = PlantGrowthMode.NutrientPurchases;
        Reject(() => PlantGenerator.Validate(invalid), "A saved selected seed with the wrong growth mode was accepted.");
        invalid = PlantCodec.Clone(selected); invalid.GeneratorVersion = 2;
        Reject(() => PlantGenerator.Validate(invalid), "A historical recipe was allowed to acquire a selected seed.");
        invalid = PlantCodec.Clone(selected); invalid.SpeciesId = first;
        Reject(() => PlantGenerator.Validate(invalid), "A selected seed was allowed to lock its species before differentiation.");

        while (selected.GrowthStep < selected.DifferentiationStep)
        {
            selected.Counts[0]++;
            selected = PlantGenerator.Advance(selected);
        }
        invalid = PlantCodec.Clone(selected); invalid.SeedSpeciesId = second;
        Reject(() => PlantGenerator.Validate(invalid), "A saved selected species was allowed to disagree with its differentiated plant.");
        string before = PlantCodec.Encode(invalid);
        Reject(() => PlantGenerator.Advance(invalid), "Growth accepted a corrupted selected species.");
        Check(PlantCodec.Encode(invalid) == before, "Failed growth mutated the corrupted input recipe.");
    }

    static void HistoricalRecipes()
    {
        foreach (int version in new[] { 1, 2 })
        {
            var historical = PlantGenerator.Create("synthetic-historical-owner", "synthetic-historical-" + version);
            historical.GeneratorVersion = version;
            historical.MeshVersion = version;
            historical.Counts = new[] { 4, 0, 0, 0, 0, 2 };
            string oldXml = PlantCodec.Encode(historical);
            Check(historical.SeedSpeciesId == null && oldXml.IndexOf("SeedSpeciesId", StringComparison.Ordinal) < 0,
                "Historical serialization gained a selected-seed field.");
            var restored = PlantCodec.Decode<PlantRecipe>(oldXml);
            PlantGenerator.Validate(restored);
            Check(PlantCodec.Encode(restored) == oldXml && restored.GeneratorVersion == version && restored.SeedSpeciesId == null,
                "Loading historical XML changed its recipe or generator version.");
            string expected = PlantGenerator.SpeciesFor(historical);
            for (int step = 0; step < historical.MaxGrowthSteps; step++)
            {
                historical = PlantGenerator.Advance(historical);
                restored = PlantGenerator.Advance(restored);
                Check(PlantCodec.Encode(restored) == PlantCodec.Encode(historical), "Historical continuation changed after reload.");
            }
            Check(restored.SpeciesId == expected && restored.SeedSpeciesId == null && restored.GeneratorVersion == version,
                "Historical species selection was replaced by purchased-seed behavior.");
        }
        var omitted = PlantGenerator.Create("synthetic-owner", "synthetic-default", 21, PlantGrowthMode.MissionCompletions);
        var explicitNull = PlantGenerator.Create("synthetic-owner", "synthetic-default", 21, PlantGrowthMode.MissionCompletions, null);
        Check(omitted.GeneratorVersion == 2 && PlantCodec.Encode(omitted) == PlantCodec.Encode(explicitNull),
            "Existing callers stopped creating the same version-2 recipe.");
    }

    static void PurchaseLifecycle()
    {
        var clock = new Clock();
        var store = new Store();
        string first = PlantCatalog.All[0].Id, alternate = PlantCatalog.All[1].Id;
        string priorId, selectedId, committed;
        Check(GardenSeedPolicy.Price == 0 && !GardenSeedPolicy.CanBuySeed(null), "Seeds must cost zero and unavailable state cannot buy.");
        using (var service = Open(store, clock))
        {
            Check(service.RefreshCycle(null), "Create synthetic purchase day: " + service.LastError);
            priorId = service.CurrentPlantInstanceId;
            string growing = StateCodec.Encode(service.Snapshot);
            Check(!service.CanBuySeed && !GardenSeedPolicy.CanBuySeed(service.Snapshot), "A growing plant enabled seed purchase.");
            Check(!service.BuySeed("synthetic-premature-buy", priorId, first) && StateCodec.Encode(service.Snapshot) == growing,
                "A seed purchase replaced a growing plant.");
            Check(service.SetPlantCompleted(priorId, true), "Complete synthetic plant: " + service.LastError);
            Check(service.CanBuySeed && GardenSeedPolicy.CanBuySeed(service.Snapshot), "Completed plant did not enable seed purchase.");
            var completed = service.Snapshot;
            string before = StateCodec.Encode(completed), album = PlantCodec.Encode(completed.PlantPhotos);
            int saves = store.Saves;
            Check(!service.BuySeed("", priorId, first)
                && !service.BuySeed("synthetic-invalid-source", "synthetic-stale-plant", first)
                && !service.BuySeed("synthetic-invalid-species", priorId, "species:absent")
                && !service.BuySeed("synthetic-missing-species", priorId, null)
                && !service.BuySeed(completed.PhotoSaveCommands[0].RequestId, priorId, first)
                && StateCodec.Encode(service.Snapshot) == before && store.Saves == saves,
                "Invalid or colliding seed command changed committed state.");
            var resetting = StateCodec.Clone(completed); resetting.FullResetPending = true;
            Check(!GardenSeedPolicy.CanBuySeed(resetting), "Pending full reset enabled seed purchase.");

            store.Fail = true;
            Check(!service.BuySeed("synthetic-selected-purchase", priorId, first), "Seed save failure was hidden.");
            Check(StateCodec.Encode(service.Snapshot) == before && StateCodec.Encode(store.State) == before,
                "Failed purchase changed the old plant, album, receipts, or wallet.");
            string attempted = PlantCodec.Encode(store.LastAttempt.PlantAppearance.Recipe);
            store.Fail = false;
            var requests = Enumerable.Range(0, 8).Select(_ => Task.Run(() => service.BuySeed("synthetic-selected-purchase", priorId, first))).ToArray();
            Task.WaitAll(requests);
            Check(requests.All(task => task.Result) && store.Saves == saves + 1,
                "Concurrent seed retries created more than one saved individual.");
            var selected = service.Snapshot;
            selectedId = service.CurrentPlantInstanceId;
            var recipe = selected.PlantAppearance.Recipe;
            Check(selectedId != priorId && selectedId == WeeklyPlants.Active(selected).Id && PlantCodec.Encode(recipe) == attempted,
                "Save retry changed deterministic selected plant identity or recipe.");
            Check(selected.Coins == 0 && selected.Coins == completed.Coins && selected.Environments.Count == completed.Environments.Count
                && selected.PurchaseReceipts.SequenceEqual(completed.PurchaseReceipts),
                "Free seed purchase changed the wallet or furniture ownership.");
            Check(recipe.SeedSpeciesId == first && recipe.SpeciesId == null && recipe.GeneratorVersion == 3
                && recipe.GrowthStep == 0 && recipe.Counts.Sum() == 0 && !selected.PlantAppearance.IsCompleted
                && GardenPlantVisuals.TotalGrowth(selected) == 0,
                "Purchased seed did not begin as an independent zero-growth selected seed.");
            Check(!service.CanBuySeed && PlantCodec.Encode(selected.PlantPhotos) == album
                && PlantCodec.Encode(selected.PlantCollection.Plants.Take(completed.PlantCollection.Plants.Count).ToList()) == PlantCodec.Encode(completed.PlantCollection.Plants),
                "New seed changed archived plants or left purchase enabled.");
            var receipt = selected.PlantStartCommands.Single();
            Check(receipt.RequestId == "synthetic-selected-purchase" && receipt.ArchivedPlantInstanceId == priorId
                && receipt.PlantInstanceId == selectedId && receipt.SeedSpeciesId == first && receipt.AppliedGrowthSteps == 0,
                "Seed receipt lost its source, selection, or applied growth.");
            committed = StateCodec.Encode(selected);
            saves = store.Saves; store.Fail = true;
            Check(service.BuySeed("synthetic-selected-purchase", priorId, first) && store.Saves == saves,
                "A committed seed retry attempted another write.");
            store.Fail = false;
            Check(!service.BuySeed("synthetic-selected-purchase", priorId, alternate)
                && !service.BuySeed("synthetic-selected-purchase", selectedId, first)
                && !service.BuySeed("synthetic-second-purchase", priorId, first)
                && !service.StartNewPlant("synthetic-selected-purchase", priorId)
                && !service.PurchaseEnvironment("synthetic-selected-purchase", "environment:E01", "left")
                && !service.SavePlantPhoto("synthetic-selected-purchase", selectedId)
                && StateCodec.Encode(service.Snapshot) == committed,
                "Conflicting seed/lifecycle/purchase retries changed selected state.");

            var corrupted = StateCodec.Clone(selected); corrupted.PlantStartCommands[0].SeedSpeciesId = alternate;
            InvalidState(corrupted, "A seed receipt was allowed to disagree with its target recipe.");
            var detached = service.Snapshot; detached.PlantAppearance.Recipe.SeedSpeciesId = alternate;
            detached.PlantCollection.Plants.Last().Recipe.SeedSpeciesId = alternate;
            detached.PlantStartCommands[0].SeedSpeciesId = alternate;
            Check(StateCodec.Encode(service.Snapshot) == committed, "Snapshot mutation changed a saved selected seed or receipt.");
        }
        using (var reopened = Open(store, clock))
        {
            Check(StateCodec.Encode(reopened.Snapshot) == committed && reopened.CurrentPlantInstanceId == selectedId && !reopened.CanBuySeed,
                "Reload lost the selected seed or purchase eligibility.");
            int saves = store.Saves;
            Check(reopened.BuySeed("synthetic-selected-purchase", priorId, first) && store.Saves == saves,
                "Restart replayed a seed purchase.");
            for (int step = 1; step <= 4; step++)
            {
                string session = "synthetic-selected-growth-" + step;
                Check(reopened.RefreshCycle(null) && reopened.BeginSession(session, "free-mission:M17", 0)
                    && reopened.StartSession(session) && reopened.CompleteSession(session, null, null),
                    "Selected seed mission growth failed: " + reopened.LastError);
                clock.Now = clock.Now.AddDays(1);
            }
            var grown = reopened.Snapshot;
            Check(grown.PlantAppearance.Recipe.GrowthStep == 8 && PlantGrowthSchedule.CompletedMissions(grown.PlantAppearance.Recipe) == 4
                && grown.PlantAppearance.Recipe.SpeciesId == first
                && grown.PlantCollection.Plants.Last().Recipe.SeedSpeciesId == first && grown.Coins == 4 * 30,
                "Saved seed selection did not survive real mission differentiation or changed rewards.");
        }
    }

    static void EverySpeciesCanBePurchased()
    {
        var store = new Store(); var clock = new Clock();
        using (var service = Open(store, clock))
        {
            foreach (var species in PlantCatalog.All)
            {
                string previous = service.CurrentPlantInstanceId;
                Check(service.SetPlantCompleted(previous, true) && service.BuySeed("synthetic-buy-" + species.Id, previous, species.Id),
                    "Catalog species was unavailable to purchase: " + species.Id + ": " + service.LastError);
                var selected = service.Snapshot;
                Check(selected.PlantAppearance.Recipe.SeedSpeciesId == species.Id && selected.PlantAppearance.Recipe.GrowthStep == 0
                    && selected.Coins == 0 && selected.PlantStartCommands.Last().SeedSpeciesId == species.Id,
                    "Catalog species purchase retained the wrong selection or cost: " + species.Id);
            }
            Check(service.Snapshot.PlantCollection.Plants.Count == 13 && service.Snapshot.PlantPhotos.Count == 12,
                "Repeated selected seeds replaced an old individual instead of preserving the collection.");
        }
    }

    static void StoredGrowthCompatibility()
    {
        var clock = new Clock();
        var historical = new GardenState { MigrationCompleted = true, Nutrient = 71, LegacyGrowth = .3f };
        GardenPlantVisuals.Sync(historical);
        var firstDay = DateTimeOffset.Parse("2026-09-01T10:00:00Z");
        for (int i = 0; i < 23; i++)
        {
            var at = firstDay.AddDays(i); string cycle = at.ToString("yyyy-MM-dd"); historical.LastCycleId = cycle;
            historical.DailyDecisions.Add(new DailyDecision { CycleId = cycle, AppliedUtc = at.ToString("O"), TimeZoneId = "UTC", VisitorId = "" });
            historical.PracticeGrowthRecords.Add(new PracticeGrowthRecord { SessionId = "synthetic-seed-stored-" + i,
                EligibilityKey = cycle + "|free-mission:M17", CycleId = cycle, MissionId = "free-mission:M17", CommittedUtc = at.ToString("O"), Outcome = PracticeGrowthOutcome.Stored });
        }
        historical.StoredGrowthSteps = 23;
        var store = new Store { State = historical };
        using (var service = Open(store, clock))
        {
            string previous = service.CurrentPlantInstanceId, first = PlantCatalog.All[0].Id, second = PlantCatalog.All[1].Id;
            string before = StateCodec.Encode(service.Snapshot);
            store.Fail = true;
            Check(!service.BuySeed("synthetic-bank-seed-one", previous, first) && StateCodec.Encode(service.Snapshot) == before,
                "Failed selected seed creation consumed historical stored growth.");
            store.Fail = false;
            Check(service.BuySeed("synthetic-bank-seed-one", previous, first), "Selected seed could not use historical stored growth: " + service.LastError);
            var grown = service.Snapshot;
            Check(grown.PlantAppearance.Recipe.GrowthStep == 21 && grown.PlantAppearance.Recipe.SpeciesId == first
                && grown.StoredGrowthSteps == 13 && grown.PlantStartCommands.Single().AppliedGrowthSteps == 10
                && grown.PlantCollection.Plants.Count == 2 && grown.Coins == 71 && service.CanBuySeed,
                "Stored-growth application lost selection, wallet, overflow, or one-purchase/one-plant identity.");
            string firstResult = StateCodec.Encode(grown);
            Check(service.BuySeed("synthetic-bank-seed-one", previous, first) && StateCodec.Encode(service.Snapshot) == firstResult,
                "Selected seed retry consumed historical growth twice.");
            Check(service.BuySeed("synthetic-bank-seed-two", service.CurrentPlantInstanceId, second),
                "Second selected seed could not receive historical overflow: " + service.LastError);
            var secondCompleted = service.Snapshot;
            Check(secondCompleted.PlantAppearance.Recipe.GrowthStep == 21 && secondCompleted.PlantAppearance.Recipe.SeedSpeciesId == second
                && secondCompleted.StoredGrowthSteps == 3 && secondCompleted.PlantStartCommands.Last().AppliedGrowthSteps == 10 && service.CanBuySeed,
                "A second free seed did not consume exactly ten retained growth events.");
            Check(service.BuySeed("synthetic-bank-seed-three", service.CurrentPlantInstanceId, second),
                "Third selected seed could not receive the remaining historical credits: " + service.LastError);
            var remaining = service.Snapshot;
            Check(remaining.PlantAppearance.Recipe.GrowthStep == 6 && remaining.PlantAppearance.Recipe.SeedSpeciesId == second
                && remaining.PlantAppearance.Recipe.SpeciesId == null && remaining.StoredGrowthSteps == 0
                && remaining.PlantStartCommands.Last().AppliedGrowthSteps == 3 && remaining.Coins == 71 && !service.CanBuySeed,
                "Historical overflow changed the seed choice or lost stored credits.");
            StateCodec.Validate(remaining);
        }
    }

    static void RecommendationsUsePreviousPlant()
    {
        for (int index = 0; index < PlantCatalog.All.Count; index++)
        {
            var profile = PlantCatalog.All[index];
            string previousSelection = PlantCatalog.All[(index + 1) % PlantCatalog.All.Count].Id;
            var previous = Selected("synthetic-recommendation-" + index, previousSelection);
            previous.Counts = profile.ExampleCounts();
            while (previous.GrowthStep < previous.DifferentiationStep) previous = PlantGenerator.Advance(previous);
            var state = new GardenState {
                SchemaVersion = CombinedPlants.SchemaVersion,
                PlantCollection = new PlantCollectionState { ActiveId = previous.InstanceId },
                PlantAppearance = new GardenPlantAppearance { Recipe = GardenPlantVisuals.CopyRecipe(previous), IsCompleted = true }
            };
            state.PlantCollection.Plants.Add(new PlantInstanceState { Id = previous.InstanceId, Recipe = previous, Completed = true });
            string before = PlantCodec.Encode(state);
            string recommended = GardenSeedPolicy.Recommendation(state);
            Check(recommended == profile.Id && recommended != previous.SpeciesId,
                "Recommendation returned the previous locked/purchased species instead of its activity profile: " + profile.Id);
            Check(GardenSeedPolicy.Recommendation(state) == recommended && PlantCodec.Encode(state) == before,
                "Recommendation was unstable or changed previous plant state: " + profile.Id);
        }
        var store = new Store(); var clock = new Clock();
        using (var service = Open(store, clock))
        {
            var fresh = service.Snapshot;
            string before = StateCodec.Encode(fresh), recommended = GardenSeedPolicy.Recommendation(fresh);
            Check(PlantCatalog.All.Any(species => species.Id == recommended)
                && recommended == PlantGenerator.SpeciesFor(fresh.PlantAppearance.Recipe)
                && GardenSeedPolicy.Recommendation(fresh) == recommended && StateCodec.Encode(fresh) == before,
                "A zero-history plant did not get a stable, nonmutating recommendation from the existing algorithm.");
        }
    }

    static void PurchaseRequiredBeforeNextMission()
    {
        var store = new Store(); var clock = new Clock();
        using (var service = Open(store, clock))
        {
            Check(service.RefreshCycle(null)
                && service.BeginSession("synthetic-before-seed-basic", "course:P01", 1)
                && service.StartSession("synthetic-before-seed-basic")
                && service.CompleteSession("synthetic-before-seed-basic", null, null)
                && service.BeginSession("synthetic-before-seed-additional", "free-mission:M17", 0)
                && service.StartSession("synthetic-before-seed-additional")
                && service.CompleteSession("synthetic-before-seed-additional", null, null),
                "Create synthetic completed mission receipts: " + service.LastError);
            string previous = service.CurrentPlantInstanceId;
            Check(service.SetPlantCompleted(previous, true), "Finish plant before seed gate: " + service.LastError);
            string completed = StateCodec.Encode(service.Snapshot); int saves = store.Saves;
            Check(!service.BeginSession("synthetic-blocked-basic", "course:P02", 2)
                && !service.BeginSession("synthetic-blocked-additional", "free-mission:M17", 0)
                && StateCodec.Encode(service.Snapshot) == completed && store.Saves == saves,
                "A completed plant let a new basic/additional mission start before buying a seed.");
            Check(service.CompletePracticeSession("synthetic-before-seed-basic")
                && service.CompletePracticeSession("synthetic-before-seed-additional")
                && StateCodec.Encode(service.Snapshot) == completed && store.Saves == saves,
                "The seed requirement blocked or replayed an already-earned mission completion.");
            Check(service.BuySeed("synthetic-unlock-next-mission", previous, PlantCatalog.All[0].Id),
                "Buy seed before next mission: " + service.LastError);
            string next = service.CurrentPlantInstanceId;
            clock.Now = clock.Now.AddDays(1);
            Check(service.RefreshCycle(null) && service.BeginSession("synthetic-blocked-basic", "course:P02", 2)
                && service.StartSession("synthetic-blocked-basic")
                && service.BeginSession("synthetic-blocked-additional", "free-mission:M17", 0)
                && service.StartSession("synthetic-blocked-additional")
                && service.CurrentPlantInstanceId == next && next != previous && service.Snapshot.PlantCollection.Plants.Count == 2,
                "Buying a seed did not unlock both mission kinds or starting a mission created another plant: " + service.LastError);
        }
    }

    static void FinishEarnedLastGrowthAfterRestart()
    {
        foreach (bool focus in new[] { false, true })
        {
            var clock = new Clock();
            var historical = new GardenState { MigrationCompleted = true, Nutrient = 23, LegacyGrowth = .2f };
            GardenPlantVisuals.Sync(historical);
            var appearance = historical.PlantAppearance;
            while (appearance.Recipe.GrowthStep < appearance.Recipe.MaxGrowthSteps - 1)
                appearance.Recipe = PlantGenerator.Advance(appearance.Recipe);
            appearance.MissionGrowthVersion = 1;
            appearance.MissionGrowthBaseStep = appearance.Recipe.GrowthStep;
            appearance.MissionGrowthBaseGrowth = .29f;
            appearance.IsCompleted = false;
            var store = new Store { State = historical };
            const string sessionId = "synthetic-final-growth-before-restart";
            string source, recipe, committed;
            using (var service = Open(store, clock))
            {
                Check(service.RefreshCycle(null), "Prepare final-growth cycle.");
                Check(focus ? service.BeginFocusSession(sessionId, "M03") : service.BeginSession(sessionId, "free-mission:M17", 0),
                    "Begin final-growth mission: " + service.LastError);
                Check(service.StartSession(sessionId), "Start final-growth mission.");
                if (focus)
                {
                    var session = service.Snapshot.Sessions.Single(item => item.SessionId == sessionId);
                    var definition = FocusMissionCatalog.FindForSession(session);
                    for (int index = 0; index < definition.Steps.Length; index++)
                    {
                        var step = definition.Steps[index];
                        string value = step.Kind == "draw" ? "DRAW1|AA_B" : step.RequiredAnswer ? "synthetic input" : null;
                        Check(service.ConfirmFocusStep(sessionId, index, value, value == null),
                            "Finish final-growth focus practice: " + service.LastError);
                    }
                }
                Check(service.CommitPracticeGrowth(sessionId), "Commit final plant growth: " + service.LastError);
                var final = service.Snapshot;
                source = service.CurrentPlantInstanceId;
                recipe = PlantCodec.Encode(final.PlantAppearance.Recipe);
                Check(final.PlantAppearance.Recipe.Mature && final.PlantAppearance.IsCompleted && final.Coins == 23
                    && final.Sessions.Single(item => item.SessionId == sessionId).Status == ParticipationState.InProgress,
                    "Fixture did not persist earned final growth before final participation reward.");
                committed = StateCodec.Encode(final);
            }
            using (var reopened = Open(store, clock))
            {
                Check(StateCodec.Encode(reopened.Snapshot) == committed && reopened.CanBuySeed,
                    "Restart altered the completed plant or earned practice receipt.");
                store.Fail = true;
                bool failed = focus ? reopened.CompleteFocusSession(sessionId) : reopened.CompleteSession(sessionId);
                Check(!failed && StateCodec.Encode(reopened.Snapshot) == committed,
                    "Failed post-restart finalization changed completed growth or reward.");
                store.Fail = false;
                Check(focus ? reopened.CompleteFocusSession(sessionId) : reopened.CompleteSession(sessionId),
                    "Seed gate blocked finalization of earned last growth after restart: " + reopened.LastError);
                var final = reopened.Snapshot;
                Check(reopened.CurrentPlantInstanceId == source && final.PlantCollection.Plants.Count == 1
                    && PlantCodec.Encode(final.PlantAppearance.Recipe) == recipe && final.PracticeGrowthRecords.Count == 1
                    && final.Coins == 53 && final.Sessions.Single(item => item.SessionId == sessionId).Status == ParticipationState.RewardCommitted,
                    "Finishing earned last growth created a successor or duplicated/lost growth and rewards.");
                string completed = StateCodec.Encode(final);
                Check(reopened.CompletePracticeSession(sessionId) && StateCodec.Encode(reopened.Snapshot) == completed,
                    "Post-restart completion retry awarded the last-growth mission twice.");
            }
        }
    }

    static void RecommendedSeedDirectPlanting()
    {
        foreach (bool withHistory in new[] { false, true })
        {
            var store = new Store(); var clock = new Clock(); string previous, planted, recommended, committed;
            string suffix = withHistory ? "history" : "empty";
            using (var service = Open(store, clock))
            {
                previous = service.CurrentPlantInstanceId;
                string growing = StateCodec.Encode(service.Snapshot); int saves = store.Saves;
                Check(!service.CanPlantRecommendedSeed && !service.PlantRecommendedSeed("synthetic-premature-recommended-" + suffix, previous)
                    && StateCodec.Encode(service.Snapshot) == growing && store.Saves == saves,
                    "Direct planting replaced a growing seed or changed the wallet.");
                if (withHistory)
                {
                    Check(service.RefreshCycle(null) && service.BeginSession("synthetic-recommended-source", "free-mission:M17", 0)
                        && service.StartSession("synthetic-recommended-source") && service.CompletePracticeSession("synthetic-recommended-source"),
                        "Create previous plant activity for recommendation: " + service.LastError);
                }
                Check(service.DebugClearPlant("synthetic-clear-before-recommended-" + suffix, previous),
                    "Prepare truly empty garden before direct planting: " + service.LastError);
                var before = service.Snapshot; string empty = StateCodec.Encode(before); saves = store.Saves;
                recommended = GardenSeedPolicy.Recommendation(before);
                Check(service.CanPlantRecommendedSeed && !GardenPlantVisuals.HasCurrentPlant(before),
                    "Empty planter did not enable direct recommended planting.");
                Check(!service.PlantRecommendedSeed("", previous)
                    && !service.PlantRecommendedSeed("synthetic-stale-recommended-" + suffix, "synthetic-missing-plant")
                    && !service.PlantRecommendedSeed("synthetic-clear-before-recommended-" + suffix, previous)
                    && StateCodec.Encode(service.Snapshot) == empty && store.Saves == saves,
                    "Invalid, stale or removal-colliding direct planting mutated saved state.");
                store.Fail = true;
                Check(!service.PlantRecommendedSeed("synthetic-recommended-" + suffix, previous),
                    "Direct planting hid a storage failure.");
                Check(StateCodec.Encode(service.Snapshot) == empty && StateCodec.Encode(store.State) == empty && store.Saves == saves,
                    "Failed direct planting changed the empty garden, prior record or wallet.");
                string attemptedRecipe = PlantCodec.Encode(store.LastAttempt.PlantAppearance.Recipe); store.Fail = false;
                var retries = Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.PlantRecommendedSeed("synthetic-recommended-" + suffix, previous))).ToArray();
                Task.WaitAll(retries);
                Check(retries.All(task => task.Result) && store.Saves == saves + 1,
                    "Concurrent direct-plant retries created more than one individual.");
                var after = service.Snapshot; planted = service.CurrentPlantInstanceId;
                Check(planted != previous && after.PlantCollection.Plants.Count == before.PlantCollection.Plants.Count + 1
                    && after.PlantAppearance.Recipe.SeedSpeciesId == recommended && PlantGenerator.SpeciesFor(after.PlantAppearance.Recipe) == recommended
                    && PlantCodec.Encode(after.PlantAppearance.Recipe) == attemptedRecipe,
                    "Direct planting ignored the existing recommendation algorithm or changed identity on retry.");
                Check(after.PlantAppearance.Recipe.GrowthStep == 0 && after.PlantAppearance.Recipe.Counts.Sum() == 0
                    && after.PlantAppearance.Recipe.GrowthScheduleVersion == PlantGrowthSchedule.CurrentVersion
                    && !after.PlantAppearance.IsCompleted && GardenPlantVisuals.HasCurrentPlant(after) && !service.CanPlantRecommendedSeed
                    && !service.CanApplyStoredPlantGrowth,
                    "Direct planting did not begin with an independent, growing zero-stage seed.");
                Check(after.Coins == before.Coins && PlantCodec.Encode(after.PlantPhotos) == PlantCodec.Encode(before.PlantPhotos)
                    && PlantCodec.Encode(after.PracticeGrowthRecords) == PlantCodec.Encode(before.PracticeGrowthRecords)
                    && PlantCodec.Encode(after.PlantCollection.Plants.Take(before.PlantCollection.Plants.Count).ToList()) == PlantCodec.Encode(before.PlantCollection.Plants),
                    "Direct planting changed prior recipes, retained records, album or coins.");
                var receipt = after.PlantStartCommands.Last();
                Check(receipt.RequestId == "synthetic-recommended-" + suffix && receipt.ArchivedPlantInstanceId == previous
                    && receipt.PlantInstanceId == planted && receipt.SeedSpeciesId == recommended && receipt.AppliedGrowthSteps == 0,
                    "Direct planting did not reuse the existing individual-start ledger.");
                committed = StateCodec.Encode(after); saves = store.Saves; store.Fail = true;
                Check(service.PlantRecommendedSeed(receipt.RequestId, previous) && StateCodec.Encode(service.Snapshot) == committed && store.Saves == saves,
                    "Acknowledging a successful direct planting requires a new save."); store.Fail = false;
                Check(!service.PlantRecommendedSeed(receipt.RequestId, planted)
                    && !service.PlantRecommendedSeed("synthetic-second-recommended-" + suffix, previous)
                    && StateCodec.Encode(service.Snapshot) == committed,
                    "A reused payload or stale callback replaced the newly planted seed.");
            }
            using (var service = Open(store, clock))
            {
                Check(StateCodec.Encode(service.Snapshot) == committed && service.CurrentPlantInstanceId == planted,
                    "Direct planting changed on reload.");
                clock.Now = clock.Now.AddDays(1);
                Check(service.RefreshCycle(null) && service.BeginSession("synthetic-recommended-growth", "free-mission:M17", 0)
                    && service.StartSession("synthetic-recommended-growth") && service.CompletePracticeSession("synthetic-recommended-growth"),
                    "Recommended seed cannot start the next mission: " + service.LastError);
                var after = service.Snapshot; string grown = StateCodec.Encode(after); int saves = store.Saves;
                Check(after.PlantAppearance.Recipe.GrowthStep == 2 && after.PlantAppearance.Recipe.SeedSpeciesId == recommended,
                    "Next mission did not credit exactly one actual stage to the recommended seed.");
                Check(service.PlantRecommendedSeed("synthetic-recommended-" + suffix, previous)
                    && StateCodec.Encode(service.Snapshot) == grown && store.Saves == saves,
                    "Old direct-plant retry recomputed a selection from the new plant or reset its growth.");
            }
        }
    }

    static void CompletedGardenMovesToAlbumBeforePlanting()
    {
        var store = new Store(); var clock = new Clock(); string source, archived, photos;
        using (var service = Open(store, clock))
        {
            source = service.CurrentPlantInstanceId; string growing = StateCodec.Encode(service.Snapshot);
            Check(!service.MoveCurrentPlantToAlbum("synthetic-growing-to-album", source)
                && StateCodec.Encode(service.Snapshot) == growing, "An unfinished growing seed was removed by the album action.");
            Check(service.SetPlantCompleted(source, true), "Prepare completed visible plant: " + service.LastError);
            var completed = service.Snapshot; string before = StateCodec.Encode(completed);
            photos = PlantCodec.Encode(completed.PlantPhotos); int saves = store.Saves;
            Check(GardenPlantVisuals.HasCurrentPlant(completed) && completed.PlantPhotos.Count == 1
                && !service.CanPlantRecommendedSeed && !service.PlantRecommendedSeed("synthetic-before-album", source)
                && StateCodec.Encode(service.Snapshot) == before && store.Saves == saves,
                "Visible completed plant was replaced before the explicit album action.");
            Check(!service.MoveCurrentPlantToAlbum("", source)
                && !service.MoveCurrentPlantToAlbum("synthetic-stale-album", "synthetic-stale-plant")
                && !service.MoveCurrentPlantToAlbum(completed.PhotoSaveCommands.Single().RequestId, source)
                && StateCodec.Encode(service.Snapshot) == before, "Invalid/stale/colliding album action mutated state.");
            store.Fail = true;
            Check(!service.MoveCurrentPlantToAlbum("synthetic-garden-to-album", source)
                && StateCodec.Encode(service.Snapshot) == before && StateCodec.Encode(store.State) == before
                && store.Saves == saves, "Failed album transition hid or removed the completed garden plant.");
            store.Fail = false;
            Check(service.MoveCurrentPlantToAlbum("synthetic-garden-to-album", source), "Album transition cannot retry: " + service.LastError);
            var empty = service.Snapshot;
            Check(!GardenPlantVisuals.HasCurrentPlant(empty) && empty.PlantAppearance.IsArchived && service.CanPlantRecommendedSeed
                && service.CurrentPlantInstanceId == source && store.Saves == saves + 1,
                "Album transition did not persist one empty-garden state.");
            Check(PlantCodec.Encode(empty.PlantPhotos) == photos && empty.PhotoSaveCommands.Count == completed.PhotoSaveCommands.Count + 1
                && empty.PhotoSaveCommands.Last().RequestId == "synthetic-garden-to-album"
                && empty.PhotoSaveCommands.Last().PhotoId == completed.PlantPhotos.Single().Id
                && empty.Coins == completed.Coins && empty.PlantCollection.Plants.Count == 1
                && PlantCodec.Encode(empty.PlantAppearance.Recipe) == PlantCodec.Encode(completed.PlantAppearance.Recipe)
                && PlantCodec.Encode(empty.PracticeGrowthRecords) == PlantCodec.Encode(completed.PracticeGrowthRecords),
                "Moving to the album duplicated its auto-saved photo or changed recipe, wallet or receipts.");
            archived = StateCodec.Encode(empty); saves = store.Saves; store.Fail = true;
            Check(service.MoveCurrentPlantToAlbum("synthetic-garden-to-album", source)
                && StateCodec.Encode(service.Snapshot) == archived && store.Saves == saves,
                "Duplicate album transition required another save or changed the empty state."); store.Fail = false;
        }
        using (var service = Open(store, clock))
        {
            Check(StateCodec.Encode(service.Snapshot) == archived && service.CanPlantRecommendedSeed,
                "Reopening after album transition restored the old garden plant.");
            Check(!service.PlantRecommendedSeed("synthetic-garden-to-album", source) && StateCodec.Encode(service.Snapshot) == archived,
                "Album transition identity was reused to plant a seed.");
            Check(service.PlantRecommendedSeed("synthetic-recommended-after-album", source), "Cannot plant after explicit album move: " + service.LastError);
            string next = service.CurrentPlantInstanceId, planted = StateCodec.Encode(service.Snapshot); int saves = store.Saves;
            Check(next != source && service.Snapshot.PlantAppearance.Recipe.GrowthStep == 0
                && PlantCodec.Encode(service.Snapshot.PlantPhotos) == photos, "New seed changed the archived photo.");
            Check(service.MoveCurrentPlantToAlbum("synthetic-garden-to-album", source)
                && StateCodec.Encode(service.Snapshot) == planted && store.Saves == saves,
                "Delayed successful album callback removed the new seed.");
            Check(!service.MoveCurrentPlantToAlbum("synthetic-new-stale-album", source)
                && !service.MoveCurrentPlantToAlbum("synthetic-garden-to-album", next)
                && !service.MoveCurrentPlantToAlbum("synthetic-recommended-after-album", next)
                && StateCodec.Encode(service.Snapshot) == planted,
                "Stale/reused album action replaced or hid the new seed.");
        }
        using (var service = Open(store, clock))
            Check(GardenPlantVisuals.HasCurrentPlant(service.Snapshot) && service.CurrentPlantInstanceId != source
                && service.Snapshot.PlantPhotos.Count == 1, "New seed/album history did not reopen together.");
    }

    static void PlantReflectionSavesWithArchive()
    {
        var clock = new Clock();
        var store = StoredBank(10);
        string plant, archived;
        using (var service = Open(store, clock))
        {
            plant = PlantForBank(service, "reflection");
            Check(service.ApplyStoredPlantGrowth("synthetic-reflection-grow", plant), service.LastError);
            var before = service.Snapshot;
            var photo = before.PlantPhotos.Single(item => item.SourcePlantInstanceId == plant);
            var mesh = PlantGeometry.Build(photo.Recipe);
            Check(mesh.Flowers.Count > 1 && photo.Reflection == null, "Reflection fixture needs several visible flowers and no prior record.");
            string unchanged = StateCodec.Encode(before);
            int saves = store.Saves;
            Check(!service.MoveCurrentPlantToAlbum("synthetic-reflection", plant, "", "")
                && StateCodec.Encode(service.Snapshot) == unchanged, "An empty reflection moved the plant.");
            store.Fail = true;
            Check(!service.MoveCurrentPlantToAlbum("synthetic-reflection", plant, "뿌듯함", "함께 자란 시간")
                && StateCodec.Encode(service.Snapshot) == unchanged && StateCodec.Encode(store.State) == unchanged,
                "A failed save stored the reflection or removed the plant.");
            store.Fail = false;
            clock.Now = clock.Now.AddHours(1);
            Check(service.MoveCurrentPlantToAlbum("synthetic-reflection", plant, "뿌듯함", "함께 자란 시간"), service.LastError);
            var after = service.Snapshot;
            var saved = after.PlantPhotos.Single(item => item.Id == photo.Id);
            var reflection = saved.Reflection;
            var highest = mesh.Flowers.OrderByDescending(f => mesh.Vertices.Skip(f.FirstTriangle * 3)
                .Take(f.TriangleCount * 3).Max(v => v.Y)).First();
            Check(reflection != null && reflection.Mood == "뿌듯함" && reflection.Note == "함께 자란 시간"
                && DateTimeOffset.Parse(reflection.CreatedUtc) == clock.Now
                && reflection.FlowerHead == highest.Head && reflection.FlowerFloret == highest.Floret,
                "The representative emotion was not attached to the highest flower.");
            Check(!GardenPlantVisuals.HasCurrentPlant(after) && service.CanPlantRecommendedSeed && store.Saves == saves + 1
                && before.Coins == after.Coins && before.DailyEmotionRecords.Count == after.DailyEmotionRecords.Count
                && before.PlantPhotos.Count == after.PlantPhotos.Count
                && PlantCodec.Encode(saved.Recipe) == PlantCodec.Encode(photo.Recipe)
                && PlantCodec.Encode(saved.Memos) == PlantCodec.Encode(photo.Memos),
                "The atomic archive changed unrelated records, wallet, or frozen appearance.");
            archived = StateCodec.Encode(after);
            Check(service.MoveCurrentPlantToAlbum("synthetic-reflection", plant, "기쁨", "중복")
                && StateCodec.Encode(service.Snapshot) == archived && store.Saves == saves + 1,
                "Replaying a reflection request replaced the stored emotion.");
            saved.Reflection.FlowerHead = photo.Recipe.Heads.Count;
            InvalidState(after, "A reflection referenced a flower missing from its photo.");
        }
        using (var service = Open(store, clock))
            Check(StateCodec.Encode(service.Snapshot) == archived, "Reopening moved the flower marker or lost the reflection.");

        using (var service = Open(new Store(), clock))
        {
            plant = service.CurrentPlantInstanceId;
            Check(service.SetPlantCompleted(plant, true)
                && service.MoveCurrentPlantToAlbum("synthetic-reflection-early", plant, "편안함", null), service.LastError);
            var photo = service.Snapshot.PlantPhotos.Single();
            Check(photo.DisplayName == GardenPlantVisuals.SpeciesName(photo.Recipe) && photo.Recipe.GrowthStep == 0,
                "An early completion freezes its species name without changing its current growth stage.");
            var saved = photo.Reflection;
            Check(saved.Mood == "편안함" && saved.Note == "" && saved.FlowerHead == -1 && saved.FlowerFloret == -1,
                "An early completion without flowers lost its record or received a fabricated flower.");
        }
    }

    static void RecommendedSeedRetainsStoredGrowthUntilFirstMission()
    {
        var clock = new Clock();
        var historical = new GardenState { MigrationCompleted = true, Nutrient = 71, LegacyGrowth = .3f };
        GardenPlantVisuals.Sync(historical);
        var firstDay = DateTimeOffset.Parse("2026-09-01T10:00:00Z");
        for (int i = 0; i < 23; i++)
        {
            var at = firstDay.AddDays(i); string cycle = at.ToString("yyyy-MM-dd"); historical.LastCycleId = cycle;
            historical.DailyDecisions.Add(new DailyDecision { CycleId = cycle, AppliedUtc = at.ToString("O"), TimeZoneId = "UTC", VisitorId = "" });
            historical.PracticeGrowthRecords.Add(new PracticeGrowthRecord { SessionId = "synthetic-direct-stored-" + i,
                EligibilityKey = cycle + "|free-mission:M17", CycleId = cycle, MissionId = "free-mission:M17", CommittedUtc = at.ToString("O"), Outcome = PracticeGrowthOutcome.Stored });
        }
        historical.StoredGrowthSteps = 23; var store = new Store { State = historical }; string source, planted;
        using (var service = Open(store, clock))
        {
            source = service.CurrentPlantInstanceId;
            Check(service.MoveCurrentPlantToAlbum("synthetic-stored-garden-to-album", source), "Move historical mature plant to album: " + service.LastError);
            var before = service.Snapshot; string saved = StateCodec.Encode(before), records = PlantCodec.Encode(before.PracticeGrowthRecords);
            store.Fail = true;
            Check(!service.PlantRecommendedSeed("synthetic-direct-stored", source) && StateCodec.Encode(service.Snapshot) == saved,
                "Failed direct planting consumed historical stored growth."); store.Fail = false;
            Check(service.PlantRecommendedSeed("synthetic-direct-stored", source), "Direct planting with a stored bank failed: " + service.LastError);
            var after = service.Snapshot; planted = service.CurrentPlantInstanceId;
            Check(after.PlantAppearance.Recipe.GrowthStep == 0 && after.PlantAppearance.Recipe.Counts.Sum() == 0
                && !after.PlantAppearance.IsCompleted && after.StoredGrowthSteps == 23
                && after.PlantStartCommands.Single().AppliedGrowthSteps == 0 && after.Coins == 71
                && PlantCodec.Encode(after.PracticeGrowthRecords) == records && after.PlantPhotos.Count == before.PlantPhotos.Count,
                "Direct planting skipped the promised seed stage or discarded/awarded the old stored bank.");
        }
        using (var service = Open(store, clock))
        {
            Check(service.CurrentPlantInstanceId == planted && service.Snapshot.PlantAppearance.Recipe.GrowthStep == 0
                && service.Snapshot.StoredGrowthSteps == 23, "Reload applied old stored growth to the new recommended seed.");
            Check(service.RefreshCycle(null) && service.BeginSession("synthetic-direct-first-mission", "free-mission:M17", 0)
                && service.StartSession("synthetic-direct-first-mission") && service.CompletePracticeSession("synthetic-direct-first-mission"),
                "Direct seed with an old bank cannot grow: " + service.LastError);
            var after = service.Snapshot;
            Check(after.PlantAppearance.Recipe.GrowthStep == 21 && after.PlantAppearance.Recipe.Counts.Sum() == 10
                && after.StoredGrowthSteps == 14 && after.Coins == 101 && after.PracticeGrowthRecords.Count == 24
                && after.PlantStartCommands.Single().AppliedGrowthSteps == 9
                && after.PracticeGrowthRecords.Last().BeforeStep == 18 && after.PracticeGrowthRecords.Last().AfterStep == 21,
                "First real mission did not apply nine retained steps plus its one credited completion.");
            string result = StateCodec.Encode(after); int saves = store.Saves;
            Check(service.PlantRecommendedSeed("synthetic-direct-stored", source)
                && StateCodec.Encode(service.Snapshot) == result && store.Saves == saves, "Stored-bank direct planting retry changed state.");
        }
    }

    static Store StoredBank(int count)
    {
        var historical = new GardenState { MigrationCompleted = true, Nutrient = 71, LegacyGrowth = .3f };
        GardenPlantVisuals.Sync(historical);
        string[] missions = { "course:P01", "free-mission:M02", "free-mission:M17", "course:P04", "free-mission:M03" };
        for (int i = 0; i < count; i++)
        {
            var at = DateTimeOffset.Parse("2026-09-01T10:00:00Z").AddDays(i);
            string cycle = at.ToString("yyyy-MM-dd"), mission = missions[i % missions.Length];
            historical.LastCycleId = cycle;
            historical.DailyDecisions.Add(new DailyDecision { CycleId = cycle, AppliedUtc = at.ToString("O"), TimeZoneId = "UTC", VisitorId = "" });
            historical.PracticeGrowthRecords.Add(new PracticeGrowthRecord { SessionId = "synthetic-bank-credit-" + i,
                EligibilityKey = cycle + "|" + mission, CycleId = cycle, MissionId = mission,
                CommittedUtc = at.ToString("O"), Outcome = PracticeGrowthOutcome.Stored });
        }
        historical.StoredGrowthSteps = count; return new Store { State = historical };
    }
    static string PlantForBank(GardenStateService service, string suffix)
    {
        string source = service.CurrentPlantInstanceId;
        Check(!service.CanApplyStoredPlantGrowth, "Stored credits were applicable to a completed historical plant.");
        Check(service.MoveCurrentPlantToAlbum("synthetic-bank-album-" + suffix, source), service.LastError);
        Check(service.PlantRecommendedSeed("synthetic-bank-plant-" + suffix, source), service.LastError);
        Check(service.Snapshot.PlantAppearance.Recipe.GrowthStep == 0 && service.CanApplyStoredPlantGrowth,
            "A bank must wait for a separate action or actual mission after seed planting.");
        return service.CurrentPlantInstanceId;
    }
    static int[] CreditProfile(GardenState state, int take, int skip = 0)
    {
        var counts = new int[6];
        foreach (var credit in state.PracticeGrowthRecords.Where(r => r.Outcome == PracticeGrowthOutcome.Stored).Skip(skip).Take(take))
        {
            GrowthCategory category;
            Check(GardenPlantVisuals.TryCategory(credit.MissionId, out category), "Synthetic stored category is missing.");
            counts[(int)category]++;
        }
        return counts;
    }
    static void DeferredStoredGrowthTransactions()
    {
        foreach (int bank in new[] { 3, 10, 23 }) foreach (bool manual in new[] { false, true })
        {
            var store = StoredBank(bank); var clock = new Clock(); string plant, finalState;
            string suffix = bank + "-" + (manual ? "manual" : "mission"), request = "synthetic-bank-apply-" + suffix;
            using (var service = Open(store, clock))
            {
                plant = PlantForBank(service, suffix);
                if (!manual)
                    Check(service.RefreshCycle(null) && service.BeginSession("synthetic-bank-first-mission", "free-mission:M17", 0)
                        && service.StartSession("synthetic-bank-first-mission"), "Start bank application mission.");
                var before = service.Snapshot; string original = StateCodec.Encode(before); int saves = store.Saves;
                Check(!service.ApplyStoredPlantGrowth(before.PlantStartCommands.Single().RequestId, plant)
                    && !service.ApplyStoredPlantGrowth("synthetic-stale-bank", "synthetic-other-plant")
                    && StateCodec.Encode(service.Snapshot) == original, "Invalid bank command changed saved state.");
                Func<bool> apply = () => manual ? service.ApplyStoredPlantGrowth(request, plant) : service.CompletePracticeSession("synthetic-bank-first-mission");
                store.Fail = true; Check(!apply(), "Stored growth save failure was hidden.");
                Check(StateCodec.Encode(service.Snapshot) == original && StateCodec.Encode(store.State) == original && store.Saves == saves,
                    "Failed stored application consumed credits, grew a plant, or awarded coins."); store.Fail = false;
                Check(apply(), "Stored growth cannot retry: " + service.LastError);
                var after = service.Snapshot; int applied = Math.Min(bank, manual ? 10 : 9), missions = applied + (manual ? 0 : 1);
                Check(PlantGrowthSchedule.CompletedMissions(after.PlantAppearance.Recipe) == missions
                    && after.StoredGrowthSteps == bank - applied && !service.CanApplyStoredPlantGrowth
                    && after.Coins == before.Coins + (manual ? 0 : GardenEconomyPolicy.AdditionalMissionCoins),
                    "Stored application counted a credit twice, spent coins or failed to reserve a real mission.");
                var command = after.PlantStartCommands.Single();
                Check(command.AppliedGrowthSteps == applied && !string.IsNullOrEmpty(command.StoredGrowthRequestId)
                    && (manual ? command.StoredGrowthRequestId == request : command.StoredGrowthRequestId.StartsWith("stored-growth:mission:", StringComparison.Ordinal)),
                    "Stored application has no stable, shared lifecycle receipt.");
                var expected = CreditProfile(after, applied);
                Check(WeeklyPlants.Active(after).BaselineCounts.SequenceEqual(expected)
                    && WeeklyPlants.Active(after).BaselineStep == PlantGrowthSchedule.VisualStepForMission(after.PlantAppearance.Recipe, applied),
                    "Stored source order/category was not retained in the baseline.");
                if (!manual)
                {
                    GrowthCategory actual; Check(GardenPlantVisuals.TryCategory("free-mission:M17", out actual), "Missing actual mission category."); expected[(int)actual]++;
                    var receipt = after.PracticeGrowthRecords.Single(r => r.Outcome == PracticeGrowthOutcome.Grown);
                    Check(receipt.BeforeStep == WeeklyPlants.Active(after).BaselineStep && receipt.AfterStep == after.PlantAppearance.Recipe.GrowthStep
                        && after.PlantCollection.Decisions.Count == 1 && after.PlantCollection.Decisions.Single().AwardedUnits == 100,
                        "Auto-applied credits fabricated mission receipts or counted as new awards.");
                }
                Check(after.PlantAppearance.Recipe.Counts.SequenceEqual(expected)
                    && after.PracticeGrowthRecords.Count == before.PracticeGrowthRecords.Count + (manual ? 0 : 1)
                    && after.PlantPhotos.Count == before.PlantPhotos.Count + (missions == 10 ? 1 : 0),
                    "Stored application changed the activity profile or duplicated a completion photo.");
                string committed = StateCodec.Encode(after); saves = store.Saves; store.Fail = true;
                Check(apply() && service.ApplyStoredPlantGrowth(command.StoredGrowthRequestId, plant)
                    && StateCodec.Encode(service.Snapshot) == committed && store.Saves == saves,
                    "Stored application retry needed storage or repeated credit consumption."); store.Fail = false;
                Check(service.PlantRecommendedSeed(command.RequestId, command.ArchivedPlantInstanceId)
                    && StateCodec.Encode(service.Snapshot) == committed && store.Saves == saves,
                    "Original planting command stopped being idempotent after deferred growth.");
                Check(!service.ApplyStoredPlantGrowth("synthetic-second-bank-application", plant)
                    && !service.ApplyStoredPlantGrowth(command.StoredGrowthRequestId, "synthetic-other-plant")
                    && !service.DebugClearPlant(command.StoredGrowthRequestId, plant)
                    && StateCodec.Encode(service.Snapshot) == committed, "A second or colliding command consumed the bank again.");
                var invalid = service.Snapshot; invalid.PlantStartCommands.Single().StoredGrowthRequestId = command.RequestId;
                InvalidState(invalid, "Stored growth identity collided with its planting request.");
                invalid = service.Snapshot; invalid.PlantStartCommands.Single().AppliedGrowthSteps--; invalid.StoredGrowthSteps++;
                InvalidState(invalid, "Stored growth count was detached from its baseline and source profile.");
                finalState = committed;
            }
            using (var service = Open(store, clock))
            {
                Check(StateCodec.Encode(service.Snapshot) == finalState && !service.CanApplyStoredPlantGrowth,
                    "Restart replayed bank growth or re-enabled its action.");
                var receipt = service.Snapshot.PlantStartCommands.Single();
                if (service.Snapshot.PlantAppearance.IsCompleted)
                {
                    Check(service.MoveCurrentPlantToAlbum("synthetic-bank-after-complete-" + suffix, plant), service.LastError);
                    Check(service.PlantRecommendedSeed("synthetic-bank-successor-" + suffix, plant), service.LastError);
                    string next = StateCodec.Encode(service.Snapshot); int saves = store.Saves;
                    Check(service.ApplyStoredPlantGrowth(receipt.StoredGrowthRequestId, plant)
                        && StateCodec.Encode(service.Snapshot) == next && store.Saves == saves,
                        "Old stored-growth retry consumed the successor's remaining bank.");
                }
                else
                {
                    clock.Now = clock.Now.AddDays(1);
                    Check(service.RefreshCycle(null) && service.BeginSession("synthetic-bank-later-mission", "free-mission:M17", 0)
                        && service.StartSession("synthetic-bank-later-mission") && service.CompletePracticeSession("synthetic-bank-later-mission"),
                        "Growth cannot continue after bank application: " + service.LastError);
                    Check(PlantGrowthSchedule.CompletedMissions(service.Snapshot.PlantAppearance.Recipe) == (manual ? 4 : 5)
                        && service.Snapshot.PlantStartCommands.Single().AppliedGrowthSteps == 3,
                        "Later real growth replayed the old bank.");
                }
            }
        }
        var raceStore = StoredBank(3); var raceClock = new Clock();
        using (var service = Open(raceStore, raceClock))
        {
            string plant = PlantForBank(service, "race");
            Check(service.RefreshCycle(null) && service.BeginSession("synthetic-bank-race", "free-mission:M17", 0)
                && service.StartSession("synthetic-bank-race"), "Prepare bank race mission.");
            var manual = Task.Run(() => service.ApplyStoredPlantGrowth("synthetic-bank-race-button", plant));
            var actual = Task.Run(() => service.CompletePracticeSession("synthetic-bank-race"));
            Task.WaitAll(manual, actual); var after = service.Snapshot;
            Check(actual.Result && after.StoredGrowthSteps == 0 && after.PlantStartCommands.Single().AppliedGrowthSteps == 3
                && PlantGrowthSchedule.CompletedMissions(after.PlantAppearance.Recipe) == 4 && after.Coins == 101
                && after.PracticeGrowthRecords.Count(r => r.Outcome == PracticeGrowthOutcome.Grown) == 1,
                "Racing button and first mission applied the bank or mission reward more than once.");
        }
        var mixedStore = StoredBank(23); var mixedClock = new Clock();
        using (var service = Open(mixedStore, mixedClock))
        {
            string original = service.CurrentPlantInstanceId;
            Check(service.BuySeed("synthetic-old-immediate-bank", original, PlantCatalog.All[0].Id), service.LastError);
            string first = service.CurrentPlantInstanceId, firstRecipe = PlantCodec.Encode(service.Snapshot.PlantAppearance.Recipe);
            Check(service.Snapshot.StoredGrowthSteps == 13 && service.Snapshot.PlantStartCommands.Single().AppliedGrowthSteps == 10,
                "Legacy immediate-consumption fixture is not at the retained bank boundary.");
            Check(service.MoveCurrentPlantToAlbum("synthetic-mixed-bank-album", first)
                && service.PlantRecommendedSeed("synthetic-mixed-deferred-seed", first), service.LastError);
            string next = service.CurrentPlantInstanceId;
            Check(service.ApplyStoredPlantGrowth("synthetic-mixed-bank-apply", next), service.LastError);
            var after = service.Snapshot;
            Check(after.StoredGrowthSteps == 3 && after.PlantStartCommands.Sum(c => c.AppliedGrowthSteps) == 20
                && WeeklyPlants.Active(after).BaselineCounts.SequenceEqual(CreditProfile(after, 10, 10))
                && PlantCodec.Encode(after.PlantCollection.Plants.Single(p => p.Id == first).Recipe) == firstRecipe,
                "Deferred consumption replayed already-used credits or changed a legacy immediate-consumption recipe.");
        }
        using (var service = Open(mixedStore, mixedClock)) StateCodec.Validate(service.Snapshot);
    }

    static int Main(string[] args)
    {
        try
        {
            if (!args.Contains("--service-only"))
            {
                SelectionAndGrowth();
                InvalidSelections();
                HistoricalRecipes();
            }
            PurchaseLifecycle();
            EverySpeciesCanBePurchased();
            StoredGrowthCompatibility();
            RecommendationsUsePreviousPlant();
            PurchaseRequiredBeforeNextMission();
            FinishEarnedLastGrowthAfterRestart();
            RecommendedSeedDirectPlanting();
            CompletedGardenMovesToAlbumBeforePlanting();
            PlantReflectionSavesWithArchive();
            RecommendedSeedRetainsStoredGrowthUntilFirstMission();
            DeferredStoredGrowthTransactions();
            Console.WriteLine(checks + " seed checks passed; " + grownProfiles + " species/profile paths, maximum " + maximumTriangles + " triangles.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
