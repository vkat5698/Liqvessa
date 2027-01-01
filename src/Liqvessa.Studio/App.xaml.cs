using Microsoft.UI.Xaml;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

public partial class App : Application
{
    private Window? window;
    private Mutex? instance;
    private CancellationTokenSource? listener;

    public App()
    {
        UnhandledException += (_, args) => Log(args.Exception);
        InitializeComponent();
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            string[] requested=Environment.GetCommandLineArgs();
            bool safeLaunch=requested.Length==2&&requested[1]=="--safe";
            bool atelierCheck=requested.Length==3&&requested[1]=="--atelier-window-check"&&DeepUiScenarios.Allowed();
            if(requested.Length!=1&&!safeLaunch&&!atelierCheck){Exit();return;}
            int deepUi=Array.IndexOf(requested,"--deep-ui-scenarios");
            int supplemental=Array.IndexOf(requested,"--studio-regression-checks");
            int usability=Array.IndexOf(requested,"--usability-checks");
            int isolatedCheck=deepUi>=0?deepUi:supplemental>=0?supplemental:usability;
            if(isolatedCheck>=0&&!DeepUiScenarios.Allowed()){
                if(isolatedCheck+1<requested.Length)DeepUiScenarios.WriteDenied(requested[isolatedCheck+1]);
                Exit();return;
            }
            int resident=Array.IndexOf(requested,"--resident-checks");
            if(resident>=0&&(!MainWindow.ResidentChecksAllowed())){
                if(resident+1<requested.Length)File.WriteAllText(requested[resident+1],System.Text.Json.JsonSerializer.Serialize(new{ok=false,error="Resident checks require an unused isolated profile and disabled shell effects."}));
                Exit();return;
            }
            instance=new Mutex(false,StudioControl.PipeName+"-owner");
            bool first;try{first=instance.WaitOne(0);}catch(AbandonedMutexException){first=true;}
            if(!first){
                instance.Dispose();instance=null;
                if(!safeLaunch)await StudioControl.SendAsync("show",3000);
                if(safeLaunch){
                    var recovery=await RestoreFromLaunchAsync();
                    if(!recovery.Confirmed)ShowSafeDeliveryFailure(recovery.Message);
                }
                Exit();return;
            }
            var main = new MainWindow();
            window = main;
            if(usability>=0){
                if(usability+1>=requested.Length){Exit();return;}
                await UsabilityChecks.Run(main.ViewModel,requested[usability+1],(Microsoft.UI.Xaml.FrameworkElement)main.Content);
                Exit();return;
            }
            if(supplemental>=0){
                if(supplemental+1>=requested.Length){Exit();return;}
                await StudioRegressionChecks.Run(requested[supplemental+1]);
                Exit();return;
            }
            if(deepUi>=0){
                if(deepUi+1>=requested.Length){Exit();return;}
                await DeepUiScenarios.Run(main.ViewModel,requested[deepUi+1],(Microsoft.UI.Xaml.FrameworkElement)main.Content);
                Exit();return;
            }
            listener=new();
            _=StudioControl.ListenAsync(command=>main.DispatcherQueue.TryEnqueue(()=>{
                if(command=="exit")main.RequestFullExit();
                else {
                    main.ShowSettings();
                    if(command=="safe")_=main.ViewModel.EnterSafeModeAsync();
                }
            }),listener.Token);
            main.Closed+=(_,_)=>{listener.Cancel();instance?.ReleaseMutex();instance?.Dispose();instance=null;};
            string[] command = Environment.GetCommandLineArgs();
            int checks = Array.IndexOf(command, "--viewmodel-checks");
            if (checks >= 0 && checks + 1 < command.Length)
            {
                await ViewModelChecks.Run(main.ViewModel, command[checks + 1], (Microsoft.UI.Xaml.FrameworkElement)main.Content);
                Exit();
                return;
            }
            window.Activate();
            if(safeLaunch){
                main.ViewModel.NavigateCommand.Execute("recovery");
                var recovery=await RestoreFromLaunchAsync();
                if(!recovery.Confirmed){
                    Environment.ExitCode=1;
                    main.ViewModel.ReportError(SafeDeliveryFailure(recovery.Message));
                }
            }
        }
        catch (Exception error) { Log(error); throw; }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(nint window,string text,string caption,uint type);
    private static Task<RecoveryLaunch.Result> RestoreFromLaunchAsync() =>
        RecoveryLaunch.TryRestoreAsync(request=>ExistingAgentEditor.Send(request,safeStart:true));
    private static string SafeDeliveryFailure(string detail)=>
        $"Отключение эффектов не подтверждено. Проверьте штатный агент в настройках Liqvessa.\n\nEffects are NOT confirmed off. Check the existing Agent from Liqvessa settings.\n\n{detail}";
    private static void ShowSafeDeliveryFailure(string detail){
        var message=SafeDeliveryFailure(detail);
        Environment.ExitCode=1;Log(new IOException(message));MessageBoxW(0,message,"Liqvessa — восстановление / recovery",0x10010);
    }
    private static void Log(Exception error)
    {
        try
        {
            Directory.CreateDirectory(ExistingAgentEditor.DataRoot);
            File.AppendAllText(Path.Combine(ExistingAgentEditor.DataRoot, "studio.log"), $"{DateTimeOffset.Now:O} {error}\n");
            foreach (System.Collections.DictionaryEntry entry in error.Data)
                File.AppendAllText(Path.Combine(ExistingAgentEditor.DataRoot, "studio.log"), $"{entry.Key}: {entry.Value}\n");
        }
        catch { }
    }
}
