using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CapstoneDesign.Plants;

namespace CapstoneDesign.Runtime.LocalState
{
    public enum MemoryRecordKind { None, SessionReflection, Experience, DailyEmotion }
    public sealed class MemoryOrganState
    {
        public string OrganId, RecordId, CreatedUtc;
        public MemoryRecordKind Kind;
        public int SlotIndex, UtcOffsetMinutes, StyleVersion = 1;
        // The record keeps one attachment snapshot, independent of later growth
        // and text edits. Version 0 is older XML awaiting an atomic upgrade.
        public int AttachmentVersion, CapturedGrowthStep;
        public string NaturalLeafId = "";
        public double CaptureX, CaptureY, CaptureZ;
        public bool AttachmentInferred;
        public bool ShouldSerializeAttachmentVersion() => AttachmentVersion != 0;
        public bool ShouldSerializeCapturedGrowthStep() => AttachmentVersion != 0;
        public bool ShouldSerializeNaturalLeafId() => !string.IsNullOrEmpty(NaturalLeafId);
        public bool ShouldSerializeCaptureX() => AttachmentVersion != 0;
        public bool ShouldSerializeCaptureY() => AttachmentVersion != 0;
        public bool ShouldSerializeCaptureZ() => AttachmentVersion != 0;
        public bool ShouldSerializeAttachmentInferred() => AttachmentInferred;
        internal MemoryOrganState Copy() => (MemoryOrganState)MemberwiseClone();
    }
    public sealed class PlantInstanceState
    {
        public string Id, CreatedUtc, CompletedUtc;
        public int Ordinal;
        public bool Legacy;
        public float LegacyGrowth;
        public string StartedCycleId="", SavedCycleId="", PhotoId="", DisplayName="";
        public bool Completed;
        // Debug removal retires the garden view, never the historical recipe or
        // its earned receipts. Missing fields preserve all existing saves.
        public string DebugClearRequestId="", DebugClearedUtc="";
        public bool DebugCleared => !string.IsNullOrEmpty(DebugClearedUtc);
        public bool ShouldSerializeDebugClearRequestId() => !string.IsNullOrEmpty(DebugClearRequestId);
        public bool ShouldSerializeDebugClearedUtc() => !string.IsNullOrEmpty(DebugClearedUtc);
        public string GardenArchiveRequestId="";
        public bool GardenArchived => !string.IsNullOrEmpty(GardenArchiveRequestId);
        public bool ShouldSerializeGardenArchiveRequestId() => !string.IsNullOrEmpty(GardenArchiveRequestId);
        public float RenderScale=1.9f;
        public int BaselineStep;
        public int[] BaselineCounts=new int[6];
        public List<GardenPlantMemo> Memos=new List<GardenPlantMemo>();
        public PlantRecipe Recipe;
        public List<MemoryOrganState> Memories = new List<MemoryOrganState>();
        internal PlantInstanceState Copy()
        {
            var copy=(PlantInstanceState)MemberwiseClone();
            copy.Recipe=GardenPlantVisuals.CopyRecipe(Recipe);
            copy.Memories=Memories.Select(m=>m.Copy()).ToList();copy.Memos=Memos.Select(m=>m.Copy()).ToList();copy.BaselineCounts=(int[])BaselineCounts.Clone();return copy;
        }
    }
    public sealed class PlantGrowthDecision
    {
        // Keep only an opaque completion token after detailed records are deleted.
        public string SessionToken, PlantId, CycleId, CreatedUtc;
        public bool Granted;
        public int Step, Category;
        // Version 0 is an existing completion: its saved geometry/scale is unchanged.
        public int AccountingVersion, AccountingSequence, AwardedUnits;
        public string SettledParticipationToken, ParticipationEligibilityToken;
        internal PlantGrowthDecision Copy() => (PlantGrowthDecision)MemberwiseClone();
    }
    public sealed class ParticipationGrowthPolicy
    {
        // Reversible engineering defaults, not clinical dose or final reward tuning.
        public const int NormalCompletionUnits = 100;
        public int Version = 1, PartialUnits = 20, DailyPartialUnits = 60, OutstandingPlantUnits = 100;
        internal ParticipationGrowthPolicy Copy() => (ParticipationGrowthPolicy)MemberwiseClone();
    }
    public sealed class ParticipationGrowthDecision
    {
        // These hashes deliberately outlive deletion of detailed mission history.
        public string SessionToken, EligibilityToken, PlantId, CycleId, CreatedUtc, Reason;
        public int Units, Category, AccountingSequence, ConfiguredPartialUnits, DailyLimitUnits, OutstandingLimitUnits, PolicyVersion = 1;
        internal ParticipationGrowthDecision Copy() => (ParticipationGrowthDecision)MemberwiseClone();
    }
    public sealed class PlantCollectionState
    {
        public int PolicyVersion = 1;
        public string ImportedLedgerDigest="";
        public string ActiveId;
        public List<PlantInstanceState> Plants = new List<PlantInstanceState>();
        public List<PlantGrowthDecision> Decisions = new List<PlantGrowthDecision>();
        public List<string> DeletedExperienceTokens = new List<string>();
        public List<string> DeletedEmotionTokens = new List<string>();
        public ParticipationGrowthPolicy ParticipationPolicy = new ParticipationGrowthPolicy();
        public List<ParticipationGrowthDecision> ParticipationDecisions = new List<ParticipationGrowthDecision>();
        internal PlantCollectionState Copy() => new PlantCollectionState {
            PolicyVersion=PolicyVersion,ImportedLedgerDigest=ImportedLedgerDigest,ActiveId=ActiveId,Plants=Plants.Select(p=>p.Copy()).ToList(),
            Decisions=Decisions.Select(d=>d.Copy()).ToList(),DeletedExperienceTokens=new List<string>(DeletedExperienceTokens),
            DeletedEmotionTokens=new List<string>(DeletedEmotionTokens),
            ParticipationPolicy=ParticipationPolicy.Copy(),ParticipationDecisions=ParticipationDecisions.Select(d=>d.Copy()).ToList() };
    }
    public static class WeeklyPlants
    {
        public const int Target = 21, DailyLimit = 3, PageSize = 21;
        public static string Token(string id) => StateCodec.Hash("plant-completion-v1|"+id);
        // ActiveId also retains the last individual's identity while the debug
        // garden is empty. Use HasCurrentPlant for visible/growing availability.
        public static PlantInstanceState Active(GardenState state) => state.PlantCollection?.Plants.FirstOrDefault(p=>p.Id==state.PlantCollection.ActiveId);
        public static int Today(GardenState state) => state.PlantCollection?.Decisions.Count(d=>d.Granted && d.CycleId==state.LastCycleId)??0;
        public static string Title(PlantInstanceState p) => p.Legacy?"이전 정원의 식물":p.Ordinal+"번째 식물";
        public static bool Migrate(GardenState state,string now,bool preserveLegacy)
        {
            return CombinedPlants.Migrate(state,now,!preserveLegacy);
        }
        static PlantInstanceState NewPlant(GardenState state,string now)
        {
            int ordinal=state.PlantCollection.Plants.Where(p=>!p.Legacy).Select(p=>p.Ordinal).DefaultIfEmpty(0).Max()+1;
            string id="weekly-"+ordinal.ToString(CultureInfo.InvariantCulture);
            var recipe=PlantGenerator.Create(state.InstallationId,id,Target,PlantGrowthMode.MissionCompletions);
            recipe.MeshVersion=PlantGeometry.CurrentMeshVersion;
            var plant=new PlantInstanceState{Id=id,Ordinal=ordinal,CreatedUtc=now,Recipe=recipe};
            state.PlantCollection.Plants.Add(plant);state.PlantCollection.ActiveId=id;return plant;
        }
        public static bool UpgradeFlowerLayout(GardenState state)
        {
            if(state.SchemaVersion==3)return false; // A stored recipe never changes on re-entry.
            bool changed=false;
            foreach(var plant in state.PlantCollection.Plants.Where(p=>!p.Legacy && p.Recipe.MeshVersion>=4 && p.Recipe.MeshVersion<PlantGeometry.CurrentMeshVersion))
            {
                plant.Recipe.MeshVersion=PlantGeometry.CurrentMeshVersion;
                PlantGeometry.Build(plant.Recipe); // A failed layout aborts the migration save.
                changed=true;
            }
            return changed;
        }
        // An occurrence key never includes policy version: changing tuning cannot pay it twice.
        public static string ParticipationKey(ActivitySession session,string cycle)
        {
            if(!FocusMissionPolicy.IsFocus(session))return null;
            string identity=session.FocusRole==FocusMissionCatalog.BasicRole
                ? "basic|"+FocusMissionPolicy.ProgramFor(session)+"|"+session.FocusOrder.ToString(CultureInfo.InvariantCulture)
                : "additional|"+session.MissionId+"|"+cycle;
            return StateCodec.Hash("participation-eligibility|"+identity);
        }
        public static int VisualCreditUnits(GardenState state,string plantId) =>
            state.PlantCollection.Decisions.Where(d=>d.PlantId==plantId && d.AccountingVersion>=1).Sum(d=>d.AwardedUnits)
            +state.PlantCollection.ParticipationDecisions.Where(d=>d.PlantId==plantId).Sum(d=>d.Units);
        // Geometry still advances at real completions only. Saved credits add persistent,
        // monotonic physical size, including while the first plant is still a seed.
        public static float VisualScale(GardenState state,string plantId)
        {
            var recipe=state.PlantCollection.Plants.FirstOrDefault(plant=>plant.Id==plantId)?.Recipe;
            // Compact growth retains the 21 visual samples and final size. This
            // presentation value never adds credits, receipts or profile counts.
            double progress=recipe?.GrowthScheduleVersion==PlantGrowthSchedule.CurrentVersion
                ? recipe.GrowthStep : (double)VisualCreditUnits(state,plantId)/ParticipationGrowthPolicy.NormalCompletionUnits;
            return 1f+.06f*(float)Math.Sqrt(progress);
        }
        static int NextAccountingSequence(PlantCollectionState c) => checked(1+Math.Max(
            c.Decisions.Select(d=>d.AccountingSequence).DefaultIfEmpty(0).Max(),
            c.ParticipationDecisions.Select(d=>d.AccountingSequence).DefaultIfEmpty(0).Max()));
        public static void EndParticipation(GardenState state,ActivitySession session,string now)
        {
            if(state.SchemaVersion!=2 || !FocusMissionPolicy.IsFocus(session) || session.FocusReview
                || session.Status!=ParticipationState.Ended || !new[]{"skipped","stopped","alternative"}.Contains(session.FocusEndReason)
                || !session.FocusStepRecords.Any(r=>!string.IsNullOrEmpty(r.PracticeStartedUtc)))return;
            GrowthCategory category;
            if(!GardenPlantVisuals.TryCategory(session.MissionId,out category))return;
            var c=state.PlantCollection;string token=Token(session.SessionId);
            if(c.ParticipationDecisions.Any(d=>d.SessionToken==token))return;
            string key=ParticipationKey(session,state.LastCycleId);
            var plant=Active(state);var policy=c.ParticipationPolicy;int units=0;string reason;
            if(c.ParticipationDecisions.Any(d=>d.EligibilityToken==key && d.Units>0))reason="already-credited";
            else if(c.ParticipationDecisions.Where(d=>d.CycleId==state.LastCycleId).Sum(d=>d.Units)+policy.PartialUnits>policy.DailyPartialUnits)reason="daily-participation-limit";
            else
            {
                if(plant.Recipe.Mature)plant=NewPlant(state,now);
                var settled=new HashSet<string>(c.Decisions.Where(d=>d.SettledParticipationToken!=null).Select(d=>d.SettledParticipationToken));
                int outstanding=c.ParticipationDecisions.Where(d=>d.PlantId==plant.Id && !settled.Contains(d.SessionToken)).Sum(d=>d.Units);
                if(outstanding+policy.PartialUnits>policy.OutstandingPlantUnits)reason="outstanding-participation-limit";
                else {units=policy.PartialUnits;reason="started-then-ended";}
            }
            c.ParticipationDecisions.Add(new ParticipationGrowthDecision {SessionToken=token,EligibilityToken=key,
                PlantId=plant.Id,CycleId=state.LastCycleId,CreatedUtc=now,Units=units,Category=(int)category,Reason=reason,PolicyVersion=policy.Version,
                AccountingSequence=NextAccountingSequence(c),ConfiguredPartialUnits=policy.PartialUnits,
                DailyLimitUnits=policy.DailyPartialUnits,OutstandingLimitUnits=policy.OutstandingPlantUnits});
        }
        public static void Complete(GardenState state,ActivitySession session,string now,int utcOffset)
        {
            if(state.SchemaVersion!=2)return;
            var collection=state.PlantCollection;string token=Token(session.SessionId);
            if(collection.Decisions.Any(d=>d.SessionToken==token))return;
            GrowthCategory category;
            if(!GardenPlantVisuals.TryCategory(session.MissionId,out category))return;
            var plant=Active(state);bool granted=Today(state)<DailyLimit;
            var settled=new HashSet<string>(collection.Decisions.Where(d=>d.SettledParticipationToken!=null).Select(d=>d.SettledParticipationToken));
            string key=ParticipationKey(session,state.LastCycleId);
            var participation=key==null?null:collection.ParticipationDecisions.FirstOrDefault(d=>d.EligibilityToken==key && d.Units>0 && !settled.Contains(d.SessionToken));
            if(granted)
            {
                if(plant.Recipe.Mature)plant=NewPlant(state,now);
                plant.Recipe.Counts[(int)category]++;
                plant.Recipe=PlantGenerator.Advance(plant.Recipe);
                if(plant.Recipe.Mature)plant.CompletedUtc=now;
            }
            collection.Decisions.Add(new PlantGrowthDecision{SessionToken=token,PlantId=plant.Id,CycleId=state.LastCycleId,
                CreatedUtc=now,Granted=granted,Step=plant.Recipe.GrowthStep,Category=(int)category,AccountingVersion=1,AccountingSequence=NextAccountingSequence(collection),
                AwardedUnits=granted?ParticipationGrowthPolicy.NormalCompletionUnits-(participation?.Units??0):0,
                ParticipationEligibilityToken=key,SettledParticipationToken=granted?participation?.SessionToken:null});
            Reflection(state,session,now,utcOffset);
        }
        public static void Reflection(GardenState state,ActivitySession session,string now,int utcOffset)
        {
            if(state.SchemaVersion!=2 && state.SchemaVersion!=3)return;
            var existing=FindMemory(state,MemoryRecordKind.SessionReflection,session.SessionId);
            bool hasText=!string.IsNullOrWhiteSpace(session.Mood)||!string.IsNullOrWhiteSpace(session.Note);
            if(!hasText) { if(existing!=null)Unlink(existing);return; }
            if(existing!=null)return;
            var decision=state.PlantCollection.Decisions.FirstOrDefault(d=>d.SessionToken==Token(session.SessionId));
            // A deliberate late edit can link an old record; migration never does so.
            var practice=state.PracticeGrowthRecords.FirstOrDefault(r=>r.SessionId==session.SessionId && r.Outcome==PracticeGrowthOutcome.Grown);
            var plantId=practice?.PlantInstanceId??decision?.PlantId
                ??(GardenPlantVisuals.HasCurrentPlant(state)?state.PlantCollection.ActiveId:null);
            if(plantId!=null)AddMemory(state,plantId,MemoryRecordKind.SessionReflection,session.SessionId,now,utcOffset);
        }
        public static MemoryOrganState FindMemory(GardenState state,MemoryRecordKind kind,string id) =>
            state.PlantCollection?.Plants.SelectMany(p=>p.Memories).FirstOrDefault(m=>m.Kind==kind && m.RecordId==id);
        public static void AddMemory(GardenState state,string plantId,MemoryRecordKind kind,string recordId,string now,int offset,bool inferLegacyAttachment=false)
        {
            if(FindMemory(state,kind,recordId)!=null)return;
            var plant=state.PlantCollection.Plants.FirstOrDefault(p=>p.Id==plantId);
            if(plant==null || (plant.Legacy && state.SchemaVersion<3))throw new InvalidOperationException("기록을 연결할 식물을 선택해 주세요.");
            int slot=plant.Memories.Count;
            var memory=new MemoryOrganState{OrganId=plant.Id+"/memory/"+slot,SlotIndex=slot,Kind=kind,
                RecordId=recordId,CreatedUtc=now,UtcOffsetMinutes=offset};
            // Reflection can run before the transaction copies its freshly grown
            // appearance into the canonical collection. Use that newer recipe.
            var appearance=state.PlantAppearance?.Recipe;
            var recipe=state.PlantCollection.ActiveId==plantId && appearance?.InstanceId==plantId
                && appearance.GrowthStep>=plant.Recipe.GrowthStep ? appearance : plant.Recipe;
            if(inferLegacyAttachment)CaptureLegacyAttachment(memory,recipe,PlantGeometry.Build(recipe));
            else
            {
                var leaf=PlantMemoryGeometry.HighestLeaf(recipe);
                CaptureAttachment(memory,recipe,leaf?.LeafId,leaf?.Center??new PlantVector(0,0,0),false);
            }
            plant.Memories.Add(memory);
        }
        static void CaptureAttachment(MemoryOrganState memory,PlantRecipe recipe,string leafId,PlantVector point,bool inferred)
        {
            memory.AttachmentVersion=1;memory.CapturedGrowthStep=recipe.GrowthStep;
            memory.NaturalLeafId=leafId??"";memory.CaptureX=point.X;memory.CaptureY=point.Y;memory.CaptureZ=point.Z;
            memory.AttachmentInferred=inferred;
        }
        static void CaptureLegacyAttachment(MemoryOrganState memory,PlantRecipe recipe,PlantMeshData mesh)
        {
            // Older saves know their former extra-sprig slot, not the botanical
            // stage at record time. Preserve that approximate displayed height;
            // do not invent historical growth or regenerate the saved recipe.
            var point=PlantMemoryGeometry.LegacyCapturePoint(memory.SlotIndex);
            var leaf=PlantMemoryGeometry.ResolveLeaf(mesh,new PlantMemoryLeaf { Slot=memory.SlotIndex });
            CaptureAttachment(memory,recipe,leaf?.LeafId,point,true);
        }
        internal static bool UpgradeMemoryAttachments(GardenState state)
        {
            if(state.PlantCollection==null)return false;
            bool changed=false;
            foreach(var plant in state.PlantCollection.Plants)
            {
                var pending=plant.Memories.Where(m=>m.AttachmentVersion==0).ToArray();
                if(pending.Length==0)continue;
                var mesh=PlantGeometry.Build(plant.Recipe);
                foreach(var memory in pending)CaptureLegacyAttachment(memory,plant.Recipe,mesh);
                changed=true;
            }
            return changed;
        }
        internal static void ValidateMemoryAttachment(MemoryOrganState memory,PlantRecipe recipe)
        {
            if(memory.AttachmentVersion==0)
            {
                if(memory.NaturalLeafId!="" || memory.CapturedGrowthStep!=0 || memory.CaptureX!=0 || memory.CaptureY!=0
                    || memory.CaptureZ!=0 || memory.AttachmentInferred)throw new InvalidDataException("Unversioned memory attachment.");
                return;
            }
            if(memory.AttachmentVersion!=1 || memory.NaturalLeafId==null || memory.NaturalLeafId.Length>96
                || memory.CapturedGrowthStep<0 || memory.CapturedGrowthStep>recipe.GrowthStep
                || !PlantGrowthSchedule.IsStableStep(recipe,memory.CapturedGrowthStep)
                || !PlantMath.Finite(memory.CaptureX)||!PlantMath.Finite(memory.CaptureY)||!PlantMath.Finite(memory.CaptureZ)
                || !PlantGenerator.InEnvelope(new PlantVector(memory.CaptureX,memory.CaptureY,memory.CaptureZ)))
                throw new InvalidDataException("Invalid memory attachment.");
            if(memory.NaturalLeafId.Length==0)
            {
                if(memory.CapturedGrowthStep!=0 || !memory.AttachmentInferred
                    && (memory.CaptureX!=0 || memory.CaptureY!=0 || memory.CaptureZ!=0))
                    throw new InvalidDataException("Missing natural memory leaf.");
            }
            else
            {
                string id=memory.NaturalLeafId;
                bool simple=id=="cotyledon/0"||id=="cotyledon/1"||id=="juvenile/0"||id=="juvenile/1";
                int index;
                bool leaf=id.StartsWith("leaf/",StringComparison.Ordinal)
                    && int.TryParse(id.Substring(5),NumberStyles.None,CultureInfo.InvariantCulture,out index)
                    && index>=2 && id=="leaf/"+index.ToString(CultureInfo.InvariantCulture);
                if(memory.CapturedGrowthStep==0 || !simple&&!leaf)
                    throw new InvalidDataException("Invalid natural memory leaf identity.");
            }
        }
        public static void Unlink(MemoryOrganState memory) { memory.Kind=MemoryRecordKind.None;memory.RecordId=null; }
        public static void Validate(GardenState state)
        {
            if(state.SchemaVersion==3){CombinedPlants.Validate(state);return;}
            var c=state.PlantCollection;
            if(state.SchemaVersion==1) { if(c!=null)throw new InvalidDataException("Plant collection requires schema 2.");return; }
            if(c==null || c.PolicyVersion!=1 || c.Plants==null || c.Decisions==null || c.DeletedExperienceTokens==null || c.ParticipationDecisions==null || c.ParticipationPolicy==null || c.Plants.Any(p=>p==null) || c.Decisions.Any(d=>d==null))throw new InvalidDataException("Invalid plant collection.");
            if(c.DeletedExperienceTokens.Any(t=>t==null||t.Length!=64) || c.DeletedExperienceTokens.Distinct().Count()!=c.DeletedExperienceTokens.Count
                || state.Experiences.Any(e=>c.DeletedExperienceTokens.Contains(Token(e.Id))))throw new InvalidDataException("Deleted experience restored by retry.");
            if(c.Plants.Select(p=>p.Id).Distinct().Count()!=c.Plants.Count || c.Plants.Count(p=>p.Legacy)>1 || Active(state)==null || Active(state).Legacy)throw new InvalidDataException("Invalid active plant.");
            var recordKeys=new HashSet<string>();int ordinal=0;
            foreach(var p in c.Plants)
            {
                PlantGenerator.Validate(p.Recipe);
                if(p.Id!=p.Recipe.InstanceId || !Timestamp(p.CreatedUtc) || p.Memories==null)throw new InvalidDataException("Invalid plant identity.");
                if(p.Legacy)
                {
                    if(p.Id!=GardenPlantVisuals.InstanceId || p.Ordinal!=0 || p.Memories.Count!=0 || p.LegacyGrowth!=GardenPlantVisuals.TotalGrowth(state)
                        || p.Recipe.BaseSeed!=state.PlantAppearance.Recipe.BaseSeed || p.Recipe.GrowthStep!=state.PlantAppearance.Recipe.GrowthStep || p.Recipe.MeshVersion!=state.PlantAppearance.Recipe.MeshVersion)throw new InvalidDataException("Legacy plant changed.");
                }
                else
                {
                    if(p.Ordinal!=++ordinal || p.Id!="weekly-"+ordinal || p.Recipe.MaxGrowthSteps!=Target || p.Recipe.GrowthMode!=PlantGrowthMode.MissionCompletions
                        || p.Recipe.Counts.Sum()!=p.Recipe.GrowthStep || (p.Recipe.Mature?!Timestamp(p.CompletedUtc):!string.IsNullOrEmpty(p.CompletedUtc)))throw new InvalidDataException("Invalid weekly progress.");
                    if(p.Id!=c.ActiveId && !p.Recipe.Mature)throw new InvalidDataException("Unfinished archived plant.");
                }
                for(int i=0;i<p.Memories.Count;i++)
                {
                    var m=p.Memories[i];
                    if(m==null || m.SlotIndex!=i || m.OrganId!=p.Id+"/memory/"+i || m.StyleVersion!=1 || !Timestamp(m.CreatedUtc)
                        || m.UtcOffsetMinutes< -840 || m.UtcOffsetMinutes>840 || !Enum.IsDefined(typeof(MemoryRecordKind),m.Kind))throw new InvalidDataException("Invalid memory organ.");
                    ValidateMemoryAttachment(m,p.Recipe);
                    if(m.Kind==MemoryRecordKind.None) { if(m.RecordId!=null)throw new InvalidDataException("Deleted memory retains reference.");continue; }
                    if(string.IsNullOrWhiteSpace(m.RecordId) || !recordKeys.Add(m.Kind+"|"+m.RecordId))throw new InvalidDataException("Duplicate memory reference.");
                    if(m.Kind==MemoryRecordKind.Experience && !state.Experiences.Any(e=>e.Id==m.RecordId))throw new InvalidDataException("Missing experience.");
                    if(m.Kind==MemoryRecordKind.SessionReflection && !state.Sessions.Any(s=>s.SessionId==m.RecordId && s.Status==ParticipationState.RewardCommitted
                        && (!string.IsNullOrWhiteSpace(s.Mood)||!string.IsNullOrWhiteSpace(s.Note))))throw new InvalidDataException("Missing reflection.");
                }
            }
            ValidateParticipation(state);
            if(Active(state).Ordinal!=ordinal)throw new InvalidDataException("Active plant order mismatch.");
            var seen=new HashSet<string>();var steps=new Dictionary<string,int>();var counts=new Dictionary<string,int[]>();var daily=new Dictionary<string,int>();
            foreach(var d in c.Decisions)
            {
                if(d.SessionToken==null || d.SessionToken.Length!=64 || !seen.Add(d.SessionToken) || !Timestamp(d.CreatedUtc)
                    || !state.DailyDecisions.Any(day=>day.CycleId==d.CycleId) || !c.Plants.Any(p=>p.Id==d.PlantId&&!p.Legacy) || d.Category<0 || d.Category>5)throw new InvalidDataException("Invalid growth decision.");
                if(!steps.ContainsKey(d.PlantId)) {steps[d.PlantId]=0;counts[d.PlantId]=new int[6];}
                if(!daily.ContainsKey(d.CycleId))daily[d.CycleId]=0;
                if(d.Granted) {steps[d.PlantId]++;counts[d.PlantId][d.Category]++;daily[d.CycleId]++;}
                else if(daily[d.CycleId]!=DailyLimit)throw new InvalidDataException("Unjustified daily growth limit.");
                if(d.Step!=steps[d.PlantId] || daily[d.CycleId]>DailyLimit)throw new InvalidDataException("Growth decision mismatch.");
            }
            foreach(var p in c.Plants.Where(p=>!p.Legacy))
                if(p.Recipe.GrowthStep!=(steps.TryGetValue(p.Id,out int step)?step:0) || (counts.ContainsKey(p.Id)&&!p.Recipe.Counts.SequenceEqual(counts[p.Id])))throw new InvalidDataException("Recipe differs from growth decisions.");
        }
        static bool ValidPolicy(int partial,int daily,int outstanding) => partial>0 && partial<ParticipationGrowthPolicy.NormalCompletionUnits
            && daily>=partial && daily<=ParticipationGrowthPolicy.NormalCompletionUnits
            && outstanding>=partial && outstanding<=ParticipationGrowthPolicy.NormalCompletionUnits;
        static void ValidateParticipation(GardenState state)
        {
            var c=state.PlantCollection;var policy=c.ParticipationPolicy;
            if(policy.Version!=1 || !ValidPolicy(policy.PartialUnits,policy.DailyPartialUnits,policy.OutstandingPlantUnits))
                throw new InvalidDataException("Invalid participation growth policy.");
            // Detailed history may be deleted and an old command ID retried. Validate the
            // durable ledger itself, not a new live session that happens to reuse that ID.
            var seen=new HashSet<string>();var sequences=new HashSet<int>();
            foreach(var d in c.ParticipationDecisions)
            {
                if(d==null || !Hash(d.SessionToken) || !seen.Add(d.SessionToken) || !Hash(d.EligibilityToken) || !Timestamp(d.CreatedUtc)
                    || !state.DailyDecisions.Any(day=>day.CycleId==d.CycleId) || !c.Plants.Any(p=>p.Id==d.PlantId&&!p.Legacy)
                    || d.Category<0 || d.Category>5 || d.PolicyVersion!=1 || d.AccountingSequence<1 || !sequences.Add(d.AccountingSequence)
                    || !ValidPolicy(d.ConfiguredPartialUnits,d.DailyLimitUnits,d.OutstandingLimitUnits))
                    throw new InvalidDataException("Invalid participation growth receipt.");
            }
            foreach(var d in c.Decisions)
            {
                if(d.AccountingVersion==0)
                {
                    if(d.AccountingSequence!=0 || d.AwardedUnits!=0 || d.SettledParticipationToken!=null || d.ParticipationEligibilityToken!=null)
                        throw new InvalidDataException("Legacy growth accounting changed.");
                    continue;
                }
                if(d.AccountingVersion!=1 || d.AccountingSequence<1 || !sequences.Add(d.AccountingSequence)
                    || (d.ParticipationEligibilityToken!=null && !Hash(d.ParticipationEligibilityToken)))throw new InvalidDataException("Unknown growth accounting.");
            }
            if(sequences.Count>0 && (sequences.Max()!=sequences.Count || sequences.Min()!=1))throw new InvalidDataException("Growth accounting event missing.");
            var events=new SortedDictionary<int,object>();
            foreach(var d in c.ParticipationDecisions)events.Add(d.AccountingSequence,d);
            foreach(var d in c.Decisions.Where(d=>d.AccountingVersion==1))events.Add(d.AccountingSequence,d);
            var eligibility=new HashSet<string>();var paid=new Dictionary<string,ParticipationGrowthDecision>();
            var settled=new HashSet<string>();var daily=new Dictionary<string,int>();var outstanding=new Dictionary<string,int>();
            foreach(var entry in events)
            {
                var participation=entry.Value as ParticipationGrowthDecision;
                if(participation!=null)
                {
                    var d=participation;
                    if(!daily.ContainsKey(d.CycleId))daily[d.CycleId]=0;
                    if(!outstanding.ContainsKey(d.PlantId))outstanding[d.PlantId]=0;
                    string reason=eligibility.Contains(d.EligibilityToken)?"already-credited"
                        : daily[d.CycleId]+d.ConfiguredPartialUnits>d.DailyLimitUnits?"daily-participation-limit"
                        : outstanding[d.PlantId]+d.ConfiguredPartialUnits>d.OutstandingLimitUnits?"outstanding-participation-limit"
                        : "started-then-ended";
                    int expected=reason=="started-then-ended"?d.ConfiguredPartialUnits:0;
                    if(d.Reason!=reason || d.Units!=expected)throw new InvalidDataException("Participation amount or limit reason differs from its ledger.");
                    if(d.Units>0)
                    {
                        eligibility.Add(d.EligibilityToken);paid.Add(d.SessionToken,d);
                        daily[d.CycleId]+=d.Units;outstanding[d.PlantId]+=d.Units;
                    }
                    continue;
                }
                var completion=(PlantGrowthDecision)entry.Value;
                var previous=completion.Granted&&completion.ParticipationEligibilityToken!=null
                    ? paid.Values.FirstOrDefault(p=>p.EligibilityToken==completion.ParticipationEligibilityToken&&!settled.Contains(p.SessionToken)):null;
                if(completion.SettledParticipationToken!=previous?.SessionToken
                    || completion.AwardedUnits!=(completion.Granted?ParticipationGrowthPolicy.NormalCompletionUnits-(previous?.Units??0):0))
                    throw new InvalidDataException("Completion growth total differs from A settlement.");
                if(previous!=null) {settled.Add(previous.SessionToken);outstanding[previous.PlantId]-=previous.Units;}
            }
        }
        static bool Hash(string text) => text!=null && text.Length==64 && text.All(c=>"0123456789ABCDEF".Contains(c));
        static bool Timestamp(string text) => DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out _);
    }

    public sealed partial class GardenStateService
    {
        int RecordOffset => (int)clock.TimeZone.GetUtcOffset(CurrentUtc).TotalMinutes;
        // The memo ID, not its reusable business-day ID, identifies an editable
        // emotion. Every projection changes in the same transaction as its source.
        public bool UpdateDailyEmotion(string memoId,string mood,string note) => Change(next=>
        {
            if((mood?.Length??0)>80||(note?.Length??0)>500||(string.IsNullOrWhiteSpace(mood)&&string.IsNullOrWhiteSpace(note)))throw new ArgumentException("감정이나 메모를 남겨 주세요.");
            var plant=next.PlantCollection.Plants.FirstOrDefault(p=>p.Memos.Any(m=>m.Id==memoId));
            var memo=plant?.Memos.FirstOrDefault(m=>m.Id==memoId)??throw new InvalidOperationException("기록을 찾을 수 없어요.");
            if(memo.Mood!=(mood??"")||memo.Note!=(note??""))next.PrivacyRevision=checked(next.PrivacyRevision+1);
            memo.Mood=mood??"";memo.Note=note??"";
            var record=next.DailyEmotionRecords.FirstOrDefault(r=>r.Id==memo.DailyEmotionRecordId&&r.MemoId==memo.Id&&r.CompletedUtc==memo.CreatedUtc);
            if(record!=null){record.Mood=memo.Mood;record.Note=memo.Note;}
            CombinedPlants.SyncProjections(next);
        });
        public bool DeleteDailyEmotion(string memoId) => Change(next=>
        {
            if(string.IsNullOrWhiteSpace(memoId))throw new ArgumentException("기록을 선택해 주세요.");
            var plant=next.PlantCollection.Plants.FirstOrDefault(p=>p.Memos.Any(m=>m.Id==memoId));
            if(plant==null)return;
            var memo=plant.Memos.First(m=>m.Id==memoId);
            next.DailyEmotionRecords.RemoveAll(r=>r.Id==memo.DailyEmotionRecordId&&r.MemoId==memo.Id&&r.CompletedUtc==memo.CreatedUtc);
            plant.Memos.Remove(memo);next.PrivacyRevision=checked(next.PrivacyRevision+1);
            string token=WeeklyPlants.Token(memo.Id);if(!next.PlantCollection.DeletedEmotionTokens.Contains(token))next.PlantCollection.DeletedEmotionTokens.Add(token);
            var memory=WeeklyPlants.FindMemory(next,MemoryRecordKind.DailyEmotion,memoId);if(memory!=null)WeeklyPlants.Unlink(memory);
            CombinedPlants.SyncProjections(next);
        });
        public bool UpdateReflection(string id,string mood,string note) => Change(next=>
        {
            var session=Session(next,id);
            if(session.Status!=ParticipationState.RewardCommitted || (mood?.Length??0)>80 || (note?.Length??0)>500)throw new InvalidOperationException("완료한 활동의 기록을 확인해 주세요.");
            if(session.Mood!=mood || session.Note!=note)next.PrivacyRevision=checked(next.PrivacyRevision+1);
            session.Mood=mood;session.Note=note;WeeklyPlants.Reflection(next,session,Now,RecordOffset);
        });
        public bool UpdateExperience(string id,string eventText,string body,string emotion,string thought) => Change(next=>
        {
            if(new[]{eventText,body,emotion,thought}.Any(v=>(v?.Length??0)>500))throw new ArgumentException("기록 길이를 확인해 주세요.");
            var e=next.Experiences.FirstOrDefault(x=>x.Id==id)??throw new InvalidOperationException("기록을 찾을 수 없어요.");
            if(e.Event!=(eventText??"") || e.Body!=(body??"") || e.Emotion!=(emotion??"") || e.Thought!=(thought??""))next.PrivacyRevision=checked(next.PrivacyRevision+1);
            e.Event=eventText??"";e.Body=body??"";e.Emotion=emotion??"";e.Thought=thought??"";
        });
        public bool DeleteExperience(string id) => Change(next=>
        {
            if(next.Experiences.RemoveAll(e=>e.Id==id)>0)
            {
                next.PrivacyRevision=checked(next.PrivacyRevision+1);
                next.PlantCollection.DeletedExperienceTokens.Add(WeeklyPlants.Token(id));
            }
            var memory=WeeklyPlants.FindMemory(next,MemoryRecordKind.Experience,id);if(memory!=null)WeeklyPlants.Unlink(memory);
        });
    }
}
