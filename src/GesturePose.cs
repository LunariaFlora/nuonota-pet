using System;
using System.Numerics;

namespace NuonotaPet;

internal sealed partial class SpiritPose
{
    // Phase landmarks identify preparation, contact, hold and recovery.
    // Sampling the same track at a later phase makes tips settle after their roots.
    readonly record struct Key(float Phase,float Value);
    // Forehead crescent height over three cycles, recentred per cycle to
    // remove the slow camera drift. The lower turn hangs for several frames.
    static readonly Key[] HoverKeys={new(0,1),new(.125f,.71f),new(.25f,.063f),new(.375f,-.63f),
        new(.5f,-.96f),new(.5625f,-1),new(.625f,-.94f),new(.75f,-.31f),new(.875f,.39f),new(1,1)};
    static readonly Key[] ListenKeys={new(0,0),new(.11f,-.12f),new(.29f,.86f),new(.45f,.73f),
        new(.56f,1),new(.68f,.96f),new(.92f,-.055f),new(1,0)};
    static readonly Key[] BowKeys={new(0,0),new(.1f,-.11f),new(.33f,1),new(.43f,.92f),
        new(.57f,.32f),new(.72f,-.18f),new(.92f,.03f),new(1,0)};
    static readonly Key[] RestKeys={new(0,0),new(.08f,-.035f),new(.32f,.94f),new(.52f,1),
        new(.64f,.96f),new(.74f,.68f),new(.88f,-.04f),new(1,0)};
    static readonly Key[] LiftKeys={new(0,0),new(.17f,-.13f),new(.43f,.96f),new(.51f,1),
        new(.72f,.22f),new(.84f,-.048f),new(1,0)};
    static readonly Key[] FoldKeys={new(0,0),new(.105f,-.1f),new(.345f,1),new(.49f,.96f),
        new(.58f,.90f),new(.785f,-.27f),new(.94f,.025f),new(1,0)};
    static readonly Key[] DipKeys={new(0,0),new(.12f,-.13f),new(.34f,1),new(.41f,.92f),
        new(.555f,-.38f),new(.73f,.13f),new(.88f,-.03f),new(1,0)};
    static readonly Key[] TailKeys={new(0,0),new(.19f,.07f),new(.42f,1),new(.54f,.93f),
        new(.72f,-.38f),new(.865f,.15f),new(1,0)};
    static readonly Key[] LookKeys={new(0,0),new(.106f,-.06f),new(.396f,.97f),new(.53f,1),
        new(.63f,.94f),new(.895f,-.014f),new(1,0)};
    static readonly Key[] SpinKeys={new(0,0),new(.16f,-.032f),new(.49f,.46f),new(.827f,1.014f),new(1,1)};
    static readonly Key[] DriftKeys={new(0,0),new(.11f,-.09f),new(.39f,.95f),new(.55f,1),
        new(.8f,.25f),new(.94f,-.03f),new(1,0)};
    // Monotone Hermite tangents keep a held pose still without a full stop
    // at every passing key. No allocations on the render thread.
    static float Curve(Key[] keys,float p)
    {
        static float Slope(Key a,Key b)=>(b.Value-a.Value)/(b.Phase-a.Phase);
        static float Tangent(float a,float b)=>a*b>0?2*a*b/(a+b):0;
        if(p<=0)return keys[0].Value;
        if(p>=1)return keys[^1].Value;
        int i=0;
        while(i+2<keys.Length&&p>keys[i+1].Phase)i++;
        Key a=keys[i],b=keys[i+1];
        float v=Slope(a,b),h=b.Phase-a.Phase,u=(p-a.Phase)/h;
        float m=i==0?0:Tangent(Slope(keys[i-1],a),v);
        float n=i+2==keys.Length?0:Tangent(v,Slope(b,keys[i+2]));
        return Mix(a.Value,b.Value,Ease(u))+u*(1-u)*h*((1-u)*m-u*n);
    }
    float spinePitch,earFold,tipFold,cupped,sweep,catchUp,attentionYaw;
    float shoulder,leadSide=1,wingRoot,wingMiddle,wingTip;
    readonly Quaternion[] wrapPose=new Quaternion[6];
    float elbowWrap,tipWrap,earFlick;

    static Matrix4x4 Frame(Vector3 direction,Vector3 face)
    {
        var along=Vector3.Normalize(direction);
        var width=Vector3.Normalize(Vector3.Cross(face,along));
        var normal=Vector3.Cross(along,width);
        return new Matrix4x4(along.X,along.Y,along.Z,0,width.X,width.Y,width.Z,0,
                             normal.X,normal.Y,normal.Z,0,0,0,0,1);
    }
    void PrepareWrap()
    {
        // Orient the bind directions and blade normals around the chest. Put
        // the crossing tips at different depths, retaining the joint lengths.
        for(int s=0;s<2;s++)
        {
            float side=1-2*s;
            Matrix4x4 previous=Matrix4x4.Identity;
            for(int k=0;k<3;k++)
            {
                int i=41+3*s+k;
                Vector3 end=k==2?Vertices[s==0?rightTip:leftTip].Position:pivot[i+1];
                var bind=Frame(end-pivot[i],new Vector3(.3f*side,-.83f,-.44f));
                Vector3 aim=k switch {
                    0=>new(.087f*side,-.191f,-.12f),
                    1=>new(-.144f*side,-.195f-.04f*side,-.139f),
                    _=>new(-.265f*side,.038f-.042f*side,.138f+.047f*side)
                };
                var facing=new Vector3((k==0?.94f:k==1?.65f:.07f)*side,-1,0);
                var pose=Matrix4x4.Transpose(bind)*Frame(aim,facing);
                wrapPose[3*s+k]=Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(pose*Matrix4x4.Transpose(previous)));
                previous=pose;
            }
        }
    }
    void FollowGesture(float dt,float bow,float doze,float tuck,float dip,float lift,float turn,float open,float sign)
    {
        // Each chain retains its motion even if a drag interrupts a gesture.
        Track(ref spinePitch,5*bow+4.7f*doze+7*tuck+18*dip-2*lift,dt,9);
        Track(ref shoulder,sign*turn,dt,8);
        Track(ref earFold,doze*.93f+tuck*.68f+dip*.35f+bow*.16f,dt,7.6f);
        Track(ref tipFold,earFold,dt,9.3f);
        Track(ref cupped,tuck,dt,9);
        Track(ref elbowWrap,cupped,dt,12);
        Track(ref tipWrap,elbowWrap,dt,12);
        Track(ref sweep,open,dt,9);
        Track(ref catchUp,sweep,dt,7.1f);
        Track(ref wingRoot,.91f*cupped+.46f*doze+.22f*bow-.44f*lift+.27f*dip,dt,10.5f);
        Track(ref wingMiddle,wingRoot,dt,8.6f);
        Track(ref wingTip,wingMiddle,dt,7.2f);
    }
}
