using System;
using System.Collections.Generic;
using System.Linq;

namespace CapstoneDesign.Plants
{
    public sealed class PlantFlowerGeometry
    {
        public int Head,Floret,FirstTriangle,TriangleCount;
        public PlantVector Center,Normal;
    }
    public sealed class PlantNaturalLeafGeometry
    {
        public string LeafId;
        public int FirstTriangle,TriangleCount;
        public PlantVector Center;
        public double TopY;
        public List<PlantVector[]> Contours=new List<PlantVector[]>();
    }
    // Engine-independent mesh buffers permit the exact geometry to be checked without Unity.
    public sealed class PlantMeshData
    {
        public bool Refined { get; private set; }
        public PlantMeshData(bool refined=false) { Refined=refined; }
        public readonly List<PlantVector> Vertices=new List<PlantVector>();
        public readonly List<PlantVector> Normals=new List<PlantVector>();
        public readonly List<PlantColor> Colors=new List<PlantColor>();
        public readonly List<PlantOrganGeometry> Organs=new List<PlantOrganGeometry>();
        public readonly List<PlantFlowerGeometry> Flowers=new List<PlantFlowerGeometry>();
        public readonly List<PlantNaturalLeafGeometry> NaturalLeaves=new List<PlantNaturalLeafGeometry>();
        internal List<PlantVector[]> CapturedLeafContours;
        public bool BroadFacets;
        public bool Volumetric;
        public int TriangleCount { get { return Vertices.Count/3; } }
        public PlantFlowerGeometry HighestFlower()
        {
            PlantFlowerGeometry highest = null;
            double highestY = double.NegativeInfinity;
            foreach (var flower in Flowers)
            {
                int end = (flower.FirstTriangle + flower.TriangleCount) * 3;
                for (int i = flower.FirstTriangle * 3; i < end; i++)
                {
                    if (Vertices[i].Y <= highestY) continue;
                    highestY = Vertices[i].Y;
                    highest = flower;
                }
            }
            return highest;
        }
        public void Triangle(PlantVector a,PlantVector b,PlantVector c,PlantColor color)
        {
            if((PlantVector.Cross(b-a,c-a)).Length<1e-12) return;
            var n=PlantVector.Cross(b-a,c-a).Normalized;
            Vertices.Add(a);Vertices.Add(b);Vertices.Add(c);
            for(int i=0;i<3;i++) { Normals.Add(n);Colors.Add(color); }
        }
        public void Tube(PlantVector a,PlantVector b,double r0,double r1,PlantColor color,int sides=6)
        {
            var direction=(b-a).Normalized; PlantVector u,v;Basis(direction,out u,out v);
            for(int i=0;i<sides;i++)
            {
                double t=2*Math.PI*i/sides,t1=2*Math.PI*(i+1)/sides;
                var x=u*Math.Cos(t)+v*Math.Sin(t);var y=u*Math.Cos(t1)+v*Math.Sin(t1);
                if(Refined)
                { Triangle(a+x*r0,b+y*r1,b+x*r1,color);Triangle(a+x*r0,a+y*r0,b+y*r1,color); }
                else
                { Triangle(a+x*r0,b+x*r1,b+y*r1,color);Triangle(a+x*r0,b+y*r1,a+y*r0,color); }
                Triangle(a,a+y*r0,a+x*r0,color);Triangle(b,b+x*r1,b+y*r1,color);
            }
        }
        public static void Basis(PlantVector n,out PlantVector u,out PlantVector v)
        {
            u=PlantVector.Cross(n,Math.Abs(n.Y)<.9?PlantVector.Up:new PlantVector(1,0,0)).Normalized;
            v=PlantVector.Cross(n,u).Normalized;
        }
        public void Orb(PlantVector at,PlantVector radii,PlantColor color,int sides=8,int rings=3)
        {
            for(int j=0;j<rings;j++) for(int i=0;i<sides;i++)
            {
                var a=SpherePoint(at,radii,i,j,sides,rings);var b=SpherePoint(at,radii,i+1,j,sides,rings);
                var c=SpherePoint(at,radii,i,j+1,sides,rings);var d=SpherePoint(at,radii,i+1,j+1,sides,rings);
                if(Refined) { Triangle(a,b,c,color);Triangle(b,d,c,color); }
                else { Triangle(a,c,b,color);Triangle(b,c,d,color); }
            }
        }
        static PlantVector SpherePoint(PlantVector c,PlantVector r,int i,int j,int sides,int rings)
        {
            double a=2*Math.PI*i/sides,b=Math.PI*j/rings;
            return c+new PlantVector(r.X*Math.Sin(b)*Math.Cos(a),r.Y*Math.Cos(b),r.Z*Math.Sin(b)*Math.Sin(a));
        }
        public void Blade(PlantVector at,PlantVector direction,double length,double width,double edge,PlantColor color,double exponent=.8,int segments=4,PlantVector? planeNormal=null,bool petal=false)
        {
            if(Volumetric) { FoldedBlade(at,direction,length,width,edge,color,planeNormal??PlantVector.Up,petal);return; }
            if(Refined) { SolidBlade(at,direction,length,width,edge,color,exponent,planeNormal??PlantVector.Up,petal);return; }
            var forward=direction.Normalized;var normal=planeNormal??PlantVector.Up;
            var cross=PlantVector.Cross(forward,normal);var side=cross.Normalized;
            if(cross.Length<1e-8) { PlantVector unused;Basis(forward,out side,out unused); }
            var left=CapturedLeafContours!=null&&!petal?new List<PlantVector>():null;
            var right=left!=null?new List<PlantVector>():null;
            for(int i=0;i<segments;i++)
            {
                double t0=(double)i/segments,t1=(double)(i+1)/segments;
                double w0=width*.5*Math.Pow(Math.Sin(Math.PI*t0),exponent)*(1+edge*Math.Sin(6*Math.PI*t0));
                double w1=width*.5*Math.Pow(Math.Sin(Math.PI*t1),exponent)*(1+edge*Math.Sin(6*Math.PI*t1));
                var a=at+forward*(length*t0)+normal*(length*.08*Math.Sin(Math.PI*t0));
                var b=at+forward*(length*t1)+normal*(length*.08*Math.Sin(Math.PI*t1));
                Triangle(a-side*w0,b-side*w1,a+side*w0,color);Triangle(a+side*w0,b-side*w1,b+side*w1,color);
                if(left!=null)
                {
                    if(i==0)left.Add(a-side*w0);
                    left.Add(b-side*w1);
                    if(i>0)right.Add(a+side*w0);
                }
            }
            if(left!=null){right.Reverse();left.AddRange(right);CapturedLeafContours.Add(left.ToArray());}
        }
        // A closed, tapered volume with two raised ridge points. The broad
        // triangular faces catch light even when the organ is seen edge-on.
        // This is geometry, not a baked highlight or a camera-facing billboard.
        void FoldedBlade(PlantVector at,PlantVector direction,double length,double width,double edge,PlantColor color,PlantVector planeNormal,bool petal)
        {
            if(length<=0||width<=0)return;
            var forward=direction.Normalized;var cross=PlantVector.Cross(forward,planeNormal);var side=cross.Normalized;
            if(cross.Length<1e-8){PlantVector unused;Basis(forward,out side,out unused);}
            var normal=PlantVector.Cross(side,forward).Normalized;
            double relief=Math.Min(length*.23,width*.52),bend=length*(petal?.18:.10);
            double[] along={0,.22,.48,.76,1,.76,.48,.22};
            double[] across={0,-.29,-.50,-.31,0,.31,.50,.29};
            var outline=new PlantVector[8];
            for(int i=0;i<8;i++)
            {
                double t=along[i],w=across[i]*width*(1+edge*.3*Math.Sin(6*Math.PI*t));
                outline[i]=at+forward*(length*t)+side*w+normal*(bend*t*t+across[i]*relief*.16);
            }
            var low=at+forward*(length*.30)+normal*(relief*.82+bend*.09);
            var high=at+forward*(length*.68)+normal*(relief+bend*.4624);
            var bottom=at+forward*(length*.49)+normal*(bend*.2401-relief*.48);
            for(int i=0;i<8;i++)
            {
                int next=(i+1)%8;var ridge=i<2||i>=6?low:high;
                Triangle(ridge,outline[next],outline[i],color.Brightness(i<4?1.04:.94));
                Triangle(bottom,outline[i],outline[next],color.Brightness(.82));
            }
            Triangle(low,high,outline[2],color.Brightness(1.10));
            Triangle(low,outline[6],high,color.Brightness(.90));
            if(CapturedLeafContours!=null&&!petal)CapturedLeafContours.Add(outline);
        }
        // RefinedMeshes/Chamomile uses an eight-point outline with separate raised
        // front and back centers. Keep that closed, faceted form at any organ size.
        void SolidBlade(PlantVector at,PlantVector direction,double length,double width,double edge,PlantColor color,double exponent,PlantVector planeNormal,bool petal)
        {
            if(length<=0||width<=0) return;
            var forward=direction.Normalized;var cross=PlantVector.Cross(forward,planeNormal);
            PlantVector side=cross.Normalized;
            if(cross.Length<1e-8) { PlantVector unused;Basis(forward,out side,out unused); }
            var normal=PlantVector.Cross(side,forward).Normalized;
            double[] along=petal?new[]{0.0,.16,.50,.84,1,.84,.50,.16}:new[]{0.0,.22,.45,.73,1,.73,.45,.22};
            double[] across=petal?new[]{0.0,-.25,-.48,-.39,0,.39,.48,.25}:new[]{0.0,-.25,-.50,-.32,0,.32,.50,.25};
            var outline=new PlantVector[8];
            // Scale relief with width as well as length, so fine divided leaves do
            // not inflate into needles, and new small organs have no fixed-size bulge.
            double relief=Math.Min(length*.12,width*.28);
            for(int i=0;i<8;i++)
            {
                double t=along[i];
                double taper=Math.Pow(Math.Max(.01,Math.Sin(Math.PI*t)),Math.Max(-.25,exponent-.8));
                double w=across[i]*width*taper*(1+edge*Math.Sin(6*Math.PI*t));
                outline[i]=at+forward*(length*t)+side*w+normal*(Math.Sin(t*Math.PI)*relief*(petal?-.40:.18));
            }
            var top=at+forward*(length*.49)+normal*(relief*(petal?.45:1));
            var bottom=at+forward*(length*.49)-normal*(relief*.60);
            for(int i=0;i<8;i++)
            {
                int next=(i+1)%8;
                Triangle(top,outline[next],outline[i],color.Brightness(i<4?1.04:.94));
                Triangle(bottom,outline[i],outline[next],color.Brightness(.80));
            }
            if(CapturedLeafContours!=null&&!petal)CapturedLeafContours.Add(outline);
        }
    }
    public static class PlantGeometry
    {
        public const int CurrentMeshVersion=6;
        static readonly PlantColor Stem=PlantColor.Hex("526F4D"),Leaf=PlantColor.Hex("739764"),LightLeaf=PlantColor.Hex("A0B787");
        public static PlantMeshData Build(PlantRecipe p, bool taperBasalStem = false)
        {
            PlantGenerator.Validate(p);
            var m=new PlantMeshData(p.MeshVersion>=2);
            m.BroadFacets=p.MeshVersion>=3;
            m.Volumetric=p.MeshVersion>=6;
            if(p.GrowthStep==0) m.Orb(new PlantVector(0,.035,0),new PlantVector(.035,.033,.052),PlantColor.Hex("AD8158"),10,4);
            else
            {
                double juvenile=p.SpeciesId==null?Math.Max(.08,Math.Min(.16,.04+.48*p.Growth)):.16;
                double axisRadius=PlantMath.Lerp(.006,p.Radius,PlantMath.Smooth(p.Growth,.25,.80));
                if(m.BroadFacets)axisRadius*=1.45;
                // Rendering matches the collar to the first grown axis. Historical mesh
                // fingerprints and natural-leaf attachment recovery keep the original shape.
                bool fitCollar=taperBasalStem && p.SpeciesId!=null;
                m.Tube(new PlantVector(0,0,0),new PlantVector(0,juvenile,0),
                    fitCollar ? axisRadius*1.12 : .006,fitCollar ? axisRadius : .005,Stem);
                // Shared cotyledons keep the same attachment and shape for the entire lifecycle.
                NaturalBlade(m,"cotyledon/0",new PlantVector(0,.045,0),new PlantVector(-1,.4,0),.075,.038,Leaf,.65);
                NaturalBlade(m,"cotyledon/1",new PlantVector(0,.049,0),new PlantVector(1,.4,0),.075,.038,LightLeaf,.65);
                if(p.SpeciesId!=null) BuildDifferentiated(m,p,axisRadius);
                else if(p.MeshVersion>=3)
                {
                    // Unfolding keeps the first six completed activities distinct.
                    double length=.035+.015*p.GrowthStep;
                    NaturalBlade(m,"juvenile/0",new PlantVector(0,juvenile,0),new PlantVector(-1,.5,1),length,length*.48,Leaf);
                    NaturalBlade(m,"juvenile/1",new PlantVector(0,juvenile-.012,0),new PlantVector(1,.5,-1),length,length*.48,LightLeaf);
                }
            }
            if(p.MeshVersion>=4 && p.SpeciesId!=null)
            {
                // Mesh-only compact style. The immutable botanical recipe and old
                // versions retain their original coordinates and proportions.
                for(int i=0;i<m.Vertices.Count;i++)
                {
                    var v=m.Vertices[i];m.Vertices[i]=new PlantVector(v.X,v.Y*.78,v.Z);
                    var n=m.Normals[i];m.Normals[i]=new PlantVector(n.X,n.Y/.78,n.Z).Normalized;
                }
                foreach(var flower in m.Flowers)
                {flower.Center=PlantFlowerLayout.Compact(flower.Center);var n=flower.Normal;flower.Normal=new PlantVector(n.X,n.Y/.78,n.Z).Normalized;}
                foreach(var leaf in m.NaturalLeaves)
                    foreach(var contour in leaf.Contours)
                        for(int i=0;i<contour.Length;i++)
                        {var v=contour[i];contour[i]=new PlantVector(v.X,v.Y*.78,v.Z);}
            }
            foreach(var leaf in m.NaturalLeaves)
            {
                int start=leaf.FirstTriangle*3,end=(leaf.FirstTriangle+leaf.TriangleCount)*3;
                var min=m.Vertices[start];var max=min;
                for(int i=start+1;i<end;i++)
                {
                    var v=m.Vertices[i];min=new PlantVector(Math.Min(min.X,v.X),Math.Min(min.Y,v.Y),Math.Min(min.Z,v.Z));
                    max=new PlantVector(Math.Max(max.X,v.X),Math.Max(max.Y,v.Y),Math.Max(max.Z,v.Z));
                }
                leaf.Center=(min+max)*.5;leaf.TopY=max.Y;
            }
            if(m.TriangleCount>8000) throw new InvalidOperationException("Plant mesh exceeds 8,000 triangle budget.");
            if(m.Vertices.Any(v=>!PlantGenerator.InEnvelope(v)))
            {
                var v=m.Vertices.First(x=>!PlantGenerator.InEnvelope(x));
                throw new InvalidOperationException("Plant mesh exceeds radius 0.60 / height 1.30 bounds: "+p.SpeciesId+" step "+p.GrowthStep+" ("+v.X+", "+v.Y+", "+v.Z+").");
            }
            return m;
        }
        static void NaturalBlade(PlantMeshData mesh,string id,PlantVector at,PlantVector direction,double length,double width,PlantColor color,double exponent=.8)
        {
            int first=mesh.TriangleCount;mesh.CapturedLeafContours=new List<PlantVector[]>();
            mesh.Blade(at,direction,length,width,0,color,exponent);
            EndNaturalLeaf(mesh,id,first);
        }
        static void EndNaturalLeaf(PlantMeshData mesh,string id,int first)
        {
            if(mesh.TriangleCount>first)mesh.NaturalLeaves.Add(new PlantNaturalLeafGeometry{LeafId=id,FirstTriangle=first,
                TriangleCount=mesh.TriangleCount-first,Contours=mesh.CapturedLeafContours});
            mesh.CapturedLeafContours=null;
        }
        static void BuildDifferentiated(PlantMeshData m,PlantRecipe p,double r)
        {
            var s=PlantCatalog.Get(p.SpeciesId);
            var layout=p.MeshVersion>=PlantFlowerLayout.Version?PlantFlowerLayout.Plan(p):null;
            for(int i=0;i<PlantGenerator.AxisCount(p);i++)
            {
                double visible=PlantGenerator.AxisVisible(p,i),radius=r*(i==0?1:.65);
                for(int k=0;k<4;k++) m.Tube(PlantGenerator.AxisPoint(p,i,visible*k/4),PlantGenerator.AxisPoint(p,i,visible*(k+1)/4),radius*(1-.10*k),radius*(.9-.10*k),Stem);
            }
            for(int index=0;index<p.Leaves.Count;index++)
            {
                var l=p.Leaves[index];
                double len=l.Length*l.Scale*(.2+.8*PlantMath.Smooth(p.Growth,l.Birth,Math.Min(1,l.Birth+.10)));
                int start=m.Vertices.Count;m.CapturedLeafContours=new List<PlantVector[]>();
                DrawLeaf(m,s.Leaf,l.Anchor,l.Direction,len,len*l.Aspect,l.Edge);
                if(m.BroadFacets)EnlargeOrgan(m,start,l.Anchor,1.65);
                EndNaturalLeaf(m,"leaf/"+PlantMath.Number(index+2),start/3);
            }
            for(int i=0;i<p.Heads.Count;i++)
            {
                var h=p.Heads[i];double open=PlantGenerator.Opening(p,i);
                // v2 terminal buds ride the growing apex, then stop before opening.
                var anchor=PlantGenerator.HeadAnchor(p,h);var tip=PlantGenerator.HeadTip(p,h);
                var offset=tip-h.Tip;
                if(layout!=null)tip=layout[i].Center+offset;
                var mid=(anchor+tip)*.5+PlantVector.Up*(p.Height*.025);
                if(p.GeneratorVersion>=2) mid.Y=Math.Min(mid.Y,Math.Max(anchor.Y,tip.Y));
                m.Tube(anchor,mid,r*.40,r*.30,Stem);m.Tube(mid,tip,r*.30,r*.20,Stem);
                for(int k=0;k<PlantGenerator.VisibleFlorets(p,h);k++)
                {
                    PlantVector at,normal;FloretPose(s,h,k,out at,out normal);
                    var localAt=(at-h.Tip)*PlantFlowerLayout.FloretSpread(s);var localNormal=normal;
                    if(layout!=null)
                    {at=layout[i].Point(localAt)+offset;normal=layout[i].Rotate(normal);}
                    else at+=offset;
                    if((at-tip).Length>.005) m.Tube(tip,at,.0025,.0015,Stem,5);
                    int organStart=m.Vertices.Count;
                    var fruit=p.Fruits.FirstOrDefault(f=>f.Head==i&&f.Floret==k&&f.Present);
                    if(fruit!=null)
                    {
                        double size=fruit.Radius*(p.Mature?1:.2+.8*PlantMath.Clip((double)(p.GrowthStep-fruit.EvaluationStep+1)/(p.MaxGrowthSteps*.25)));
                        var drawingAt=layout==null?at:localAt;
                        m.Orb(drawingAt,new PlantVector(size,size*(s.Id=="species:pink-rose"?1.3:1),size),PlantColor.Hex(s.Id=="species:pink-rose"?"C46F54":"CB6E62"));
                        if(s.Id=="species:pink-rose") m.Orb(drawingAt+PlantVector.Up*(size*1.2),new PlantVector(size*.35,size*.15,size*.35),Stem,5,2);
                        if(layout!=null)ApplyFlowerPose(m,organStart,layout[i],offset);
                        continue;
                    }
                    double brightness=1+.04*(2*PlantMath.U(p.BaseSeed,"head/"+PlantMath.Number(i)+"/floret/"+PlantMath.Number(k),"light")-1);
                    double diameter=h.Diameter*h.Scale*(.25+.75*open);
                    if(layout!=null)
                    {
                        DrawFlower(m,p,s,h,i,localAt,localNormal,diameter*PlantFlowerLayout.Amplification(s),open,h.Color.Brightness(brightness));
                        ApplyFlowerPose(m,organStart,layout[i],offset);
                    }
                    else DrawFlower(m,p,s,h,i,at,normal,diameter,open,h.Color.Brightness(brightness));
                    if(m.BroadFacets&&layout==null)EnlargeOrgan(m,organStart,at,PlantFlowerLayout.Amplification(s));
                    m.Flowers.Add(new PlantFlowerGeometry{Head=i,Floret=k,FirstTriangle=organStart/3,TriangleCount=(m.Vertices.Count-organStart)/3,Center=at,Normal=normal});
                }
            }
        }
        static void ApplyFlowerPose(PlantMeshData mesh,int start,FlowerPose pose,PlantVector offset)
        {
            for(int i=start;i<mesh.Vertices.Count;i++)
            {mesh.Vertices[i]=pose.Point(mesh.Vertices[i])+offset;mesh.Normals[i]=pose.Rotate(mesh.Normals[i]);}
        }
        internal static PlantVector[] FlowerLayoutTemplate(PlantRecipe p,SpeciesDefinition s,HeadRecipe h,int index)
        {
            var mesh=new PlantMeshData(true){Volumetric=p.MeshVersion>=6};
            double diameter=h.Diameter*h.Scale*PlantFlowerLayout.Amplification(s);
            for(int k=0;k<h.Florets;k++)
            {
                PlantVector at,normal;FloretPose(s,h,k,out at,out normal);
                at=(at-h.Tip)*PlantFlowerLayout.FloretSpread(s);
                DrawFlower(mesh,p,s,h,index,at,normal,diameter,1,h.Color);
                DrawFlower(mesh,p,s,h,index,at,normal,diameter*.25,0,h.Color);
                if(s.FruitCap>0)
                {
                    double radius=s.Id=="species:pink-rose"?.042:.0216;
                    mesh.Orb(at,new PlantVector(radius,radius*(s.Id=="species:pink-rose"?1.3:1),radius),h.Color);
                    if(s.Id=="species:pink-rose")mesh.Orb(at+PlantVector.Up*(radius*1.2),new PlantVector(radius*.35,radius*.15,radius*.35),h.Color,5,2);
                }
            }
            return mesh.Vertices.ToArray();
        }
        // A local, uniformly scaled organ keeps flat normals and attachment intact.
        // The shared envelope caps amplification for large species at the boundary.
        static void EnlargeOrgan(PlantMeshData m,int start,PlantVector anchor,double requested)
        {
            double factor=requested;
            for(int i=start;i<m.Vertices.Count;i++)
            {
                var d=m.Vertices[i]-anchor;
                if(d.Y>0)factor=Math.Min(factor,(1.28-anchor.Y)/d.Y);
                else if(d.Y<0)factor=Math.Min(factor,(.001-anchor.Y)/d.Y);
                double a=d.X*d.X+d.Z*d.Z;
                if(a>1e-12)
                {
                    double b=2*(anchor.X*d.X+anchor.Z*d.Z),c=anchor.X*anchor.X+anchor.Z*anchor.Z-.58*.58;
                    factor=Math.Min(factor,(-b+Math.Sqrt(Math.Max(0,b*b-4*a*c)))/(2*a));
                }
            }
            factor=Math.Max(.05,Math.Min(requested,factor));
            for(int i=start;i<m.Vertices.Count;i++)m.Vertices[i]=anchor+(m.Vertices[i]-anchor)*factor;
            if(m.CapturedLeafContours!=null)
                foreach(var contour in m.CapturedLeafContours)
                    for(int i=0;i<contour.Length;i++)contour[i]=anchor+(contour[i]-anchor)*factor;
        }
        public sealed class FlowerEnvelope
        {
            public bool Fits;
            public PlantVector Center;
            public double Radius;
        }
        // Use the actual low-poly template instead of a large spherical estimate for
        // tall racemes or wide flat sunflower heads at a terminal growth point.
        public static FlowerEnvelope HeadEnvelope(PlantRecipe p,SpeciesDefinition s,HeadRecipe h,int index)
        {
            var m=new PlantMeshData(p.MeshVersion>=2);double d=h.Diameter*h.Scale;
            for(int k=0;k<h.Florets;k++)
            {
                PlantVector at,normal;FloretPose(s,h,k,out at,out normal);
                DrawFlower(m,p,s,h,index,at,normal,d,1,h.Color);
                DrawFlower(m,p,s,h,index,at,normal,d*.25,0,h.Color);
                if(s.FruitCap>0)
                {
                    double radius=s.Id=="species:pink-rose"?.042:.0216;
                    m.Orb(at,new PlantVector(radius,radius*(s.Id=="species:pink-rose"?1.3:1),radius),h.Color);
                }
            }
            var min=new PlantVector(m.Vertices.Min(v=>v.X),m.Vertices.Min(v=>v.Y),m.Vertices.Min(v=>v.Z));
            var max=new PlantVector(m.Vertices.Max(v=>v.X),m.Vertices.Max(v=>v.Y),m.Vertices.Max(v=>v.Z));
            var center=(min+max)*.5;
            return new FlowerEnvelope { Fits=m.Vertices.All(v=>PlantGenerator.InEnvelope(v)),Center=center,Radius=m.Vertices.Max(v=>(v-center).Length) };
        }
        static void DrawLeaf(PlantMeshData m,LeafShape shape,PlantVector at,PlantVector dir,double length,double width,double edge)
        {
            if(m.BroadFacets)width=Math.Max(width,length*(shape==LeafShape.Divided?.42:shape==LeafShape.Narrow?.22:.32));
            if(shape==LeafShape.Divided||shape==LeafShape.Compound)
            {
                var side=PlantVector.Cross(dir,PlantVector.Up).Normalized;
                m.Tube(at,at+dir*length,.0018,.0008,Stem,4);
                int pairs=shape==LeafShape.Compound?2:m.BroadFacets?2:4;
                for(int j=0;j<pairs;j++) for(int sign=-1;sign<=1;sign+=2)
                {
                    double t=.20+.60*j/pairs;
                    var start=at+dir*(length*t); var outward=(dir*.32+side*sign).Normalized;
                    double size=shape==LeafShape.Compound?length*.36:length*(.27-.10*t);
                    m.Blade(start,outward,size,shape==LeafShape.Compound?width*.65:width*(m.BroadFacets?.65:.35),edge,Leaf,.8,3);
                }
                if(shape==LeafShape.Compound) m.Blade(at+dir*(length*.65),dir,length*.35,width*.65,edge,LightLeaf,.8,3);
                return;
            }
            double exponent=(shape==LeafShape.Sword||shape==LeafShape.Strap||shape==LeafShape.Narrow)?1.4:shape==LeafShape.Spoon?.65:.8;
            if(shape==LeafShape.Heart) // Paired basal lobes retain a heart-like silhouette.
            {
                var side=PlantVector.Cross(dir,PlantVector.Up).Normalized;
                m.Blade(at,dir+side*.35,length*.70,width*.75,edge,Leaf,.55,5);
                m.Blade(at,dir-side*.35,length*.70,width*.75,edge,LightLeaf,.55,5);
            }
            m.Blade(at,dir,length,width,edge,Leaf,exponent,6);
        }
        public static void FloretPose(SpeciesDefinition s,HeadRecipe h,int k,out PlantVector at,out PlantVector normal)
        {
            at=h.Tip;normal=PlantVector.Up;double d=h.Diameter*h.Scale;
            if(s.Flower==FlowerShape.Hydrangea||s.Id=="species:forget-me-not")
            {
                double y=1-(k+.5)/h.Florets,angle=k*2.399963229728653;
                var sphere=new PlantVector(Math.Sqrt(1-y*y)*Math.Cos(angle),y,Math.Sqrt(1-y*y)*Math.Sin(angle));
                at+=sphere*(d*.60*Math.Sqrt(h.Florets));normal=(sphere+PlantVector.Up*.4).Normalized;
            }
            else if(s.Flower==FlowerShape.Lavender)
            { var outwards=PlantVector.Direction(k*137.507764);at+=PlantVector.Up*(k*d*.55)+outwards*(d*.25);normal=(outwards+PlantVector.Up*.3).Normalized; }
            else if(h.Florets>1)
            {
                at+=new PlantVector(d*(.50+.15*k),d*.60*k,d*.25*(k%2==0?1:-1));
                normal=s.Flower==FlowerShape.Trumpet?new PlantVector(.8,.5,0).Normalized:new PlantVector(.15,-1,0).Normalized;
            }
            else if(s.Flower==FlowerShape.Snowdrop) { at+=new PlantVector(d*.1,0,0);normal=new PlantVector(.15,-1,0).Normalized; }
        }
        static void DrawFlower(PlantMeshData m,PlantRecipe p,SpeciesDefinition s,HeadRecipe h,int head,PlantVector at,PlantVector normal,double d,double open,PlantColor color)
        {
            if(open<.02)
            { m.Orb(at,new PlantVector(d*.43,d*.65,d*.43),Leaf,7,3);return; }
            PlantVector u,v;PlantMeshData.Basis(normal,out u,out v);
            if(s.Flower==FlowerShape.Bell||s.Flower==FlowerShape.Trumpet)
            { Cup(m,at,normal,u,v,d,h.Petals,open,color);return; }
            if(s.Flower==FlowerShape.Snowdrop)
            {
                for(int j=0;j<6;j++)
                {
                    double a=2*Math.PI*(j%3)/3+(j>=3?Math.PI/3:0);
                    var dir=(normal*(1-.5*open)+(u*Math.Cos(a)+v*Math.Sin(a))*(.35+.45*open)).Normalized;
                    m.Blade(at,dir,d*(j<3?.70:.34),d*(j<3?.23:.20),0,j<3?color:PlantColor.Hex(s.Center),.8,4,normal,true);
                }
                return;
            }
            for(int k=0;k<h.Petals;k++)
            {
                double a=2*Math.PI*k/h.Petals+.03*(2*PlantMath.U(p.BaseSeed,"head/"+PlantMath.Number(head)+"/petal/"+PlantMath.Number(k),"angle")-1);
                var radial=u*Math.Cos(a)+v*Math.Sin(a);
                double lift=m.Volumetric?.18+.12*(k%2):.08;
                var dir=(radial*open+normal*(1-open+lift)).Normalized;
                double width=d*(h.Petals>=10?.18:.48);
                double length=d*.47;
                if(m.Volumetric&&s.Id=="species:sunflower")width=d*.31;
                if(s.Flower==FlowerShape.Lavender) { length*=k<2?.80:1.15;width*=.8; }
                var baseAt=at+radial*(d*.06);
                if(m.Volumetric)baseAt+=normal*(d*.018*(k%2)*open);
                m.Blade(baseAt,dir,length,width,0,color,.65,4,normal,true);
            }
            double center=s.Id=="species:sunflower"?.25:s.Flower==FlowerShape.Rays?.17:.075;
            if(m.Volumetric)
            {
                // Orient the raised disk with the bloom, rather than world Y.
                // A sunflower's deep seed head is the reference's main volume.
                double depth=s.Id=="species:sunflower"?.20:s.Id=="species:chamomile"?.13:center*.85;
                OrientedOrb(m,at+normal*(d*depth*.48),normal,u,v,new PlantVector(d*center,d*depth,d*center),PlantColor.Hex(s.Center),10,5);
                return;
            }
            if(m.Refined&&s.Id=="species:chamomile")
            {
                // A raised golden disk with small pollen facets, as in the reference.
                var disk=at+normal*(d*.045);
                OrientedOrb(m,disk,normal,u,v,new PlantVector(d*.20,d*.095,d*.20),PlantColor.Hex(s.Center),10,4);
                for(int i=0;i<7;i++)
                {
                    double a=i*2.399963229728653;
                    var pollen=disk+(u*Math.Cos(a)+v*Math.Sin(a))*(d*.085)+normal*(d*.081);
                    OrientedOrb(m,pollen,normal,u,v,new PlantVector(d*.026,d*.018,d*.026),PlantColor.Hex(s.Center).Brightness(i%2==0?1.18:1.04),5,2);
                }
                return;
            }
            m.Orb(at+normal*(d*.03),new PlantVector(d*center,d*center*.65,d*center),PlantColor.Hex(s.Center),8,3);
        }
        static void OrientedOrb(PlantMeshData m,PlantVector at,PlantVector normal,PlantVector u,PlantVector v,PlantVector radii,PlantColor color,int sides,int rings)
        {
            var local=new PlantMeshData(true);local.Orb(new PlantVector(),radii,color,sides,rings);
            for(int i=0;i<local.Vertices.Count;i+=3)
            {
                var a=local.Vertices[i];var b=local.Vertices[i+1];var c=local.Vertices[i+2];
                // (u, normal, -v) is a right-handed frame.
                // Small seed/pollen color differences distinguish broad facets;
                // all faces still use their real normals and scene lighting.
                var facet=m.Volumetric?color.Brightness(.88+.045*((i/3*5)%7)):color;
                m.Triangle(at+u*a.X+normal*a.Y-v*a.Z,at+u*b.X+normal*b.Y-v*b.Z,at+u*c.X+normal*c.Y-v*c.Z,facet);
            }
        }
        static void Cup(PlantMeshData m,PlantVector at,PlantVector n,PlantVector u,PlantVector v,double d,int lobes,double open,PlantColor color)
        {
            if(m.Refined) { SolidCup(m,at,n,u,v,d,lobes,open,color);return; }
            int sides=lobes*2;
            for(int ring=0;ring<3;ring++) for(int k=0;k<sides;k++)
            {
                var a=CupPoint(at,n,u,v,d,open,ring,k,sides);var b=CupPoint(at,n,u,v,d,open,ring,k+1,sides);
                var c=CupPoint(at,n,u,v,d,open,ring+1,k,sides);var e=CupPoint(at,n,u,v,d,open,ring+1,k+1,sides);
                m.Triangle(a,c,b,color);m.Triangle(b,c,e,color);
            }
        }
        static void SolidCup(PlantMeshData m,PlantVector at,PlantVector n,PlantVector u,PlantVector v,double d,int lobes,double open,PlantColor color)
        {
            int sides=lobes*2;double thickness=d*.035*(.35+.65*open);
            var outside=new PlantVector[4,sides];var inside=new PlantVector[4,sides];
            for(int ring=0;ring<4;ring++) for(int k=0;k<sides;k++)
            {
                double angle=2*Math.PI*k/sides;
                outside[ring,k]=CupPoint(at,n,u,v,d,open,ring,k,sides);
                inside[ring,k]=outside[ring,k]-(u*Math.Cos(angle)+v*Math.Sin(angle))*thickness;
            }
            for(int k=0;k<sides;k++)
            {
                int next=(k+1)%sides;
                for(int ring=0;ring<3;ring++)
                {
                    var a=outside[ring,k];var b=outside[ring,next];var c=outside[ring+1,k];var e=outside[ring+1,next];
                    m.Triangle(a,b,c,color);m.Triangle(b,e,c,color);
                    a=inside[ring,k];b=inside[ring,next];c=inside[ring+1,k];e=inside[ring+1,next];
                    m.Triangle(a,c,b,color.Brightness(.84));m.Triangle(b,c,e,color.Brightness(.84));
                }
                m.Triangle(outside[3,k],outside[3,next],inside[3,k],color.Brightness(1.05));
                m.Triangle(outside[3,next],inside[3,next],inside[3,k],color.Brightness(1.05));
                m.Triangle(outside[0,k],inside[0,k],outside[0,next],color.Brightness(.80));
                m.Triangle(outside[0,next],inside[0,k],inside[0,next],color.Brightness(.80));
            }
        }
        static PlantVector CupPoint(PlantVector at,PlantVector n,PlantVector u,PlantVector v,double d,double open,int ring,int k,int sides)
        {
            double t=ring/3.0,a=2*Math.PI*k/sides;
            double radius=d*(.09+.32*Math.Sin(t*Math.PI*.6))*(.35+.65*open);
            if(ring==3) radius*=k%2==0?1.12:.92;
            return at+n*(d*.65*t)+(u*Math.Cos(a)+v*Math.Sin(a))*radius;
        }
    }
}
