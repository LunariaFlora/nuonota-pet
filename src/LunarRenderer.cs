using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

namespace NuonotaPet;

[StructLayout(LayoutKind.Sequential)]
internal struct LitVertex
{
    internal Vector3 Position, Normal;
    internal Vector2 UV;
    internal Vector4 Material;
    internal LitVertex(Vector3 p, Vector3 normal, Vector2 uv, Vector4 info)
    {
        Position=p; Normal=normal; UV=uv; Material=info;
    }
}

internal sealed unsafe class LunarRenderer : IDisposable
{
    const string Library="Nuonota.Render.dll";
    const string Prefix="NPC_Others_MoonFairy01_Tex_";
    [StructLayout(LayoutKind.Sequential)]
    struct Scene
    {
        public float Width, Height, WorldWidth, CentreZ;
        public float Time, Glow, LightBackground, Spare;
    }
    sealed class Engine : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Engine():base(true) { }
        protected override bool ReleaseHandle() { MoonDestroy(handle); return true; }
    }
    [DllImport(Library, CharSet=CharSet.Unicode, ExactSpelling=true, CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    static extern Engine MoonCreate(StringBuilder desc,int count);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    static extern int MoonTexture(Engine p,int slot,int width,int height,byte* pixels);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    static extern int MoonFrame(Engine p,LitVertex* v,int nv,int* indices,int ni,int opaque,
                                Scene* scene,byte* destination,int pitch);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    static extern void MoonDestroy(IntPtr engine);
    readonly Engine engine;
    internal string Adapter { get; }
    byte[] pixels=Array.Empty<byte>();
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal byte[] Pixels=>pixels;
    public LunarRenderer()
    {
        var name=new StringBuilder(512);
        engine=MoonCreate(name,name.Capacity);
        if(engine.IsInvalid)throw new InvalidOperationException("Direct3D 11: "+name);
        Adapter=name.ToString();
        try
        {
            Upload(0,Prefix+"Diffuse");
            // Packed RGBA channels; the WIC conversion supplies unassociated BGRA.
            Upload(1,Prefix+"Lightmap_A",Prefix+"Lightmap_G",Prefix+"Lightmap_B");
            Upload(2,Prefix+"Mask_R",Prefix+"Mask_G",Prefix+"Mask_B",Prefix+"Mask_A");
            Upload(3,"Eff_Noise_28_01_R","Eff_Noise_28_01_G","Eff_Noise_28_01_B");
        }
        catch { engine.Dispose(); throw; }
    }
    void Upload(int slot,params string[] channels)
    {
        var bytes=Array.Empty<byte>(); int width=0,height=0;
        for(int c=0;c<channels.Length;++c)
        {
            string path=Path.Combine(Program.Root,"assets","model","Luonnotar",channels[c]+".png");
            using var source=File.OpenRead(path);
            BitmapSource b=BitmapFrame.Create(source,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            if(b.Format!=PixelFormats.Bgra32)b=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
            if(c==0)
            {
                width=b.PixelWidth; height=b.PixelHeight; bytes=new byte[checked(width*height*4)];
            }
            if(b.PixelWidth!=width||b.PixelHeight!=height)throw new InvalidDataException("Atlas size: "+path);
            if(channels.Length==1) b.CopyPixels(bytes,width*4,0);
            else
            {
                byte[] src=new byte[bytes.Length];b.CopyPixels(src,width*4,0);
                int offset=c==3?3:2-c;
                for(int i=0;i<bytes.Length;i+=4)bytes[i+offset]=src[i];
            }
        }
        fixed(byte* p=bytes) Marshal.ThrowExceptionForHR(MoonTexture(engine,slot,width,height,p));
    }
    internal void Draw(SpiritPose pose,int width,int height,float glow,bool lightBackground=false)
    {
        if(width!=Width||height!=Height)
        {
            pixels=new byte[checked(width*height*4)];Width=width;Height=height;
        }
        Scene scene=new() {
            Width=width,Height=height,WorldWidth=pose.WorldWidth,CentreZ=pose.CentreZ,
            Time=(float)(pose.Time%16384),Glow=glow,LightBackground=lightBackground?1:0
        };
        fixed(byte* dst=pixels)
        fixed(LitVertex* v=pose.Vertices)
        fixed(int* indices=pose.Indices)
            Marshal.ThrowExceptionForHR(MoonFrame(engine,v,pose.VertexCount,indices,pose.IndexCount,
                                      pose.OpaqueCount,&scene,dst,width*4));
    }
    internal bool Hit(double u,double v)
    {
        if(!(u>=0&&u<1&&v>=0&&v<1)||pixels.Length==0)return false;
        int x=(int)(u*Width),y=(int)(v*Height);
        // A halo or sparse motes must not block clicks intended for other applications.
        return pixels[(y*Width+x)*4+3]>=170;
    }
    internal BitmapSource Snapshot()
    {
        var bitmap=BitmapSource.Create(Width,Height,96,96,PixelFormats.Pbgra32,null,pixels,Width*4);
        bitmap.Freeze();return bitmap;
    }
    public void Dispose()=>engine.Dispose();
}
