using System;
using System.Linq;
using CapstoneDesign.Plants;

static class MemoryLeafAffordanceTests
{
    static int checks;
    static void Check(bool condition,string message) {checks++;if(!condition)throw new Exception(message);}
    static void Run()
    {
        foreach(int version in new[]{1,2,6})
        foreach(var species in PlantCatalog.All)
        foreach(int step in new[]{0,9,21})
        {
            var recipe=PlantGenerator.Create("synthetic-memory-affordance",species.Id,21,PlantGrowthMode.MissionCompletions);
            recipe.MeshVersion=version;recipe.Counts=species.ExampleCounts();
            for(int i=0;i<step;i++)recipe=PlantGenerator.Advance(recipe);
            string before=PlantCodec.Encode(recipe);
            var ordinary=PlantGeometry.Build(recipe);
            var memories=Enumerable.Range(0,43).Select(i=>new PlantMemoryLeaf{OrganId="synthetic-memory-"+i,Slot=i,Linked=true}).ToArray();
            for(int page=0;page<3;page++)
            {
                var linked=PlantMemoryGeometry.Build(recipe,memories,page);
                Check(linked.Vertices.SequenceEqual(ordinary.Vertices),"Natural memories changed base plant vertices");
                Check(linked.Normals.SequenceEqual(ordinary.Normals),"Natural memories changed base plant normals");
                Check(linked.Colors.SequenceEqual(ordinary.Colors),"Natural memories changed base plant colours");
                Check(linked.Organs.SelectMany(o=>o.MemoryIds).OrderBy(id=>id).SequenceEqual(
                    memories.Reverse().Take(ordinary.NaturalLeaves.Count).Select(m=>m.OrganId).OrderBy(id=>id).ToArray()),"Distinct natural leaves did not retain the newest available records");
                Check(linked.Organs.Count<=ordinary.NaturalLeaves.Count&&linked.Organs.All(o=>o.Selectable&&o.MemoryIds.Length==1),"Physical leaf groups repeated or became unselectable");
                Check(linked.TriangleCount<=8000 && linked.Vertices.All(v=>PlantGenerator.InEnvelope(v)),"Memory affordance exceeded geometry bounds");
                Check(linked.Normals.All(n=>Math.Abs(n.Length-1)<1e-8),"Memory affordance has nonunit normals");
                Check(PlantCodec.Encode(recipe)==before,"Rendering modified the recipe");
                foreach(var memory in memories)memory.Linked=false;
                var unlinked=PlantMemoryGeometry.Build(recipe,memories,page);
                Check(linked.Vertices.SequenceEqual(unlinked.Vertices) && linked.Normals.SequenceEqual(unlinked.Normals),"Deleting a record moved its natural leaf");
                Check(linked.NaturalLeaves.Select(o=>o.Center).SequenceEqual(unlinked.NaturalLeaves.Select(o=>o.Center)),"Record deletion moved natural attachment centres");
                Check(unlinked.Organs.Count==0,"Unlinked leaf remained interactive");
                Check(linked.Colors.SequenceEqual(unlinked.Colors),"Record deletion changed the saved botanical appearance");
                foreach(var memory in memories)memory.Linked=true;
                var rebuilt=PlantMemoryGeometry.Build(PlantCodec.Decode<PlantRecipe>(before),memories,page);
                Check(rebuilt.Vertices.SequenceEqual(linked.Vertices) && rebuilt.Colors.SequenceEqual(linked.Colors),"Re-entry changed memory appearance");
            }
        }
    }
    public static int Main()
    {
        try {Run();Console.WriteLine("Memory leaf affordance PASS: "+checks);return 0;}
        catch(Exception error){Console.Error.WriteLine(error.Message);return 1;}
    }
}
