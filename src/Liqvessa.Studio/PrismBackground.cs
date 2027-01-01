using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using System.Numerics;

namespace Liqvessa.Studio;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer prismTimer=new(){Interval=TimeSpan.FromMilliseconds(33)};
    private readonly System.Diagnostics.Stopwatch prismClock=new();
    private readonly Windows.UI.ViewManagement.UISettings motionSettings=new();
    private PixelShaderEffect? prismShader;
    private int prismFrames;
    private bool prismFocused=true,slowFrames;
    private double sceneTime,previousTime,rateStart;
    private int samples;
    private sealed record Motion(int Speed,int Intensity,bool Auto);
    private static string MotionPath=>Path.Combine(ExistingAgentEditor.DataRoot,"motion.json");
    private readonly DispatcherTimer saveMotion=new(){Interval=TimeSpan.FromMilliseconds(350)};
    private void InitPrismSettings()
    {
        try{
            if(new FileInfo(MotionPath) is {Exists:true,Length:<1024} &&
               System.Text.Json.JsonSerializer.Deserialize<Motion>(File.ReadAllText(MotionPath)) is { Speed:>=0 and <=200,Intensity:>=0 and <=100 } m){
                MotionSpeed.Value=m.Speed;
                MotionIntensity.Value=m.Intensity;
                MotionAuto.IsOn=m.Auto;
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException){ViewModel.ReportError(e.Message);}
        MotionSpeed.ValueChanged+=(_,_)=>MotionChanged();
        MotionIntensity.ValueChanged+=(_,_)=>MotionChanged();
        MotionAuto.Toggled+=(_,_)=>MotionChanged();
        saveMotion.Tick+=(_,_)=>SaveMotion();
        PlayPrism();
    }
    private void MotionChanged()
    {
        saveMotion.Stop();
        saveMotion.Start();
        UpdatePrismRate();
        PlayPrism();
    }
    private void SaveMotion()
    {
        saveMotion.Stop();
        try{
            Directory.CreateDirectory(ExistingAgentEditor.DataRoot);
            var m=new Motion((int)MotionSpeed.Value,(int)MotionIntensity.Value,MotionAuto.IsOn);
            Liqvessa.Core.ProfileStore.AtomicWrite(MotionPath,System.Text.Json.JsonSerializer.Serialize(m));
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){ViewModel.ReportError(e.Message);}
    }
    private void UpdatePrismRate()
    {
        var ms=!MotionAuto.IsOn?33:!prismFocused?67:slowFrames?50:33;
        prismTimer.Interval=TimeSpan.FromMilliseconds(ms);
        samples=0;
        rateStart=prismClock.Elapsed.TotalSeconds;
    }
    private string? prismError;

    private void LoadPrism(CanvasControl sender,Microsoft.Graphics.Canvas.UI.CanvasCreateResourcesEventArgs args)
    {
        prismTimer.Tick-=TickPrism;
        prismTimer.Tick+=TickPrism;
        prismShader?.Dispose();
        prismShader=null;
        try{
            prismShader=new PixelShaderEffect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Assets","Prism.cso")));
            prismError=null;
        }catch(Exception e){prismError=e.Message;}
        PlayPrism();
    }

    private bool CanRenderBackground => AppWindow.IsVisible &&
        AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    private void PlayPrism()
    {
        if(fullExit)return;
        if(prismShader is null){prismTimer.Stop();prismClock.Stop();return;}
        bool enabled=motionSettings.AnimationsEnabled&&PrismBackdrop.Visibility==Visibility.Visible&&prismError is null;
        PrismBackdrop.Opacity=MotionIntensity.Value/100;
        PrismSurface.Opacity=enabled?1:0;
        bool play=enabled&&MotionSpeed.Value>0&&MotionIntensity.Value>0&&CanRenderBackground;
        if(play==prismTimer.IsEnabled)return;
        if(play){prismClock.Start();UpdatePrismRate();prismTimer.Start();}
        else{prismTimer.Stop();prismClock.Stop();}
    }

    private void TickPrism(object? sender,object args)
    {
        if(!CanRenderBackground || prismFrames%30==0)PlayPrism();
        if(prismTimer.IsEnabled)PrismSurface.Invalidate();
    }
    private void DrawPrism(CanvasControl sender,CanvasDrawEventArgs args)
    {
        if(fullExit || !CanRenderBackground || prismShader is null || prismError!=null ||
           sender.ActualWidth<1 || sender.ActualHeight<1)return;
        try{
            double now=prismClock.Elapsed.TotalSeconds;
            sceneTime+=Math.Min(.15,now-previousTime)*MotionSpeed.Value/100;
            previousTime=now;
            if(prismTimer.IsEnabled&&prismFocused&&MotionAuto.IsOn&&++samples>=45){
                double ms=(now-rateStart)*1000/samples;
                slowFrames=slowFrames?ms>54:ms>48;
                UpdatePrismRate();
            }
            float scale=sender.Dpi/96f;
            prismShader.Properties["Frame"]=new Vector4((float)sender.ActualWidth*scale,(float)sender.ActualHeight*scale,(float)sceneTime,0);
            args.DrawingSession.DrawImage(prismShader,Vector2.Zero,new Windows.Foundation.Rect(0,0,sender.ActualWidth,sender.ActualHeight));
            prismFrames++;
        }catch(Exception e){prismError=e.Message;PlayPrism();}
    }

    private void ReleasePrism()
    {
        if(saveMotion.IsEnabled)SaveMotion();
        prismTimer.Stop();
        prismTimer.Tick-=TickPrism;
        prismShader?.Dispose();
        prismShader=null;
        PrismSurface.RemoveFromVisualTree();
    }
}
