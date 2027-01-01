using System.Runtime.InteropServices;
using Liqvessa.Core;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.DirectX;

namespace Liqvessa.Studio.Controls;

public sealed partial class LiveGlassView : UserControl
{
    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Options { public uint Size,Regular;public float Refraction,Blur,Radius,Tint;public uint Color;public float Dpi; }
    [DllImport("Liqvessa.GlassRender.dll",CallingConvention=CallingConvention.Cdecl)] private static extern nint LiqvessaGlassCreate(nint host);
    [DllImport("Liqvessa.GlassRender.dll",CallingConvention=CallingConvention.Cdecl)] private static extern int LiqvessaGlassRender(nint instance,Rectangle area,in Options options,[Out] byte[] pixels,uint capacity);
    [DllImport("Liqvessa.GlassRender.dll",CallingConvention=CallingConvention.Cdecl)] private static extern void LiqvessaGlassDestroy(nint instance);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window,ref Point point);
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    private nint host,instance;
    private CanvasBitmap? bitmap;
    private byte[] pixels=[];
    private MaterialSettings settings=new();
    private int radius=8,tint=12;private uint color=0x202331;
    private bool busy,disposed;
    public string Status {get;private set;}="off";
    public int Frames {get;private set;}
    public LiveGlassView(){InitializeComponent();timer.Tick+=(_,_)=>Tick();Unloaded+=(_,_)=>Stop();}
    public void Configure(nint window,MaterialSettings value,int corner,int opacity,string colorText){
        host=window;settings=value;radius=corner;tint=opacity;
        if(uint.TryParse(colorText.TrimStart('#'),System.Globalization.NumberStyles.HexNumber,null,out uint rgb))color=rgb;
        if(value.Enabled&&!disposed){if(instance==0){try{instance=LiqvessaGlassCreate(host);}catch(Exception e){Status=e.Message;}if(instance==0){Status="Live glass unavailable";return;}}timer.Start();}
        else Stop();
    }
    private void Stop(){timer.Stop();if(instance!=0){LiqvessaGlassDestroy(instance);instance=0;}bitmap?.Dispose();bitmap=null;Canvas.Invalidate();Status="off";}
    public void Close(){if(disposed)return;Stop();disposed=true;Canvas.RemoveFromVisualTree();}
    private void Tick(){
        if(busy||!settings.Enabled||instance==0||ActualWidth<1||ActualHeight<1)return;
        busy=true;
        try{if(Canvas.Device is null)return;float dpi=Canvas.Dpi;int width=(int)Math.Ceiling(ActualWidth*dpi/96),height=(int)Math.Ceiling(ActualHeight*dpi/96);
            if(width<1||height<1||width>8192||height>8192)return;
            if(pixels.Length!=width*height*4){pixels=new byte[width*height*4];bitmap?.Dispose();bitmap=null;}
            Point origin=new();if(!ClientToScreen(host,ref origin))return;
            var area=new Rectangle{Left=origin.X,Top=origin.Y,Right=origin.X+width,Bottom=origin.Y+height};
            var options=new Options{Size=(uint)Marshal.SizeOf<Options>(),Regular=settings.Mode=="regular"?1u:0u,Refraction=settings.Refraction,Blur=settings.Blur,Radius=radius,Tint=tint/100f,Color=color,Dpi=dpi};
            int result=LiqvessaGlassRender(instance,area,options,pixels,(uint)pixels.Length);Status=result==0?"live":result==1?"connecting":"render error "+result;
            if(result!=0){bitmap?.Dispose();bitmap=null;Canvas.Invalidate();return;}
            if(bitmap is null)bitmap=CanvasBitmap.CreateFromBytes(Canvas.Device,pixels,width,height,DirectXPixelFormat.B8G8R8A8UIntNormalized,dpi,CanvasAlphaMode.Premultiplied);
            else bitmap.SetPixelBytes(pixels);
            Canvas.Invalidate();
            ++Frames;
        }catch(Exception e){Status=e.Message;timer.Stop();}
        finally{busy=false;}
    }
    private void OnDraw(CanvasControl sender,CanvasDrawEventArgs args){if(bitmap is not null)args.DrawingSession.DrawImage(bitmap,new Windows.Foundation.Rect(0,0,ActualWidth,ActualHeight));}
}
