using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
using Liqvessa.Core;

namespace Liqvessa.Studio.Controls;

public sealed partial class LiquidGlassView
{
    private bool atelierRegular;
    private static Color Ink => Hex(0x102B32);
    private Rect AtelierLens(float width, float height)
    {
        float w = Math.Min(395, width * .58f), h = Math.Min(230, (height - 82) * .55f);
        float x = Math.Clamp(center.X * width - w / 2, 12, Math.Max(12, width - w - 12));
        float y = Math.Clamp(center.Y * height - h / 2, 36, Math.Max(36, height - 79 - h));
        return new(x, y, w, h);
    }

    private static Rect AtelierDock(float width, float height)
    {
        float w = Math.Min(236, width - 18);
        return new((width - w) / 2, height - 65, w, 46);
    }

    private void OnLensModeClick(object sender, RoutedEventArgs _)
    {
        atelierRegular = ReferenceEquals(sender, AtelierRegular);
        AtelierClear.IsChecked = !atelierRegular;
        AtelierRegular.IsChecked = atelierRegular;
        if (ready) Surface.Invalidate();
    }

    private CanvasRenderTarget CreateAtelierScene(ICanvasResourceCreator creator, float w, float h)
    {
        var scene = new CanvasRenderTarget(creator, w, h, 96);
        using var d = scene.CreateDrawingSession();
        uint[] colors = settings.Scene switch {
            1 => [0xFFF0DD, 0xDE907C, 0xE2B8FA, 0x8A4C7E],
            2 => [0xF1F4D6, 0x6CB6AA, 0xB9DCE4, 0x2F6377],
            _ => [0xDCEDEB, 0xAB9CE7, 0xF7BC91, 0x347D83]
        };
        using var bg = new CanvasLinearGradientBrush(d, [
            new CanvasGradientStop{Position=0,Color=Hex(colors[0])}, new CanvasGradientStop{Position=.44f,Color=Hex(colors[1])},
            new CanvasGradientStop{Position=.78f,Color=Hex(colors[2])}, new CanvasGradientStop{Position=1,Color=Hex(colors[3])}
        ]) { StartPoint=new(0,0), EndPoint=new(w,h) };
        d.FillRectangle(0,0,w,h,bg);

        // Broad color planes, then small details the refraction can actually bend.
        using var sheen = new CanvasRadialGradientBrush(d, Color.FromArgb(210,255,245,219), Color.FromArgb(0,255,245,219))
        { Center=new(.79f*w,.30f*h), RadiusX=.58f*w, RadiusY=.58f*h };
        d.FillRectangle(0,0,w,h,sheen);
        float s = MathF.Sin(phase) * .023f * w;
        d.FillEllipse(w*.91f+s,h*.75f,w*.27f,h*.39f,Color.FromArgb(137,19,104,108));
        d.FillEllipse(w*.16f,h*.70f,w*.33f,h*.51f,Color.FromArgb(105,88,69,157));
        for(int i=0;i<27;i++)
        {
            float y = (i-5)*h*.05f;
            using var path = new CanvasPathBuilder(d);
            path.BeginFigure(-15,y+h*.09f);
            path.AddCubicBezier(new(w*.20f,y+h*.46f),new(w*.32f,y+h*.68f),new(w*.52f+s,y+h*.29f));
            path.AddCubicBezier(new(w*.69f,y-h*.09f),new(w*.83f,y-h*.18f),new(w+15,y+h*.16f));
            path.EndFigure(CanvasFigureLoop.Open);
            using var shape=CanvasGeometry.CreatePath(path);
            d.DrawGeometry(shape, i%5==0 ? Color.FromArgb(144,26,54,76) : Color.FromArgb(126,255,255,255), i%5==0 ? 1.65f : .8f);
        }
        // Sparse near-vertical engraving crosses the broad horizontal contours.
        // On wide stages both normals now have source detail to refract at the rim.
        for(int i=0;i<22;i++)
        {
            float x=w*.18f+i*w*.028f;
            using var stripe=new CanvasPathBuilder(d);
            stripe.BeginFigure(x-w*.042f,h*.12f);
            stripe.AddCubicBezier(new(x+w*.051f,h*.365f),new(x-w*.04f,h*.55f),new(x+w*.058f,h*.83f));
            stripe.EndFigure(CanvasFigureLoop.Open);
            using var geometry=CanvasGeometry.CreatePath(stripe);
            d.DrawGeometry(geometry, i%4==0 ? Color.FromArgb(108,43,78,88) : Color.FromArgb(91,247,255,255), i%4==0 ? 1.65f : 1f);
        }
        using var mark = new CanvasTextFormat{FontFamily="Segoe UI Variable Text",FontSize=11};
        d.DrawText("A T E L I E R   /   0 1", new Vector2(18,15), Ink, mark);
        for(int i=0;i<6;i++)d.DrawLine(20+i*9,h-22,20+i*9,h-22-(i%3==0?8:4),Ink,1);
        return scene;
    }

    private GlassSettings AtelierMaterial(GlassSettings material, bool regular) => material with {
        Tint = Math.Min(material.Tint, 70) + (regular ? 5 : 0),
        Blur = Math.Min(24, material.Blur * (regular ? 1.35 : .55)),
        Refraction = Math.Min(120, material.Refraction * (regular ? .78 : 1))
    };

    private void RenderAtelier(CanvasDrawingSession d, CanvasRenderTarget scene, float w, float h, GlassSettings material, bool regular, bool drawControls)
    {
        d.DrawImage(scene);
        var lens=AtelierLens(w,h);
        float r=Math.Min((float)material.Radius, (float)lens.Height*.45f);
        var optics=AtelierMaterial(material,regular);
        if(material.Enabled) DrawGlass(d,scene,lens,r,optics,w,h);
        else d.DrawRoundedRectangle(lens,r,r,Color.FromArgb(135,255,255,255),1);
        var dock=AtelierDock(w,h);
        if(material.Enabled)
        {
            var selected = new Rect(dock.X+(regular ? dock.Width/2 : 0),dock.Y,dock.Width/2,dock.Height);
            DrawGlass(d,scene,selected,22,optics with { Refraction=optics.Refraction*.62, Blur=2, Tint=25, Shine=80 },w,h);
        }
        d.DrawRoundedRectangle(dock,23,23,Color.FromArgb(220,255,255,255),1);
        if(drawControls)
        {
            using var f=new CanvasTextFormat{FontFamily="Segoe UI Variable Text",FontSize=14,
                FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,HorizontalAlignment=CanvasHorizontalAlignment.Center,
                VerticalAlignment=CanvasVerticalAlignment.Center};
            // Far above the underlying texture; labels stay legible in exports.
            d.FillRoundedRectangle(dock,23,23,Color.FromArgb(124,251,253,250));
            d.DrawText("Clear",new Rect(dock.X,dock.Y,dock.Width/2,dock.Height),Ink,f);
            d.DrawText("Regular",new Rect(dock.X+dock.Width/2,dock.Y,dock.Width/2,dock.Height),Ink,f);
        }
    }
}
