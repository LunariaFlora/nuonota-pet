using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NuonotaPet;

// Deterministic checks and review frames use the same pose, GPU and alpha path as the pet.
// No window, tray, cursor or preferences. --studio, --studio check, --studio compare.
internal static partial class Studio
{
    static readonly Color Ground=Color.FromRgb(28,33,49);
    static void Save(string name,BitmapSource b,Color? bg=null)
    {
        if(bg.HasValue)
        {
            var scene=new DrawingVisual();
            using(var c=scene.RenderOpen())
            {
                var bounds=new Rect(0,0,b.PixelWidth,b.PixelHeight);
                c.DrawRectangle(new SolidColorBrush(bg.Value),null,bounds);c.DrawImage(b,bounds);
            }
            var image=new RenderTargetBitmap(b.PixelWidth,b.PixelHeight,96,96,PixelFormats.Pbgra32);
            image.Render(scene);b=image;
        }
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(b));
        using var output=File.Create(Path.Combine(Program.Data,name+".png"));enc.Save(output);
    }
    internal static string Run(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var result=new StringBuilder();
        var pose=new SpiritPose();
        using var gpu=new LunarRenderer();
        result.AppendLine($"Direct3D 11 | {gpu.Adapter} | {pose.BoneCount} bones | {pose.MeshVertexCount} vertices");
        void Render(string name,int w=640,int h=720,float glow=1,bool transparent=false)
        {
            gpu.Draw(pose,w,h,glow);
            Save(name,gpu.Snapshot(),transparent?null:Ground);
        }
        if(args.Length>1 && args[1]=="compare")
        {
            Export(pose,gpu,args);return result.AppendLine("PASS: comparison").ToString();
        }
        for(int i=0;i<8;i++)
        {
            double t=i*2.13333333/8;
            pose.Animate(t,1.0/60,false,"idle",0,0,0,false,true,0);
            Render("beat-"+i);
            result.AppendLine($"phase {i}: tip=({pose.RightTipX:F3},{pose.TipZ:F3}) ear=({pose.EarTip.X:F3},{pose.EarTip.Z:F3}) brow={pose.Forehead.Z:F3}");
        }
        foreach(int angle in new[]{-18,0,15,45,90,135,180,270})
        {
            pose.Animate(1.2,1.0/60,false,"idle",0,0,0,false,true,angle);
            Render("front-"+angle);
        }
        pose.Animate(.93,.016,false,"idle",0,0,0,false,true,0);
        Render("transparent",640,720,1,true);
        gpu.Draw(pose,640,720,1,true);
        Save("light",gpu.Snapshot(),Color.FromRgb(250,250,252));
        gpu.Draw(pose,408,498,1,true);
        Save("light-desktop",gpu.Snapshot(),Color.FromRgb(250,250,252));
        Render("small",204,249);Render("dpi",306,374);
        Render("off",640,720,0);
        var checkPose=new SpiritPose();
        checkPose.Animate(1,.016,true,"idle",0,0,0,false,true,0);
        gpu.Draw(checkPose,640,720,1);Save("rest",gpu.Snapshot(),Ground);
        for(int i=0;i<96;i++)
            pose.Animate(1.0+i/60.0,1/60.0,false,"happy",i/180.0,0,0,false,true);
        Render("hello");
        if(args.Length>1 && args[1]=="check") Verify(result,gpu);
        return result.AppendLine("PASS").ToString();
    }

    static void Verify(StringBuilder result,LunarRenderer gpu)
    {
        CheckMotion(result);
        var pose=new SpiritPose();
        var times=new double[240];
        foreach(var (w,h) in new[]{(204,249),(306,374),(408,498),(640,720),(936,1100)})
        {
            int count=w>640?90:times.Length;
            for(int i=-15;i<count;i++)
            {
                var start=Stopwatch.GetTimestamp();
                pose.Animate((i+15)/60.0,1.0/60,false,"idle",0,.82,0,false,true);
                gpu.Draw(pose,w,h,1,(i&1)==0);
                if(i>=0)times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if(i%9!=0)continue;
                if(!gpu.Hit(.5,.35)||gpu.Hit(.03,.05))throw new InvalidDataException("Pointer mask");
                var px=gpu.Pixels;
                if(px[((int)(h*.35)*w+w/2)*4+3]!=255)throw new InvalidDataException("Face alpha");
                for(int j=0;j<px.Length;j+=4)
                    if(Math.Max(Math.Max(px[j],px[j+1]),px[j+2])>px[j+3])
                        throw new InvalidDataException("Non-premultiplied pixel");
                for(int j=0;j<h;j++)
                    if(Math.Max(px[j*w*4+3],px[(j+1)*w*4-1])>1)
                        throw new InvalidDataException("Hard viewport edge");
            }
            Array.Sort(times,0,count);
            result.AppendLine($"{w}x{h}: median {times[count/2]:F3} ms, p95 {times[(int)(count*.95)]:F3} ms for pose, D3D & readback");
        }
        result.AppendLine("PASS: solid face, click mask, Pbgra32 and transparent margins");
    }

    static void CheckMotion(StringBuilder report)
    {
        float maxDelta=0,minSpan=100,maxSpan=0;
        var a=new SpiritPose();
        for(int i=0;i<360;i++)
        {
            a.Animate(i/60.0,1.0/60,false,"idle",0,0,0,false,true,0);
            minSpan=Math.Min(minSpan,a.RightTipX-a.LeftTipX);maxSpan=Math.Max(maxSpan,a.RightTipX-a.LeftTipX);
        }
        if(minSpan<.54f||maxSpan>1.00f||maxSpan-minSpan is <.15f or >.30f)
            throw new InvalidDataException("Resting feather range");
        report.AppendLine($"Idle feather span: {minSpan:F3} to {maxSpan:F3} world units");
        foreach(var (action,length) in new[]{("idle",6),("happy",3),("turn",4),("orbit",5),("listen",4),("sigh",4),("drift",4),("jump",2),("gather",4),("glide",4),("sleep",5),("drag",6)})
        {
            var q=new SpiritPose();Vector3 previous=default;
            for(int f=-30;f<length*60+90;f++)
            {
                double t=f/60d;
                bool running=t>=0&&t<length;
                bool drag=action=="drag"&&running;
                double vx=drag?770*Math.Sin(3*t):0;
                double vy=drag?530*Math.Sin(4*t):0;
                q.Animate(t+.5,1/60.0,running&&action=="sleep",running?action:"idle",Math.Clamp(t/length,0,1),
                          0,vx,drag,true,null,vy);
                if(action=="happy")q.ValidateSymmetry();
                if(q.BoundsLow.X<-.725f||q.BoundsHigh.X>.725f||q.BoundsLow.Z<-.695f||q.BoundsHigh.Z>.905f)
                    throw new InvalidDataException($"Clipping {action}, {t:F3}, {q.BoundsLow}, {q.BoundsHigh}");
                if(!float.IsFinite(q.RightTipX+q.LeftTipX+q.Forehead.Z))throw new InvalidDataException("Nonfinite pose");
                var now=new Vector3(q.RightTipX,q.LeftTipX,q.TipZ);
                if(f>-30)maxDelta=MathF.Max(maxDelta,Vector3.Distance(previous,now));
                previous=now;
            }
        }
        report.AppendLine($"PASS: transitions, bounds, ear symmetry. Max combined tip step {maxDelta:F4}");
        if(maxDelta>.095f)throw new InvalidDataException("Motion discontinuity");
        var quiet=new SpiritPose();var full=new SpiritPose();
        float quietMin=3,quietMax=0,step=0;float previousTip=0;
        for(int k=0;k<360;k++)
        {
            quiet.Animate(k/60.0,1d/60,false,"idle",0,0,0,false,true,0,0,true);
            quietMin=Math.Min(quietMin,quiet.RightTipX-quiet.LeftTipX);
            quietMax=Math.Max(quietMax,quiet.RightTipX-quiet.LeftTipX);
            full.Animate(k/60.0,1d/60,false,"idle",0,0,0,false,true,0,0,k>=69&&k<180);
            if(k>0)step=Math.Max(step,Math.Abs(full.RightTipX-previousTip));
            previousTip=full.RightTipX;
        }
        if(quietMax-quietMin>(maxSpan-minSpan)*.68f||step>.035f)
            throw new InvalidDataException("Gentle idle transition");
        report.AppendLine($"Gentle span {quietMin:F3} to {quietMax:F3}, largest tip step {step:F4}");
        CheckRibbons(report);
        CheckStillness(report);
    }

    static void CheckStillness(StringBuilder report)
    {
        for(int seed=0;seed<120;seed++)
        {
            var rng=new Random(seed);var deck=new IdleDirector();int quiet=0;
            for(int i=0;i<90;i++)
            {
                string prior=deck.Last;
                string step=deck.Draw(rng,i>=72);
                if(prior==step)throw new InvalidDataException("Repeated automatic action");
                if(step=="turn"||step=="orbit")
                {
                    if(quiet<2||i>=72)throw new InvalidDataException("Back-to-back turns");
                    quiet=0;
                }
                else quiet++;
            }
        }
        foreach(int fps in new[]{30,60})
        {
            var spirit=new SpiritPose();
            double lo=10,hi=-10;
            for(int i=0;i<fps*12;i++)
            {
                spirit.Animate(i/(double)fps,1d/fps,false,"idle",0,0,0,false,true);
                lo=Math.Min(lo,spirit.Forehead.X);hi=Math.Max(hi,spirit.Forehead.X);
            }
            double span=(hi-lo)*204/SpiritPose.CameraWidth;
            if(span>.35)throw new InvalidDataException("Idle drift "+span);
            report.AppendLine($"PASS: {fps} Hz, 12 s horizontal forehead travel {span:F3} DIP peak to peak, size 220.");
            double shift=0;
            for(int i=0;i<fps*8;i++)
            {
                double t=i/(double)fps;
                spirit.Animate(12+t,1d/fps,false,"idle",0,1.85*Math.Sin(t*3),0,false,true,null,0,false,Math.Cos(t));
                var centre=spirit.Torso;
                double spill=Math.Max(0,Math.Max(spirit.BoundsHigh.X,-spirit.BoundsLow.X)-.515);
                shift=Math.Max(shift,(Math.Abs(centre.X)+spill)*204/SpiritPose.CameraWidth);
            }
            report.AppendLine($"Cursor tracking: maximum lateral torso shift at a docked edge {shift:F2} DIP.");
            if(shift>1.5)throw new InvalidDataException("Cursor moved body instead of gaze");
        }
    }

    static void CheckRibbons(StringBuilder report)
    {
        foreach(int fps in new[]{30,60})
        {
            var pet=new SpiritPose();
            double vx=0,vy=0,dt=1d/fps;
            float maxTurn=0,maxIdle=0,maxRelease=0;
            Vector3 lo=new(99),hi=new(-99);
            for(int i=0;i<fps*18;i++)
            {
                double t=i*dt;
                bool held=t>=6&&t<14;
                // Run the same speed filter as the window. Include hard reversals,
                // a diagonal pass and a release at speed, at both supported rates.
                double sx=t<8?1050*Math.Sign(Math.Sin(5*t)):t<13?2900*Math.Sin(t*6.5):1160;
                double sy=t<8?-460:t<13?2700*Math.Cos(5*t):660;
                vx+=((held?sx:0)-vx)*(1-Math.Exp(-dt*9));
                vy+=((held?sy:0)-vy)*(1-Math.Exp(-dt*9));
                pet.Animate(t,dt,false,"idle",0,0,vx,held,true,null,vy);
                float turn=pet.MaxRibbonTurn();
                maxTurn=Math.Max(turn,maxTurn);
                if(t>=14)maxRelease=Math.Max(turn,maxRelease);
                if(t<6)
                {
                    maxIdle=Math.Max(turn,maxIdle);
                    var p=pet.RibbonExtremities;
                    lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);
                }
            }
            var ranges=hi-lo;
            report.AppendLine($"Ribbons at {fps} Hz: idle X spans {ranges.X:F3}/{ranges.Y:F3}, max tangent change {maxTurn:F2} degrees, after release {maxRelease:F2}");
            if(!float.IsFinite(maxTurn)||maxIdle>4||maxTurn>12||ranges.X>.052f||ranges.Y>.052f||ranges.Z>.055f)
                throw new InvalidDataException("Ribbon discontinuity or excessive idle travel");
        }
    }
    static partial void Export(SpiritPose pose,LunarRenderer gpu,string[] args);
}

internal sealed partial class SpiritPose
{
    internal Vector3 Torso=>Vector3.Transform(pivot[34],skin[4]*root);
    internal Vector3 RibbonExtremities=>new(stripCenters[stripCenters.Length/2-1].X,stripCenters[^1].X,stripCenters[^1].Z);
    internal float MaxRibbonTurn()
    {
        float max=0;
        for(int i=1;i<strips.Length-1;i++)
        {
            if(strips[i].Distance<.34f||strips[i].Side!=strips[i+1].Side)continue;
            Vector3 u=stripCenters[i]-stripCenters[i-1],v=stripCenters[i+1]-stripCenters[i];
            if(u.Z>=0||v.Z>=0)throw new InvalidDataException("Ribbon doubled back");
            float dot=Vector3.Dot(Vector3.Normalize(u),Vector3.Normalize(v));
            float flat=Vector2.Dot(Vector2.Normalize(new(u.X,u.Z)),Vector2.Normalize(new(v.X,v.Z)));
            max=Math.Max(max,MathF.Acos(Math.Clamp(Math.Min(dot,flat),-1,1))/Deg);
        }
        return max;
    }
}
