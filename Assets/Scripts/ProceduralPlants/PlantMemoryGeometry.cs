using System;
using System.Collections.Generic;
using System.Linq;

namespace CapstoneDesign.Plants
{
    // Presentation inputs contain identifiers and captured geometry only; never emotion text.
    public sealed class PlantMemoryLeaf
    {
        public string OrganId;
        public string CreatedUtc;
        public int Slot;
        public bool Linked;
        public int AttachmentVersion,CapturedGrowthStep;
        public string NaturalLeafId;
        public double CaptureX,CaptureY,CaptureZ;
        public bool AttachmentInferred;
    }
    public sealed class PlantOrganGeometry
    {
        // A displayed natural leaf represents one record.
        public string OrganId,NaturalLeafId;
        public string[] MemoryIds=Array.Empty<string>();
        public int FirstTriangle,TriangleCount;
        public PlantVector Center;
        public bool Selectable;
    }
    public static class PlantMemoryGeometry
    {
        // Retained for old callers and deterministic legacy attachment recovery.
        public const int PageSize=21;
        public static PlantMeshData Build(PlantRecipe recipe,IEnumerable<PlantMemoryLeaf> memories,int page=0,bool taperBasalStem=false)
        {
            if(page<0)throw new ArgumentOutOfRangeException(nameof(page));
            var mesh=PlantGeometry.Build(recipe,taperBasalStem);
            var all=(memories??Enumerable.Empty<PlantMemoryLeaf>()).ToArray();
            if(all.Any(m=>m==null||m.Slot<0)||all.Select(m=>m.Slot).Distinct().Count()!=all.Length)
                throw new ArgumentException("Invalid memory slots.");
            var linked=all.Where(m=>m.Linked).OrderBy(m=>m.CreatedUtc??"",StringComparer.Ordinal).ThenBy(m=>m.Slot).ToArray();
            if(linked.Any(m=>string.IsNullOrWhiteSpace(m.OrganId))||linked.Select(m=>m.OrganId).Distinct().Count()!=linked.Length)
                throw new ArgumentException("Invalid memory identities.");
            var leaves=mesh.NaturalLeaves.OrderBy(l=>l.Center.Y).ThenByDescending(l=>l.LeafId,StringComparer.Ordinal).ToArray();
            var points=linked.Select(CapturePoint).ToArray();
            if(linked.Length==0||leaves.Length==0)return mesh;

            var newest=linked[linked.Length-1];
            int high=leaves.Length-1;
            // Keep the top leaf free after growth until the next emotion record.
            if(high>0&&newest.AttachmentVersion==1&&!newest.AttachmentInferred&&newest.CapturedGrowthStep<recipe.GrowthStep)
                high--;
            int first=Math.Max(0,linked.Length-(high+1));
            for(int i=linked.Length-1;i>=first;i--)
            {
                var memory=linked[i];
                int low=i-first;
                var leaf=ChooseLeaf(leaves.Skip(low).Take(high-low+1),memory,points[i]);
                high=Array.IndexOf(leaves,leaf)-1;
                mesh.Organs.Add(new PlantOrganGeometry{OrganId=memory.OrganId,NaturalLeafId=leaf.LeafId,
                    MemoryIds=new[]{memory.OrganId},FirstTriangle=leaf.FirstTriangle,
                    TriangleCount=leaf.TriangleCount,Center=leaf.Center,Selectable=true});
            }
            mesh.Organs.Reverse();
            return mesh;
        }

        public static PlantNaturalLeafGeometry HighestLeaf(PlantRecipe recipe)
            =>PlantGeometry.Build(recipe).NaturalLeaves.OrderByDescending(leaf=>leaf.Center.Y)
                .ThenBy(leaf=>leaf.LeafId,StringComparer.Ordinal).FirstOrDefault();

        public static PlantNaturalLeafGeometry ResolveLeaf(PlantMeshData mesh,PlantMemoryLeaf memory)
        {
            if(mesh==null)throw new ArgumentNullException(nameof(mesh));
            return ChooseLeaf(mesh.NaturalLeaves,memory,CapturePoint(memory));
        }

        static PlantVector CapturePoint(PlantMemoryLeaf memory)
        {
            if(memory==null)throw new ArgumentNullException(nameof(memory));
            if(memory.Slot<0||memory.AttachmentVersion<0||memory.AttachmentVersion>1)
                throw new ArgumentException("Invalid memory attachment.");
            var captured=memory.AttachmentVersion==0?LegacyCapturePoint(memory.Slot)
                :new PlantVector(memory.CaptureX,memory.CaptureY,memory.CaptureZ);
            if(!PlantMath.Finite(captured.X)||!PlantMath.Finite(captured.Y)||!PlantMath.Finite(captured.Z))
                throw new ArgumentException("Invalid captured leaf position.");
            return captured;
        }

        static PlantNaturalLeafGeometry ChooseLeaf(IEnumerable<PlantNaturalLeafGeometry> leaves,PlantMemoryLeaf memory,PlantVector captured)
        {
            // Keep the captured identity when its height order permits it.
            var same=leaves.FirstOrDefault(leaf=>leaf.LeafId==memory.NaturalLeafId);
            if(same!=null)return same;
            return leaves.OrderBy(leaf=>Math.Abs(leaf.Center.Y-captured.Y))
                .ThenBy(leaf=>(leaf.Center.X-captured.X)*(leaf.Center.X-captured.X)
                    +(leaf.Center.Z-captured.Z)*(leaf.Center.Z-captured.Z))
                .ThenBy(leaf=>leaf.LeafId,StringComparer.Ordinal).FirstOrDefault();
        }

        // Exact centre of the former basal memory leaf; used only to infer a
        // historical attachment. No stem, blade, vein or extra triangles are made.
        public static PlantVector LegacyCapturePoint(int slot)
        {
            if(slot<0)throw new ArgumentOutOfRangeException(nameof(slot));
            int index=slot%PageSize;
            var at=new PlantVector(0,.08+(index/3)*.048,0);
            var direction=PlantVector.Direction(index*137.507764,.25);
            var start=at+direction*.035;
            return start+direction*(.17*.52);
        }
    }
}
