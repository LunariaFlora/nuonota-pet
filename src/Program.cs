using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace NuonotaPet;

public sealed class Preferences
{
    public string Skin { get; set; } = "original";
    public double Size { get; set; } = 230;
    public double X { get; set; } = double.MinValue;
    public double Y { get; set; } = double.MinValue;
    public bool Wander { get; set; } = false;
    public bool Follow { get; set; } = true;
    public bool Topmost { get; set; } = true;
    public bool Paused { get; set; } = false;
    public int FrameRate { get; set; } = 60;
    public int AppearanceRevision { get; set; } = 0;
    public bool Moonlight { get; set; } = true;
    public bool IdleActions { get; set; } = true;
    public bool GentleIdle { get; set; }
    public int Glow { get; set; } = 2;
    public bool LightBackground { get; set; }
}

public static class Program
{
    public static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    public static readonly string Data = Path.Combine(Root, "data");
    [STAThread]
    public static void Main(string[] args)
    {
        Directory.CreateDirectory(Data);
        if(args.Contains("--window-check")){PetWindow.WindowCheck();return;}
        if(args.Contains("--timing-check")){PetWindow.TimingCheck(args);return;}
        if (args.Length>0 && args[0]=="--studio")
        {
            string report=Path.Combine(Data,"studio-test.txt");
            File.WriteAllText(report,"RUNNING");
            try { File.WriteAllText(report,Studio.Run(args)); }
            catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex);Environment.ExitCode=1;}
            return;
        }
        if (args.Contains("--self-test")) { PetWindow.SelfTest(); return; }
        if(args.Contains("--motion-test"))
        {
            var report=Path.Combine(Data,"motion-test.txt");File.WriteAllText(report,"RUNNING");
            try{PetWindow.MotionTest();}catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex);Environment.ExitCode=1;}return;
        }
        if (args.Contains("--render-test")) { PetWindow.RenderTest(); return; }
        if (args.Contains("--rig-test"))
        {
            var report=Path.Combine(Data,"rig-test.txt");File.WriteAllText(report,"RUNNING");
            try{PetWindow.RigTest();}catch(Exception ex){File.WriteAllText(report,"FAIL: "+ex);Environment.ExitCode=1;}
            return;
        }
        using var mutex = new Mutex(true, "Local\\NuonotaPet.Standalone", out bool first);
        if (!first) return;
        try
        {
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (_, e) =>
            {
                File.AppendAllText(Path.Combine(Data,"error.log"), DateTime.Now+" "+e.Exception+Environment.NewLine);
            };
            var pet=new PetWindow();
            if(args.Contains("--bottom-left"))pet.Loaded+=(_,_)=>pet.PlaceAtBottom(true);
            app.Run(pet);
        }
        catch (Exception e)
        {
            File.AppendAllText(Path.Combine(Data,"error.log"), DateTime.Now+" "+e+Environment.NewLine);
            System.Windows.MessageBox.Show("桌宠未能启动。请保留 data/error.log 以便排查。\n"+e.Message,"努昂诺塔");
        }
    }
}

public sealed partial class PetWindow : Window
{
    private readonly Preferences prefs;
    private readonly System.Windows.Controls.Image sprite = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Grid body = new();
    private MoonRig? legacy;
    private readonly bool hasModel;
    private MoonRig Legacy
    {
        get
        {
            if(legacy==null)
            {
                legacy=new MoonRig{Width=body.ActualWidth,Height=body.ActualHeight};
                body.Children.Add(legacy);
            }
            return legacy;
        }
    }
    private SpiritView? spirit;
    private bool failedModern,ready,dirty=true,diagnostic;
    private bool Enhanced=>prefs.Skin=="hd"&&spirit!=null;
    private double previousTop,velocityY,actionDuration;
    private readonly IdleDirector repertoire=new();
    private bool spontaneous;
    private readonly TranslateTransform floating = new();
    private readonly RotateTransform lean = new();
    private readonly ScaleTransform breathe = new(1,1);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Random random = new();
    private readonly Forms.NotifyIcon tray;
    private readonly ContextMenu menu = new();
    private BitmapSource[][]? original;
    private bool dragging, moved, sleeping, passThrough;
    private Point down, start;
    private double lastTick, phase, frameTime, nextBehavior=4.5, stateEnd, drift;
    private int row, frame;
    private string action = "idle";
    private readonly TextBlock bubble = new() { Text="", Foreground=Brushes.White, FontSize=13, TextAlignment=TextAlignment.Center, Margin=new Thickness(10,4,10,4) };
    private readonly Border bubbleBox;
    private double bubbleEnd;
    private double velocityX,previousLeft,renderStart;
    private double nextRender;
    private FrameClock? frameClock;
    private int UpdateRate=>prefs.Paused?8:prefs.FrameRate;
    private int renderCount;
    private static readonly int[] Counts = {6,8,8,4,5,8,6,6,6,8,8};
    private static readonly int[][] Durations = {
        new[]{280,110,110,140,140,320},new[]{120,120,120,120,120,120,120,220},new[]{120,120,120,120,120,120,120,220},
        new[]{140,140,140,280},new[]{140,140,140,140,280},new[]{140,140,140,140,140,140,140,240},
        new[]{150,150,150,150,150,260},new[]{120,120,120,120,120,220},new[]{150,150,150,150,150,280},
        new[]{120,120,120,120,120,120,120,120},new[]{120,120,120,120,120,120,120,120}
    };
    private static BitmapSource Load(string path)
    {
        var b = new BitmapImage(); b.BeginInit(); b.CacheOption=BitmapCacheOption.OnLoad;
        b.UriSource=new Uri(path); b.EndInit(); b.Freeze(); return b;
    }
    private static BitmapSource Crop(BitmapSource image,int x,int y,int w,int h)
    { var b=new CroppedBitmap(image,new Int32Rect(x,y,w,h));b.Freeze();return b; }
    private static BitmapSource[][] LoadOriginal()
    {
        var sheet=Load(Path.Combine(Program.Root,"assets","original-spritesheet.png"));
        if(sheet.PixelWidth!=1536 || sheet.PixelHeight!=2288) throw new InvalidDataException("原版图集尺寸不正确");
        return Enumerable.Range(0,11).Select(r=>Enumerable.Range(0,Counts[r]).Select(c=>Crop(sheet,c*192,r*208,192,208)).ToArray()).ToArray();
    }
    public PetWindow(bool check=false)
    {
        diagnostic=check;
        try { prefs=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(Program.Data,"settings.json")))??new(); }
        catch { prefs=new(); }
        prefs.Size=double.IsFinite(prefs.Size)?Math.Clamp(prefs.Size,140,640):360;
        prefs.FrameRate=prefs.FrameRate==30?30:60;
        prefs.Glow=Math.Clamp(prefs.Glow,0,3);
        if(prefs.Skin is not ("hd" or "legacy" or "original"))prefs.Skin="hd";
        // Only the selected skin needs to be resident. In particular the old image
        // sheet and the classic WPF mesh have no role in the Direct3D path.
        hasModel=File.Exists(Path.Combine(Program.Root,"assets","model","rig.json")) &&
                 File.Exists(Path.Combine(Program.Root,"assets","model","Luonnotar","NPC_Others_MoonFairy01_Tex_Diffuse.png"));
        if(hasModel&&prefs.AppearanceRevision<2)
        {
            prefs.Skin="hd";prefs.Size=380;prefs.X=double.MinValue;prefs.Y=double.MinValue;prefs.AppearanceRevision=2;
        }
        if(!hasModel)prefs.Skin="original";
        if(check)prefs=new Preferences{Skin="hd",Size=220,AppearanceRevision=2,Topmost=false,Follow=false,IdleActions=false};
        Title="努昂诺塔 · 独立桌宠"; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true; Background=Brushes.Transparent; ShowInTaskbar=false; ShowActivated=false;
        Topmost=prefs.Topmost; Width=prefs.Size; Height=prefs.Size*1.15+36;
        var layout=new Grid { Background=Brushes.Transparent };
        body.Background=Brushes.Transparent;
        body.Margin=new Thickness(8,30,8,10); body.RenderTransformOrigin=new Point(.5,.65);
        var group=new TransformGroup();group.Children.Add(breathe);group.Children.Add(lean);group.Children.Add(floating);
        body.RenderTransform=group;body.Children.Add(sprite);layout.Children.Add(body);
        body.SizeChanged+=(_,_)=>{
            if(legacy!=null){legacy.Width=body.ActualWidth;legacy.Height=body.ActualHeight;}
            dirty=true;
        };
        DpiChanged+=(_,_)=>{dirty=true;RefreshDisplay();};
        if(prefs.Skin=="hd")EnsureSpirit();
        // The image itself receives pointer input only on nontransparent character pixels (native hit test below).
        bubbleBox=new Border{Background=new SolidColorBrush(Color.FromArgb(220,38,39,61)),CornerRadius=new CornerRadius(12),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Child=bubble,Visibility=Visibility.Collapsed,IsHitTestVisible=false};
        layout.Children.Add(bubbleBox);Content=layout;ContextMenu=menu;
        RenderOptions.SetBitmapScalingMode(sprite,BitmapScalingMode.HighQuality);
        tray=new Forms.NotifyIcon { Icon=System.Drawing.SystemIcons.Application,Text="努昂诺塔 · 右键打开菜单",Visible=!check };
        tray.MouseClick+=(_,e)=>Dispatcher.Invoke(()=>
        {if(e.Button==Forms.MouseButtons.Right){BuildTrayMenu();tray.ContextMenuStrip?.Show(Forms.Cursor.Position);} else {Show();ResetPosition();}});
        MouseLeftButtonDown+=OnDown;MouseMove+=OnMove;MouseLeftButtonUp+=OnUp;
        LostMouseCapture+=(_,_)=>{if(dragging&&!IsMouseCaptured)CompleteDrag();};
        MouseWheel+=(_,e)=>SetSize(prefs.Size+(e.Delta>0?20:-20));
        ContextMenuOpening+=(_,_)=>BuildMenu();
        SourceInitialized+=(_,_)=>
        {
            var source=(HwndSource)PresentationSource.FromVisual(this);source.AddHook(Hook);
            var hwnd=source.Handle;long style=GetWindowLongPtr(hwnd,-20).ToInt64();
            SetWindowLongPtr(hwnd,-20,new IntPtr(style|0x08000000|0x00000080));
        };
        Loaded+=(_,_)=>{
            if(!diagnostic)
            {
                if(prefs.X==double.MinValue||!double.IsFinite(prefs.X)||!double.IsFinite(prefs.Y))ResetPosition();
                else {Left=prefs.X;Top=prefs.Y;ClampPosition();}
            }
            previousLeft=Left;previousTop=Top;clock.Restart();ready=true;
            BuildMenu();Tick();
            if(!diagnoseWpf)frameClock=FrameClock.Start(Dispatcher,DrawFrame,UpdateRate);
            if(frameClock==null)CompositionTarget.Rendering+=Render;
        };
        Closing+=(_,_)=>{ready=false;CompositionTarget.Rendering-=Render;frameClock?.Dispose();};
        Closed+=(_,_)=>{Save();tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Dispose();spirit?.Dispose();};
    }
    private void EnsureSpirit()
    {
        if(spirit!=null||failedModern)return;
        try { spirit=new SpiritView();body.Children.Add(spirit);dirty=true; }
        catch(Exception ex){Fallback(ex);}
    }
    private void Fallback(Exception error)
    {
        if(spirit!=null){body.Children.Remove(spirit);spirit.Dispose();spirit=null;}
        failedModern=true;dirty=true;
        try{File.AppendAllText(Path.Combine(Program.Data,"renderer.log"),DateTime.Now+" "+error+Environment.NewLine);}catch(IOException){}
        if(ready){ClampPosition();ResetPlacementMotion();Say("已切换至兼容三维",3);}
    }
    private void SelectSkin(string skin)
    {
        var before=Limits(WorkArea());
        if(skin!="legacy"&&legacy!=null){body.Children.Remove(legacy);legacy=null;}
        if(skin!="original"){sprite.Source=null;original=null;}
        prefs.Skin=skin;
        if(skin=="hd"){failedModern=false;EnsureSpirit();}
        else if(spirit!=null){body.Children.Remove(spirit);spirit.Dispose();spirit=null;}
        SetAction("idle",0);Refit(before);Save();
    }
    private void OnDown(object sender,MouseButtonEventArgs e)
    {
        if(e.ClickCount==2){Interact();return;}
        sleeping=false;SetAction("idle",0);dragging=true;moved=false;down=PointToScreen(e.GetPosition(this));start=new Point(Left,Top);CaptureMouse();
    }
    private void OnMove(object sender,System.Windows.Input.MouseEventArgs e)
    {
        if(!dragging)return;
        var p=PointToScreen(e.GetPosition(this));var dpi=VisualTreeHelper.GetDpi(this);
        double dx=(p.X-down.X)/dpi.DpiScaleX,dy=(p.Y-down.Y)/dpi.DpiScaleY;
        MoveDrag(dx,dy);
    }
    private void OnUp(object sender,MouseButtonEventArgs e)
    {
        if(!dragging)return;CompleteDrag();
        if(!moved)Interact();
    }
    private void Interact(){sleeping=false;SetAction("happy",3);}
    private void SetAction(string name,double seconds=3,bool automatic=false)
    {
        spontaneous=automatic;
        action=name;row=name=="happy"?3:name=="jump"?4:name=="walk"?(drift>=0?1:2):0;
        frame=0;frameTime=0;actionDuration=seconds;stateEnd=phase+seconds;
        if(name!="idle")nextBehavior=stateEnd+BreakDuration();
        dirty=true;
    }
    private void Render(object? sender,EventArgs e)
    {
        var now=clock.Elapsed.TotalSeconds;
        double interval=1.0/UpdateRate;
        // Keep the phase of the frame clock across an occasional late WPF callback.
        // Never queue multiple updates after a stall, a display change or resume.
        if(now+.0018<nextRender)return;
        nextRender=Math.Max(nextRender+interval,now+.23*interval);
        DrawFrame();
    }
    private void DrawFrame()
    {
        if(!ready||!IsLoaded||PresentationSource.FromVisual(this)?.CompositionTarget==null)return;
        var now=clock.Elapsed.TotalSeconds;
        Tick();
        if(timing!=null)timing.Add((now,(clock.Elapsed.TotalSeconds-now)*1000));
        if(now<2||diagnostic||prefs.Paused){renderStart=0;renderCount=0;return;}
        if(renderStart==0)renderStart=now;
        renderCount++;
        if(now-renderStart>=12)
        {
            try{File.WriteAllText(Path.Combine(Program.Data,"performance.json"),JsonSerializer.Serialize(new{
                version="0.8.0",targetFps=prefs.FrameRate,observedUpdateFps=Math.Round((renderCount-1)/(now-renderStart),1),
                automaticGestures=repertoire.Count,lastGesture=repertoire.Last,
                seconds=Math.Round(now-renderStart,2),skin=prefs.Skin,renderer=Enhanced?"Direct3D 11":prefs.Skin=="original"?"Atlas":"WPF 3D",
                adapter=spirit?.Adapter,clock=frameClock!=null?"frame timer":"WPF",width=spirit?.RenderWidth,height=spirit?.RenderHeight,
                meshVertices=spirit?.Pose.MeshVertexCount??legacy?.VertexCount??0,bones=spirit?.Pose.BoneCount??legacy?.BoneCount??0,
                note="Window animation updates, not a GPU present-time trace"}));}catch(IOException){}
            renderStart=0;renderCount=0;
        }
    }
    private double BreakDuration()=>Enhanced?(prefs.GentleIdle?13:7)+random.NextDouble()*7:random.Next(15,30);
    private void ToggleGestures()
    {
        prefs.IdleActions=!prefs.IdleActions;
        if(!prefs.IdleActions&&spontaneous)SetAction("idle",0);
        nextBehavior=phase+(prefs.IdleActions?1.6:BreakDuration());
        dirty=true;Save();
    }
    private void AdvanceActions()
    {
        if(prefs.Paused)return;
        if(action!="idle"&&phase>=stateEnd)SetAction("idle",0);
        // An unmoving pointer over the pet is a common resting position.
        // Suppress movement during actual input, menus, rest and pause.
        if(dragging||sleeping||menu.IsOpen||tray.ContextMenuStrip?.Visible==true||
           phase<nextBehavior||action!="idle"||(!prefs.IdleActions&&!prefs.Wander))return;
        NextIdle();
    }
    private void NextIdle()
    {
        if(prefs.Wander&&!IsMouseOver&&random.Next(3)==0)
        {
            drift=random.Next(2)==0?-1:1;
            SetAction("walk",random.Next(3,7));return;
        }
        if(!prefs.IdleActions){nextBehavior=phase+random.Next(18,36);return;}
        if(Enhanced)
        {
            string choice=repertoire.Draw(random,prefs.GentleIdle);
            SetAction(choice,IdleDirector.Duration(choice)*(.94+.12*random.NextDouble()),true);
        }
        else
        {
            int choice=random.Next(3);SetAction(choice==0?"happy":choice==1?"turn":"jump",choice==0?3:choice==1?4:2);
        }
    }
    private void Tick()
    {
        double now=clock.Elapsed.TotalSeconds,dt=Math.Clamp(now-lastTick,0,.09);lastTick=now;
        if(now>bubbleEnd)bubbleBox.Visibility=Visibility.Collapsed;
        if(prefs.Paused&&!dirty){previousLeft=Left;previousTop=Top;return;}
        if(prefs.Paused)dt=0;
        dirty=false;phase+=dt;
        bool mesh=prefs.Skin!="original"&&hasModel;
        sprite.Visibility=mesh?Visibility.Collapsed:Visibility.Visible;
        if(legacy!=null)legacy.Visibility=mesh&&!Enhanced?Visibility.Visible:Visibility.Hidden;
        if(spirit!=null)spirit.Visibility=Enhanced?Visibility.Visible:Visibility.Collapsed;
        if(!prefs.Paused)
        {
            AdvanceActions();
            if(action=="walk"&&!dragging&&!sleeping&&prefs.Wander&&!IsMouseOver&&!menu.IsOpen)
            {
                double before=Left;Left+=drift*35*dt;ClampPosition();
                if(Math.Abs(Left-before)<.01){drift=-drift;row=drift>0?1:2;}
            }
        }
        double progress=actionDuration<=0?0:Math.Clamp(1-(stateEnd-phase)/actionDuration,0,1);
        double target=0,pitch=0;
        if(prefs.Follow&&!sleeping&&!dragging&&ready&&PresentationSource.FromVisual(this)?.CompositionTarget!=null)
        {
            var p=Forms.Cursor.Position;var center=PointToScreen(new Point(Width/2,Height/2));
            var dpi=VisualTreeHelper.GetDpi(this);
            double dx=(p.X-center.X)/dpi.DpiScaleX,dy=(p.Y-center.Y)/dpi.DpiScaleY;
            double distance=Math.Sqrt(dx*dx+dy*dy);
            double radius=Math.Clamp(prefs.Size*1.85,360,680);
            double fade=Math.Clamp((distance-radius*.42)/(radius*.9),0,1);
            double attention=Enhanced?1-fade*fade*(3-2*fade):1;
            target=Enhanced?2.25*Math.Tanh(dx/185)*attention:Math.Clamp((p.X-center.X)/170,-2.5,2.5);
            pitch=Math.Tanh(dy/243)*attention;
        }
        if(dt>0)
        {
            double blend=1-Math.Exp(-dt*9);
            velocityX+=(Math.Clamp((Left-previousLeft)/dt,-3400,3400)-velocityX)*blend;
            velocityY+=(Math.Clamp((Top-previousTop)/dt,-3400,3400)-velocityY)*blend;
        }
        previousLeft=Left;previousTop=Top;
        if(mesh)
        {
            lean.Angle=0;breathe.ScaleX=breathe.ScaleY=1;
            if(Enhanced)
            {
                try
                {
                    var view=spirit!;
                    view.Pose.Animate(phase,dt,sleeping,action,progress,target,velocityX,dragging,prefs.Moonlight,
                                      null,velocityY,prefs.GentleIdle,pitch);
                    ProtectPose(view.Pose,dt);
                    view.Present(prefs.Glow switch {0=>0,1=>.55f,3=>1.52f,_=>1},prefs.LightBackground);
                    return;
                }
                catch(Exception ex){Fallback(ex);}
            }
            floating.X=floating.Y=0;
            Legacy.Animate(phase,dt,sleeping,action,progress,target,velocityX,dragging,prefs.Moonlight);
            return;
        }
        frameTime+=dt*1000;
        if(frameTime>=Durations[row][frame]){frameTime-=Durations[row][frame];frame=(frame+1)%Counts[row];}
        floating.Y=Math.Sin(phase*1.7)*(sleeping?1.5:3);
        floating.X=0;
        breathe.ScaleX=1+Math.Sin(phase*1.7)*.008;breathe.ScaleY=1-Math.Sin(phase*1.7)*.006;
        if(action=="jump")floating.Y-=Math.Pow(Math.Sin(progress*Math.PI),2)*48;
        if(action=="orbit"){floating.X=22*Math.Sin(progress*2*Math.PI);floating.Y-=12*(1-Math.Cos(progress*2*Math.PI));}
        if(action=="happy")target-=4*Math.Sin(progress*Math.PI);
        lean.Angle+=(target-lean.Angle)*Math.Min(1,dt*5);
        sprite.Source=CurrentFrame();
    }
    private BitmapSource CurrentFrame()
    {
        original??=LoadOriginal();
        return original[sleeping?6:row][sleeping?0:frame];
    }
    private void Say(string text,double seconds)
    {
        var area=WorkArea();
        bubbleBox.Margin=new Thickness(Math.Max(0,area.Left-Left),Math.Max(0,area.Top-Top),
                                       Math.Max(0,Left+Width-area.Right),0);
        bubble.Text=text;bubbleBox.Visibility=Visibility.Visible;bubbleEnd=clock.Elapsed.TotalSeconds+seconds;
    }
    private void Save()
    {
        if(ready&&frameClock!=null)frameClock.Rate=UpdateRate;
        if(diagnostic)return;
        prefs.X=Left;prefs.Y=Top;
        try{var path=Path.Combine(Program.Data,"settings.json");File.WriteAllText(path+".tmp",JsonSerializer.Serialize(prefs,new JsonSerializerOptions{WriteIndented=true}));File.Move(path+".tmp",path,true);}catch(IOException){}
    }
    private void TogglePass(){passThrough=!passThrough;Say(passThrough?"穿透已开启 · 托盘可关闭":"现在可以拖动我啦",3);BuildMenu();}
    private void TogglePause()
    {
        prefs.Paused=!prefs.Paused;
        lastTick=clock.Elapsed.TotalSeconds;
        nextRender=renderStart=0;
        renderCount=0;
        Save();
    }
    private void BuildMenu()
    {
        menu.Items.Clear();
        menu.Items.Add(new MenuItem{Header="努昂诺塔  ☾",IsEnabled=false});
        menu.Items.Add(new Separator());
        void Gesture(string name,double classic){sleeping=false;SetAction(name,Enhanced?IdleDirector.Duration(name):classic);}
        Add("低头回应（单击）",Interact);Add("轻轻浮升",()=>Gesture("jump",2));
        Add("侧身回望",()=>Gesture("turn",4));
        Add("轻盈回旋",()=>Gesture("orbit",5));
        if(Enhanced)
        {
            var more=new MenuItem{Header="待机小动作"};
            foreach(var v in new[]{("歪头倾听","listen"),("合耳小憩","sigh"),("抬头轻摆","drift"),
                                   ("拢羽抱身","gather"),("俯身掠起","glide")})
            {
                var m=new MenuItem{Header=v.Item1};m.Click+=(_,_)=>Gesture(v.Item2,0);
                more.Items.Add(m);
            }
            menu.Items.Add(more);
        }
        Add("垂耳休息 / 醒来",()=>{sleeping=!sleeping;SetAction("idle",0);},true,sleeping);
        Add("自由游走",()=>{prefs.Wander=!prefs.Wander;SetAction("idle",0);nextBehavior=phase+1;Save();},true,prefs.Wander);
        Add("偶尔做小动作",ToggleGestures,true,prefs.IdleActions);
        Add("随鼠标转向",()=>{prefs.Follow=!prefs.Follow;Save();},true,prefs.Follow);
        if(Enhanced)Add("轻缓待机",()=>{prefs.GentleIdle=!prefs.GentleIdle;dirty=true;Save();},true,prefs.GentleIdle);
        Add("月轮流光",()=>{prefs.Moonlight=!prefs.Moonlight;dirty=true;Save();},true,prefs.Moonlight);
        if(Enhanced)
        {
            var glow=new MenuItem{Header="柔光强度"};
            foreach(var item in new[]{("关闭",0),("微光",1),("标准",2),("明亮",3)})
            {
                var m=new MenuItem{Header=item.Item1,IsCheckable=true,IsChecked=prefs.Glow==item.Item2};
                m.Click+=(_,_)=>{prefs.Glow=item.Item2;dirty=true;Save();};glow.Items.Add(m);
            }
            glow.Items.Add(new Separator());
            var line=new MenuItem{Header="浅色背景描边",IsCheckable=true,IsChecked=prefs.LightBackground};
            line.Click+=(_,_)=>{prefs.LightBackground=!prefs.LightBackground;dirty=true;Save();};
            glow.Items.Add(line);menu.Items.Add(glow);
        }
        Add("暂停动画",TogglePause,true,prefs.Paused);
        Add("省电模式 · 30 FPS",()=>{prefs.FrameRate=prefs.FrameRate==30?60:30;nextRender=renderStart=0;renderCount=0;Save();},true,prefs.FrameRate==30);
        menu.Items.Add(new Separator());
        var skins=new MenuItem{Header="切换外观"};
        foreach(var item in new[]{(failedModern?"月灵 · 柔光三维（重试）":"月灵 · 柔光三维","hd"),("经典三维 · 0.6","legacy"),("原版 · 动画图集","original")})
        {var m=new MenuItem{Header=item.Item1,IsCheckable=true,IsChecked=(failedModern&&prefs.Skin=="hd"?"legacy":prefs.Skin)==item.Item2,IsEnabled=item.Item2=="original"||hasModel};m.Click+=(_,_)=>SelectSkin(item.Item2);skins.Items.Add(m);}
        menu.Items.Add(skins);
        var sizes=new MenuItem{Header="大小（也可滚轮调整）"};
        foreach(int s in new[]{200,280,380,480,600}){var m=new MenuItem{Header=s+"（随屏幕缩放）"};m.Click+=(_,_)=>SetSize(s);sizes.Items.Add(m);}menu.Items.Add(sizes);
        Add("始终置顶",()=>{prefs.Topmost=!prefs.Topmost;Topmost=prefs.Topmost;Save();},true,prefs.Topmost);
        Add("鼠标穿透（托盘可恢复）",TogglePass,true,passThrough);
        Add("贴近屏幕底边",()=>PlaceAtBottom());
        Add("回到屏幕左下角",ResetPosition);
        menu.Items.Add(new Separator());
        Add("打开素材文件夹",()=>Process.Start(new ProcessStartInfo("explorer.exe",Path.Combine(Program.Root,"assets")){UseShellExecute=true}));
        Add("使用说明",()=>Process.Start(new ProcessStartInfo(Path.Combine(Program.Root,"使用说明.txt")){UseShellExecute=true}));
        Add("退出",Close);
    }
    private void Add(string title,Action run,bool check=false,bool isChecked=false){var m=new MenuItem{Header=title,IsCheckable=check,IsChecked=isChecked};m.Click+=(_,_)=>run();menu.Items.Add(m);}
    private void BuildTrayMenu()
    {
        tray.ContextMenuStrip?.Dispose();var m=new Forms.ContextMenuStrip();
        m.Items.Add("显示桌宠 / 回到屏幕",null,(_,_)=>{Show();ResetPosition();});
        m.Items.Add("贴近屏幕底边",null,(_,_)=>PlaceAtBottom());
        m.Items.Add(new Forms.ToolStripMenuItem("偶尔做小动作",null,(_,_)=>ToggleGestures()){Checked=prefs.IdleActions});
        m.Items.Add(passThrough?"关闭鼠标穿透":"开启鼠标穿透",null,(_,_)=>TogglePass());
        m.Items.Add(prefs.Paused?"继续动画":"暂停动画",null,(_,_)=>TogglePause());
        if(hasModel)m.Items.Add("月灵 · 柔光三维",null,(_,_)=>SelectSkin("hd"));
        if(hasModel)m.Items.Add("经典三维 · 0.6",null,(_,_)=>SelectSkin("legacy"));
        m.Items.Add("原版 · 动画图集",null,(_,_)=>SelectSkin("original"));
        m.Items.Add("退出",null,(_,_)=>Close());tray.ContextMenuStrip=m;
    }
    private IntPtr Hook(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(msg==0x007e||(msg==0x001a&&wParam.ToInt64()==0x002f))RefreshDisplay();
        if(msg==0x0084) // WM_NCHITTEST: avoid blocking clicks through the transparent canvas.
        {
            if(passThrough||!ready||PresentationSource.FromVisual(this)?.CompositionTarget==null){handled=true;return new IntPtr(-1);}
            int packed=unchecked((int)lParam.ToInt64());var p=PointFromScreen(new Point((short)(packed&0xffff),(short)(packed>>16)));
            if(Enhanced)
            {
                handled=true;
                if(Content is UIElement { Clip: RectangleGeometry clip }&&
                   (p.X<clip.Rect.Left||p.X>=clip.Rect.Right||p.Y<clip.Rect.Top||p.Y>=clip.Rect.Bottom))
                    return new IntPtr(-1);
                return new IntPtr(spirit!.Contains(TranslatePoint(p,spirit))?1:-1);
            }
            if(prefs.Skin!="original")
            {
                bool hit=false;
                if(legacy!=null)VisualTreeHelper.HitTest(legacy,null,result=>{if(result is System.Windows.Media.Media3D.RayMeshGeometry3DHitTestResult)hit=true;return HitTestResultBehavior.Stop;},new PointHitTestParameters(TranslatePoint(p,legacy)));
                handled=true;return new IntPtr(hit?1:-1);
            }
            var local=TranslatePoint(p,sprite);var b=sprite.Source as BitmapSource;
            if(b!=null&&sprite.ActualWidth>0&&sprite.ActualHeight>0)
            {
                double scale=Math.Min(sprite.ActualWidth/b.PixelWidth,sprite.ActualHeight/b.PixelHeight);
                int x=(int)Math.Floor((local.X-(sprite.ActualWidth-b.PixelWidth*scale)/2)/scale);
                int y=(int)Math.Floor((local.Y-(sprite.ActualHeight-b.PixelHeight*scale)/2)/scale);
                bool transparent=x<0||y<0||x>=b.PixelWidth||y>=b.PixelHeight;
                if(!transparent && (b.Format==PixelFormats.Bgra32||b.Format==PixelFormats.Pbgra32))
                {byte[] px=new byte[4];b.CopyPixels(new Int32Rect(x,y,1,1),px,4,0);transparent=px[3]<18;}
                if(transparent){handled=true;return new IntPtr(-1);}
                handled=true;return new IntPtr(1);
            }
        }
        return IntPtr.Zero;
    }
    public static void SelfTest()
    {
        var frames=LoadOriginal();int total=frames.Sum(a=>a.Length);
        if(total!=73)throw new Exception("Unexpected frame count: "+total);
        foreach(var row in frames)foreach(var frame in row)if(frame.PixelWidth!=192||frame.PixelHeight!=208)throw new Exception("Invalid frame");
        var hdPath=Path.Combine(Program.Root,"assets","hd","expressions-clean.png");
        string extra="HD not present";
        if(File.Exists(hdPath)){var b=Load(hdPath);if(b.PixelWidth%2!=0||b.PixelHeight%2!=0)throw new Exception("Invalid HD grid");extra="HD "+b.PixelWidth+"x"+b.PixelHeight;}
        var faithfulPath=Path.Combine(Program.Root,"assets","moon-spirit","idle-v2.png");
        if(File.Exists(faithfulPath)){var b=Load(faithfulPath);if(b.PixelWidth<512||b.PixelHeight<512)throw new Exception("Spirit texture is too small");extra="Original-reference spirit "+b.PixelWidth+"x"+b.PixelHeight;}
        File.WriteAllText(Path.Combine(Program.Data,"self-test.txt"),"PASS: 73 original frames; dimensions valid; "+extra+"; "+DateTime.Now);
    }
    public static void RenderTest()
    {
        // No desktop window or input: independently verify the production mesh renderer.
        var path=Path.Combine(Program.Root,"assets","moon-spirit","idle-v2.png");
        BitmapSource source;
        if(File.Exists(path))source=Load(path);
        else{var sheet=Load(Path.Combine(Program.Root,"assets","hd","expressions-clean.png"));source=Crop(sheet,0,0,sheet.PixelWidth/2,sheet.PixelHeight/2);}
        var rig=new MoonMesh{Width=480,Height=480};rig.SetTexture(source);
        var aura=new MoonAura{Width=480,Height=480};
        var layout=new Grid{Width=480,Height=480,Background=new SolidColorBrush(Color.FromRgb(27,32,49))};layout.Children.Add(aura);layout.Children.Add(rig);
        layout.Measure(new Size(480,480));layout.Arrange(new Rect(0,0,480,480));layout.UpdateLayout();
        var stopwatch=Stopwatch.StartNew();
        for(int i=0;i<3;i++)
        {
            rig.Animate(i*.45,false,"idle",0,0);aura.Animate(i*.45);layout.UpdateLayout();
            var bitmap=new RenderTargetBitmap(480,480,96,96,PixelFormats.Pbgra32);bitmap.Render(layout);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(Path.Combine(Program.Data,"render-"+i+".png"));encoder.Save(output);
        }
        layout.Background=null;layout.UpdateLayout();
        var alphaTest=new RenderTargetBitmap(480,480,96,96,PixelFormats.Pbgra32);alphaTest.Render(layout);
        var pixel=new byte[4];alphaTest.CopyPixels(new Int32Rect(253,172,1,1),pixel,4,0);
        if(pixel[3]<240)throw new InvalidDataException("Body opacity test failed: alpha="+pixel[3]);
        File.WriteAllText(Path.Combine(Program.Data,"render-test.txt"),"PASS: three distinct production mesh frames; opaque body alpha="+pixel[3]+"/255; offscreen rendering in "+stopwatch.ElapsedMilliseconds+" ms.");
    }
    public static void MotionTest()
    {
        var chain=new AppendageDynamics();chain.Reset();
        for(int i=0;i<12;i++)chain.Update(1.0/60,450,0);
        if(Math.Abs(chain.Bend[0])<Math.Abs(chain.Bend[5])+1)throw new Exception("Tips must lag behind roots");
        for(int i=0;i<60;i++)chain.Update(1.0/60,450,0);
        double before=chain.Bend[5];chain.Update(1.0/60,-450,0);
        if(before<5||chain.Bend[5]<0)throw new Exception("Reversal must retain tip inertia");
        for(int i=0;i<120;i++)chain.Update(1.0/60,-450,0);
        chain.Update(1.0/60,0,0);double released=chain.Bend[5];
        if(released>-5)throw new Exception("Release must retain secondary motion");
        for(int i=0;i<360;i++)chain.Update(1.0/60,0,0);
        if(chain.Bend.Any(v=>Math.Abs(v)>.1))throw new Exception("Chain did not settle");
        for(int i=0;i<90;i++)chain.Update(1.0/60,0,i*3);
        if(Math.Abs(chain.Twist[5])<10)throw new Exception("Spin must drive trailing twist");
        var rig=new MoonRig{Width=640,Height=720};
        var layout=new Grid{Width=640,Height=720,Background=new SolidColorBrush(Color.FromRgb(28,33,49))};layout.Children.Add(rig);
        layout.Measure(new Size(640,720));layout.Arrange(new Rect(0,0,640,720));layout.UpdateLayout();
        var folder=Path.Combine(Program.Data,"drag-review");Directory.CreateDirectory(folder);double speed=0;
        for(int i=0;i<420;i++)
        {
            double t=i/60.0,target=t<.5?0:t<1.5?450:t<2.5?-450:t<3.5?300:0;
            speed+=(target-speed)*8/60.0;
            rig.Animate(t,1.0/60,false,"idle",0,0,speed,t>=.5&&t<3.5,true);layout.UpdateLayout();
            if(i%3!=0)continue;
            var b=new RenderTargetBitmap(640,720,96,96,PixelFormats.Pbgra32);b.Render(layout);
            var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(b));using var file=File.Create(Path.Combine(folder,$"frame-{i/3:D3}.png"));e.Save(file);
        }
        File.WriteAllText(Path.Combine(Program.Data,"motion-test.txt"),$"PASS: tip delay, reversal inertia, release persistence ({released:F1} deg), settling and spin-driven twist; 7-second production-rig drag sequence rendered.");
    }
    public static void RigTest()
    {
        var rig=new MoonRig{Width=640,Height=720};
        var layout=new Grid{Width=640,Height=720,Background=new SolidColorBrush(Color.FromRgb(28,33,49))};layout.Children.Add(rig);
        layout.Measure(new Size(640,720));layout.Arrange(new Rect(0,0,640,720));layout.UpdateLayout();
        foreach(int angle in new[]{0,45,90,180,270})
        {
            rig.Animate(1,.016,false,"idle",0,0,0,false,true,angle);layout.UpdateLayout();
            var bitmap=new RenderTargetBitmap(640,720,96,96,PixelFormats.Pbgra32);bitmap.Render(layout);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(Path.Combine(Program.Data,"rig-"+angle+".png"));encoder.Save(output);
        }
        rig.Animate(1,.016,false,"idle",0,0,0,false,true,0);layout.UpdateLayout();
        for(int i=0;i<=60;i++){rig.Animate(i*.05,.05,false,"happy",i/60.0,0,0,false,true,0);rig.ValidateEarSymmetry();}
        rig.Animate(1,.016,false,"idle",0,0,0,false,true,0);layout.UpdateLayout();
        bool hit=false;VisualTreeHelper.HitTest(rig,null,result=>{if(result is System.Windows.Media.Media3D.RayMeshGeometry3DHitTestResult)hit=true;return HitTestResultBehavior.Stop;},new PointHitTestParameters(new Point(320,265)));
        if(!hit)throw new InvalidDataException("3D pointer hit test failed");
        layout.Background=null;layout.UpdateLayout();var alpha=new RenderTargetBitmap(640,720,96,96,PixelFormats.Pbgra32);alpha.Render(layout);
        var px=new byte[4];alpha.CopyPixels(new Int32Rect(320,265,1,1),px,4,0);if(px[3]<250)throw new InvalidDataException("3D body must be opaque");
        var frames=Path.Combine(Program.Data,"orbit-review");Directory.CreateDirectory(frames);
        layout.Background=new SolidColorBrush(Color.FromRgb(28,33,49));
        for(int i=0;i<90;i++)
        {
            rig.Animate(i/18.0,1.0/18,false,"orbit",i/89.0,0,0,false,true);layout.UpdateLayout();
            var b=new RenderTargetBitmap(640,720,96,96,PixelFormats.Pbgra32);b.Render(layout);
            var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(b));using var file=File.Create(Path.Combine(frames,$"frame-{i:D3}.png"));e.Save(file);
        }
        foreach(string action in new[]{"happy","turn","sleep"})
        {
            rig.Animate(0,.016,false,"idle",0,0,0,false,true,0);
            var folder=Path.Combine(Program.Data,action+"-review");Directory.CreateDirectory(folder);
            for(int i=0;i<72;i++)
            {
                rig.Animate(i/18.0,1.0/18,action=="sleep",action,i/71.0,0,0,false,true);layout.UpdateLayout();
                var b=new RenderTargetBitmap(640,720,96,96,PixelFormats.Pbgra32);b.Render(layout);
                var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(b));using var file=File.Create(Path.Combine(folder,$"frame-{i:D3}.png"));e.Save(file);
            }
        }
        var timer=Stopwatch.StartNew();for(int i=0;i<120;i++)rig.Animate(i/60.0,1.0/60,false,"idle",0,0,0,false,true);
        File.WriteAllText(Path.Combine(Program.Data,"rig-test.txt"),$"PASS: {rig.BoneCount} bones; {rig.VertexCount} vertices; five orientations, greeting, glance and flourish rendered; 61 greeting ear symmetry checks; ray hit test passed; body alpha={px[3]}; CPU animation updates {timer.ElapsedMilliseconds/120.0:F2} ms/frame");
    }
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]private static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static extern IntPtr SetWindowLongPtr(IntPtr h,int index,IntPtr value);
}
