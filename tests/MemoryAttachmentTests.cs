using System;
using System.IO;
using System.Linq;
using CapstoneDesign.Plants;
using CapstoneDesign.Runtime.LocalState;

// Synthetic XML stores only; no Unity, device or real app save.
static class MemoryAttachmentTests
{
    static int checks;
    sealed class Clock : IClock
    {
        public DateTimeOffset Now=DateTimeOffset.Parse("2026-11-16T10:00:00Z");
        public DateTimeOffset UtcNow=>Now;
        public TimeZoneInfo TimeZone=>TimeZoneInfo.Utc;
    }
    sealed class Store : IStateStore
    {
        public string Xml;
        public int Saves;
        public bool Fail;
        public GardenState Load()=>Xml==null?null:StateCodec.Decode(Xml);
        public void Save(GardenState state)
        {
            if(Fail)throw new IOException("Synthetic attachment save failure");
            Xml=StateCodec.Encode(state);Saves++;
        }
    }
    static void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
    static GardenStateService Service(Store store,Clock clock)=>new GardenStateService(store,clock,new DemoBalanceConfig{VisitorChancePercent=0});
    static MemoryOrganState Memory(GardenState state,string id)=>state.PlantCollection.Plants.SelectMany(p=>p.Memories).Single(m=>m.RecordId==id);
    static string Attachment(MemoryOrganState memory)=>string.Join("|",memory.AttachmentVersion,memory.CapturedGrowthStep,memory.NaturalLeafId,
        memory.CaptureX.ToString("R"),memory.CaptureY.ToString("R"),memory.CaptureZ.ToString("R"),memory.AttachmentInferred);
    static void Complete(GardenStateService service,string id,string mission="free-mission:M17")
    {
        Check(service.RefreshCycle(null),service.LastError);
        Check(service.BeginSession(id,mission,mission.StartsWith("course:")?1:0),service.LastError);
        Check(service.StartSession(id)&&service.CompleteSession(id),service.LastError);
    }
    static void ExactHighest(GardenState state,MemoryOrganState memory)
    {
        var recipe=state.PlantCollection.Plants.Single(p=>p.Memories.Any(m=>m.OrganId==memory.OrganId)).Recipe;
        var leaf=PlantMemoryGeometry.HighestLeaf(recipe);
        Check(leaf!=null&&memory.AttachmentVersion==1&&!memory.AttachmentInferred,"New live memory must have a precise natural attachment.");
        Check(memory.NaturalLeafId==leaf.LeafId&&memory.CapturedGrowthStep==recipe.GrowthStep
            &&memory.CaptureX==leaf.Center.X&&memory.CaptureY==leaf.Center.Y&&memory.CaptureZ==leaf.Center.Z,
            "Memory did not capture the highest current natural leaf exactly.");
    }
    static void FrozenAcrossGrowthAlbumAndEdits()
    {
        var store=new Store();var clock=new Clock();string plantId,organId,memoId,frozen,recipe;
        using(var service=Service(store,clock))
        {
            Check(service.Open(),service.LastError);
            Complete(service,"synthetic-basic","course:P01");Complete(service,"synthetic-additional");
            Check(service.BeginDailyEmotion(service.CurrentCycleId),service.LastError);
            string daily=DailyEmotionPolicy.RecordId(service.CurrentCycleId);
            Check(service.CompleteDailyEmotion(daily,"synthetic calm","synthetic remembered day"),service.LastError);
            var state=service.Snapshot;var memory=WeeklyPlants.Active(state).Memories.Single();
            ExactHighest(state,memory);plantId=service.CurrentPlantInstanceId;organId=memory.OrganId;memoId=memory.RecordId;frozen=Attachment(memory);
            Check(memory.CapturedGrowthStep==4,"Daily emotion should attach after both actual growth stages.");
            int coins=state.Coins,writes=store.Saves;
            Check(service.CompleteDailyEmotion(daily,"ignored retry","ignored retry")&&store.Saves==writes
                &&Attachment(Memory(service.Snapshot,memoId))==frozen&&service.CoinBalance==coins,"Duplicate completion changed attachment or reward.");
            Check(service.UpdateDailyEmotion(memoId,"synthetic thanks","synthetic edited day"),service.LastError);
            Check(Attachment(Memory(service.Snapshot,memoId))==frozen,"Text edit moved its attachment.");
            for(int i=0;i<8;i++)
            {
                clock.Now=clock.Now.AddDays(1);Complete(service,"synthetic-growth-"+i);
                Check(Attachment(Memory(service.Snapshot,memoId))==frozen,"Later growth reattached the old record to the newest leaf.");
            }
            state=service.Snapshot;recipe=PlantCodec.Encode(state.PlantAppearance.Recipe);
            Check(state.PlantAppearance.Recipe.Mature&&state.PlantPhotos.Single().SourcePlantInstanceId==plantId,"Actual maturity did not archive its individual.");
            Check(service.MoveCurrentPlantToAlbum("synthetic-memory-album",plantId)&&service.PlantRecommendedSeed("synthetic-memory-next",plantId),service.LastError);
            Check(WeeklyPlants.Active(service.Snapshot).Memories.Count==0&&Attachment(Memory(service.Snapshot,memoId))==frozen,"New seed stole or rebound the archived memory.");
            Check(service.UpdateDailyEmotion(memoId,"synthetic archive edit","synthetic archive note"),service.LastError);
            Check(Attachment(Memory(service.Snapshot,memoId))==frozen,"Archived edit moved attachment.");
            Check(service.DeleteDailyEmotion(memoId),service.LastError);
            var tombstone=service.Snapshot.PlantCollection.Plants.Single(p=>p.Id==plantId).Memories.Single(m=>m.OrganId==organId);
            Check(tombstone.Kind==MemoryRecordKind.None&&tombstone.RecordId==null&&Attachment(tombstone)==frozen,"Deletion lost tombstone identity or position.");
            Check(PlantCodec.Encode(service.Snapshot.PlantPhotos.Single().Recipe)==recipe,"Memory edit/delete changed botanical appearance.");
        }
        int saved=store.Saves;
        using(var reopened=Service(store,clock))
        {
            Check(reopened.Open()&&store.Saves==saved,"Current attachment reload should not write or migrate again.");
            var memory=reopened.Snapshot.PlantCollection.Plants.Single(p=>p.Id==plantId).Memories.Single(m=>m.OrganId==organId);
            Check(Attachment(memory)==frozen&&memory.Kind==MemoryRecordKind.None,"Reload moved/resurrected deleted attachment.");
        }
    }
    static void NoLeafAtomicFailureAndLatestProjection()
    {
        var store=new Store();var clock=new Clock();
        using(var service=Service(store,clock))
        {
            Check(service.Open(),service.LastError);
            string before=store.Xml;int writes=store.Saves;store.Fail=true;
            Check(!service.SaveExperience("synthetic-seed-memory","중립","synthetic note",null,null,null)
                &&store.Xml==before&&store.Saves==writes&&WeeklyPlants.Active(service.Snapshot).Memories.Count==0,"Failed record save leaked attachment.");
            store.Fail=false;
            Check(service.SaveExperience("synthetic-seed-memory","중립","synthetic note",null,null,null),service.LastError);
            var memory=Memory(service.Snapshot,"synthetic-seed-memory");string seedAttachment=Attachment(memory);
            Check(memory.AttachmentVersion==1&&memory.CapturedGrowthStep==0&&memory.NaturalLeafId==""
                &&memory.CaptureX==0&&memory.CaptureY==0&&memory.CaptureZ==0&&!memory.AttachmentInferred,"A seed record must not invent a leaf.");
            Complete(service,"synthetic-first-growth");
            Check(Attachment(Memory(service.Snapshot,"synthetic-seed-memory"))==seedAttachment,"Seed-only attachment metadata was rewritten during growth.");
            Check(service.SaveExperience("synthetic-natural-memory","중립","synthetic note",null,null,null),service.LastError);
            ExactHighest(service.Snapshot,Memory(service.Snapshot,"synthetic-natural-memory"));
            var pending=service.Snapshot;var active=WeeklyPlants.Active(pending);
            pending.PlantAppearance.Recipe.Counts[0]++;
            pending.PlantAppearance.Recipe=PlantGenerator.AdvanceMission(pending.PlantAppearance.Recipe);
            WeeklyPlants.AddMemory(pending,active.Id,MemoryRecordKind.Experience,"synthetic-before-collection-sync",clock.UtcNow.ToString("O"),0);
            var latest=Memory(pending,"synthetic-before-collection-sync");var leaf=PlantMemoryGeometry.HighestLeaf(pending.PlantAppearance.Recipe);
            Check(latest.CapturedGrowthStep==pending.PlantAppearance.Recipe.GrowthStep&&latest.CapturedGrowthStep>active.Recipe.GrowthStep
                &&latest.NaturalLeafId==leaf.LeafId&&latest.CaptureY==leaf.Center.Y,"Attachment used stale canonical recipe before transaction projection sync.");
        }
    }
    static void ClearAttachment(MemoryOrganState memory)
    {
        memory.AttachmentVersion=memory.CapturedGrowthStep=0;memory.NaturalLeafId="";
        memory.CaptureX=memory.CaptureY=memory.CaptureZ=0;memory.AttachmentInferred=false;
    }
    static string WithoutAttachments(GardenState state)
    {
        var copy=StateCodec.Clone(state);
        foreach(var memory in copy.PlantCollection.Plants.SelectMany(p=>p.Memories))ClearAttachment(memory);
        return StateCodec.Encode(copy);
    }
    static void LegacyUpgradeFailureAndIdempotence()
    {
        var store=new Store();var clock=new Clock();
        using(var service=Service(store,clock))
        {
            Check(service.Open(),service.LastError);Complete(service,"synthetic-legacy-growth");
            for(int i=0;i<24;i++)Check(service.SaveExperience("synthetic-legacy-memory-"+i,"중립","synthetic archived text",null,null,null),service.LastError);
            Check(service.DeleteExperience("synthetic-legacy-memory-0"),service.LastError);
            Check(service.SetPlantCompleted(service.CurrentPlantInstanceId,true),service.LastError);
            var legacy=service.Snapshot;
            foreach(var memory in legacy.PlantCollection.Plants.SelectMany(p=>p.Memories))ClearAttachment(memory);
            store.Xml=StateCodec.Encode(legacy);
        }
        string original=store.Xml;int writes=store.Saves;
        Check(!original.Contains("<AttachmentVersion>")&&!original.Contains("<NaturalLeafId>")&&!original.Contains("<CaptureY>"),"Default attachment fields leaked into historical XML.");
        store.Fail=true;
        using(var reopen=Service(store,clock))
        {
            Check(!reopen.Open()&&store.Xml==original&&store.Saves==writes,"Failed migration damaged original storage.");
            bool unavailable=false;try{var value=reopen.Snapshot;}catch(InvalidOperationException){unavailable=true;}
            Check(unavailable,"Failed migration exposed an unsaved attachment state.");
            store.Fail=false;Check(reopen.Open()&&store.Saves==writes+1,"Migration retry should commit one state.");
            var migrated=reopen.Snapshot;
            Check(WithoutAttachments(migrated)==original,"Attachment upgrade changed historical recipe, records, coins, photos or receipts.");
            foreach(var plant in migrated.PlantCollection.Plants)
            {
                var mesh=PlantGeometry.Build(plant.Recipe);
                foreach(var memory in plant.Memories)
                {
                    var point=PlantMemoryGeometry.LegacyCapturePoint(memory.SlotIndex);
                    var leaf=PlantMemoryGeometry.ResolveLeaf(mesh,new PlantMemoryLeaf{Slot=memory.SlotIndex});
                    Check(memory.AttachmentVersion==1&&memory.AttachmentInferred&&memory.CapturedGrowthStep==plant.Recipe.GrowthStep,
                        "Legacy upgrade incorrectly claims a known record-time stage.");
                    Check(memory.NaturalLeafId==(leaf?.LeafId??"")&&memory.CaptureX==point.X&&memory.CaptureY==point.Y&&memory.CaptureZ==point.Z,
                        "Legacy slot/page attachment does not preserve its old displayed height.");
                }
            }
            Check(reopen.Open()&&store.Saves==writes+1,"Repeated Open wrote attachment migration twice.");
        }
        string upgraded=store.Xml;
        using(var reopen=Service(store,clock))Check(reopen.Open()&&store.Saves==writes+1&&store.Xml==upgraded,"Restart duplicated the migration or memories.");
    }
    static void RejectMalformedAttachments()
    {
        var store=new Store();var clock=new Clock();GardenState baseline;
        using(var service=Service(store,clock))
        {
            Check(service.Open(),service.LastError);Complete(service,"synthetic-validation-growth");
            Check(service.SaveExperience("synthetic-validation-memory","중립","synthetic note",null,null,null),service.LastError);baseline=service.Snapshot;
        }
        Action<MemoryOrganState>[] changes={m=>m.AttachmentVersion=2,m=>m.CaptureY=double.NaN,m=>m.CaptureX=double.PositiveInfinity,
            m=>m.CaptureY=100,m=>m.CapturedGrowthStep=21,m=>m.CapturedGrowthStep=1,m=>m.NaturalLeafId="",m=>m.NaturalLeafId="flower/0",
            m=>m.NaturalLeafId="leaf/01",m=>m.NaturalLeafId="leaf/-1",m=>m.NaturalLeafId=null,m=>m.AttachmentVersion=0};
        foreach(var change in changes)
        {
            var state=StateCodec.Clone(baseline);change(WeeklyPlants.Active(state).Memories.Single());
            bool rejected=false;try{StateCodec.Validate(state);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"Malformed attachment passed persistence validation.");
        }
    }
    public static int Main()
    {
        try{FrozenAcrossGrowthAlbumAndEdits();NoLeafAtomicFailureAndLatestProjection();LegacyUpgradeFailureAndIdempotence();RejectMalformedAttachments();Console.WriteLine("Memory attachment PASS: "+checks);return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
