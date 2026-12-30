using System;
using System.Numerics;

namespace NuonotaPet;

internal sealed partial class SpiritPose
{
    // Three local joints sampled at eighths of a ~64-frame, 30 Hz beat. Values are
    // model-space angles in degrees, fitted to paired feather silhouettes at 92–99 s.
    // During the upstroke the base is already folding while the distal curl still lifts.
    static readonly Vector3[][] Feather={
        new Vector3[]{new(2.9f,0.9f,3.4f),new(-6.4f,-1.3f,4.7f),new(-16.1f,-3.5f,9.0f),new(-23.9f,-4.6f,11.4f),
                      new(-22.3f,-2.9f,8.1f),new(-10.4f,2.7f,4.9f),new(-0.1f,4.5f,6.1f),new(4.9f,3.0f,6.1f)},
        new Vector3[]{new(13.0f,1.4f,14.1f),new(15.9f,-2.6f,23.4f),new(14.8f,-6.6f,33.9f),new(9.4f,-11.2f,37.2f),
                      new(3.1f,-12.0f,26.3f),new(-2.4f,-3.6f,10.8f),new(-3.2f,3.0f,7.4f),new(4.3f,4.3f,10.5f)},
        new Vector3[]{new(9.4f,1.9f,4.3f),new(19.1f,0.5f,9.8f),new(17.8f,-0.6f,12.6f),new(9.5f,-3.3f,8.4f),
                      new(2.0f,-5.5f,-2.6f),new(-6.6f,-2.3f,-10.4f),new(-14.0f,2.8f,-7.3f),new(-7.2f,4.5f,-0.1f)}
    };
    // The paired cape points descend past the blue hem just after the upper stroke.
    static readonly Vector3[][] Cape={
        new Vector3[]{new(4.1f,-14.8f,3.9f),new(7.1f,-18.4f,5.3f),new(3.0f,-12.5f,3.5f),new(-2.9f,-3.3f,1.2f),
                      new(-7.8f,4.1f,-1.7f),new(-8.3f,4.7f,-3.1f),new(-4.8f,0.3f,-1.0f),new(0.7f,-8.3f,1.8f)},
        new Vector3[]{new(13.6f,-10.1f,11.5f),new(15.4f,-11.2f,13.0f),new(12.4f,-9.3f,10.9f),new(8.8f,-6.6f,8.7f),
                      new(6.2f,-4.8f,6.3f),new(6.1f,-5.2f,5.1f),new(8.0f,-6.3f,6.6f),new(11.3f,-8.4f,9.3f)}
    };
    static readonly Vector3[] QuietFeather={new(7,-1,2),new(15,1,7),new(26,-1,1)};
    readonly AppendageDynamics secondary=new();
    string previousAction="idle";
    float lastProgress,atStart,restBlend,gentle,lean,lateralWind,verticalWind;
    float ribbonBend,ribbonTrail,ribbonRise;
    float gaze,headYaw,headRoll,turnBank,actionRise,fold,hands,bodyYaw;
    bool initialized;
    internal float Heading=>bodyYaw;
    internal float RestBlend=>restBlend;
    internal float Cycle {get;private set;}
    static float Ease(float x) {x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    static float Mix(float x,float y,float a)=>x+(y-x)*a;
    static float Angle(float a)=>(a%360+540)%360-180;
    static float Pulse(float p,float start,float peak,float end)
        =>Ease((p-start)/(peak-start))*Ease((end-p)/(end-peak));
    static void Track(ref float x,float y,float dt,float rate)
        =>x+=(y-x)*(1-MathF.Exp(-dt*rate));
    static Vector3 Sample(Vector3[] keys,float cycle)
    {
        float index=cycle*(8/MathF.Tau);
        int whole=(int)MathF.Floor(index);float u=index-whole;
        var a=keys[(whole-1)&7];var b=keys[whole&7];var c=keys[(whole+1)&7];var d=keys[(whole+2)&7];
        return b+.5f*u*((c-a)+u*(2*a-5*b+4*c-d+u*(-a+3*b-3*c+d)));
    }
    internal void Animate(double t,double delta,bool asleep,string action,double fraction,double cursor,
                          double speed,bool dragging,bool moonlight,double? fixedYaw=null,
                          double speedY=0,bool calmMode=false,double cursorY=0)
    {
        Time=t;float dt=Math.Clamp((float)delta,0,.09f);
        float p=Math.Clamp((float)fraction,0,1);
        float x=(float)Math.Clamp(speed,-1540,1540),y=(float)Math.Clamp(speedY,-1540,1540);
        if(previousAction!=action||p<lastProgress-.05f)
        {
            atStart=Angle(bodyYaw);previousAction=action;
        }
        lastProgress=p;
        if(!initialized){restBlend=asleep?1:0;gentle=calmMode?1:0;initialized=true;}
        Track(ref restBlend,asleep?1:0,dt,3.15f);
        Track(ref gentle,calmMode?1:0,dt,3.4f);
        float sleep=Ease(restBlend);
        float rise=Pulse(p,0,.5f,1);
        float bow=action=="happy"?Pulse(p,.07f,.383f,.96f):0;
        float reply=action=="happy"?Pulse(p,.425f,.70f,1):0;
        float listen=action=="listen"?Pulse(p,.028f,.44f,.983f):0;
        float sigh=action=="sigh"?Pulse(p,.01f,.55f,.96f):0;
        float drift=action=="drift"?Pulse(p,0,.48f,1):0;
        float jump=action=="jump"?rise:0;
        float spin=action=="orbit"?rise:0;
        float turn=action=="turn"?Pulse(p,.113f,.54f,.985f):0;
        float sign=atStart<0?-1:1;
        float target=dragging?Math.Clamp(x*.115f,-71,71):
                     action=="walk"?Math.Sign(x)*54f:(float)cursor*7.4f;
        target*=1-sleep;
        if(action=="happy")target*=1-bow*.82f-reply*.20f;
        if(action=="turn")target=atStart+sign*(turn*99-8*Pulse(p,0,.105f,.225f));
        if(action=="orbit")
        {
            // One continuous angular speed curve with a wind-up and a gentle overshoot.
            target=atStart+360*Ease((p-.113f)/.797f)-9*Pulse(p,0,.135f,.26f)+5*Pulse(p,.765f,.90f,1);
        }
        if(action=="listen")target+=sign*listen*7;
        if(action=="drift")target-=sign*drift*18;
        if(fixedYaw.HasValue)
        {
            bodyYaw=(float)fixedYaw.Value;
            secondary.Reset(bodyYaw);
        }
        else
        {
            if(action=="orbit"||action=="turn")bodyYaw=target;
            else bodyYaw=Angle(bodyYaw+Angle(target-bodyYaw)*(1-MathF.Exp(-dt*(dragging?7:4.1f))));
            secondary.Update(dt,x,bodyYaw);
        }
        float headLead=sign*(action=="turn"?13*Pulse(p,0,.24f,.56f)-11*Pulse(p,.53f,.704f,.975f):0);
        if(action=="orbit")headLead=14*Pulse(p,.03f,.24f,.59f)-8*Pulse(p,.59f,.78f,1);
        float bank=action=="orbit"?9*Pulse(p,.18f,.48f,.72f)-5*Pulse(p,.59f,.77f,1)-4*Pulse(p,0,.15f,.31f):
                   action=="turn"?sign*(3.7f*Pulse(p,.08f,.29f,.62f)-2.2f*Pulse(p,.58f,.81f,1)):0;
        Track(ref lean,Math.Clamp(-x*.021f,-14,14),dt,7.2f);
        Track(ref lateralWind,Math.Clamp(x/675,-1,1),dt,6);
        Track(ref verticalWind,Math.Clamp(y/650,-1,1),dt,5);
        // The band first follows the torso, then its loose end catches up. Keep
        // its inertia in desktop axes so a turn cannot reverse the trailing end.
        Track(ref ribbonBend,MathF.Tanh(x/580),dt,9);
        Track(ref ribbonTrail,ribbonBend,dt,5.8f);
        Track(ref ribbonRise,MathF.Tanh(y/660),dt,6);
        Track(ref headYaw,headLead+sign*(listen*10-drift*5)+(float)cursor*1.55f*(1-bow)*(1-sleep),dt,8);
        Track(ref gaze,Math.Clamp((float)cursorY,-1,1)*3.0f*(1-sleep)+bow*11-reply*3.3f+8.5f*sigh-5*drift,dt,10);
        Track(ref headRoll,sign*(-listen*9+drift*4.1f),dt,8);
        Track(ref turnBank,bank,dt,11);
        Track(ref actionRise,.097f*jump+.061f*spin+.027f*drift-.017f*bow-.029f*sigh,dt,11);
        Track(ref fold,.47f*sigh+.22f*bow-.29f*jump,dt,8);
        Track(ref hands,bow*.67f+reply+.63f*jump+.8f*spin+drift*.44f,dt,9);

        // Exactly 64 source frames per nominal cycle. Slight multi-cycle phase drift avoids
        // repeated alignment of the moon, feather tips, star glints and head movements.
        float slow=(float)(t%16384);
        float cycle=(float)((t*(Math.Tau*30/64)+.15*Math.Sin(t*.668)+.056*Math.Sin(t*1.04))%Math.Tau);
        Cycle=cycle;
        float slowSway=MathF.Sin(slow*.71f+.3f);
        float breath=MathF.Cos(cycle);
        float active=(1-.91f*sleep)*Mix(1,.42f,Ease(gentle));
        float calm=Mix(1,.23f,sleep)*Mix(1,.67f,Ease(gentle));
        // A small sweep about the hanging pose keeps the full phase lag while
        // leaving the stronger gesture and drag responses independent of idle.
        float rearSway=active*.295f;
        float balance=(.82f*slowSway+.43f*MathF.Sin(slow*1.39f))*.66f*calm;
        float floatZ=active*(.0145f*breath+.0012f*MathF.Cos(2*cycle-.55f))
                    +(.0034f+.0039f*sleep)*MathF.Sin(slow*1.58f)+actionRise-.024f*sleep;
        float floatX=(.006f*slowSway+.003f*MathF.Sin(cycle-.63f))*calm;
        var centre=new Vector3(0,.164f,.278f);
        root=Matrix4x4.CreateTranslation(-centre)*Matrix4x4.CreateRotationZ(bodyYaw*Deg)
            *Matrix4x4.CreateRotationY((lean+turnBank+balance)*Deg)
            *Matrix4x4.CreateTranslation(centre+new Vector3(floatX,0,floatZ));
        BonePose(0);
        // The halo follows slow translation, but never bobs rigidly with the forehead.
        BonePose(1,.91f*slowSway,0,0,new Vector3(.003f*slowSway,.0f,
                    -.0134f*breath*active+.005f*MathF.Sin(slow*1.37f-.44f)+.027f*sleep));
        BonePose(2,-.54f*balance,.96f*calm*MathF.Sin(cycle-.21f));
        BonePose(3,-balance,.9f*calm*MathF.Sin(cycle-.9f));
        BonePose(4,-.8f*balance,.89f*MathF.Sin(cycle+.49f)*active+1.9f*verticalWind+.93f*fold);
        float open=.5f-.5f*MathF.Cos(cycle-.06f);
        for(int s=0;s<2;s++)
        {
            int i=5+s*3;float side=s==0?1:-1;
            // The hands stay near each other. The cape panels catch the upward stroke later.
            float elbow=active*(3.9f-8.8f*open)-3.6f*hands+3*sleep;
            BonePose(i,side*elbow,2.7f*active*MathF.Sin(cycle-.25f)+hands*2.5f);
            BonePose(i+1,side*(elbow*.42f+1.6f),-1.65f*MathF.Sin(cycle-.84f)*active-3*hands);
            BonePose(i+2,side*(3.5f-7.5f*open)*active,2.8f*active*MathF.Sin(cycle-.66f));
        }
        BonePose(11,0,1.5f*active*MathF.Sin(cycle+.37f));
        for(int s=0;s<2;s++)
        {
            float side=s==0?1:-1;
            for(int k=0;k<6;k++)
            {
                float wave=cycle-k*.71f-.2f;
                BonePose(12+6*s+k,
                    side*calm*(1.72f*MathF.Sin(wave-.35f)+.66f*MathF.Cos(slow*1.28f-k*.43f))+(float)secondary.Bend[k]*.23f,
                    2.95f*calm*MathF.Sin(wave)+lateralWind*1.1f+verticalWind*1.2f+(float)secondary.Depth[k]*.24f,
                    (float)secondary.Twist[k]*.25f);
            }
        }
        BonePose(24,active*MathF.Sin(cycle),2*active*MathF.Cos(cycle));
        BonePose(25,-active*MathF.Sin(cycle),2*active*MathF.Cos(cycle));
        for(int k=0;k<2;k++)
        {
            float side=1-2*k;
            var first=Vector3.Lerp(new Vector3(0,-6,2),Sample(Cape[0],cycle),active);
            var end=Vector3.Lerp(new Vector3(9,-7,8),Sample(Cape[1],cycle),active);
            BonePose(26+k*4,side*(first.X-2.7f*hands),first.Y+verticalWind*7,side*first.Z);
            BonePose(27+k*4,side*end.X,end.Y+verticalWind*6,side*end.Z);
        }
        // Limit the hem lift so its gold edge still peeks out at full span.
        float billow=active*(.5f-.5f*MathF.Cos(cycle-1.17f));
        BonePose(28,0,5.9f*active*MathF.Sin(cycle-1.45f)+billow*1.2f+verticalWind*6);
        BonePose(29,0,7.6f*active*MathF.Sin(cycle-1.92f)+billow*2.1f+verticalWind*5);
        BonePose(32,2.5f*active*MathF.Sin(cycle-.66f),3.7f*active*MathF.Cos(cycle));
        BonePose(33,-2.5f*active*MathF.Sin(cycle-.66f),3.7f*active*MathF.Cos(cycle));
        float headPitch=gaze+9*sleep+active*(1.31f*MathF.Sin(cycle-.21f)+.57f*MathF.Sin(slow*1.33f))+.8f*verticalWind;
        BonePose(34,headRoll+.48f*balance,headPitch,headYaw);
        float droop=Math.Clamp(sleep+.7f*fold,0,1);
        for(int s=0;s<2;s++)
        {
            float side=s==0?1:-1;
            float top=(2.6f+3.0f*MathF.Cos(cycle-.11f))*active;
            float tip=(1.4f+1.65f*MathF.Cos(cycle-.57f))*active;
            float perk=.5f*hands+MathF.Abs(headRoll)*.21f;
            BonePose(35+2*s,side*(top+perk*1.8f-4*sleep)+(float)secondary.Bend[0]*.106f,
                     86*droop+2.4f*active*MathF.Sin(cycle-.1f)+1.5f*verticalWind+(float)secondary.Depth[0]*.11f,
                     (float)secondary.Twist[0]*.13f);
            BonePose(36+2*s,side*(tip-1.2f*perk+1*sleep)+(float)secondary.Bend[1]*.13f,
                     71*droop+2.3f*active*MathF.Sin(cycle-.7f)+(float)secondary.Depth[1]*.13f,
                     (float)secondary.Twist[1]*.13f);
            BonePose(39+s,side*(1.7f*active*MathF.Sin(cycle-.20f)-5*sleep-1.4f*hands),
                     active*.95f*MathF.Sin(cycle-.60f),side*(.95f*calm*MathF.Sin(cycle-.8f)));
            for(int k=0;k<3;k++)
            {
                var a=Sample(Feather[k],cycle);
                float mix=rearSway*(1-.20f*MathF.Abs(lateralWind));
                var nominal=k==0?new Vector3(4,2,3):k==1?new Vector3(11.5f,3,5):new Vector3(12,0,2);
                a=Vector3.Lerp(nominal,a,mix);
                a=Vector3.Lerp(a,QuietFeather[k],sleep);
                float follow=k==0?.56f:k==1?.42f:.31f;
                float openBias=(k==0?-3.4f:-1.7f)*hands+(k==1?4:1)*fold;
                // The long feather inherits the head pivot, with a partial counter-rotation
                // during a nod. An abrupt greeting must not throw both tips through the face.
                BonePose(41+3*s+k,
                    side*(a.X+openBias)+(float)secondary.Bend[k]*follow-(k==0?.56f:0)*headRoll,
                    a.Y+verticalWind*(k+1)*2.6f+(float)secondary.Depth[k]*follow-(k==0?.77f:0)*headPitch,
                    side*a.Z+(float)secondary.Twist[k]*follow-(k==0?.55f:0)*headYaw);
            }
        }
        Deform(cycle,calm);
        if(moonlight) AddMoonlight(slow);
    }
}
