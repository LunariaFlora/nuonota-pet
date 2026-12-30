using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NuonotaPet;

internal sealed class SpiritView : FrameworkElement, IDisposable
{
    public readonly SpiritPose Pose=new();
    readonly LunarRenderer gpu=new();
    WriteableBitmap? image;
    public string Adapter=>gpu.Adapter;
    public int RenderWidth=>gpu.Width;
    public int RenderHeight=>gpu.Height;
    public SpiritView()
    {
        IsHitTestVisible=false;
        SnapsToDevicePixels=true;
        UseLayoutRounding=true;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.Linear);
    }
    public bool Contains(Point p)
        =>ActualWidth>0&&ActualHeight>0&&gpu.Hit(p.X/ActualWidth,p.Y/ActualHeight);
    public void Present(float glow,bool lightBackground)
    {
        if(ActualWidth<=0||ActualHeight<=0)return;
        var dpi=VisualTreeHelper.GetDpi(this);
        // Bound the offscreen surfaces even on a very high-DPI monitor.
        double scale=Math.Min(1,Math.Min(1152/(ActualWidth*dpi.DpiScaleX),1472/(ActualHeight*dpi.DpiScaleY)));
        int w=Math.Max(32,(int)Math.Round(ActualWidth*dpi.DpiScaleX*scale));
        int h=Math.Max(32,(int)Math.Round(ActualHeight*dpi.DpiScaleY*scale));
        if(image==null||image.PixelWidth!=w||image.PixelHeight!=h)
        {
            image=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
            InvalidateVisual();
        }
        gpu.Draw(Pose,w,h,glow,lightBackground);
        image.WritePixels(new Int32Rect(0,0,w,h),gpu.Pixels,w*4,0);
    }
    protected override void OnRender(DrawingContext context)
    {
        if(image!=null)context.DrawImage(image,new Rect(0,0,ActualWidth,ActualHeight));
    }
    public void Dispose() { image=null;gpu.Dispose(); }
}
