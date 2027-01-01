using System.Text.Json;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.Storage.Streams;

namespace Liqvessa.Studio;

public sealed partial class MainWindow
{
    private bool atelierCaptureStarted;
    private async Task CaptureAtelierWindows(string directory)
    {
        if(atelierCaptureStarted)return;
        atelierCaptureStarted=true;
        Directory.CreateDirectory(directory);
        try
        {
            if(!DeepUiScenarios.Allowed())throw new InvalidOperationException("Window diagnostic requires isolated data and disabled shell.");
            var saved=new Liqvessa.Core.ThemeProfile {Language="en",WindowRadius=12};
            var current=new Liqvessa.Core.ActiveState(true,saved with {Language="ru",WindowRadius=40});
            if(EditorStartupState.Merge(saved,current,true,false,true) is not {Language:"en",WindowRadius:40} ||
                EditorStartupState.Merge(saved,current,true,true,true).WindowRadius!=12)
                throw new InvalidOperationException("Applied state migration or editor draft precedence failed.");
            ViewModel.NavigateCommand.Execute("all");
            ViewModel.GlassEnabled=true;
            ViewModel.GlassRefraction=85;
            ViewModel.GlassBlur=3;
            ViewModel.GlassTint=8;
            ViewModel.GlassRadius=56;
            ViewModel.GlassShine=62;
            ViewModel.GlassAnimation=false;
            var evidence=new List<object>();
            foreach(var (name,w,h,compact) in new[] {("Atelier-window-wide",1250,825,false),("Atelier-window-compact",640,915,true)})
            {
                double dpi=Root.XamlRoot.RasterizationScale;
                AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Ceiling(w*dpi),(int)Math.Ceiling(h*dpi)));
                ViewModel.NavigateCommand.Execute("all");
                await Task.Delay(650);
                if(EnableAllCard.Visibility!=Visibility.Visible || MaterialCard.Visibility!=Visibility.Collapsed ||
                    EnableAllButton.ActualWidth<80 || DisableAllButton.ActualWidth<80 || PrismImage.ActualWidth<100)
                    throw new InvalidOperationException("Missing master action or overlapping material card.");
                int firstFrame=prismFrames;
                foreach(var page in new[]{"menus","all","later"}){
                if(page!="later")ViewModel.NavigateCommand.Execute(page);
                else await Task.Delay(1500);
                await Task.Delay(660);
                if((page!="menus")!=(PrismPose.ScaleX==1))throw new InvalidOperationException("Backdrop did not settle.");
                var overview=new RenderTargetBitmap();
                await overview.RenderAsync(Root);
                using(var pixels=DataReader.FromBuffer(await overview.GetPixelsAsync()))
                {
                    byte[] data=new byte[pixels.UnconsumedBufferLength];
                    pixels.ReadBytes(data);
                    using var frame=CanvasBitmap.CreateFromBytes(CanvasDevice.GetSharedDevice(),data,overview.PixelWidth,
                        overview.PixelHeight,DirectXPixelFormat.B8G8R8A8UIntNormalized,96,CanvasAlphaMode.Premultiplied);
                    await frame.SaveAsync(Path.Combine(directory,name+(page=="all"?"-overview.png":"-"+page+".png")),CanvasBitmapFileFormat.Png);
                }
                }
                if(prismFrames-firstFrame<5)throw new InvalidOperationException("No live frames: "+prismError);
                if(!compact&&Environment.GetEnvironmentVariable("LIQVESSA_RECORD_PRISM")=="1"){
                    using var output=File.Create(Path.Combine(directory,"prism.bgra"));
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    int frames=0;
                    while(clock.Elapsed.TotalSeconds<8){
                        var bitmap=new RenderTargetBitmap();
                        await bitmap.RenderAsync(Root,924,612);
                        using var clipReader=DataReader.FromBuffer(await bitmap.GetPixelsAsync());
                        var buffer=new byte[clipReader.UnconsumedBufferLength];
                        clipReader.ReadBytes(buffer);
                        await output.WriteAsync(buffer);
                        frames++;
                        await Task.Delay(12);
                        if(clock.Elapsed.TotalSeconds>=8)File.WriteAllText(Path.Combine(directory,"clip.json"),JsonSerializer.Serialize(new{bitmap.PixelWidth,bitmap.PixelHeight,frames,seconds=clock.Elapsed.TotalSeconds}));
                    }
                }
                if(!compact&&AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter){
                    presenter.Minimize();
                    await Task.Delay(450);
                    int paused=prismFrames;
                    await Task.Delay(350);
                    if(prismTimer.IsEnabled||prismFrames!=paused)throw new InvalidOperationException("Background still drawing while minimized");
                    presenter.Restore();
                    await Task.Delay(650);
                    if(prismFrames<=paused)throw new InvalidOperationException("Background did not restart");
                }
                if(!compact){
                    StylePreview.IsExpanded=true;
                    await Task.Delay(300);
                    for(int i=3;i<6;i++){
                        SamplePicker.SelectedIndex=i;
                        await Task.Delay(100);
                        if(ViewModel.ProfileName!=Liqvessa.Core.ThemeProfile.Presets[i].Name||ViewModel.WindowsRadius!=Liqvessa.Core.ThemeProfile.Presets[i].WindowRadius)
                            throw new InvalidOperationException("Preset preview failed");
                    }
                    if(Liqvessa.Runtime.AgentClient.IsRunning)throw new InvalidOperationException("Preview launched agent");
                    var sample=new RenderTargetBitmap();
                    await sample.RenderAsync(StylePreview);
                    using(var previewReader=DataReader.FromBuffer(await sample.GetPixelsAsync())){
                        var rgba=new byte[previewReader.UnconsumedBufferLength];
                        previewReader.ReadBytes(rgba);
                        using var preview=CanvasBitmap.CreateFromBytes(CanvasDevice.GetSharedDevice(),rgba,sample.PixelWidth,sample.PixelHeight,DirectXPixelFormat.B8G8R8A8UIntNormalized,96,CanvasAlphaMode.Premultiplied);
                        await preview.SaveAsync(Path.Combine(directory,"style.png"),CanvasBitmapFileFormat.Png);
                    }
                    StylePreview.IsExpanded=false;
                    ViewModel.NavigateCommand.Execute("settings");
                    await Task.Delay(350);
                    if(StudioThemePicker.SelectedItem is not string initial || string.IsNullOrWhiteSpace(initial))
                        throw new InvalidOperationException("Missing theme label");
                    foreach(int index in new[]{0,1,2,1}){
                        StudioThemePicker.SelectedIndex=index;
                        if(studioAppearance?.Choice!=(StudioThemeChoice)index)throw new InvalidOperationException("Theme selection failed");
                    }
                    ViewModel.LanguageCommand.Execute(null);
                    if(!Equals(StudioThemePicker.SelectedItem,ViewModel["AppearanceDark"]))throw new InvalidOperationException("Theme translation failed");
                    ViewModel.LanguageCommand.Execute(null);
                    await Task.Delay(450);
                    var settings=new RenderTargetBitmap();
                    await settings.RenderAsync(Root);
                    using(var settingPixels=DataReader.FromBuffer(await settings.GetPixelsAsync())){
                        var rgba=new byte[settingPixels.UnconsumedBufferLength];
                        settingPixels.ReadBytes(rgba);
                        using var preview=CanvasBitmap.CreateFromBytes(CanvasDevice.GetSharedDevice(),rgba,settings.PixelWidth,settings.PixelHeight,DirectXPixelFormat.B8G8R8A8UIntNormalized,96,CanvasAlphaMode.Premultiplied);
                        await preview.SaveAsync(Path.Combine(directory,"settings.png"),CanvasBitmapFileFormat.Png);
                    }
                    MotionSpeed.Value=0;
                    MotionIntensity.Value=55;
                    MotionAuto.IsOn=false;
                    await Task.Delay(600);
                    if(prismTimer.IsEnabled||PrismBackdrop.Opacity<.54||PrismBackdrop.Opacity>.56||!File.Exists(MotionPath))
                        throw new InvalidOperationException("Motion settings failed");
                    MotionSpeed.Value=100;MotionIntensity.Value=100;MotionAuto.IsOn=true;
                    prismFocused=false;UpdatePrismRate();
                    if(prismTimer.Interval.TotalMilliseconds<60)throw new InvalidOperationException("Inactive rate failed");
                    prismFocused=true;UpdatePrismRate();
                    if(!prismTimer.IsEnabled||prismTimer.Interval.TotalMilliseconds>50)throw new InvalidOperationException("Motion resume failed");
                }
                ViewModel.NavigateCommand.Execute("glass");
                await Task.Delay(600);
                if(Root.ActualWidth<100||GlassView.ActualWidth<90)throw new InvalidOperationException("Window not measured.");
                bool expectedGeometry=compact
                    ? AtelierRightColumn.Width.Value==0&&Grid.GetRow(AtelierInspector)==1
                    : AtelierRightColumn.Width.Value>0&&Grid.GetColumn(AtelierInspector)==1;
                if(!expectedGeometry)throw new InvalidOperationException("Unexpected inspector layout: "+name);
                var (active,keyboardFocusable)=GlassView.SelectAtelierForWindowCheck(compact);
                await Task.Delay(150);
                if(!active)throw new InvalidOperationException("Real Clear / Regular selection did not change.");
                var back=new RenderTargetBitmap();
                await back.RenderAsync(Root);
                int pw=back.PixelWidth,ph=back.PixelHeight;
                if(pw<200||ph<200)throw new InvalidOperationException("XAML bitmap unavailable.");
                using var reader=DataReader.FromBuffer(await back.GetPixelsAsync());
                byte[] bytes=new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(bytes);
                var device=CanvasDevice.GetSharedDevice();
                using var xaml=CanvasBitmap.CreateFromBytes(device,bytes,pw,ph,DirectXPixelFormat.B8G8R8A8UIntNormalized,96,CanvasAlphaMode.Premultiplied);
                using var result=new CanvasRenderTarget(device,pw,ph,96);
                using var stage=GlassView.RenderAtelierStageForWindowCheck(device,compact);
                var origin=GlassView.TransformToVisual(Root).TransformPoint(new Point(0,0));
                var area=new Rect(origin.X*pw/Root.ActualWidth,origin.Y*ph/Root.ActualHeight,
                    GlassView.ActualWidth*pw/Root.ActualWidth,GlassView.ActualHeight*ph/Root.ActualHeight);
                using(var draw=result.CreateDrawingSession())
                {
                    draw.Clear(Microsoft.UI.Colors.White);
                    draw.DrawImage(xaml);
                    using var clip=CanvasGeometry.CreateRoundedRectangle(draw,area,20,20);
                    using(draw.CreateLayer(1,clip))draw.DrawImage(stage,area,new Rect(0,0,stage.Size.Width,stage.Size.Height));
                }
                await result.SaveAsync(Path.Combine(directory,name+".png"),CanvasBitmapFileFormat.Png);
                evidence.Add(new{name,pw,ph,layoutDip=Root.ActualWidth,scale=dpi,prismFrames,expectedGeometry,active,keyboardFocusable});
            }
            File.WriteAllText(Path.Combine(directory,"window-check.json"),JsonSerializer.Serialize(new{ok=true,evidence}));
        }
        catch(Exception error)
        {
            File.WriteAllText(Path.Combine(directory,"window-check.json"),JsonSerializer.Serialize(new{ok=false,error=error.ToString()}));
        }
        finally { RequestFullExit(); }
    }
}
