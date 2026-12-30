using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NuonotaPet;
internal static partial class Studio
{
    const int Panel=720, CanvasH=864, ContentH=794;
    static readonly (double End,string Label,string Action)[] Shots={
        (6.4,"自然待机","idle"),(9.4,"低头回应","happy"),(13.4,"侧身回望","turn"),
        (18.4,"轻盈回旋","orbit"),(21.8,"垂耳休息","sleep"),(24,"醒来","idle")
    };
    static void TextAt(DrawingContext dc,double x,double y,string text,double size,Color color,bool bold=false)
    {
        var style=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,
                               bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
        var line=new FormattedText(text,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                                   style,size,new SolidColorBrush(color),1);
        dc.DrawText(line,new Point(x-line.Width/2,y-line.Height/2));
    }
    static byte[] Background(string action)
    {
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            var bg=new LinearGradientBrush(Color.FromRgb(18,23,47),Color.FromRgb(34,43,78),90);
            dc.DrawRectangle(bg,null,new Rect(0,0,Panel*2,CanvasH));
            for(int i=0;i<=1;i++)
            {
                double mid=Panel*(i+.5);
                var b=new RadialGradientBrush(Color.FromArgb(110,81,106,167),Color.FromArgb(0,39,55,108));
                dc.DrawRectangle(b,null,new Rect(i*Panel,8,Panel,808));
                TextAt(dc,mid,799,i==0?"0.6    经典三维":"0.7.1    柔光三维",24,
                       i==0?Color.FromRgb(198,209,239):Color.FromRgb(249,240,213),true);
            }
            var line=new Pen(new SolidColorBrush(Color.FromArgb(49,184,200,246)),1);
            dc.DrawLine(line,new Point(Panel,96),new Point(Panel,766));
            TextAt(dc,Panel,48,action,24,Color.FromRgb(219,231,255),true);
            dc.DrawLine(line,new Point(Panel-138,48),new Point(Panel-78,48));
            dc.DrawLine(line,new Point(Panel+78,48),new Point(Panel+138,48));
        }
        var target=new RenderTargetBitmap(Panel*2,CanvasH,96,96,PixelFormats.Pbgra32);
        target.Render(visual);
        byte[] pixels=new byte[Panel*CanvasH*8];target.CopyPixels(pixels,Panel*8,0);return pixels;
    }
    static void Place(byte[] background,byte[] layer,int x)
    {
        int index=0;
        for(int y=0;y<ContentH;y++)
        {
            int pos=((y+12)*Panel*2+x)*4;
            for(int i=0;i<Panel;i++,pos+=4,index+=4)
            {
                int a=layer[index+3];if(a==0)continue;
                for(int c=0;c<3;c++)background[pos+c]=(byte)Math.Min(255,layer[index+c]+((255-a)*background[pos+c]+127)/255);
            }
        }
    }
    static partial void Export(SpiritPose pose,LunarRenderer gpu,string[] args)
    {
        bool still=args.Length>2&&args[2]=="still";
        const int fps=60;
        var rig=new MoonRig{Width=Panel,Height=ContentH};
        var layout=new Grid{Width=Panel,Height=ContentH};
        layout.Children.Add(rig);layout.Measure(new Size(Panel,ContentH));
        layout.Arrange(new Rect(0,0,Panel,ContentH));layout.UpdateLayout();
        string dest=Path.Combine(Program.Data,"comparison.mp4");
        var config=new ProcessStartInfo("ffmpeg.exe"){UseShellExecute=false,RedirectStandardInput=true,
                        CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        foreach(string arg in new[]{"-nostdin","-loglevel","error","-y","-f","rawvideo","-pixel_format","bgra",
            "-video_size",$"{Panel*2}x{CanvasH}","-framerate",fps.ToString(),"-i","pipe:0","-an","-c:v","libx264",
            "-threads","5","-preset","fast","-crf","15","-vf","scale=out_color_matrix=bt709,format=yuv420p",
            "-colorspace","bt709","-color_trc","bt709","-color_primaries","bt709","-movflags","+faststart",dest})
            config.ArgumentList.Add(arg);
        using var encoder=still?null:Process.Start(config)??throw new InvalidOperationException("FFmpeg");
        int shot=0;var background=Background(Shots[0].Label);
        var old=new byte[Panel*ContentH*4];var frame=new byte[background.Length];
        var target=new RenderTargetBitmap(Panel,ContentH,96,96,PixelFormats.Pbgra32);
        try
        {
            for(int i=0;i<(int)(Shots[^1].End*fps);i++)
            {
                double t=i/(double)fps;
                if(t>=Shots[shot].End){shot++;background=Background(Shots[shot].Label);}
                double start=shot==0?0:Shots[shot-1].End;
                double u=(t-start)/(Shots[shot].End-start);
                bool asleep=Shots[shot].Action=="sleep";string act=asleep?"idle":Shots[shot].Action;
                double cursor=shot==0&&t>2.14?Math.Sin((t-2.14)*Math.PI/2.13)*.87:0;
                rig.Animate(t,1d/fps,asleep,act,u,cursor,0,false,true);
                pose.Animate(t,1d/fps,asleep,act,u,cursor,0,false,true);
                bool poster=i==66;
                if(still&&!poster)continue;
                layout.UpdateLayout();target.Clear();target.Render(layout);
                target.CopyPixels(old,Panel*4,0);
                gpu.Draw(pose,Panel,ContentH,1);
                background.CopyTo(frame,0);Place(frame,old,0);Place(frame,gpu.Pixels,Panel);
                if(poster)
                {
                    var b=BitmapSource.Create(Panel*2,CanvasH,96,96,PixelFormats.Pbgra32,null,frame,Panel*8);
                    Save("comparison",b);
                    if(still)break;
                }
                encoder!.StandardInput.BaseStream.Write(frame);
            }
        }
        finally
        {
            if(encoder!=null)
            {
                encoder.StandardInput.Close();encoder.WaitForExit();
                if(encoder.ExitCode!=0)throw new IOException("FFmpeg exited "+encoder.ExitCode);
            }
        }
    }
}
