using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using CapstoneDesign.Plants;

namespace CapstoneDesign.Runtime.LocalState
{
    // Only the preview recipe and synthetic additions are persisted. Existing memories
    // are read from the source plant so edits and deletions are reflected immediately.
    public sealed class DebugGardenPlant
    {
        public string SourceId, Generation;
        public int Revision;
        public bool FromEmpty, FreshSeed, Archived;
        public PlantRecipe Recipe;
        public List<DebugGardenLeaf> Leaves = new List<DebugGardenLeaf>();

        public static DebugGardenPlant For(GardenState state)
        {
            var source = state.PlantAppearance.Recipe;
            bool empty = !GardenPlantVisuals.HasCurrentPlant(state);
            var preview = state.DebugPlant;
            if (preview != null && preview.SourceId == source.InstanceId && preview.FromEmpty == empty)
                return preview;
            return new DebugGardenPlant {
                SourceId = source.InstanceId, FromEmpty = empty,
                Recipe = empty ? NewSeed(state.InstallationId, source.InstanceId, null) : GardenPlantVisuals.CopyRecipe(source)
            };
        }

        static PlantRecipe NewSeed(string owner, string source, string species)
        {
            var seed = PlantGenerator.Create(owner, source, PlantGrowthSchedule.VisualTarget,
                PlantGrowthMode.MissionCompletions, species, PlantGrowthSchedule.CurrentVersion);
            seed.MeshVersion = PlantGeometry.CurrentMeshVersion;
            return seed;
        }

        internal DebugGardenPlant Copy() => new DebugGardenPlant {
            SourceId = SourceId, Generation = Generation, Revision = Revision, FromEmpty = FromEmpty, FreshSeed = FreshSeed, Archived = Archived, Recipe = GardenPlantVisuals.CopyRecipe(Recipe),
            Leaves = Leaves.Select(leaf => leaf.Copy()).ToList()
        };

        public bool Matches(DebugGardenPlant other) => other != null && SourceId == other.SourceId
            && Archived == other.Archived && FromEmpty == other.FromEmpty && FreshSeed == other.FreshSeed && Generation == other.Generation
            && Revision == other.Revision && Recipe.BaseSeed == other.Recipe.BaseSeed
            && Recipe.GrowthStep == other.Recipe.GrowthStep;

        internal static void DiscardOrphan(GardenState state)
        {
            var preview = state.DebugPlant;
            if (preview == null || (preview.SourceId == state.PlantAppearance?.Recipe?.InstanceId
                && preview.FromEmpty == !GardenPlantVisuals.HasCurrentPlant(state))) return;
            if (preview.Leaves.Count > 0) state.PrivacyRevision = checked(state.PrivacyRevision + 1);
            state.DebugPlant = null;
        }

        internal void Validate()
        {
            PlantGenerator.Validate(Recipe);
            if (Revision < 0 || string.IsNullOrEmpty(SourceId) || Recipe.InstanceId != SourceId || Leaves == null
                || !PlantGrowthSchedule.IsStableStep(Recipe) || Leaves.Count > PlantGrowthSchedule.MissionTarget(Recipe) + 1)
                throw new InvalidDataException("Invalid plant preview.");
            var steps = new HashSet<int>();
            foreach (var leaf in Leaves)
            {
                var a = leaf?.Attachment;
                if (a == null || !steps.Add(a.CapturedGrowthStep) || a.CapturedGrowthStep < 0 || a.CapturedGrowthStep > Recipe.GrowthStep
                    || !PlantGrowthSchedule.IsStableStep(Recipe, a.CapturedGrowthStep) || a.AttachmentVersion != 1
                    || a.OrganId != SourceId + "/demo-leaf/" + a.CapturedGrowthStep || a.RecordId != a.OrganId
                    || a.Kind != MemoryRecordKind.DailyEmotion || !DateTimeOffset.TryParse(a.CreatedUtc, out _)
                    || !PlantMath.Finite(a.CaptureX) || !PlantMath.Finite(a.CaptureY) || !PlantMath.Finite(a.CaptureZ)
                    || (string.IsNullOrWhiteSpace(leaf.Note) && string.IsNullOrWhiteSpace(leaf.Mood))
                    || (leaf.Note?.Length ?? 0) > 500 || (leaf.Mood?.Length ?? 0) > 50)
                    throw new InvalidDataException("Invalid preview memory.");
            }
        }

        public bool HasLeafAtCurrentStep => Leaves.Any(leaf => leaf.Attachment.CapturedGrowthStep == Recipe.GrowthStep);

        static void MeetDifferentiationMinimum(PlantRecipe recipe)
        {
            int minimum = recipe.GrowthScheduleVersion == 0 ? 6 : 4;
            int missing = minimum - recipe.Counts.Sum();
            if (missing > 0) recipe.Counts[(int)GrowthCategory.Reflection] += missing;
        }

        internal void Grow()
        {
            if (Recipe.Mature) throw new InvalidOperationException("Final growth stage.");
            if (Recipe.GrowthScheduleVersion == 0 && Recipe.SpeciesId == "species:lavender"
                && (Recipe.Heads.Any(h => h.Florets > 6) || Recipe.Heads.Sum(h => h.Florets) + 5 * (Recipe.TargetHeads - Recipe.Heads.Count) > 25))
                RebuildSpecies(Recipe.BaseSeed, Recipe.SpeciesId);
            Recipe.Counts[(int)GrowthCategory.Reflection]++;
            int target = PlantGrowthSchedule.VisualStepForMission(Recipe, PlantGrowthSchedule.CompletedMissions(Recipe) + 1);
            if (Recipe.GrowthStep < Recipe.DifferentiationStep && target >= Recipe.DifferentiationStep)
                MeetDifferentiationMinimum(Recipe);
            Recipe = PlantGenerator.AdvanceMission(Recipe, limitPreviewFlowers: true);
        }

        internal void SelectSpecies(string owner, string species)
        {
            PlantCatalog.Get(species);
            if (Recipe.SeedSpeciesId == species || Recipe.SpeciesId == species) return;
            RebuildSpecies(owner, species);
        }

        void RebuildSpecies(string owner, string species)
        {
            var next = PlantGenerator.Create(owner, Recipe.InstanceId, Recipe.MaxGrowthSteps, PlantGrowthMode.MissionCompletions,
                species, Recipe.GrowthScheduleVersion);
            next.BaseSeed = Recipe.BaseSeed;
            next.MeshVersion = Recipe.MeshVersion;
            next.Counts = (int[])Recipe.Counts.Clone();
            if (Recipe.GrowthStep >= next.DifferentiationStep) MeetDifferentiationMinimum(next);
            while (next.GrowthStep < Recipe.GrowthStep) next = PlantGenerator.Advance(next, limitPreviewFlowers: true);
            Recipe = next;
        }

        internal void Restart(string owner, string species)
        {
            Recipe = NewSeed(owner, SourceId, species);
            Archived = false;
            FreshSeed = true;
            Leaves.Clear();
        }

        internal void AddLeaf(string note, string mood, string now)
        {
            note = (note ?? "").Trim();
            mood = (mood ?? "").Trim();
            if (HasLeafAtCurrentStep || (note.Length == 0 && mood.Length == 0) || note.Length > 500 || mood.Length > 50)
                throw new InvalidOperationException("Enter one preview note per stage, up to 500 characters.");
            var leaf = PlantMemoryGeometry.HighestLeaf(Recipe);
            string id = SourceId + "/demo-leaf/" + Recipe.GrowthStep;
            Leaves.Add(new DebugGardenLeaf {
                Note = note, Mood = mood, Attachment = new MemoryOrganState {
                    OrganId = id, RecordId = id, CreatedUtc = now, Kind = MemoryRecordKind.DailyEmotion,
                    AttachmentVersion = 1, CapturedGrowthStep = Recipe.GrowthStep, NaturalLeafId = leaf?.LeafId ?? "",
                    CaptureX = leaf?.Center.X ?? 0, CaptureY = leaf?.Center.Y ?? 0, CaptureZ = leaf?.Center.Z ?? 0
                }
            });
        }

        public GardenState Project(GardenState source)
        {
            var view = source.Copy();
            var plant = BuildIndividual(FromEmpty || FreshSeed ? null : WeeklyPlants.Active(source));
            view.PlantAppearance = new GardenPlantAppearance { Recipe = Recipe, MissionGrowthVersion = 1, IsCompleted = Recipe.Mature, IsArchived = Archived };
            view.PlantCollection = new PlantCollectionState { ActiveId = SourceId, Plants = new List<PlantInstanceState> { plant } };
            return view;
        }

        internal PlantInstanceState BuildIndividual(PlantInstanceState original)
        {
            var plant = original != null ? original.Copy() : new PlantInstanceState { Id = SourceId };
            // Older plants may have earned a different scale through the historical growth ledger.
            // Keep that size at the fork point, including during a same-stage species change.
            float baselineScale = original?.RenderScale ?? 1.9f;
            int baselineStep = original?.Recipe.GrowthStep ?? 0;
            plant.RenderScale = baselineScale * (float)((1 + .06 * Math.Sqrt(Recipe.GrowthStep)) / (1 + .06 * Math.Sqrt(baselineStep)));
            plant.Recipe = Recipe;
            plant.Completed = Recipe.Mature;
            foreach (var leaf in Leaves)
            {
                var organ = leaf.Attachment.Copy();
                organ.SlotIndex = plant.Memories.Count;
                plant.Memories.Add(organ);
                plant.Memos.Add(new GardenPlantMemo { Id = organ.RecordId, PlantInstanceId = SourceId, CreatedUtc = organ.CreatedUtc,
                    Mood = string.IsNullOrEmpty(leaf.Mood) ? "시연 기록" : leaf.Mood, Note = leaf.Note });
            }
            return plant;
        }
    }

    public sealed class DebugGardenPhoto
    {
        public string Id, StartedCycleId, SavedCycleId;
        public float Scale;
        public DebugGardenPlant Plant;
        public GardenPlantReflection Reflection;
        // Keep references to participant memories. Edits and deletions remain authoritative.
        public List<string> SourceOrgans = new List<string>();

        internal DebugGardenPhoto Copy() => new DebugGardenPhoto {
            Id = Id, StartedCycleId = StartedCycleId, SavedCycleId = SavedCycleId, Scale = Scale,
            Plant = Plant.Copy(), Reflection = Reflection.Copy(), SourceOrgans = new List<string>(SourceOrgans)
        };

        internal void Validate()
        {
            if (Id == null || !Id.StartsWith("demo-photo:", StringComparison.Ordinal) || Plant?.Recipe?.Mature != true
                || Reflection == null || string.IsNullOrWhiteSpace(Reflection.Mood) || Reflection.Mood.Length > 80
                || (Reflection.Note?.Length ?? 0) > 500 || !DateTimeOffset.TryParse(Reflection.CreatedUtc, out _)
                || !PlantMath.Finite(Scale) || Scale <= 0 || SourceOrgans == null)
                throw new InvalidDataException("Invalid demo photo.");
            Plant.Validate();
        }

        // The caller owns a detached read snapshot. Synthetic photos never enter the participant collection.
        public void AppendToAlbumView(GardenState view)
        {
            var source = view.PlantCollection.Plants.FirstOrDefault(p => p.Id == Plant.SourceId);
            var individual = Plant.BuildIndividual(Plant.FromEmpty || Plant.FreshSeed ? null : source);
            individual.Id = Id;
            individual.RenderScale = Scale;
            var allowed = new HashSet<string>(SourceOrgans.Concat(Plant.Leaves.Select(l => l.Attachment.OrganId)));
            individual.Memories.RemoveAll(m => !allowed.Contains(m.OrganId));
            var recordIds = new HashSet<string>(individual.Memories.Select(m => m.RecordId));
            individual.Memos.RemoveAll(m => !recordIds.Contains(m.Id));
            foreach (var memo in individual.Memos) memo.PlantInstanceId = Id;
            view.PlantCollection.Plants.Add(individual);
            view.PlantPhotos.Add(new GardenPlantPhoto { Id = Id, SourcePlantInstanceId = Id, Recipe = Plant.Recipe,
                DisplayName = GardenPlantVisuals.SpeciesName(Plant.Recipe), Scale = Scale, Memos = individual.Memos,
                StartedCycleId = StartedCycleId, SavedCycleId = SavedCycleId, SavedUtc = Reflection.CreatedUtc, Reflection = Reflection });
        }
    }

    public sealed class DebugGardenLeaf
    {
        public string Note, Mood;
        public MemoryOrganState Attachment;
        internal DebugGardenLeaf Copy() => new DebugGardenLeaf { Note = Note, Mood = Mood, Attachment = Attachment.Copy() };
    }

    public sealed partial class GardenStateService
    {
        bool EditPlantDemo(DebugGardenPlant expected, Action<DebugGardenPlant, GardenState> edit, bool allowArchived = false)
        {
            return Change(next => {
                var preview = DebugGardenPlant.For(next);
                if (!preview.Matches(expected) || (preview.Archived && !allowArchived))
                    throw new InvalidOperationException("Preview changed. Reopen the plant controls.");
                edit(preview, next);
                if (preview.Generation == null) preview.Generation = Guid.NewGuid().ToString("N");
                preview.Revision = checked(preview.Revision + 1);
                next.DebugPlant = preview;
            }, updateGarden: false);
        }

        public bool ArchiveDebugPlant(DebugGardenPlant expected, string mood, string note)
        {
            return EditPlantDemo(expected, (preview, next) => {
                mood = mood?.Trim(); note = (note ?? "").Trim();
                if (!preview.Recipe.Mature || string.IsNullOrEmpty(mood) || mood.Length > 80 || note.Length > 500)
                    throw new InvalidOperationException("A mature demo plant and a representative mood are required.");
                var source = preview.FromEmpty || preview.FreshSeed ? null : WeeklyPlants.Active(next);
                var flower = PlantGeometry.Build(preview.Recipe).HighestFlower();
                next.DebugPlantAlbum.Add(new DebugGardenPhoto {
                    Id = "demo-photo:" + Guid.NewGuid().ToString("N"), Plant = preview.Copy(),
                    StartedCycleId = source?.StartedCycleId ?? "", SavedCycleId = CycleFor(next),
                    Scale = preview.BuildIndividual(source).RenderScale,
                    SourceOrgans = source?.Memories.Select(m => m.OrganId).ToList() ?? new List<string>(),
                    Reflection = new GardenPlantReflection { CreatedUtc = Now, Mood = mood, Note = note,
                        FlowerHead = flower?.Head ?? -1, FlowerFloret = flower?.Floret ?? -1 }
                });
                preview.Archived = true;
            });
        }
        public bool AdvanceDebugPlant(DebugGardenPlant expected) => EditPlantDemo(expected, (p, s) => p.Grow());
        public bool SelectDebugPlant(DebugGardenPlant expected, string species) => EditPlantDemo(expected, (p, s) => p.SelectSpecies(s.InstallationId, species));
        public bool RestartDebugPlant(DebugGardenPlant expected, string species) => EditPlantDemo(expected, (p, s) => {
            if (p.Leaves.Count > 0) s.PrivacyRevision = checked(s.PrivacyRevision + 1);
            p.Restart(s.InstallationId, species);
        }, allowArchived: true);
        public bool AddDebugPlantLeaf(DebugGardenPlant expected, string note, string mood = null) => EditPlantDemo(expected, (p, s) => p.AddLeaf(note, mood, Now));
    }
}
