using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CapstoneDesign.Plants;

// Pure synthetic geometry: no Unity, store, device, or user records.
static class NaturalMemoryGeometryTests
{
    static int checks,meshes,contours;
    static void Check(bool ok,string message){checks++;if(!ok)throw new Exception(message);}
    static void Reject(Action action,string message)
    {bool rejected=false;try{action();}catch(ArgumentException){rejected=true;}Check(rejected,message);}
    static string Point(PlantVector p)=>string.Join(",",new[]{p.X,p.Y,p.Z}.Select(v=>v.ToString("R",CultureInfo.InvariantCulture)));
    static string Edge(PlantVector a,PlantVector b)
    {string first=Point(a),second=Point(b);return string.CompareOrdinal(first,second)<=0?first+"|"+second:second+"|"+first;}
    static string Fingerprint(PlantMeshData mesh)
    {
        using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream))
        {
            for(int i=0;i<mesh.Vertices.Count;i++)
            {var v=mesh.Vertices[i];var n=mesh.Normals[i];var c=mesh.Colors[i];foreach(var value in new[]{v.X,v.Y,v.Z,n.X,n.Y,n.Z,c.R,c.G,c.B})writer.Write(value);}
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }
    static PlantMemoryLeaf Captured(PlantNaturalLeafGeometry leaf,int step,int slot=0)=>new PlantMemoryLeaf{
        OrganId="synthetic-natural-memory-"+slot,Slot=slot,Linked=true,AttachmentVersion=1,CapturedGrowthStep=step,
        NaturalLeafId=leaf.LeafId,CaptureX=leaf.Center.X,CaptureY=leaf.Center.Y,CaptureZ=leaf.Center.Z};
    static string Groups(PlantMeshData mesh)=>string.Join("|",mesh.Organs.Select(o=>o.NaturalLeafId+":"+o.OrganId+":"+string.Join(",",o.MemoryIds)));
    static void Metadata(PlantMeshData mesh,string context)
    {
        Check(mesh.NaturalLeaves.Select(l=>l.LeafId).Distinct().Count()==mesh.NaturalLeaves.Count,"Duplicate leaf ID: "+context);
        foreach(var leaf in mesh.NaturalLeaves)
        {
            Check(leaf.FirstTriangle>=0&&leaf.TriangleCount>0&&leaf.FirstTriangle+leaf.TriangleCount<=mesh.TriangleCount,"Leaf range: "+context);
            var points=mesh.Vertices.Skip(leaf.FirstTriangle*3).Take(leaf.TriangleCount*3).ToArray();
            var min=new PlantVector(points.Min(v=>v.X),points.Min(v=>v.Y),points.Min(v=>v.Z));
            var max=new PlantVector(points.Max(v=>v.X),points.Max(v=>v.Y),points.Max(v=>v.Z));
            Check(leaf.Center.Equals((min+max)*.5)&&leaf.TopY==max.Y,"Annotation did not use final transformed vertices: "+context);
            var edges=new HashSet<string>();
            for(int i=0;i<points.Length;i+=3)for(int k=0;k<3;k++)edges.Add(Edge(points[i+k],points[i+(k+1)%3]));
            Check(leaf.Contours.Count>0,"Natural leaf lacks contours: "+context);
            foreach(var contour in leaf.Contours)
            {
                contours++;Check(contour.Length>=3,"Incomplete blade perimeter: "+context);
                for(int i=0;i<contour.Length;i++)Check(edges.Contains(Edge(contour[i],contour[(i+1)%contour.Length])),
                    "Contour departed from an actual triangle edge: "+context+" "+leaf.LeafId+" vertex "+i);
            }
        }
    }
    static void AssertDisplayedStem(PlantRecipe recipe, PlantMeshData original)
    {
        var displayed=PlantMemoryGeometry.Build(recipe,null,taperBasalStem:true);
        int collarVertices=original.NaturalLeaves[0].FirstTriangle*3;
        Check(displayed.TriangleCount==original.TriangleCount
            && displayed.Vertices.Skip(collarVertices).SequenceEqual(original.Vertices.Skip(collarVertices)),
            "Taper moved an existing leaf, flower or upper axis");
        var firstAxis=original.NaturalLeaves[1];
        int axisStart=(firstAxis.FirstTriangle+firstAxis.TriangleCount)*3;
        double collarY=displayed.Vertices.Take(collarVertices).Max(v=>v.Y);
        Func<PlantVector,double> radius=v=>Math.Sqrt(v.X*v.X+v.Z*v.Z);
        double bottom=displayed.Vertices.Take(collarVertices).Where(v=>v.Y==0).Max(radius);
        double collar=displayed.Vertices.Take(collarVertices).Where(v=>v.Y==collarY).Max(radius);
        // The first tube follows the slightly bent axis. Its horizontal
        // projection can be marginally narrower than its radial collar.
        double upper=radius(displayed.Vertices[axisStart]);
        Check(bottom>collar && upper>collar*.98 && upper<collar*1.02,"Visible basal stem has a radius jump");
    }
    static void AllSpeciesAndVersions()
    {
        var signatures=new List<string>();
        foreach(var species in PlantCatalog.All)
        {
            var p=PlantGenerator.Create("synthetic-natural-parity",species.Id,21,PlantGrowthMode.MissionCompletions,species.Id,PlantGrowthSchedule.CurrentVersion);
            p.MeshVersion=6;p.Counts=species.ExampleCounts();
            for(int step=0;step<=21;step++)
            {
                if(step>0)p=PlantGenerator.Advance(p);
                for(int version=1;version<=6;version++)
                {
                    var recipe=PlantCodec.Clone(p);recipe.MeshVersion=version;string saved=PlantCodec.Encode(recipe);
                    string context=species.Id+"/"+step+"/"+version;var bare=PlantGeometry.Build(recipe);meshes++;
                    if (step==recipe.MaxGrowthSteps) AssertDisplayedStem(recipe,bare);
                    string fingerprint=Fingerprint(bare);signatures.Add(context+"="+fingerprint);Metadata(bare,context);
                    Check(bare.NaturalLeaves.Count==(step==0?0:2+(recipe.SpeciesId==null?(version>=3?2:0):recipe.Leaves.Count)),"Natural leaf count: "+context);
                    var records=Enumerable.Range(0,43).Select(i=>new PlantMemoryLeaf{Slot=i,OrganId="synthetic-many-"+i,Linked=i%3!=0}).ToArray();
                    var linked=PlantMemoryGeometry.Build(recipe,records);
                    Check(Fingerprint(linked)==fingerprint&&linked.TriangleCount==bare.TriangleCount,"Memory geometry changed the botanical mesh: "+context);
                    var expected=records.Where(r=>r.Linked).Reverse().Take(bare.NaturalLeaves.Count).Reverse().Select(r=>r.OrganId).ToArray();
                    Check(linked.Organs.Select(o=>o.OrganId).SequenceEqual(expected),"The newest records should fit distinct leaves in date order: "+context);
                    Check(linked.Organs.Count<=bare.NaturalLeaves.Count&&linked.Organs.Select(o=>o.NaturalLeafId).Distinct().Count()==linked.Organs.Count,"Physical leaf duplicated: "+context);
                    foreach(var organ in linked.Organs)
                    {
                        var natural=bare.NaturalLeaves.Single(l=>l.LeafId==organ.NaturalLeafId);
                        Check(organ.FirstTriangle==natural.FirstTriangle&&organ.TriangleCount==natural.TriangleCount&&organ.Center.Equals(natural.Center)
                            &&organ.Selectable&&organ.MemoryIds.SequenceEqual(new[]{organ.OrganId}),"Each leaf should have exactly one record: "+context);
                    }
                    if(step==0)Check(PlantMemoryGeometry.HighestLeaf(recipe)==null,"A seed invented a natural leaf");
                    else
                    {
                        var highest=PlantMemoryGeometry.HighestLeaf(recipe);
                        Check(highest.LeafId==bare.NaturalLeaves.OrderByDescending(l=>l.Center.Y).ThenBy(l=>l.LeafId,StringComparer.Ordinal).First().LeafId,"Highest leaf mismatch");
                    }
                    Check(PlantCodec.Encode(recipe)==saved,"Geometry mutated its recipe: "+context);
                }
            }
        }
        // Frozen immediately before adding annotations, over 1,584 bare meshes.
        // These binary vertex/normal/color fingerprints exclude all new metadata.
        using(var sha=SHA256.Create())Check(BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n",signatures)))).Replace("-","")
            =="037D5C4F906D96500A5EFA767FEF045E19DCFBB3FDEC85AE79AF10AB18D8F16D","Natural annotations changed pre-existing bare geometry");
    }
    static void RemapGroupingAndDeletion()
    {
        foreach(var species in PlantCatalog.All)
        {
            var p=PlantGenerator.Create("synthetic-natural-remap",species.Id,21,PlantGrowthMode.MissionCompletions,species.Id,1);
            p.MeshVersion=6;p.Counts=species.ExampleCounts();PlantMemoryLeaf original=null,permanent=null;
            for(int step=1;step<=21;step++)
            {
                p=PlantGenerator.Advance(p);var mesh=PlantGeometry.Build(p);
                if(step==2)original=Captured(PlantMemoryGeometry.HighestLeaf(p),step);
                if(original!=null)
                {
                    string input=PlantCodec.Encode(original);var target=PlantMemoryGeometry.ResolveLeaf(mesh,original);
                    var expected=mesh.NaturalLeaves.FirstOrDefault(l=>l.LeafId==original.NaturalLeafId)
                        ??mesh.NaturalLeaves.OrderBy(l=>Math.Abs(l.Center.Y-original.CaptureY))
                            .ThenBy(l=>Math.Pow(l.Center.X-original.CaptureX,2)+Math.Pow(l.Center.Z-original.CaptureZ,2))
                            .ThenBy(l=>l.LeafId,StringComparer.Ordinal).First();
                    Check(target.LeafId==expected.LeafId,"Juvenile disappearance did not choose closest saved height");
                    Check(PlantCodec.Encode(original)==input,"Remapping rewrote captured attachment");
                    Check(Groups(PlantMemoryGeometry.Build(p,new[]{original}))==Groups(PlantMemoryGeometry.Build(PlantCodec.Clone(p),new[]{original})),"Reload changed mapping");
                }
                if(permanent==null&&mesh.NaturalLeaves.Any(l=>l.LeafId.StartsWith("leaf/",StringComparison.Ordinal)))permanent=Captured(mesh.NaturalLeaves.First(l=>l.LeafId.StartsWith("leaf/",StringComparison.Ordinal)),step,1);
                if(permanent!=null)Check(PlantMemoryGeometry.ResolveLeaf(mesh,permanent).LeafId==permanent.NaturalLeafId,"A retained permanent leaf changed identity");
            }
            var chosen=PlantMemoryGeometry.HighestLeaf(p);
            var many=Enumerable.Range(0,65).Select(i=>Captured(chosen,p.GrowthStep,i)).ToArray();
            var all=PlantMemoryGeometry.Build(p,many);
            Check(all.Organs.Count==all.NaturalLeaves.Count&&all.Organs.Last().OrganId==many[64].OrganId
                &&all.Organs.Last().NaturalLeafId==chosen.LeafId,"Each leaf has one recent record and the newest uses the highest leaf");
            for(int i=1;i<all.Organs.Count;i++)Check(all.Organs[i-1].Center.Y<=all.Organs[i].Center.Y,"Dates run from low to high");
            for(int page=0;page<5;page++)Check(Groups(PlantMemoryGeometry.Build(p,many,page))==Groups(all),"Legacy paging changed distinct attachments");
            many[64].Linked=false;var deleted=PlantMemoryGeometry.Build(p,many);
            Check(deleted.Organs.Count==all.Organs.Count&&deleted.Organs.Last().OrganId==many[63].OrganId
                &&deleted.Organs.All(o=>o.OrganId!=many[64].OrganId),"Deletion releases the leaf and restores the next eligible older record");
            Check(Fingerprint(all)==Fingerprint(deleted),"Deletion changed natural leaf geometry or color");
            var past=Captured(chosen,p.GrowthStep-1);
            var upcoming=PlantMemoryGeometry.Build(p,new[]{past});
            Check(upcoming.Organs.All(o=>o.NaturalLeafId!=chosen.LeafId),"Growth should leave the highest leaf unassigned");
            var newer=Captured(chosen,p.GrowthStep,1);
            newer.CreatedUtc="2026-11-16T12:00:00Z";past.CreatedUtc="2026-11-15T12:00:00Z";
            var ordered=PlantMemoryGeometry.Build(p,new[]{newer,past});
            Check(ordered.Organs[0].OrganId==past.OrganId&&ordered.Organs[1].NaturalLeafId==chosen.LeafId&&ordered.Organs[1].OrganId==newer.OrganId,
                "Saving the next date fills the highest leaf and moves the older record below it");
            foreach(var memory in many)memory.Linked=false;
            Check(PlantMemoryGeometry.Build(p,many).Organs.Count==0,"Deleted records retained selectable geometry");
            Reject(()=>PlantMemoryGeometry.Build(p,new[]{many[0],many[0]}),"Duplicate slots accepted");
            Reject(()=>PlantMemoryGeometry.Build(p,many,-1),"Negative page accepted");
            many[0].Linked=true;many[0].CaptureY=double.NaN;
            Reject(()=>PlantMemoryGeometry.Build(p,many),"Invalid captured position accepted");
        }
        var tie=new PlantMeshData();
        tie.NaturalLeaves.Add(new PlantNaturalLeafGeometry{LeafId="leaf/4",Center=new PlantVector(1,.5,0)});
        tie.NaturalLeaves.Add(new PlantNaturalLeafGeometry{LeafId="leaf/3",Center=new PlantVector(-1,.5,0)});
        var absent=new PlantMemoryLeaf{AttachmentVersion=1,CaptureY=.5,Slot=0};
        Check(PlantMemoryGeometry.ResolveLeaf(tie,absent).LeafId=="leaf/3","Equal-height/distance tie is not ordinal deterministic");
        absent.CaptureX=.8;Check(PlantMemoryGeometry.ResolveLeaf(tie,absent).LeafId=="leaf/4","XZ distance tie-break ignored");
        absent.NaturalLeafId="leaf/3";Check(PlantMemoryGeometry.ResolveLeaf(tie,absent).LeafId=="leaf/3","Existing natural identity lost priority");
        Check(PlantMemoryGeometry.LegacyCapturePoint(0).Equals(PlantMemoryGeometry.LegacyCapturePoint(21)),"Legacy slot page inference drifted");
    }
    public static int Main()
    {
        try{AllSpeciesAndVersions();RemapGroupingAndDeletion();Console.WriteLine("Natural memory geometry PASS: "+checks+" checks, "+meshes+" unchanged bare meshes, "+contours+" true blade contours.");return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
