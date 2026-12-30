using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace NuonotaPet;

public sealed partial class PetWindow
{
    private Rect work=Rect.Empty;
    private bool displayPending;
    private double edgeX,edgeY;

    private Rect WorkArea()
    {
        var handle=new WindowInteropHelper(this).Handle;
        var screen=Forms.Screen.FromHandle(handle).WorkingArea;
        var transform=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice??Matrix.Identity;
        return work=new Rect(transform.Transform(new Point(screen.Left,screen.Top)),
                             transform.Transform(new Point(screen.Right,screen.Bottom)));
    }

    // WPF positions and the work area are in DIPs. Project a stable resting
    // envelope, leaving only the empty part of the layered window past the edge.
    // Recomputing the limit from a single frame would move the window as it bobs.
    private Rect Limits(Rect area)
    {
        double side=0,above=0,below=0;
        if(Enhanced)
        {
            var pad=body.Margin;
            double w=Width-pad.Left-pad.Right,h=Height-pad.Top-pad.Bottom;
            double scale=w/SpiritPose.CameraWidth;
            // World extents include the resting ribbon ends and the halo.
            side=Math.Max(0,Width*.5-.515*scale-2);
            above=Math.Max(0,pad.Top+h*.5-(.838-SpiritPose.CameraZ)*scale-3);
            below=Math.Max(0,pad.Bottom+h*.5-(SpiritPose.CameraZ+.413)*scale-1.5);
        }
        double left=area.Left-side,top=area.Top-above;
        return new Rect(new Point(left,top),new Point(Math.Max(left,area.Right-Width+side),
                                                     Math.Max(top,area.Bottom-Height+below)));
    }
    private void ConstrainPosition(double x,double y,Rect limits)
    {
        Left=Math.Clamp(x,limits.Left,limits.Right);
        Top=Math.Clamp(y,limits.Top,limits.Bottom);
        ClipToWorkArea();
    }
    // Even a one-bit alpha in a layered window can make WindowFromPoint
    // choose it over the taskbar. Mask the dim outer halo at the work edge.
    private void ClipToWorkArea()
    {
        if(Content is not UIElement surface)return;
        if(!Enhanced||work.IsEmpty||(dragging&&Forms.SystemInformation.MonitorCount>1)||
           work.Contains(new Rect(Left,Top,Width,Height)))
        {
            if(surface.Clip!=null)surface.Clip=null;
            return;
        }
        var dpi=VisualTreeHelper.GetDpi(this);
        double l=Math.Max(0,Math.Ceiling((work.Left-Left)*dpi.DpiScaleX-1e-5)/dpi.DpiScaleX);
        double t=Math.Max(0,Math.Ceiling((work.Top-Top)*dpi.DpiScaleY-1e-5)/dpi.DpiScaleY);
        double r=Math.Min(Width,Math.Floor((work.Right-Left)*dpi.DpiScaleX+1e-5)/dpi.DpiScaleX);
        double b=Math.Min(Height,Math.Floor((work.Bottom-Top)*dpi.DpiScaleY+1e-5)/dpi.DpiScaleY);
        var visible=new Rect(l,t,Math.Max(0,r-l),Math.Max(0,b-t));
        if(surface.Clip is RectangleGeometry mask)
        {
            if(mask.Rect!=visible)mask.Rect=visible;
        }
        else surface.Clip=new RectangleGeometry(visible);
    }
    private void ClampPosition()=>ConstrainPosition(Left,Top,Limits(WorkArea()));
    private void ResetPosition()=>PlaceAtBottom(true);
    internal void PlaceAtBottom(bool leftCorner=false)
    {
        var r=Limits(WorkArea());
        ConstrainPosition(leftCorner?r.Left:Left,r.Bottom,r);
        ResetPlacementMotion();Save();
    }
    private void ResetPlacementMotion()
    {
        previousTop=Top;previousLeft=Left;velocityX=velocityY=0;
        edgeX=edgeY=0;dirty=true;
    }
    private void Refit(Rect before,bool resizing=false)
    {
        var after=Limits(WorkArea());
        double x=Math.Abs(Left-before.Left)<1.5?after.Left:
                 Math.Abs(Left-before.Right)<1.5?after.Right:Left;
        double y=Math.Abs(Top-before.Top)<1.5?after.Top:
                 resizing?Top+after.Bottom-before.Bottom:
                 Math.Abs(Top-before.Bottom)<1.5?after.Bottom:Top;
        ConstrainPosition(x,y,after);
        ResetPlacementMotion();
    }
    private void SetSize(double size)
    {
        var before=Limits(WorkArea());
        prefs.Size=Math.Clamp(size,140,640);
        Width=prefs.Size;Height=prefs.Size*1.15+36;
        Refit(before,true);Save();
    }
    private void RefreshDisplay()
    {
        if(!ready||displayPending)return;
        displayPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
        {
            displayPending=false;
            if(!ready)return;
            if(!dragging&&!work.IsEmpty)Refit(Limits(work));
            else {WorkArea();ClipToWorkArea();}
            dirty=true;
        }));
    }
    private void CompleteDrag()
    {
        if(!dragging)return;
        dragging=false;
        if(IsMouseCaptured)ReleaseMouseCapture();
        ClampPosition();
        // A boundary correction is not a fling. Retain the measured velocity,
        // discard any position jump due to releasing outside the monitor.
        previousLeft=Left;previousTop=Top;dirty=true;Save();
        if(moved)nextBehavior=phase+BreakDuration();
    }
    private void MoveDrag(double dx,double dy)
    {
        if(Math.Abs(dx)+Math.Abs(dy)>4)moved=true;
        double x=start.X+dx,y=start.Y+dy;
        // Do not trap a drag on its starting display. Clamp on release when
        // multiple monitors are attached and Windows is updating the DPI.
        if(Forms.SystemInformation.MonitorCount>1)
        {
            Left=x;Top=y;ClipToWorkArea();
        }
        else ConstrainPosition(x,y,Limits(work.IsEmpty?WorkArea():work));
        if(prefs.Paused)dirty=true;
    }

    private void ProtectPose(SpiritPose pose,double dt)
    {
        if(work.IsEmpty)WorkArea();
        double w=body.ActualWidth,h=body.ActualHeight;
        if(w<=0||h<=0)return;
        double scale=w/pose.WorldWidth;
        double cx=Left+body.Margin.Left+w*.5,cy=Top+body.Margin.Top+h*.5;
        double dx=Math.Max(0,work.Left+1.5-cx-scale*pose.BoundsLow.X)
                 -Math.Max(0,cx+scale*pose.BoundsHigh.X-work.Right+1.5);
        double dy=Math.Max(0,work.Top+2-cy-scale*(pose.CentreZ-pose.BoundsHigh.Z))
                 -Math.Max(0,cy+scale*(pose.CentreZ-pose.BoundsLow.Z)-work.Bottom+.75);
        if(dragging&&Forms.SystemInformation.MonitorCount>1)dx=dy=0;
        // Large gestures can overshoot the idle envelope. Ease only the image
        // back in after the gesture, never the mouse anchor or the saved HWND.
        static double Inset(double current,double target,double elapsed)
        {
            if(elapsed<=0||Math.Sign(target)*Math.Sign(current)<0||Math.Abs(target)>=Math.Abs(current))return target;
            double value=target+(current-target)*Math.Exp(-elapsed*14);
            return Math.Abs(value)<.025?0:value;
        }
        floating.X=edgeX=Inset(edgeX,dx,dt);
        floating.Y=edgeY=Inset(edgeY,dy,dt);
    }
}
