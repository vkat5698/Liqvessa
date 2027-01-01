using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.Win32.SafeHandles;

namespace Liqvessa.Studio;

// Supplemental regressions: deliberately outside UI001–064 / the 192-case audit.
internal static class StudioRegressionChecks
{
    private sealed record Result(string Id,string Name,bool Pass,string Evidence,string? Error,long DurationMs);
    private static readonly ThemeProfile Seed=new(){Language="en",Scope="userWindows",WindowGlass=new(){Enabled=true,Opacity=51,TintColor="#135724"}};
    internal static async Task Run(string output)
    {
        if(!DeepUiScenarios.Allowed())throw new InvalidOperationException("Supplemental Studio checks require isolated data and disabled shell effects.");
        string root=ProfileStore.Root;Directory.CreateDirectory(root);
        using var owner=new FileStream(Path.Combine(root,"studio-regression-fixture.owner"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        var results=new List<Result>();
        async Task Case(string id,string name,Func<List<string>,Task> action)
        {
            var notes=new List<string>();var watch=Stopwatch.StartNew();bool pass=false;string? error=null;
            string data=Path.GetFullPath(Path.Combine(root,id));
            if(!data.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||Directory.Exists(data))throw new IOException("New owned fixture required.");
            Directory.CreateDirectory(data);Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",data);
            try{await action(notes);pass=true;}catch(Exception ex){error=ex.ToString();notes.Add("FAIL "+ex.Message);}
            finally{
                LocalCaptureSession.End();Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",root);
                results.Add(new(id,name,pass,string.Join("\n",notes),error,watch.ElapsedMilliseconds));
                File.WriteAllText(output,JsonSerializer.Serialize(new{suite="StudioSupplemental",outside192=true,ok=results.Count==4&&results.All(r=>r.Pass),scenarios=results},ProfileStore.Json));
            }
        }
        await Case("SUP001","Rejected Apply cancels a preview already queued at the command gate",notes=>OpacityRace(notes,false));
        await Case("SUP002","Lost Apply reply cancels a preview already queued at the command gate",notes=>OpacityRace(notes,true));
        await Case("SUP003","Oplock-controlled growth cannot bypass the Studio active-state byte limit",SnapshotGrowth);
        await Case("SUP004","Studio accepts exactly 131072 bytes and rejects 131073 bytes",notes=>{
            string path=Path.Combine(ProfileStore.Root,"active.json");File.WriteAllBytes(path,PaddedState(131072));
            var exact=EditorStartupState.ReadActive(path);Require(exact.Enabled&&exact.Profile.WindowGlass.Opacity==51,"131072-byte valid state is accepted",notes);
            File.WriteAllBytes(path,PaddedState(131073));bool rejected=false;try{EditorStartupState.ReadActive(path);}catch(InvalidDataException ex){rejected=true;notes.Add(ex.Message);}
            Require(rejected,"131073-byte valid state is rejected before parsing",notes);return Task.CompletedTask;
        });
    }
    private static void Require(bool value,string message,List<string> notes){notes.Add((value?"PASS ":"FAIL ")+message);if(!value)throw new InvalidOperationException(message);}
    private static async Task Idle(StudioViewModel vm)
    {
        var until=DateTime.UtcNow.AddSeconds(8);while(vm.IsBusy&&DateTime.UtcNow<until)await Task.Delay(10);
        if(vm.IsBusy)throw new TimeoutException("Studio command did not finish.");await Task.Delay(25);
    }
    private static async Task Reply(NamedPipeServerStream pipe,AgentReply reply)
    {
        using var writer=new StreamWriter(pipe,new UTF8Encoding(false),1024,true){AutoFlush=true};await writer.WriteLineAsync(JsonSerializer.Serialize(reply,AgentClient.WireJson));
    }
    private static NamedPipeServerStream Server()=>new(AgentClient.PipeName,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    private static async Task<AgentRequest> Receive(NamedPipeServerStream pipe,CancellationToken cancel)
    {
        await pipe.WaitForConnectionAsync(cancel);using var reader=new StreamReader(pipe,Encoding.UTF8,false,1024,true);
        return JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync(cancel))!,AgentClient.WireJson)!;
    }
    private static async Task<AgentRequest> Exchange(StudioViewModel vm,ICommand command)
    {
        using var pipe=Server();using var timeout=new CancellationTokenSource(5000);var incoming=Receive(pipe,timeout.Token);command.Execute(null);var sent=await incoming;
        ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,sent.Profile!),ProfileStore.Json));
        await Reply(pipe,new(true,"Initial Windows apply accepted",Enabled:true));await Idle(vm);return sent;
    }
    private static async Task OpacityRace(List<string> notes,bool lost)
    {
        ProfileStore.Write(Path.Combine(ProfileStore.Root,"profile.json"),Seed);
        var vm=new StudioViewModel(_=>Task.FromResult<string?>(null));
        try{
            await Exchange(vm,vm.ApplyWindowGlassCommand);
            vm.ExplorerTransparency=72;
            using var apply=Server();using var receiveTimeout=new CancellationTokenSource(5000);var applying=Receive(apply,receiveTimeout.Token);
            vm.NavigateCommand.Execute("start");vm.ApplyShellCommand.Execute(null);var sent=await applying;
            notes.Add("Held real section Apply IPC: "+sent.Command+"; preview requested density=28.");
            await Task.Delay(450); // The earlier 300 ms continuation can now reach the held semaphore.
            var confirmed=typeof(StudioViewModel).GetField("acceptedProfile",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(vm);
            var preview=typeof(StudioViewModel).GetField("opacityPreview",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(vm);
            notes.Add("At held Apply boundary: accepted snapshot null="+(confirmed is null)+"; preview token present="+(preview is not null));
            using var trailing=Server();using var trailingTimeout=new CancellationTokenSource(1000);var queued=Receive(trailing,trailingTimeout.Token);
            if(lost){using var writer=new StreamWriter(apply,new UTF8Encoding(false),1024,true){AutoFlush=true};await writer.WriteLineAsync("");}
            else await Reply(apply,new(false,"Injected section Apply rejection",Enabled:true));
            await Idle(vm);string applyError=vm.OperationError;notes.Add("Error after Apply: "+applyError);
            AgentRequest? unexpected=null;
            try{unexpected=await queued;}catch(OperationCanceledException){notes.Add("No trailing opacity request in 1000 ms bounded observation.");}
            if(unexpected is not null){
                notes.Add("UNEXPECTED real IPC after failed Apply: "+JsonSerializer.Serialize(unexpected,AgentClient.WireJson));
                await Reply(trailing,new(true,"Opacity accepted despite failed Apply",Enabled:true));
                await Task.Delay(100);notes.Add("Error after unexpected opacity reply: "+vm.OperationError);
            }
            Require(unexpected is null,"No opacity IPC may escape after Apply invalidates its accepted snapshot",notes);
            Require(vm.HasOperationError&&vm.OperationError==applyError,"Useful Apply error is preserved without a null-reference replacement",notes);
            Require(!vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Unconfirmed Apply has no accepted opacity indication",notes);
        }finally{vm.StopPreview();await Idle(vm);}
    }
    private static byte[] PaddedState(int length)
    {
        var json=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new ActiveState(true,Seed),ProfileStore.Json));
        if(json.Length>length)throw new ArgumentOutOfRangeException(nameof(length));var bytes=new byte[length];json.CopyTo(bytes,0);bytes.AsSpan(json.Length).Fill(0x20);return bytes;
    }
    private static async Task SnapshotGrowth(List<string> notes)
    {
        string path=Path.Combine(ProfileStore.Root,"active.json");File.WriteAllBytes(path,PaddedState(2048));
        using var oplock=new GrowthOplock(path);
        var reading=Task.Run(()=>{try{return (State:EditorStartupState.ReadActive(path),Error:(Exception?)null);}catch(Exception ex){return (State:(ActiveState?)null,Error:ex);}});
        if(!await Task.Run(()=>oplock.WaitForRead(5000))){oplock.Close();var early=await reading;throw new IOException("Controlled oplock read interception did not occur. Reader: "+early.Error);}
        notes.Add("Batch oplock intercepted the reader's data open; initial file length=2048 bytes. No timing stress loop used.");
        oplock.Grow(PaddedState(131073));notes.Add("Owned writer grew the same file to 131073 bytes before acknowledging the pending read open.");
        oplock.Close();var result=await reading.WaitAsync(TimeSpan.FromSeconds(5));
        notes.Add(result.Error is null?"Reader ACCEPTED oversized state; enabled="+result.State!.Enabled:"Reader rejected: "+result.Error.GetType().Name+": "+result.Error.Message);
        Require(result.Error is InvalidDataException,"Length check must observe the same opened snapshot as the subsequent read",notes);
    }

    // A real Windows batch oplock deterministically pauses the data open. The
    // old FileInfo.Length metadata lookup completes first without breaking it;
    // a same-stream reader pauses before checking Length and sees the new size.
    private sealed class GrowthOplock : IDisposable
    {
        private readonly SafeFileHandle file;
        private readonly EventWaitHandle broken=new(false,EventResetMode.ManualReset);
        private readonly nint overlapped;
        private bool closed;
        public GrowthOplock(string path)
        {
            file=CreateFile(path,0xC0000000,7,0,3,0x40000000,0);
            if(file.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            overlapped=Marshal.AllocHGlobal(Marshal.SizeOf<Overlapped>());
            Marshal.StructureToPtr(new Overlapped{Event=broken.SafeWaitHandle.DangerousGetHandle()},overlapped,false);
            bool immediate=DeviceIoControl(file,0x00090008,0,0,0,0,out _,overlapped);
            int error=Marshal.GetLastWin32Error();
            if(immediate||error!=997){Dispose();throw new IOException("Cannot establish controlled batch oplock; Win32="+error);}
        }
        public bool WaitForRead(int milliseconds)=>broken.WaitOne(milliseconds);
        public void Grow(byte[] bytes)
        {
            using var done=new EventWaitHandle(false,EventResetMode.ManualReset);
            nint operation=Marshal.AllocHGlobal(Marshal.SizeOf<Overlapped>());nint buffer=Marshal.AllocHGlobal(bytes.Length);
            try{
                Marshal.Copy(bytes,0,buffer,bytes.Length);Marshal.StructureToPtr(new Overlapped{Event=done.SafeWaitHandle.DangerousGetHandle()},operation,false);
                bool immediate=WriteFile(file,buffer,(uint)bytes.Length,out uint written,operation);int error=Marshal.GetLastWin32Error();
                if(!immediate&&(error!=997||!GetOverlappedResult(file,operation,out written,true)))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                if(written!=bytes.Length||!FlushFileBuffers(file))throw new IOException("Controlled growth write incomplete.");
            }finally{Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(operation);}
        }
        public void Close(){if(closed)return;closed=true;CancelIoEx(file,overlapped);GetOverlappedResult(file,overlapped,out _,true);file.Dispose();}
        public void Dispose(){Close();Marshal.FreeHGlobal(overlapped);broken.Dispose();}
        [StructLayout(LayoutKind.Sequential)]private struct Overlapped{public nint Internal,InternalHigh;public uint Offset,OffsetHigh;public nint Event;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="CreateFileW")]private static extern SafeFileHandle CreateFile(string path,uint access,uint share,nint security,uint disposition,uint flags,nint template);
        [DllImport("kernel32.dll",SetLastError=true)]private static extern bool DeviceIoControl(SafeFileHandle file,uint code,nint input,uint inputSize,nint output,uint outputSize,out uint returned,nint overlapped);
        [DllImport("kernel32.dll",SetLastError=true)]private static extern bool WriteFile(SafeFileHandle file,nint buffer,uint count,out uint written,nint overlapped);
        [DllImport("kernel32.dll",SetLastError=true)]private static extern bool GetOverlappedResult(SafeFileHandle file,nint overlapped,out uint count,bool wait);
        [DllImport("kernel32.dll",SetLastError=true)]private static extern bool FlushFileBuffers(SafeFileHandle file);
        [DllImport("kernel32.dll",SetLastError=true)]private static extern bool CancelIoEx(SafeFileHandle file,nint overlapped);
    }
}
