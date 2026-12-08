using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime.LocalState;

// Synthetic state only. Clearing the visible plant retains its historical owner,
// without completing it, creating a replacement seed, or resetting earned data.
static class DebugPlantClearTests
{
    static int checks;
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
            if (Fail) throw new IOException("Synthetic plant clear save failure.");
            State = StateCodec.Clone(candidate); Saves++;
        }
    }
    static void Check(bool ok, string message) { checks++; if (!ok) throw new Exception(message); }
    static GardenStateService Open(IStateStore store, Clock clock)
    {
        var service = new GardenStateService(store, clock, new DemoBalanceConfig { VisitorChancePercent = 0 });
        Check(service.Open(), "Open synthetic clear state: " + service.LastError); return service;
    }
    static string Saved(GardenStateService service) => StateCodec.Encode(service.Snapshot);
    static PlantInstanceState Plant(GardenState state, string id) => state.PlantCollection.Plants.Single(p => p.Id == id);
    static void Equal<T>(T a, T b, string message) => Check(PlantCodec.Encode(a) == PlantCodec.Encode(b), message);
    static void Invalid(GardenState value, string message)
    {
        bool rejected = false;
        try { StateCodec.Validate(value); }
        catch (InvalidDataException) { rejected = true; }
        catch (ArgumentException) { rejected = true; }
        Check(rejected, message);
    }
    static void Ready(GardenStateService service, string id, string code, int order = 0)
    {
        Check(service.BeginFocusSession(id, code, order), "Select synthetic mission " + id + ": " + service.LastError);
        Check(service.StartSession(id), "Start synthetic mission " + id + ": " + service.LastError);
        var session = service.Snapshot.Sessions.Single(s => s.SessionId == id);
        var mission = FocusMissionCatalog.FindForSession(session);
        for (int i = 0; i < mission.Steps.Length; i++)
        {
            var step = mission.Steps[i];
            string answer = step.RequiredAnswer ? step.Options.FirstOrDefault() ?? "synthetic answer" : null;
            Check(service.ConfirmFocusStep(id, i, answer, answer == null), "Confirm synthetic mission: " + service.LastError);
        }
    }
    static void CompleteDay(GardenStateService service, string suffix)
    {
        Check(service.RefreshCycle(null), "Refresh synthetic day.");
        Check(service.SelectMbctProgram("8w"), "Select synthetic course.");
        int order = FocusMissionPolicy.NextOrder(service.Snapshot, "8w");
        Ready(service, "synthetic-basic-" + suffix, FocusMissionPolicy.MissionAt(order, "8w").Code, order);
        Check(service.CompletePracticeSession("synthetic-basic-" + suffix), "Complete basic: " + service.LastError);
        Ready(service, "synthetic-additional-" + suffix, "M03");
        Check(service.CompletePracticeSession("synthetic-additional-" + suffix), "Complete additional: " + service.LastError);
        Check(service.BeginDailyEmotion(service.CurrentCycleId), "Begin synthetic daily emotion: " + service.LastError);
        Check(service.CompleteDailyEmotion(DailyEmotionPolicy.RecordId(service.CurrentCycleId), "synthetic calm", "synthetic retained note"),
            "Complete synthetic daily emotion: " + service.LastError);
    }
    static void Preserved(GardenState before, GardenState after, string source)
    {
        Check(before.Coins == after.Coins && before.GardenXp == after.GardenXp && before.LegacyGrowth == after.LegacyGrowth,
            "Clearing changed wallet, XP or historical growth.");
        Equal(before.Environments, after.Environments, "Clearing changed furniture.");
        Equal(before.PurchaseCommands, after.PurchaseCommands, "Clearing changed purchases.");
        Equal(before.PurchaseReceipts, after.PurchaseReceipts, "Clearing changed purchase receipts.");
        Equal(before.RewardReceipts, after.RewardReceipts, "Clearing changed reward receipts.");
        Equal(before.Sessions, after.Sessions, "Clearing changed sessions or recommendation inputs.");
        Equal(before.DailyEmotionRecords, after.DailyEmotionRecords, "Clearing changed emotion history.");
        Equal(before.Experiences, after.Experiences, "Clearing changed experience history.");
        Equal(before.PracticeGrowthRecords, after.PracticeGrowthRecords, "Clearing changed growth receipts.");
        Equal(before.PlantStartCommands, after.PlantStartCommands, "Clearing changed seed receipts.");
        Equal(before.PlantPhotos, after.PlantPhotos, "Clearing changed album snapshots.");
        Equal(before.PhotoSaveCommands, after.PhotoSaveCommands, "Clearing changed album receipts.");
        Equal(before.PlantCollection.Decisions, after.PlantCollection.Decisions, "Clearing changed growth accounting.");
        Equal(before.PlantCollection.ParticipationDecisions, after.PlantCollection.ParticipationDecisions, "Clearing changed retained partial growth.");
        Equal(before.DailyDecisions, after.DailyDecisions, "Clearing changed daily recommendation decisions.");
        Equal(before.PracticePreferences, after.PracticePreferences, "Clearing changed practice preferences.");
        Check(before.StoredGrowthSteps == after.StoredGrowthSteps, "Clearing lost previously stored growth.");
        Check(before.PlantCollection.Plants.Count == after.PlantCollection.Plants.Count, "Clearing deleted an owner or fabricated a new seed.");
        foreach (var previous in before.PlantCollection.Plants)
        {
            var current = Plant(after, previous.Id);
            if (previous.Id != source) { Equal(previous, current, "Clearing modified another plant."); continue; }
            Equal(previous.Recipe, current.Recipe, "Clearing rerolled, reset or advanced the recipe.");
            Equal(previous.Memos, current.Memos, "Clearing lost memo ownership.");
            Equal(previous.Memories, current.Memories, "Clearing changed memory links.");
            Check(previous.Completed == current.Completed && previous.CompletedUtc == current.CompletedUtc
                && previous.RenderScale == current.RenderScale && previous.CreatedUtc == current.CreatedUtc,
                "Clearing fabricated completion or changed historical dimensions/dates.");
        }
    }
    static void Empty(GardenStateService service, string source)
    {
        var state = service.Snapshot;
        Check(!GardenPlantVisuals.HasCurrentPlant(state) && !GardenSeedPolicy.HasGrowingPlant(state)
            && !GardenPlantVisuals.CanGrow(state), "Cleared garden still has a visible/growing seed.");
        Check(service.CanBuySeed && GardenSeedPolicy.CanBuySeed(state) && service.MissionPlantAvailability != null,
            "Empty garden did not enable seed shop and block mission starts.");
        Check(Plant(state, source).DebugCleared && !string.IsNullOrEmpty(Plant(state, source).DebugClearRequestId)
            && state.PlantAppearance.IsArchived && state.PlantCollection.ActiveId == source,
            "Empty projection lost its retained historical owner.");
        StateCodec.Validate(state);
    }
    static void FreshLifecycleAndFailure()
    {
        var clock = new Clock(); var store = new Store(); string source, cleared, successor;
        using (var service = Open(store, clock))
        {
            source = service.CurrentPlantInstanceId; var before = service.Snapshot;
            Check(!PlantCodec.Encode(Plant(before, source)).Contains("DebugClear"), "Uncleared historical serialization gained clear fields.");
            string initial = Saved(service); int saves = store.Saves;
            Check(!service.DebugClearPlant("", source) && !service.DebugClearPlant("synthetic-wrong-owner", "synthetic-missing")
                && Saved(service) == initial && store.Saves == saves, "Invalid clear request mutated state.");
            store.Fail = true;
            Check(!service.DebugClearPlant("synthetic-clear-fresh", source), "Synthetic clear storage failure was hidden.");
            Check(Saved(service) == initial && StateCodec.Encode(store.State) == initial && store.Saves == saves,
                "Failed clear changed live or durable state.");
            store.Fail = false;
            var attempts = Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.DebugClearPlant("synthetic-clear-fresh", source))).ToArray();
            Task.WaitAll(attempts);
            Check(attempts.All(t => t.Result) && store.Saves == saves + 1, "Concurrent clear retries were not one atomic write.");
            Preserved(before, service.Snapshot, source); Empty(service, source);
            cleared = Saved(service); saves = store.Saves; store.Fail = true;
            Check(service.DebugClearPlant("synthetic-clear-fresh", source) && Saved(service) == cleared && store.Saves == saves,
                "Successful clear retry required storage or changed state."); store.Fail = false;
            Check(service.DebugClearPlant("synthetic-already-empty", source) && Saved(service) == cleared && store.Saves == saves,
                "Repeated clear of an already empty planter rewrote its timestamp or marker.");
            var malformed = service.Snapshot; malformed.PlantAppearance.IsArchived = false;
            Invalid(malformed, "A cleared plant with a visible projection was accepted.");
            Check(!service.BeginSession("synthetic-empty-additional", "free-mission:M17", 0)
                && !service.BeginFocusSession("synthetic-empty-basic", "P01", 1)
                && Saved(service) == cleared, "A mission started with no seed.");
        }
        using (var service = Open(store, clock))
        {
            Check(Saved(service) == cleared, "Reload resurrected a cleared seed or changed its history."); Empty(service, source);
            string recommendation = GardenSeedPolicy.Recommendation(service.Snapshot);
            Check(PlantCatalog.All.Any(s => s.Id == recommendation), "Empty garden lacks a valid deterministic recommendation.");
            Check(service.BuySeed("synthetic-after-clear", source, recommendation), "Cannot buy after clear: " + service.LastError);
            successor = service.CurrentPlantInstanceId;
            Check(successor != source && GardenPlantVisuals.HasCurrentPlant(service.Snapshot) && !service.CanBuySeed
                && service.Snapshot.PlantAppearance.Recipe.GrowthStep == 0 && service.Snapshot.PlantAppearance.Recipe.Counts.Sum() == 0,
                "Purchase did not create exactly one independent seed.");
            string purchased = Saved(service); int saves = store.Saves;
            Check(service.DebugClearPlant("synthetic-clear-fresh", source) && Saved(service) == purchased && store.Saves == saves,
                "Retrying an old clear erased the newly purchased seed.");
            Check(!service.DebugClearPlant("synthetic-stale-clear", source)
                && !service.DebugClearPlant("synthetic-clear-fresh", successor)
                && !service.DebugClearPlant("synthetic-after-clear", successor)
                && Saved(service) == purchased, "Stale, reused or purchase-colliding clear request was accepted.");
            Check(service.RefreshCycle(null) && service.BeginSession("synthetic-new-growth", "free-mission:M17", 0)
                && service.StartSession("synthetic-new-growth") && service.CompletePracticeSession("synthetic-new-growth"),
                "Newly purchased seed cannot grow: " + service.LastError);
            Check(service.Snapshot.PlantAppearance.Recipe.GrowthStep == 2 && Plant(service.Snapshot, source).Recipe.GrowthStep == 0,
                "New growth was credited to the cleared seed.");
            var invalid = service.Snapshot; Plant(invalid, source).DebugClearedUtc = "";
            Invalid(invalid, "A clear receipt without its timestamp was accepted.");
            invalid = service.Snapshot; Plant(invalid, source).DebugClearRequestId = "";
            Invalid(invalid, "A cleared historical individual without a command identity was accepted.");
            invalid = service.Snapshot; Plant(invalid, source).DebugClearedUtc = "invalid-date";
            Invalid(invalid, "Malformed clear timestamp was accepted.");
            invalid = service.Snapshot; Plant(invalid, source).DebugClearRequestId = invalid.PlantStartCommands.Single().RequestId;
            Invalid(invalid, "Persisted clear marker collided with a seed purchase.");
        }
        using (var service = Open(store, clock))
            Check(service.CurrentPlantInstanceId == successor && service.Snapshot.PlantAppearance.Recipe.GrowthStep == 2,
                "New seed and old clear marker failed to reopen together.");
    }
    static void RichHistoryAndRepeatedClear()
    {
        var clock = new Clock(); var store = new Store(); string second, stateAfterThird;
        using (var service = Open(store, clock))
        {
            CompleteDay(service, "first");
            for (int i = 0; i < 15; i++) Check(service.AddTestCoins(), "Fund synthetic furniture.");
            Check(service.PurchaseEnvironment("synthetic-furniture-one", "environment:E01", "left"), "Buy synthetic mini flower garden.");
            Check(service.PurchaseEnvironment("synthetic-furniture-two", "environment:E02", "right"), "Buy synthetic shelter.");
            Check(service.SaveExperience("synthetic-experience-before", "중립", "synthetic event", "", "synthetic calm", ""), "Save synthetic experience: " + service.LastError);
            string first = service.CurrentPlantInstanceId;
            Check(service.SetPlantCompleted(first, true), "Complete first owner to retain one existing photo.");
            Check(service.BuySeed("synthetic-second-seed", first, PlantCatalog.All[0].Id), "Create second individual.");
            second = service.CurrentPlantInstanceId; clock.Now = clock.Now.AddDays(1); CompleteDay(service, "second");
            var before = service.Snapshot;
            Check(before.PlantPhotos.Count == 1 && Plant(before, second).Recipe.GrowthStep > 0 && !Plant(before, second).Completed
                && Plant(before, second).Memos.Count == 1 && before.Environments.Count == 2, "Rich partial clear fixture is incomplete.");
            Check(!service.DebugClearPlant("synthetic-furniture-one", second), "Furniture command identity was reused for clear.");
            Check(!service.DebugClearPlant(before.PhotoSaveCommands[0].RequestId, second), "Album command identity was reused for clear.");
            Check(service.DebugClearPlant("synthetic-clear-partial", second), "Clear partial retained owner: " + service.LastError);
            Preserved(before, service.Snapshot, second); Empty(service, second);
            var clearedMemories = Plant(service.Snapshot, second).Memories;
            Check(service.SaveExperience("synthetic-experience-empty", "중립", "synthetic independent event", "", "", ""),
                "A record could not be stored while the garden is empty: " + service.LastError);
            Equal(clearedMemories, Plant(service.Snapshot, second).Memories, "A newly written record attached a leaf to the cleared plant.");
            Check(service.Snapshot.Experiences.Count == 2, "Empty-garden record disappeared.");
        }
        using (var service = Open(store, clock))
        {
            Empty(service, second); var beforeBuy = service.Snapshot;
            Check(service.BuySeed("synthetic-third-seed", second, PlantCatalog.All[1].Id),
                "Partial cleared owner cannot be succeeded while retaining historical receipts: " + service.LastError);
            Equal(beforeBuy.PlantCollection.Plants, service.Snapshot.PlantCollection.Plants.Take(2).ToList(), "Seed purchase changed old owners/memos.");
            Equal(beforeBuy.PlantPhotos, service.Snapshot.PlantPhotos, "Seed purchase archived an unfinished cleared owner.");
            Check(service.Snapshot.DailyEmotionRecords.Count == 2 && service.Snapshot.PracticeGrowthRecords.Count == 4
                && service.Snapshot.PlantStartCommands.Count == 2 && service.Snapshot.Environments.Count == 2
                && service.Snapshot.Coins == beforeBuy.Coins, "Successor lost retained activity, furniture, coins or receipt chains.");
            stateAfterThird = Saved(service);
        }
        using (var service = Open(store, clock))
        {
            Check(Saved(service) == stateAfterThird, "Historical cleared memo/receipt chains fail after restart.");
            var retired = Plant(service.Snapshot, second); string memoId = retired.Memos.Single().Id;
            int coins = service.CoinBalance; var growth = service.Snapshot.PracticeGrowthRecords;
            Check(service.UpdateDailyEmotion(memoId, "synthetic revised calm", "synthetic edited note"),
                "Retired plant emotion cannot be edited: " + service.LastError);
            Check(Plant(service.Snapshot, second).Memos.Single().Note == "synthetic edited note"
                && service.Snapshot.DailyEmotionRecords.Any(r => r.MemoId == memoId && r.Note == "synthetic edited note"),
                "Retired memo/source edit disagrees.");
            Check(service.DeleteDailyEmotion(memoId), "Retired plant emotion cannot be deleted: " + service.LastError);
            Check(Plant(service.Snapshot, second).Memos.Count == 0
                && !service.Snapshot.DailyEmotionRecords.Any(r => r.MemoId == memoId)
                && Plant(service.Snapshot, second).Memories.All(m => m.RecordId != memoId)
                && service.CoinBalance == coins, "Deleting a retired memo lost reward history or left its linked leaf.");
            Equal(retired.Recipe, Plant(service.Snapshot, second).Recipe, "Editing/deleting a retired memo changed its recipe.");
            Equal(growth, service.Snapshot.PracticeGrowthRecords, "Editing/deleting a retired memo changed growth receipts.");
            string third = service.CurrentPlantInstanceId; var before = service.Snapshot;
            Check(service.DebugClearPlant("synthetic-clear-third", third), "Clear a previously purchased zero-stage seed.");
            Preserved(before, service.Snapshot, third);
            Check(service.BuySeed("synthetic-fourth-seed", third, PlantCatalog.All[2].Id), "Cannot buy again after repeated clear: " + service.LastError);
            Check(service.Snapshot.PlantCollection.Plants.Count == 4 && service.Snapshot.PlantPhotos.Count == 1,
                "Repeated clear fabricated album entries or lost historical individuals.");
        }
        using (var service = Open(store, clock)) StateCodec.Validate(service.Snapshot);
    }
    static void CompletedPlantClear()
    {
        var store = new Store(); var clock = new Clock(); string source, result;
        using (var service = Open(store, clock))
        {
            source = service.CurrentPlantInstanceId;
            for (int i = 0; i < 10; i++)
            {
                if (i > 0) clock.Now = clock.Now.AddDays(1);
                string session = "synthetic-mature-" + i;
                Check(service.RefreshCycle(null) && service.BeginSession(session, "free-mission:M17", 0)
                    && service.StartSession(session) && service.CompletePracticeSession(session), "Grow completed fixture: " + service.LastError);
            }
            var before = service.Snapshot;
            Check(before.PlantAppearance.Recipe.Mature && before.PlantPhotos.Count == 1, "Fixture did not finish naturally.");
            Check(service.DebugClearPlant("synthetic-clear-mature", source), "Clear mature plant: " + service.LastError);
            Preserved(before, service.Snapshot, source); Empty(service, source); result = Saved(service);
        }
        using (var service = Open(store, clock))
        {
            Check(Saved(service) == result, "Mature clear/photo state did not reopen.");
            Check(service.BuySeed("synthetic-after-mature-clear", source, PlantCatalog.All[0].Id), "Purchase after mature clear failed.");
            Check(service.Snapshot.PlantPhotos.Count == 1 && service.Snapshot.PracticeGrowthRecords.Count == 10 && service.CoinBalance == 300,
                "Mature clear/purchase duplicated photo, credit or reward.");
        }
    }
    static void HistoricalRecipeClear()
    {
        var store = new Store(); var clock = new Clock(); string source, historicalRecipe;
        using (var service = new GardenStateService(store, clock, new DemoBalanceConfig(),
            new LegacySnapshot { Nutrient = 137, GardenXp = 81, Growth = .2f }))
        {
            Check(service.Open(), "Open synthetic historical twelve-stage plant: " + service.LastError);
            source = service.CurrentPlantInstanceId; var before = service.Snapshot;
            historicalRecipe = PlantCodec.Encode(before.PlantAppearance.Recipe);
            Check(before.PlantAppearance.Recipe.MaxGrowthSteps == 12 && before.PlantAppearance.Recipe.GrowthScheduleVersion == 0,
                "Historical fixture was silently converted to compact growth.");
            Check(service.DebugClearPlant("synthetic-legacy-clear", source), "Clear historical recipe: " + service.LastError);
            Preserved(before, service.Snapshot, source); Empty(service, source);
        }
        using (var service = Open(store, clock))
        {
            Check(service.BuySeed("synthetic-after-legacy-clear", source, PlantCatalog.All[0].Id),
                "Historical cleared recipe prevents a new seed: " + service.LastError);
            Check(PlantCodec.Encode(Plant(service.Snapshot, source).Recipe) == historicalRecipe
                && service.Snapshot.PlantAppearance.Recipe.GrowthScheduleVersion == 1 && service.CoinBalance == 137,
                "Buying a new seed changed old recipe serialization, wallet or new growth schedule.");
        }
        using (var service = Open(store, clock)) StateCodec.Validate(service.Snapshot);
    }
    static void ActiveAndPendingReceipts()
    {
        foreach (bool alreadyGrown in new[] { false, true })
        foreach (bool buyBeforeFinish in new[] { false, true })
        {
            var store = new Store(); var clock = new Clock(); string source;
            using (var service = Open(store, clock))
            {
                Check(service.RefreshCycle(null), "Open pending cycle."); Ready(service, "synthetic-pending", "M03");
                source = service.CurrentPlantInstanceId;
                if (alreadyGrown) Check(service.CommitPracticeGrowth("synthetic-pending"), "Create historical split growth receipt.");
                var before = service.Snapshot;
                Check(service.DebugClearPlant("synthetic-clear-pending", source), "Clear pending practice: " + service.LastError);
                Preserved(before, service.Snapshot, source);
            }
            using (var service = Open(store, clock))
            {
                if (buyBeforeFinish) Check(service.BuySeed("synthetic-pending-successor", source, PlantCatalog.All[0].Id), "Buy before pending completion.");
                if (!alreadyGrown && !buyBeforeFinish)
                {
                    string empty = Saved(service);
                    Check(!service.CompletePracticeSession("synthetic-pending") && Saved(service) == empty,
                        "Ungrown practice completed/gained coins without a seed.");
                    Check(service.BuySeed("synthetic-pending-successor", source, PlantCatalog.All[0].Id), "Unblock preserved practice with seed purchase.");
                }
                Check(service.CompletePracticeSession("synthetic-pending"), "Preserved pending practice cannot finalize: " + service.LastError);
                var after = service.Snapshot;
                Check(after.PracticeGrowthRecords.Count == 1 && after.Coins == 30
                    && after.Sessions.Single().Status == ParticipationState.RewardCommitted,
                    "Pending completion lost or duplicated growth/reward.");
                var receipt = after.PracticeGrowthRecords.Single();
                Check(receipt.PlantInstanceId == (alreadyGrown ? source : service.CurrentPlantInstanceId),
                    "Previously earned growth migrated to a different owner.");
                Check(Plant(after, source).Recipe.GrowthStep == (alreadyGrown ? 2 : 0), "Historical recipe changed during pending finalization.");
                if (alreadyGrown && !buyBeforeFinish) Empty(service, source);
                string committed = Saved(service); int saves = store.Saves; store.Fail = true;
                Check(service.CompletePracticeSession("synthetic-pending") && Saved(service) == committed && store.Saves == saves,
                    "Finalized practice retried its award or demanded storage."); store.Fail = false;
            }
            using (var service = Open(store, clock)) StateCodec.Validate(service.Snapshot);
        }
    }
    static void RealFileFailureAndReload()
    {
        string prefix = Path.Combine(Path.GetTempPath(), "capstone-debug-plant-clear-");
        string directory = prefix + Guid.NewGuid().ToString("N"), path = Path.Combine(directory, "synthetic-state.xml");
        string source, committed;
        Directory.CreateDirectory(directory);
        try
        {
            var clock = new Clock();
            using (var file = new FileStateStore(path))
            using (var service = Open(file, clock))
            {
                source = service.CurrentPlantInstanceId; string before = Saved(service), durable = File.ReadAllText(path);
                Directory.CreateDirectory(path + ".tmp");
                Check(!service.DebugClearPlant("synthetic-file-clear", source) && Saved(service) == before
                    && File.ReadAllText(path) == durable, "Real staging failure lost the original plant.");
                Directory.Delete(path + ".tmp");
                Check(service.DebugClearPlant("synthetic-file-clear", source), "Real staging failure could not retry: " + service.LastError);
                committed = Saved(service); Empty(service, source);
            }
            using (var file = new FileStateStore(path))
            using (var service = Open(file, clock))
            {
                Check(Saved(service) == committed, "Real file reload recreated a seed.");
                Check(service.DebugClearPlant("synthetic-file-clear", source) && Saved(service) == committed,
                    "Real file clear retry changed the committed empty state.");
                Check(service.BuySeed("synthetic-file-buy", source, PlantCatalog.All[0].Id), "Real file seed purchase failed.");
            }
            using (var file = new FileStateStore(path))
            using (var service = Open(file, clock))
                Check(GardenPlantVisuals.HasCurrentPlant(service.Snapshot) && service.CurrentPlantInstanceId != source,
                    "Real file successor failed to reopen.");
        }
        finally
        {
            string resolved = Path.GetFullPath(directory);
            if (!resolved.StartsWith(Path.GetFullPath(prefix), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected synthetic fixture cleanup target.");
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }
    static void Main()
    {
        FreshLifecycleAndFailure(); RichHistoryAndRepeatedClear(); CompletedPlantClear(); HistoricalRecipeClear();
        ActiveAndPendingReceipts(); RealFileFailureAndReload();
        Console.WriteLine("Debug plant clear tests passed: " + checks + " assertions.");
    }
}
