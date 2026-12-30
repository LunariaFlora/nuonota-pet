using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace NuonotaPet;

// Rotations are expressed about rest-space pivots, then inherited through the hierarchy.
// This is inverse-bind skinning in model axes, independent of the artist's local bone axes.
internal sealed partial class SpiritPose
{
    sealed class Bone
    {
        public string name {get;set;}="";
        public int parent {get;set;}
        public float[] inverse {get;set;}=Array.Empty<float>();
    }
    sealed class PointData
    {
        public float[] p {get;set;}=Array.Empty<float>();
        public float[] n {get;set;}=Array.Empty<float>();
        public float[] uv {get;set;}=Array.Empty<float>();
        public float a {get;set;}
        public float[][] weights {get;set;}=Array.Empty<float[]>();
    }
    sealed class Surface
    {
        public string name {get;set;}="";
        public PointData[] vertices {get;set;}=Array.Empty<PointData>();
        public int[] triangles {get;set;}=Array.Empty<int>();
    }
    sealed class Model
    {
        public Bone[] bones {get;set;}=Array.Empty<Bone>();
        public Surface[] meshes {get;set;}=Array.Empty<Surface>();
    }
    readonly record struct Weight(int Bone,float Amount);
    readonly record struct SkinPoint(Vector3 Position,Vector3 Normal,int First,int End);
    readonly record struct Section(float Side,float Distance,float RestZ,int[] Points);
    readonly Bone[] bones;
    readonly SkinPoint[] rest;
    readonly Weight[] weights;
    readonly Section[] strips;
    readonly Vector3[] stripCenters;
    readonly Matrix4x4[] skin;
    readonly Vector3[] pivot;
    readonly int staticIndexCount;
    internal readonly LitVertex[] Vertices=new LitVertex[12288];
    internal readonly int[] Indices=new int[53248];
    internal int VertexCount {get;private set;}
    internal int IndexCount {get;private set;}
    internal int OpaqueCount {get;private set;}
    internal int MeshVertexCount=>rest.Length;
    internal int BoneCount=>bones.Length;
    internal double Time {get;private set;}
    internal const float CameraWidth=1.45f,CameraZ=.098f;
    internal float WorldWidth=>CameraWidth;
    internal float CentreZ=>CameraZ;
    internal float LeftTipX {get;private set;}
    internal float RightTipX {get;private set;}
    internal float TipZ {get;private set;}
    internal Vector3 Forehead {get;private set;}
    internal Vector3 EarTip {get;private set;}
    internal Vector3 MoonCentre {get;private set;}
    internal Vector3 BoundsLow {get;private set;}
    internal Vector3 BoundsHigh {get;private set;}
    int leftTip,rightTip,earTip;
    Matrix4x4 root;
    const float Deg=MathF.PI/180;

    internal SpiritPose()
    {
        string path=Path.Combine(Program.Root,"assets","model","rig-lit.json");
        using var input=File.OpenRead(path);
        var model=JsonSerializer.Deserialize<Model>(input)??throw new InvalidDataException("Missing rig");
        bones=model.bones;
        if(bones.Length!=47||bones[34].name!="Bone_Head01_M"||bones[46].name!="Bone_EarC03_R")
            throw new InvalidDataException("Unrecognized skeleton");
        pivot=new Vector3[bones.Length];skin=new Matrix4x4[bones.Length];
        for(int i=0;i<bones.Length;i++)
        {
            var a=bones[i].inverse;
            var inv=new Matrix4x4(a[0],a[4],a[8],a[12],a[1],a[5],a[9],a[13],
                                  a[2],a[6],a[10],a[14],a[3],a[7],a[11],a[15]);
            if(!Matrix4x4.Invert(inv,out var bind)||bones[i].parent>=i)throw new InvalidDataException("Bind pose");
            pivot[i]=bind.Translation;
        }
        var points=new List<SkinPoint>();
        var links=new List<Weight>();
        var sections=new List<Section>();
        foreach(var part in model.meshes.OrderBy(s=>s.name=="Body"?0:s.name=="Moon"?1:2))
        {
            int start=points.Count;
            bool strip=part.name.StartsWith("Eff_",StringComparison.Ordinal);
            float side=part.name.EndsWith("01",StringComparison.Ordinal)?1:-1;
            foreach(var v in part.vertices)
            {
                int first=links.Count;
                float total=v.weights.Sum(w=>w[1]);
                if(total<.99f||total>1.01f)throw new InvalidDataException("Vertex weights");
                foreach(var w in v.weights)links.Add(new((int)w[0],w[1]/total));
                Vector3 p=new(v.p),n=new(v.n);
                int k=points.Count;
                if(part.name=="Body")
                {
                    if(p.X<-.57f)leftTip=k;
                    if(p.X>.57f)rightTip=k;
                    if(p.Z>.693f&&p.X>0)earTip=k;
                }
                float type=strip?2:part.name=="Moon"||v.weights[0][0]==1?1:0;
                Vertices[k]=new(p,n,new(v.uv),new(type,strip?v.a:1,p.Z,strip?side:0));
                points.Add(new(p,n,first,links.Count));
            }
            foreach(int local in part.triangles)
            {
                if((uint)local>=part.vertices.Length)throw new InvalidDataException("Mesh index");
                Indices[IndexCount++]=start+local;
            }
            if(!strip) OpaqueCount=IndexCount;
            else
            {
                foreach(var group in Enumerable.Range(start,points.Count-start).GroupBy(i=>MathF.Round(Vertices[i].UV.Y,4)))
                    sections.Add(new(side,group.Key,group.Average(i=>points[i].Position.Z),group.ToArray()));
            }
        }
        if(leftTip==0||rightTip==0||earTip==0||IndexCount!=22080||sections.Count!=62)
            throw new InvalidDataException("Unexpected topology");
        rest=points.ToArray();weights=links.ToArray();
        strips=sections.OrderBy(s=>s.Side).ThenBy(s=>s.Distance).ToArray();
        stripCenters=new Vector3[strips.Length];
        staticIndexCount=IndexCount;
        PrepareWrap();
    }
    void BonePose(int i,float spread=0,float pitch=0,float yaw=0,Vector3 delta=default)
    {
        var p=pivot[i];
        Matrix4x4 rotation=Matrix4x4.CreateRotationY(spread*Deg)
                         * Matrix4x4.CreateRotationX(pitch*Deg)
                         * Matrix4x4.CreateRotationZ(yaw*Deg);
        if(i>=41)
        {
            float wrap=((i-41)%3) switch {0=>cupped,1=>elbowWrap,_=>tipWrap};
            if(wrap>.0001f)rotation=Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(
                Quaternion.CreateFromRotationMatrix(rotation),wrapPose[i-41],Ease(wrap)));
        }
        rotation.Translation=p-Vector3.TransformNormal(p,rotation)+delta;
        int parent=bones[i].parent;
        skin[i]=parent<0?rotation:rotation*skin[parent];
    }
    void Deform(float cycle,float calm)
    {
        VertexCount=rest.Length;IndexCount=staticIndexCount;
        for(int i=0;i<rest.Length;i++)
        {
            ref readonly var b=ref rest[i];
            var p=Vector3.Zero;var n=Vector3.Zero;
            for(int j=b.First;j<b.End;j++)
            {
                var w=weights[j];ref readonly var m=ref skin[w.Bone];
                p+=Vector3.Transform(b.Position,m)*w.Amount;
                n+=Vector3.TransformNormal(b.Normal,m)*w.Amount;
            }
            Vertices[i].Position=p;
            Vertices[i].Normal=n;
        }
        // Pivot behind the head: a three-quarter view still fits at the frontal camera scale.
        Vector3 lo=new(float.MaxValue),hi=new(float.MinValue);
        for(int i=0;i<rest.Length;i++)
        {
            ref var v=ref Vertices[i];
            v.Position=Vector3.Transform(v.Position,root);
            v.Normal=Vector3.TransformNormal(v.Normal,root);
            if(v.Material.X<1.5f){lo=Vector3.Min(lo,v.Position);hi=Vector3.Max(hi,v.Position);}
        }
        ShapeRibbons(cycle,calm);
        // A luminous band has thickness at grazing angles. Transport the cross-section
        // down its skinned curve, keeping the depth and a small natural twist.
        for(int i=0;i<strips.Length;i++)
        {
            var row=strips[i];float u=row.Distance;
            int prev=i>0&&strips[i-1].Side==row.Side?i-1:i;
            int next=i+1<strips.Length&&strips[i+1].Side==row.Side?i+1:i;
            var tangent=stripCenters[next]-stripCenters[prev];
            var axis=new Vector3(-tangent.Z,0,tangent.X);
            axis/=MathF.Max(.001f,axis.Length());
            var center=stripCenters[i];
            float width=.005f+.017f*Ease((u-.24f)/.68f)+.0012f*MathF.Sin(7*u-cycle+row.Side);
            foreach(int k in row.Points)
            {
                ref var v=ref Vertices[k];
                float signed=(.502f-v.UV.X)*2.06f*row.Side;
                var original=v.Position-center;
                v.Position=center+axis*(width*signed)+new Vector3(.09f,.6f,.09f)*original;
                lo=Vector3.Min(lo,v.Position);hi=Vector3.Max(hi,v.Position);
            }
        }
        float half=WorldWidth*.5f-.037f;
        float dx=MathF.Max(0,-half-lo.X)-MathF.Max(0,hi.X-half);
        if(dx!=0)
        {
            root.M41+=dx;lo.X+=dx;hi.X+=dx;
            for(int i=0;i<rest.Length;i++)Vertices[i].Position.X+=dx;
            for(int i=0;i<stripCenters.Length;i++)stripCenters[i].X+=dx;
        }
        BoundsLow=lo;BoundsHigh=hi;
        LeftTipX=Vertices[leftTip].Position.X;RightTipX=Vertices[rightTip].Position.X;
        TipZ=Vertices[rightTip].Position.Z;EarTip=Vertices[earTip].Position;
        Forehead=Vector3.Transform(new Vector3(0,-.098f,.373f),skin[34]*root);
        MoonCentre=Vector3.Transform(pivot[1],skin[1]*root);
    }
    void ShapeRibbons(float cycle,float calm)
    {
        // Retain the skinned attachment and section depth. The emitted strip is
        // one continuous curve in world space, rather than per-bone offsets
        // rounded to the closest link. Its tangent always points downwards.
        float t=(float)(Time%16384);
        int rows=strips.Length/2;
        float angle=(bodyYaw+(float)secondary.Twist[2]*.30f)*Deg;
        var right=new Vector3(MathF.Cos(angle),MathF.Sin(angle),0);
        var back=new Vector3(-right.Y,right.X,0);
        var origin=Vector3.Transform(new Vector3(0,.173f,0),skin[11]*root);
        for(int start=0;start<strips.Length;start+=rows)
        {
            float side=strips[start].Side;
            float z0=strips[start].RestZ,span=z0-strips[start+rows-1].RestZ;
            Vector3 p0=default;
            foreach(int k in strips[start].Points)p0+=Vertices[k].Position;
            p0/=strips[start].Points.Length;
            float sway=calm*(.0043f*MathF.Sin(cycle-.3f*side)+.002f*MathF.Sin(1.17f*t+.6f));
            float wake=(float)secondary.Twist[3]*.0013f;
            var p1=Vector3.Transform(new Vector3(.012f*side,.221f,.035f),skin[11]*root);
            var p2=origin+right*(side*.067f-sway)+back*(.039f+side*.020f+.10f*sweep)
                +new Vector3(-.079f*ribbonBend+wake*.4f,0,-.198f+.020f*ribbonRise);
            var p3=origin+right*(side*(.091f+.003f*calm*MathF.Sin(cycle-1.3f))+sway)
                  +back*(.084f+side*.042f+.006f*calm*MathF.Cos(cycle-.8f)+.245f*catchUp)
                  +new Vector3(-.185f*ribbonTrail+wake,0,-.389f+.045f*ribbonTrail*ribbonTrail+.027f*ribbonRise+.099f*catchUp*catchUp);
            for(int j=0;j<rows;j++)
            {
                int i=start+j;
                var row=strips[i];
                float a=(z0-row.RestZ)/span,b=1-a;
                Vector3 center=p0*(b*b*b)+p1*(3*b*b*a)+p2*(3*b*a*a)+p3*(a*a*a);
                float phase=cycle-7.2f*a+.2f*side;
                center+=right*(.0041f*a*calm*MathF.Sin(phase))+back*(.0048f*a*calm*MathF.Cos(phase));
                Vector3 old=default;
                foreach(int k in row.Points)old+=Vertices[k].Position;
                Vector3 delta=center-old/row.Points.Length;
                stripCenters[i]=center;
                foreach(int k in row.Points)Vertices[k].Position+=delta;
            }
        }
    }
    internal void ValidateSymmetry()
    {
        // Mirror in the head's frame. A nod can rotate the whole head, as well as
        // the compensating feather motion around its centre, without folding one ear.
        if(!Matrix4x4.Invert(skin[34],out var headInverse))throw new InvalidDataException("Singular head");
        foreach(var pair in new[]{(35,37),(36,38),(39,40),(41,44),(42,45),(43,46)})
        {
            var a=Vector3.Transform(pivot[pair.Item1],skin[pair.Item1]*headInverse);
            var b=Vector3.Transform(pivot[pair.Item2],skin[pair.Item2]*headInverse);
            if(Math.Abs(a.X+b.X)+Math.Abs(a.Y-b.Y)+Math.Abs(a.Z-b.Z)>.003f)
                throw new InvalidDataException("Asymmetric bones: "+pair);
        }
    }
}
