using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CapstoneDesign.Plants
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter),typeof(MeshRenderer))]
    public sealed class ProceduralPlantView : MonoBehaviour
    {
        Mesh ownedMesh;
        Material ownedMaterial;
        public NaturalMemoryLeafGlow MemoryGlow { get; private set; }
        public int TriangleCount { get; private set; }
        public PlantMeshData Geometry { get; private set; }
        // Call only after committing growth or restoring a save; no Update or per-frame RNG.
        public void Render(PlantRecipe recipe,IEnumerable<PlantMemoryLeaf> memories=null,int page=0)
        {
            var data=PlantMemoryGeometry.Build(recipe,memories,page,taperBasalStem:true);
            Geometry=data;
            var vertices=new Vector3[data.Vertices.Count];var normals=new Vector3[vertices.Length];
            var colors=new Color[vertices.Length];var indices=new int[vertices.Length];
            for(int i=0;i<vertices.Length;i++)
            {
                var v=data.Vertices[i];var n=data.Normals[i];var c=data.Colors[i];
                vertices[i]=new Vector3((float)v.X,(float)v.Y,(float)v.Z);
                normals[i]=new Vector3((float)n.X,(float)n.Y,(float)n.Z);
                colors[i]=new Color((float)c.R,(float)c.G,(float)c.B,1);indices[i]=i;
            }
            if(ownedMaterial==null)
            {
                var shader=Resources.Load<Shader>("ProceduralPlants/PlantVertexColor");
                if(shader==null) throw new InvalidOperationException("Procedural plant vertex color shader is missing.");
                ownedMaterial=new Material(shader) { name="Procedural plant (owned)",hideFlags=HideFlags.DontSave };
            }
            var next=new Mesh { name="ProceduralPlant_"+recipe.GrowthStep,indexFormat=IndexFormat.UInt16,hideFlags=HideFlags.DontSave };
            next.vertices=vertices;next.normals=normals;next.colors=colors;next.triangles=indices;next.RecalculateBounds();
            var old=ownedMesh;ownedMesh=next;
            GetComponent<MeshFilter>().sharedMesh=next;
            var renderer=GetComponent<MeshRenderer>();renderer.sharedMaterial=ownedMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.TwoSided;
            renderer.receiveShadows=true;
            TriangleCount=data.TriangleCount;Release(old);
            if(MemoryGlow==null && data.Organs.Exists(organ=>organ.Selectable))
            {
                var node=new GameObject("Natural memory leaf glow");node.transform.SetParent(transform,false);
                node.layer=gameObject.layer;node.hideFlags=HideFlags.DontSave;
                MemoryGlow=node.AddComponent<NaturalMemoryLeafGlow>();
            }
            MemoryGlow?.Rebuild(data);
        }
        static void Release(UnityEngine.Object resource)
        { if(resource!=null) { if(Application.isPlaying) Destroy(resource);else DestroyImmediate(resource); } }
        // Editor preview scenes do not reliably send OnDestroy to runtime-only
        // components, so both home retirement and the shared studio call this.
        public void DisposeOwnedResources()
        {
            MemoryGlow?.DisposeOwnedResources();
            var filter=GetComponent<MeshFilter>();if(filter!=null)filter.sharedMesh=null;
            var renderer=GetComponent<MeshRenderer>();if(renderer!=null)renderer.sharedMaterial=null;
            Release(ownedMesh);Release(ownedMaterial);ownedMesh=null;ownedMaterial=null;
            Geometry=null;TriangleCount=0;
        }
        void OnDestroy() => DisposeOwnedResources();
    }
}
