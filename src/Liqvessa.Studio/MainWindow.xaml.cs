using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Composition.SystemBackdrops;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

public sealed partial class MainWindow : Window
{
    public StudioViewModel ViewModel { get; }
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool polling;
    private NativeSnapshot? ownOutline;
    private bool fullExit, hiding,sessionEnding;
    private SessionExitGuard? sessionGuard;
    public static bool ResidentChecksAllowed(){
        string? path=Environment.GetEnvironmentVariable("AURELIS_DATA_DIR");
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1"||string.IsNullOrWhiteSpace(path))return false;
        return Directory.Exists(path)&&!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AurelisStudio"),StringComparison.OrdinalIgnoreCase)&&!AgentClient.IsRunning;
    }
    public void ShowSettings(){if(fullExit)return;AppWindow.Show();Activate();_=ViewModel.RefreshStartupAsync();}
    public void RequestFullExit(){fullExit=true;statusTimer.Stop();Close();Application.Current.Exit();}
    private async Task HideToTrayAsync(){
        if(hiding||fullExit)return;hiding=true;
        try{
            var reply=await ExistingAgentEditor.Send(new("status"));
            if(!fullExit&&reply.TrayReady)AppWindow.Hide();
            else if(!fullExit)ViewModel.ReportError(ViewModel["TrayUnavailable"]);
        }catch(Exception error){ViewModel.ReportError(error.Message);}
        finally{hiding=false;}
    }
    public MainWindow()
    {
        InitializeComponent();
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "dev";
        Title = "Liqvessa " + version;
        VersionLabel.Text = version;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Liqvessa.ico"));
        ViewModel = new StudioViewModel(PickFile);
        Root.DataContext = ViewModel;
        InitPrismSettings();
        sessionGuard=new(WindowNative.GetWindowHandle(this),value=>sessionEnding=value);
        Closed+=(_,_)=>sessionGuard.Dispose();


        // The detached editor closes only its own window. The installed Agent is not stopped or relaunched.
        Root.Loaded+=async(_,_)=>{
            await ViewModel.RefreshStartupAsync();
            // No Agent starts on opening the detached editor.
        };
        statusTimer.Tick += async (_, _) => { try{ViewModel.RenewLocalWork();}catch(Exception error){LocalCaptureSession.End();ViewModel.ReportError(error.Message);}if (polling || !ViewModel.MonitorAgent) return; polling = true; try { await ViewModel.RefreshAgentAsync(); } finally { polling = false; } };
        // Deterministic IPC diagnostics own their server; background polling would steal requests.
        if(!Environment.GetCommandLineArgs().Any(arg=>arg is "--viewmodel-checks" or "--deep-ui-scenarios" or "--studio-regression-checks" or "--usability-checks"))statusTimer.Start();
        Closed += (_, _) => { fullExit=true;ReleasePrism();statusTimer.Stop();LocalCaptureSession.End();ViewModel.StopPreview();LiveView.Close();if(ownOutline is NativeSnapshot snapshot)NativeEngine.LiqvessaRestore(snapshot); };
        AppWindow.Changed+=(_,_)=>{UpdateOutline();PlayPrism();};
        Root.Loaded+=(_,_)=>PlayPrism();
        ViewModel.PropertyChanged += (_, _) => { UpdateGlass(); SyncThemeNames(); };
        ViewModel.SectionChanged += () => {
            ContentScroller.ChangeView(null,0,null,true);
            MovePrism();
            UpdateNavigation();
        };
        Root.ActualThemeChanged+=(_,_)=>UpdateNavigation();
        UpdateGlass();
        Activated += (_, args) =>
        {
            bool focused = args.WindowActivationState != WindowActivationState.Deactivated;
            prismFocused=focused;
            UpdatePrismRate();
            GlassView.SetActive(focused && ViewModel.GlassVisibility == Visibility.Visible);

        };
        GlassView.Ready += async (_, _) =>
        {
            string[] command = Environment.GetCommandLineArgs();
            int diagnostic = Array.IndexOf(command, "--glass-diagnostics");
            if (diagnostic >= 0 && diagnostic + 1 < command.Length)
            {
                try { ViewModel.Report(await GlassView.RunDiagnosticsAsync(command[diagnostic + 1])); }
                catch (Exception error) { ViewModel.ReportError(error.ToString()); }
                finally { if (command.Contains("--exit-after-diagnostics")) Application.Current.Exit(); }
            }
        };
        if (Environment.GetCommandLineArgs().Contains("--glass-diagnostics")) ViewModel.NavigateCommand.Execute("glass");
        if(Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()){
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleRegion); }
        InitializeStudioAppearance();
        var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
        var area = display?.WorkArea;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(Math.Min(1270, Math.Max(400, (area?.Width ?? 1300) - 24)),
            Math.Min(860, Math.Max(360, (area?.Height ?? 900) - 24))));
        Root.SizeChanged += (_, e) => {
            PrismBackdrop.Clip=new RectangleGeometry{Rect=new Windows.Foundation.Rect(0,0,e.NewSize.Width,e.NewSize.Height)};
            bool compact=e.NewSize.Width<930;
            RailWidth.Width=new GridLength(compact?64:232);
            BrandLabel.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            VersionLabel.Visibility=BrandLabel.Visibility;
            UpdateNavigation();
            MasterActions.Orientation=e.NewSize.Width<460?Microsoft.UI.Xaml.Controls.Orientation.Vertical:Microsoft.UI.Xaml.Controls.Orientation.Horizontal;
            var narrow = e.NewSize.Width < 1040;
            AtelierRightColumn.Width = narrow ? new GridLength(0) : new GridLength(270);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(AtelierInspector, narrow ? 0 : 1);
            Microsoft.UI.Xaml.Controls.Grid.SetRow(AtelierInspector, narrow ? 1 : 0);
            WindowRightColumn.Width = narrow || WindowsCompatibility.Windows10 ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(WindowPreviewPanel, narrow ? 0 : 1);
            Microsoft.UI.Xaml.Controls.Grid.SetRow(WindowPreviewPanel, narrow ? 1 : 0);
            GlassView.Height = narrow ? 388 : 485;
            AtelierContent.Margin = narrow ? new Thickness(12,13,12,17) : new Thickness(24,16,24,24);
            WindowActions.Orientation=e.NewSize.Width<830?Microsoft.UI.Xaml.Controls.Orientation.Vertical:Microsoft.UI.Xaml.Controls.Orientation.Horizontal;
            bool stacked=e.NewSize.Width<690;
            ValuesLabel.Visibility=stacked||WindowsCompatibility.Windows10?Visibility.Collapsed:Visibility.Visible;
            SurfaceRightColumn.Width=stacked?new GridLength(0):new GridLength(1,GridUnitType.Star);
            SurfaceGrid.RowSpacing=stacked?10:12;
            for(int i=0;i<SurfaceGrid.Children.Count;i++){
                var child=(FrameworkElement)SurfaceGrid.Children[i];
                Microsoft.UI.Xaml.Controls.Grid.SetColumn(child,stacked?0:i%2);
                Microsoft.UI.Xaml.Controls.Grid.SetRow(child,stacked?i:i/2);
            }
            Microsoft.UI.Xaml.Controls.Grid.SetColumn(ProfileActions,stacked?0:1);
            Microsoft.UI.Xaml.Controls.Grid.SetRow(ProfileActions,stacked?1:0);
        };
        if (Environment.GetCommandLineArgs().Contains("--atelier-preview"))
            ViewModel.NavigateCommand.Execute("glass");
        var arguments=Environment.GetCommandLineArgs();
        int atelierCheck=Array.IndexOf(arguments,"--atelier-window-check");
        if(atelierCheck>=0&&atelierCheck+1<arguments.Length&&DeepUiScenarios.Allowed())
            Root.Loaded+=async (_,_)=>await CaptureAtelierWindows(arguments[atelierCheck+1]);
        int liveCheck=Array.IndexOf(arguments,"--live-material-checks");
        if(liveCheck>=0&&liveCheck+1<arguments.Length)Root.Loaded+=async(_,_)=>await CheckLiveMaterial(arguments[liveCheck+1]);
        int captureCheck=Array.IndexOf(arguments,"--capture-safe-checks");
        if(captureCheck>=0&&captureCheck+1<arguments.Length)Root.Loaded+=async(_,_)=>await CheckCaptureSafety(arguments[captureCheck+1]);
        int startupCheck=Array.IndexOf(arguments,"--local-startup-checks");
        int resident=Array.IndexOf(arguments,"--resident-checks");
        if(resident>=0&&resident+1<arguments.Length)Root.Loaded+=async(_,_)=>await CheckResident(arguments[resident+1]);
        if(arguments.Contains("--local-live")||startupCheck>=0){
            bool started=false;
            Root.Loaded+=(_,_)=>{
                if(started)return;started=true;
                // Apply only after the first XAML loading transaction has ended.
                DispatcherQueue.TryEnqueue(async()=>{
                    try{
                        if(startupCheck>=0&&(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1"||string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR"))))throw new InvalidOperationException("Startup checks require an isolated data directory.");
                        await ViewModel.EnableLocalLiveAsync();
                        if(startupCheck>=0&&startupCheck+1<arguments.Length){
                            await Task.Delay(1500);
                            bool visible=GetWindowDisplayAffinity(WindowNative.GetWindowHandle(this),out uint affinity)&&affinity==0;
                            bool ok=LocalCaptureSession.IsConfirmed&&ViewModel.LiveMaterial&&visible;
                            File.WriteAllText(arguments[startupCheck+1],System.Text.Json.JsonSerializer.Serialize(new{ok,affinity,localConfirmed=LocalCaptureSession.IsConfirmed,live=ViewModel.LiveMaterial}));
                            LocalCaptureSession.End();await ExistingAgentEditor.Send(new("stop"));Application.Current.Exit();
                        }
                    }catch(Exception error){ViewModel.ReportError(error.ToString());if(startupCheck>=0&&startupCheck+1<arguments.Length){File.WriteAllText(arguments[startupCheck+1],System.Text.Json.JsonSerializer.Serialize(new{ok=false,error=error.ToString()}));Application.Current.Exit();}}
                });
            };
        }
    }

    private void UpdateNavigation()
    {
        bool compact=RailWidth.Width.Value<100;
        foreach(var button in NavRail.Children.OfType<Microsoft.UI.Xaml.Controls.Button>())
        {
            var content=(Microsoft.UI.Xaml.Controls.StackPanel)button.Content;
            content.Children[1].Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            bool selected=Equals(button.CommandParameter,ViewModel.Section);
            if(selected)button.Background=(Brush)Application.Current.Resources["AtelierPillBrush"];
            else button.ClearValue(Microsoft.UI.Xaml.Controls.Control.BackgroundProperty);
            button.FontWeight=selected?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private async Task CheckResident(string output){
        var passed=new List<string>();
        System.Diagnostics.Process? ownedAgent=null;
        bool isolated=false;
        void Check(bool value,string description){if(!value)throw new InvalidOperationException(description);passed.Add(description);}
        async Task Wait(Func<bool> value){var until=DateTime.UtcNow.AddSeconds(8);while(!value()&&DateTime.UtcNow<until)await Task.Delay(25);Check(value(),"resident state reached");}
        try{
            if(!ResidentChecksAllowed())throw new InvalidOperationException("Resident checks require an unused, non-production profile directory.");
            isolated=true;
            ownedAgent=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Liqvessa.Agent.exe"),"--serve"){UseShellExecute=false,CreateNoWindow=true})??throw new IOException("Cannot start owned test agent.");
            var reply=await ExistingAgentEditor.Send(new("status"),start:false);Check(!ownedAgent.HasExited&&reply.TrayReady,"native agent tray icon registered");
            ViewModel.LocalWorkConfirmed=true;
            PostNativeMessage(WindowNative.GetWindowHandle(this),0x10,0,0);await Wait(()=>!AppWindow.IsVisible);Check(LocalCaptureSession.IsConfirmed,"close hides settings and retains local confirmation");
            await Task.Delay(22000);Check(LocalCaptureSession.IsConfirmed,"hidden settings renew local confirmation beyond lease lifetime");
            using(var second=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Liqvessa.Studio.exe")){UseShellExecute=false,CreateNoWindow=true})??throw new IOException("Cannot test second launch")){
                await second.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token);Check(second.ExitCode==0,"second launch redirects to existing settings instance");
            }
            await Wait(()=>AppWindow.IsVisible);
            await ViewModel.RefreshStartupAsync();bool before=ViewModel.StartupEnabled;ViewModel.StartupEnabled=!before;
            await Wait(()=>!ViewModel.StartupBusy);Check(ViewModel.StartupEnabled!=before,"startup switch changes isolated registration state");
            File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=true,passed}));
        }catch(Exception error){File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=false,passed,error=error.ToString()}));}
        finally{if(isolated&&ownedAgent is not null&&!ownedAgent.HasExited){LocalCaptureSession.End();try{await ExistingAgentEditor.Send(new("stop"),start:false);}catch{}}ownedAgent?.Dispose();RequestFullExit();}
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool GetWindowDisplayAffinity(nint window,out uint affinity);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="PostMessageW")]private static extern bool PostNativeMessage(nint window,uint message,nuint w,nint l);
    private async Task CheckCaptureSafety(string output){
        try{
            if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1"||string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))throw new InvalidOperationException("An isolated data directory is required.");
            var handle=WindowNative.GetWindowHandle(this);
            if(!GetWindowDisplayAffinity(handle,out uint before))throw new InvalidOperationException("Cannot read initial capture affinity.");
            ViewModel.LocalWorkConfirmed=true;ViewModel.LiveMaterial=true;
            await Task.Delay(500);
            if(!GetWindowDisplayAffinity(handle,out uint after)||after!=before||after!=0||LiveView.Frames!=0)throw new InvalidOperationException("The control application became capture-excluded.");
            File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=true,affinity=after,frames=LiveView.Frames,externalLiveRequested=ViewModel.LiveMaterial}));
        }catch(Exception e){File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=false,error=e.ToString()}));}
        finally{ViewModel.LiveMaterial=false;Application.Current.Exit();}
    }
    [System.Runtime.InteropServices.DllImport("Liqvessa.GlassRender.dll",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]private static extern int LiqvessaGlassTestXaml(nint target);
    private async Task CheckLiveMaterial(string output){
        var handle=WindowNative.GetWindowHandle(this);GetWindowDisplayAffinity(handle,out uint before);
        try{
            if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1"||string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))throw new InvalidOperationException("An isolated data directory is required.");
            ViewModel.LocalWorkConfirmed=true;ViewModel.MaterialModeIndex=0;ViewModel.LiveMaterial=true;
            LiveView.Configure(handle,ViewModel.MaterialConfiguration,8,30,"#202331");
            async Task WaitForFrames(int target){var end=DateTime.UtcNow.AddSeconds(12);while(LiveView.Frames<target&&DateTime.UtcNow<end)await Task.Delay(50);if(LiveView.Frames<target)throw new InvalidOperationException("Live renderer did not present frames: "+LiveView.Status);}
            await WaitForFrames(4);int clear=LiveView.Frames;GetWindowDisplayAffinity(handle,out uint during);
            ViewModel.MaterialModeIndex=1;LiveView.Configure(handle,ViewModel.MaterialConfiguration,8,30,"#202331");await WaitForFrames(clear+4);int regular=LiveView.Frames-clear;
            nint native=WinRT.MarshalInspectable<Microsoft.UI.Xaml.UIElement>.FromManaged(Root);int xaml;
            try{xaml=LiqvessaGlassTestXaml(native);}finally{WinRT.MarshalInspectable<Microsoft.UI.Xaml.UIElement>.DisposeAbi(native);}
            if(xaml!=0)throw new InvalidOperationException("Native XAML image material failed: "+xaml);
            ViewModel.LiveMaterial=false;GetWindowDisplayAffinity(handle,out uint after);
            if(during!=0x11||before!=after)throw new InvalidOperationException("Capture-affinity restoration failed.");
            File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=true,clearFrames=clear,regularFrames=regular,nativeXaml=xaml,excludedDuringLive=during==0x11,restoredAffinity=before==after}));
        }catch(Exception e){File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(new{ok=false,error=e.ToString()}));}
        finally{ViewModel.LiveMaterial=false;Application.Current.Exit();}
    }

    private bool? acrylic;
    private void UpdateOutline(){
        if(ViewModel.CustomWindowRadius&&ownOutline is null){if(NativeEngine.LiqvessaCapture((ulong)WindowNative.GetWindowHandle(this),0x41555245,out var snapshot)==0)ownOutline=snapshot;}
        if(ownOutline is NativeSnapshot outline&&(outline.Style.Mask&64u)!=0)NativeEngine.LiqvessaRound(outline,ViewModel.CustomWindowRadius?(int)ViewModel.WindowsRadius:61);
    }
    private void UpdateGlass()
    {
        UpdateOutline();
        // The native window owns its outer contour; do not cut the background
        // a second time when the requested region radius is unsupported.
        // The control application must remain visible for remote access, screenshots
        // and remote recovery, including when external experimental capture is on.
        LiveView.Configure(WindowNative.GetWindowHandle(this),ViewModel.MaterialConfiguration with {Enabled=false},0,(int)(100-ViewModel.ExplorerTransparency),ViewModel.ExplorerTint);
        GlassView.Configure(ViewModel.GlassConfiguration, ViewModel.Language, ViewModel.GlassVisibility == Visibility.Visible);

        UpdateStudioBackdrop();
    }

    private readonly Storyboard prismMotion=new();
    private void MovePrism()
    {
        var (zoom,angle,x,y)=ViewModel.Section switch {
            "material" => (1.36,-7, .07,-.06),
            "glass" => (1.52,10,-.08,.06),
            "windows" => (1.32,5,.06,.05),
            "start" => (1.55,-12,.12,-.05),
            "taskbar" => (1.47,8,-.05,-.10),
            "menus" => (1.64,-5,-.13,.08),
            "recovery" => (1.27,4,-.04,.04),
            "settings" => (1.41,-6,.05,.09),
            _ => (1.0,0,0.0,0.0)
        };
        var p=PrismPose;
        var current=(p.ScaleX,p.Rotation,p.TranslateX,p.TranslateY,PrismImage.Opacity);
        prismMotion.Stop();
        prismMotion.Children.Clear();
        bool animate=new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        p.ScaleX=p.ScaleY=zoom;
        p.Rotation=angle;
        p.TranslateX=x*Root.ActualWidth;
        p.TranslateY=y*Root.ActualHeight;
        PrismImage.Opacity=ViewModel.Section=="all"?1:.56;
        if(!animate)return;
        void Tween(DependencyObject target,string property,double from,double to)
        {
            if(from==to)return;
            var tween=new DoubleAnimation {From=from,To=to,Duration=TimeSpan.FromMilliseconds(540),
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
            Storyboard.SetTarget(tween,target);
            Storyboard.SetTargetProperty(tween,property);
            prismMotion.Children.Add(tween);
        }
        Tween(p,"ScaleX",current.ScaleX,zoom);
        Tween(p,"ScaleY",current.ScaleX,zoom);
        Tween(p,"Rotation",current.Rotation,angle);
        Tween(p,"TranslateX",current.TranslateX,p.TranslateX);
        Tween(p,"TranslateY",current.TranslateY,p.TranslateY);
        Tween(PrismImage,"Opacity",current.Opacity,PrismImage.Opacity);
        if(prismMotion.Children.Count>0)prismMotion.Begin();
    }

    private void UpdateStudioBackdrop()
    {
        PrismBackdrop.Visibility=studioAppearance?.Current==StudioResolvedTheme.Contrast?Visibility.Collapsed:Visibility.Visible;
        PlayPrism();
        bool enabled = ViewModel.DesktopAcrylic && studioAppearance?.Current != StudioResolvedTheme.Contrast;
        if (acrylic == enabled) return;
        acrylic = enabled;
        bool supported = DesktopAcrylicController.IsSupported();
        SystemBackdrop = acrylic.Value && supported ? new DesktopAcrylicBackdrop() : null;
        AtelierPaper.Opacity = acrylic.Value && supported ? 0.88 : 1;
    }

    private void OnCenterGlass(object sender, RoutedEventArgs args) => GlassView.CenterGlass();

    private async Task<string?> PickFile(bool save)
    {
        nint handle = WindowNative.GetWindowHandle(this);
        if (save)
        {
            var picker = new FileSavePicker { SuggestedFileName = "Liqvessa-theme" };
            picker.FileTypeChoices.Add("Liqvessa JSON", new List<string> { ".json" });
            InitializeWithWindow.Initialize(picker, handle);
            return (await picker.PickSaveFileAsync())?.Path;
        }
        else
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, handle);
            return (await picker.PickSingleFileAsync())?.Path;
        }
    }
}
