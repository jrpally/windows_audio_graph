using System.Diagnostics;
using System.IO;
using System.Text;


namespace AudioInspector;
public static class Inventory {
    public static async Task<Snapshot> Read(CancellationToken cancellation){
        var result=new Snapshot();
        var endpoints=Task.Run(()=>ReadEndpoints(result,cancellation),cancellation);
        var services=Task.Run(()=>{
            try{SystemProbe.Inventory(result.Vendor);}
            catch(Exception e){result.Vendor.Errors.Add("Service and process inventory incomplete. "+e.Message);}
        },cancellation);
        await Task.WhenAll(endpoints,services).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        var hosts=await endpoints;
        var browser=Task.Run(()=>ChromeIndicators.Read(result),cancellation);
        try{VendorEvidence.Read(result,hosts);}catch(Exception e){result.Vendor.Errors.Add("Component inventory incomplete. "+e.Message);result.Problems.Add(result.Vendor.Errors.Last());}
        result.ChromeWindows=await browser.ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        Enhancements.Record(result);
        EffectAudit.Run(result);
        result.FinishedUtc=DateTime.UtcNow;
        return result;
    }

    static async Task<AudioHostModules> ReadEndpoints(Snapshot result,CancellationToken cancellation){
        var hosts=AudioHostModules.Inspect();
        result.HostDlls=hosts.CompleteModules;
        try{result.Plugins=PluginCatalog.Read();}
        catch(Exception e){result.Problems.Add("Could not check audio plugin registrations. "+e.Message);}
        using var process=new Process {StartInfo=new(Path.Combine(AppContext.BaseDirectory,"collector.exe")){
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,UseShellExecute=false,CreateNoWindow=true}};
        process.Start();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try {
            string output=await process.StandardOutput.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            foreach(var line in output.Split('\n',StringSplitOptions.RemoveEmptyEntries)){
                var f=line.TrimEnd('\r').Split('\t').Select(Uri.UnescapeDataString).ToArray();
                if(f[0]=="error"){result.Problems.Add(string.Join(" · ",f.Skip(1))); continue;}
                if(f.Length==4&&f[0]=="mediaTitle")result.MediaItems.Add(new(f[1],f[2],f[3]));
                if(f.Length==2&&f[0]=="player")result.PlayingMediaApps.Add(f[1]);
                if(f.Length==2&&f[0]=="players")result.PlayerStatus=f[1];
                if(f[0]=="spec" && f.Length==4){
                    if(!result.Specifications.TryGetValue(f[1],out var fields))result.Specifications[f[1]]=fields=new();
                    fields[f[2]]=f[3];
                }
                if(f[0]=="offload" && f.Length==3)result.Offload[f[1]]=f[2];
                if(f[0]=="endpoint"){
                    string state=f[4] switch {"1"=>"Active","2"=>"Disabled","4"=>"Absent","8"=>"Unplugged",_=>"Unknown"};
                    result.Directions[f[1]]=f[3];
                    result.Add(new(f[1],"Endpoint",f[2],state,"IMMDevice",f[3]+" · "+f[1]));
                    try { EndpointEffects.Read(result,f[1],f[3],hosts); } catch(Exception e){result.Problems.Add(f[2]+" · "+e.Message);}
                } else if(f[0]=="session"){
                    string session="session:"+f[2];
                    result.Add(new(session,"Session",f[4]+" session",f[4],"IAudioSessionControl2",f[2]));
                    result.Edges.Add(new(session,f[1],"Endpoint association"));
                    if(int.TryParse(f[3],out int pid)){
                        string name=pid==0?"System sounds":"PID "+pid;
                        if(pid>0)try {using var p=Process.GetProcessById(pid);name=p.ProcessName+" · "+pid;}catch(ArgumentException){} catch(System.ComponentModel.Win32Exception){}
                        var key="pid:"+pid;
                        result.Add(new(key,"Process",name,"Observed","GetProcessId",f[5]));
                        result.Edges.Add(new(key,session,f[5]));
                    }
                }
            }
            if(process.ExitCode!=0) result.Problems.Add("Collector exited with code "+process.ExitCode);
        } finally {if(!process.HasExited)process.Kill();}
        try{EndpointEffects.IncludeRegistryEndpoints(result,hosts);}catch(Exception e){result.Problems.Add("Endpoint registry inventory · "+e.Message);}
        return hosts;
    }
}
