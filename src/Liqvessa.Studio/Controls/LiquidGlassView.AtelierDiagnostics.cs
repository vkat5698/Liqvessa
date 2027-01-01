using System.Text.Json;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using Liqvessa.Core;

namespace Liqvessa.Studio.Controls;

public sealed partial class LiquidGlassView
{
    private async Task<string> RunAtelierDiagnostics(string directory)
    {
        Directory.CreateDirectory(directory);
        var cases=new List<object>();
        bool ok=true;
        var material=settings with { Enabled=true, Refraction=85, Blur=3, Tint=8, Shine=62, Radius=56 };
        foreach(var (name,w,h) in new[] { ("atelier-wide",1160,590), ("atelier-compact",570,480) })
        {
            using var scene=CreateAtelierScene(Surface,w,h);
            using var live=new CanvasRenderTarget(Surface,w,h,96);
            using var flat=new CanvasRenderTarget(Surface,w,h,96);
            using var regular=new CanvasRenderTarget(Surface,w,h,96);
            using(var d=live.CreateDrawingSession()) RenderAtelier(d,scene,w,h,material,false,true);
            using(var d=flat.CreateDrawingSession()) RenderAtelier(d,scene,w,h,material with { Refraction=0 },false,true);
            using(var d=regular.CreateDrawingSession()) RenderAtelier(d,scene,w,h,material,true,true);
            byte[] a=live.GetPixelBytes(), b=flat.GetPixelBytes(), c=regular.GetPixelBytes();
            var lens=AtelierLens(w,h);
            double edgeMean=DifferenceIn(a,b,w,new Rect(lens.Left+4,lens.Y+lens.Height*.28,24,lens.Height*.44));
            double centerMean=DifferenceIn(a,b,w,new Rect(lens.X+lens.Width*.45,lens.Y+lens.Height*.28,lens.Width*.10,lens.Height*.44));
            double outsideMean=DifferenceIn(a,b,w,new Rect(12,18,42,38));
            long variantDifference=Difference(a,c);
            bool pass=edgeMean>=1 && edgeMean>=centerMean && outsideMean<=.1 && variantDifference>=10000;
            ok &= pass;
            cases.Add(new{name,w,h,edgeMean,centerMean,outsideMean,variantDifference,pass});
            await live.SaveAsync(Path.Combine(directory,name+"-live.png"),CanvasBitmapFileFormat.Png);
            await flat.SaveAsync(Path.Combine(directory,name+"-zero.png"),CanvasBitmapFileFormat.Png);
            await regular.SaveAsync(Path.Combine(directory,name+"-regular.png"),CanvasBitmapFileFormat.Png);
        }
        ProfileStore.AtomicWrite(Path.Combine(directory,"atelier-report.json"),
            JsonSerializer.Serialize(new{ok,cases,renderer="Win2D own scene / Direct2D DisplacementMapEffect"},ProfileStore.Json));
        return ok ? "Atelier PASS" : "Atelier FAILED";
    }

    private static double DifferenceIn(byte[] a,byte[] b,int width,Rect region)
    {
        long sum=0,count=0;
        for(int y=(int)region.Top;y<(int)region.Bottom;y++)
            for(int x=(int)region.Left;x<(int)region.Right;x++)
            {
                int i=(y*width+x)*4;
                sum+=Math.Abs(a[i]-b[i])+Math.Abs(a[i+1]-b[i+1])+Math.Abs(a[i+2]-b[i+2]);
                count+=3;
            }
        return sum/(double)Math.Max(1L,count);
    }
}
