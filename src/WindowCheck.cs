using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NuonotaPet;

public sealed partial class PetWindow
{
    List<(double Time,double Cost)>? timing;
    bool diagnoseWpf;
    public static void TimingCheck(string[] args)
    {
        string report=Path.Combine(Program.Data,"timing-test.txt");
        File.WriteAllText(report,"RUNNING");
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            var window=new PetWindow(true){Opacity=0,Left=32,Top=32,passThrough=true,timing=new(1500),diagnoseWpf=args.Contains("wpf")};
            if(args.Contains("30"))window.prefs.FrameRate=30;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(18) };
            timer.Tick+=(_,_)=>{timer.Stop();window.Close();};
            window.Loaded+=(_,_)=>timer.Start();app.Run(window);
            var data=window.timing.Where(p=>p.Time>2).ToArray();
            if(data.Length<30||!window.Enhanced)throw new InvalidDataException("No frames");
            var intervals=Enumerable.Range(1,data.Length-1).Select(i=>(data[i].Time-data[i-1].Time)*1000).Order().ToArray();
            var costs=data.Select(p=>p.Cost).Order().ToArray();
            double limit=1500d/window.prefs.FrameRate;
            string Stats(double[] samples)=>$"p50={samples[samples.Length/2]:F2}, p95={samples[(int)(samples.Length*.95)]:F2}, p99={samples[(int)(samples.Length*.99)]:F2}, max={samples[^1]:F2} ms";
            var p=Process.GetCurrentProcess();
            File.WriteAllText(report,$"Window updates={(data.Length-1)/(data[^1].Time-data[0].Time):F2} Hz on {window.spirit?.Adapter}, {(window.frameClock!=null?"timer":"WPF")}\n"+
                $"Gap {Stats(intervals)}  over {limit:F0}ms: {intervals.Count(v=>v>limit)}/{intervals.Length}\n"+
                $"Tick {Stats(costs)}\nManaged {GC.GetTotalMemory(false)/1048576} MiB; private {p.PrivateMemorySize64/1048576} MiB\n");
        }
        catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex);Environment.ExitCode=1;}
    }
    [DllImport("user32.dll", EntryPoint="SendMessageW")]
    static extern IntPtr SendMessage(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);

    // A real, transparent HWND in the test process. No synthetic input and no changes
    // to the user's preferences. The tray is hidden for the entire diagnostic session.
    public static void WindowCheck()
    {
        string path=Path.Combine(Program.Data,"window-test.txt");
        var result=new StringBuilder();
        File.WriteAllText(path,"RUNNING");
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            var window=new PetWindow(true){Opacity=0,Left=24,Top=24};
            window.Loaded+=(_,_)=>window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                try {window.Exercise(result);result.AppendLine("PASS");}
                catch(Exception e){result.AppendLine("FAIL: "+e);Environment.ExitCode=1;}
                finally {window.Close();}
            }));
            app.Run(window);
            File.WriteAllText(path,result.ToString());
        }
        catch(Exception e){File.WriteAllText(path,"FAIL: "+e);Environment.ExitCode=1;}
    }
    void Exercise(StringBuilder log)
    {
        void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
        var handle=new WindowInteropHelper(this).Handle;
        long Hit(double x,double y)
        {
            var p=PointToScreen(new Point(body.Margin.Left+body.ActualWidth*x,body.Margin.Top+body.ActualHeight*y));
            int xy=unchecked((ushort)Math.Round(p.X)|((int)(ushort)Math.Round(p.Y)<<16));
            return SendMessage(handle,0x0084,IntPtr.Zero,new IntPtr(xy)).ToInt64();
        }
        void Step()
        {
            UpdateLayout();dirty=true;Tick();UpdateLayout();dirty=true;Tick();
        }
        byte[] Capture()
        {
            var b=new RenderTargetBitmap(440,578,192,192,PixelFormats.Pbgra32);
            b.Render((Visual)Content);
            var pixels=new byte[440*578*4];b.CopyPixels(pixels,440*4,0);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(b));
            using(var file=File.Create(Path.Combine(Program.Data,phase<1?"window-a.png":"window-b.png")))encoder.Save(file);
            log.AppendLine($"WPF foreground alpha {pixels[(235*440+220)*4+3]}");
            Check(pixels[(235*440+220)*4+3]>250,"WPF face was not drawn");
            Check(pixels[3]==0,"WPF corner was not transparent");
            return pixels;
        }
        void Click(string text,string? nested=null)
        {
            BuildMenu();
            var m=menu.Items.OfType<MenuItem>().Single(i=>(string)i.Header==text);
            if(nested!=null)m=m.Items.OfType<MenuItem>().Single(i=>(string)i.Header==nested);
            m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,m));Step();
        }
        foreach(int s in new[]{140,220,380,640,220})
        {
            SetSize(s);Step();
            Check(Enhanced,"Direct3D fallback at "+s);
            long face=Hit(.5,.36),corner=Hit(.03,.04);
            log.AppendLine($"DIP {s}, content {body.ActualWidth:F1}×{body.ActualHeight:F1}, rendered {spirit!.RenderWidth}×{spirit.RenderHeight}, hit {face}, corner {corner}");
            Check(face==1&&corner==-1,"Hit testing");
            Check(Math.Abs(spirit.ActualWidth-body.ActualWidth)<1.1,"Image stretched outside canvas");
        }
        prefs.Paused=true;phase=.29;Step();var initial=Capture();
        phase=1.36;Step();var spread=Capture();prefs.Paused=false;
        int changes=0;
        for(int i=3;i<spread.Length;i+=4)if(Math.Abs((int)initial[i]-spread[i])>96)changes++;
        Check(changes>5000,"A second pose did not reach the WPF window");
        log.AppendLine($"Rendered WPF alpha differences across a half stroke: {changes} pixels");
        CheckPlacement(log,Step,Hit,()=>Click("贴近屏幕底边"));
        CheckAutomatic(log,()=>Click("偶尔做小动作"));
        Click("鼠标穿透（托盘可恢复）");Check(Hit(.5,.36)==-1,"Pass-through");TogglePass();
        Click("暂停动画");double paused=phase;
        Click("柔光强度","微光");Check(prefs.Glow==1&&phase==paused,"Glow/pause");
        Click("柔光强度","浅色背景描边");Check(prefs.LightBackground&&phase==paused,"White background");
        Click("月轮流光");Check(!prefs.Moonlight&&phase==paused,"Effects changed time");
        Click("轻缓待机");Check(prefs.GentleIdle,"Gentle idle");
        Click("切换外观","经典三维 · 0.6");Check(!Enhanced&&legacy?.IsVisible==true&&Hit(.5,.36)==1,"Classic");
        Click("切换外观","原版 · 动画图集");Check(sprite.IsVisible&&sprite.Source!=null,"Sprite");
        Click("切换外观","月灵 · 柔光三维");Check(Enhanced&&Hit(.5,.36)==1&&paused==phase,"Paused switch");
        Click("暂停动画");Click("待机小动作","歪头倾听");Check(action=="listen","Listen");
        Click("轻盈回旋");Check(action=="orbit"&&actionDuration==IdleDirector.Duration("orbit"),"Orbit");
        Click("垂耳休息 / 醒来");Check(sleeping,"Rest");
        Click("垂耳休息 / 醒来");Check(!sleeping,"Wake");
        Click("省电模式 · 30 FPS");Check(prefs.FrameRate==30,"30 FPS");
        BuildTrayMenu();Check(tray.ContextMenuStrip!.Items.Count>=7,"Tray menu");
        log.AppendLine("PASS: live window, hit test, pause, opacity, motion options, tray, three skins, 30 FPS setting.");
    }

    void CheckAutomatic(StringBuilder log,Action toggle)
    {
        void Check(bool ok,string msg){if(!ok)throw new InvalidDataException("Idle: "+msg);}
        double savePhase=phase;
        var played=new HashSet<string>();
        toggle();
        Check(prefs.IdleActions&&nextBehavior>phase&&nextBehavior<phase+2,"re-enable delay");
        phase=nextBehavior+.05;
        prefs.Paused=true;AdvanceActions();prefs.Paused=false;
        sleeping=true;AdvanceActions();sleeping=false;
        dragging=true;AdvanceActions();dragging=false;
        Check(repertoire.Count==0,"input guard");
        for(int n=0;n<9;n++)
        {
            phase=nextBehavior+.01;AdvanceActions();
            Check(spontaneous&&action==repertoire.Last&&played.Add(action),"no new gesture");
            phase=stateEnd+.01;AdvanceActions();
            Check(action=="idle"&&nextBehavior-phase is >6 and <15,"missing recovery");
        }
        phase=nextBehavior+.01;AdvanceActions();toggle();
        phase+=70;AdvanceActions();
        Check(action=="idle"&&!prefs.IdleActions&&repertoire.Count==10,"opt-out");
        log.AppendLine($"PASS: automatic window sequence {string.Join(", ",played)}. Pause, drag, rest, disable and re-enable.");
        foreach(var item in new[]{("拢羽抱身","gather"),("俯身掠起","glide")})
        {
            BuildMenu();
            var submenu=menu.Items.OfType<MenuItem>().Single(m=>(string)m.Header=="待机小动作");
            var command=submenu.Items.OfType<MenuItem>().Single(m=>(string)m.Header==item.Item1);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,command));
            Check(action==item.Item2&&!spontaneous,"manual gesture unavailable");
            SetAction("idle",0);
        }
        phase=savePhase;nextBehavior=phase+4.5;
    }

    void CheckPlacement(StringBuilder log,Action step,Func<double,double,long> hit,Action dock)
    {
        void Check(bool valid,string what){if(!valid)throw new InvalidDataException("Placement: "+what);}
        var area=WorkArea();
        prefs.Paused=true;
        Left=area.Left+(area.Width-Width)*.5;Top=area.Top+40;
        var fromX=Left;
        dock();
        Check(Math.Abs(Left-fromX)<1,"dock changed horizontal position");
        Check(Math.Abs(Top-Limits(area).Bottom)<1,"dock missed work area");
        // Snapshot the composed WPF content including placement offsets, without
        // taking screen captures, moving the mouse or activating the window.
        double Gap(int index)
        {
            int w=(int)Math.Ceiling(Width*2),h=(int)Math.Ceiling(Height*2);
            var target=new RenderTargetBitmap(w,h,192,192,PixelFormats.Pbgra32);
            target.Render((Visual)Content);
            var pixels=new byte[w*h*4];target.CopyPixels(pixels,w*4,0);
            int last=pixels.Length-1;while(last>=0&&pixels[last]==0)last-=4;
            int halo=last;
            while(last>=0&&pixels[last]<16)last-=4;
            Check(last>=0,"empty pose");
            if(index==0&&Width==220)
            {
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
                using var file=File.Create(Path.Combine(Program.Data,"at-bottom.png"));encoder.Save(file);
            }
            var device=PresentationSource.FromVisual(this)!.CompositionTarget!.TransformFromDevice;
            double realTop=device.Transform(PointToScreen(new Point(0,0))).Y;
            double bleed=realTop+(halo/(4*w)+1)*.5-area.Bottom;
            Check(bleed<.51,"halo overlaps taskbar by "+bleed+" DIP");
            return area.Bottom-realTop-(last/(4*w)+1)*.5;
        }
        foreach(int size in new[]{220,140,380,640,220})
        {
            SetSize(size);step();
            var r=Limits(area);
            Check(Math.Abs(Top-r.Bottom)<1,"lost bottom on resize");
            if(r.Height<2)continue;
            double min=10000,max=-10000;
            int count=size==220?16:4;
            for(int i=0;i<count;i++)
            {
                phase=i*2.13333333/count;step();
                double gap=Gap(i);
                min=Math.Min(min,gap);max=Math.Max(max,gap);
                Check(Math.Abs(Top-r.Bottom)<1,"idle moved window");
            }
            log.AppendLine($"Dock {size} DIP: removed {r.Bottom+Height-area.Bottom:F1} DIP of margin, visible bottom gap {min:F1}..{max:F1} DIP");
            Check(min>=-1.0&&max<Math.Max(9,size*.05),"unexpected bottom clearance");
            Check(hit(.5,.36)==1&&hit(.5,.98)==-1,"docked hit mask");
        }
        ResetPosition();step();
        var limits=Limits(area);
        Check(Math.Abs(Left-limits.Left)<1&&Math.Abs(Top-limits.Bottom)<1,"lower-left reset");
        // Exercise the actual drag and release path with a window-local delta.
        start=new Point(Left,Top);dragging=true;moved=false;
        MoveDrag(30,36);
        CompleteDrag();step();
        Check(moved&&!dragging&&Math.Abs(Top-limits.Bottom)<1,"drag release");
        Check(Math.Abs(previousTop-Top)<1,"false release velocity");
        prefs.Glow=3;step();Gap(1);prefs.Glow=2;
        log.AppendLine("PASS: no glow over the taskbar, including maximum brightness.");
        if(area.Width>Width+4&&area.Height>Height+4)
        {
            start=new Point(Left,Top);dragging=true;moved=false;
            MoveDrag(area.Left+(area.Width-Width)*.5-Left,area.Top+(area.Height-Height)*.5-Top);
            CompleteDrag();step();
            Check(((UIElement)Content).Clip==null,"mask remained after undocking");
            dock();step();
            Check(((UIElement)Content).Clip is RectangleGeometry,"mask missing after redocking");
        }
        SelectSkin("legacy");step();
        Check(((UIElement)Content).Clip==null,"clip left on classic skin");
        Check(Top+Height<=area.Bottom+1,"legacy overflow");
        SelectSkin("hd");step();
        Check(Math.Abs(Top-limits.Bottom)<1,"lost bottom on skin switch");
        // Test all gestures where a transient pose is wider than the resting one.
        double maxShift=0;
        foreach(double side in new[]{limits.Left,limits.Right})
        {
            ConstrainPosition(side,limits.Bottom,limits);ResetPlacementMotion();
            var pose=spirit!.Pose;
            for(int k=0;k<300;k++)
            {
                pose.Animate(k/60d,1d/60,false,"orbit",k/300d,0,0,false,true);
                ProtectPose(pose,1d/60);
                double scale=body.ActualWidth/pose.WorldWidth;
                double cx=Left+body.Margin.Left+body.ActualWidth*.5+floating.X;
                double cy=Top+body.Margin.Top+body.ActualHeight*.5+floating.Y;
                Check(cx+scale*pose.BoundsLow.X>=Math.Max(area.Left,Left)-.5&&
                      cx+scale*pose.BoundsHigh.X<=Math.Min(area.Right,Left+Width)+.5,"clipped orbit");
                Check(cy+scale*(pose.CentreZ-pose.BoundsLow.Z)<=area.Bottom+.5,"clipped ribbon");
                maxShift=Math.Max(maxShift,Math.Abs(floating.X));
            }
        }
        log.AppendLine($"PASS: bottom menu, resize, release, switching and both side turns. Largest inward adjustment {maxShift:F1} DIP");
        ConstrainPosition(fromX,area.Top+40,limits);ResetPlacementMotion();prefs.Paused=false;step();
    }
}
