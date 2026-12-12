using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace AudioInspector;
public record Node(string Id,string Kind,string Name,string State,string Source,string Evidence);
public record Edge(string From,string To,string Relation);
public sealed class Snapshot {
    public DateTime StartedUtc {get;} = DateTime.UtcNow;
    public DateTime FinishedUtc {get;set;}
    public string OS {get;} = Environment.OSVersion.VersionString;
    public Dictionary<string,Node> Nodes {get;} = new();
    public List<Edge> Edges {get;} = new();
    public List<string> Problems {get;} = new();
    public void Add(Node node) => Nodes[node.Id]=node;
}
public static class Inventory {
    public static async Task<Snapshot> Read(CancellationToken cancellation){
        var result=new Snapshot();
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
                if(f[0]=="endpoint"){
                    string state=f[4] switch {"1"=>"Active","2"=>"Disabled","4"=>"Absent","8"=>"Unplugged",_=>"Unknown"};
                    result.Add(new(f[1],"Endpoint",f[2],state,"IMMDevice",f[3]+" · "+f[1]));
                    try { Effects(result,f[1],f[3]); } catch(Exception e){result.Problems.Add(f[2]+" · "+e.Message);}
                } else if(f[0]=="session"){
                    string session="session:"+f[2];
                    result.Add(new(session,"Session",f[4]+" session",f[4],"IAudioSessionControl2",f[2]));
                    result.Edges.Add(new(session,f[1],"Endpoint association"));
                    if(int.TryParse(f[3],out int pid)){
                        string name=pid==0?"System / PID 0":"PID "+pid;
                        if(pid>0)try {using var p=Process.GetProcessById(pid);name=p.ProcessName+" · "+pid;}catch(ArgumentException){} catch(System.ComponentModel.Win32Exception){}
                        var key="pid:"+pid;
                        result.Add(new(key,"Process",name,"Observed","GetProcessId",f[5]));
                        result.Edges.Add(new(key,session,f[5]));
                    }
                }
            }
            if(process.ExitCode!=0) result.Problems.Add("Collector exited with code "+process.ExitCode);
        } finally {if(!process.HasExited)process.Kill();}
        result.FinishedUtc=DateTime.UtcNow;
        return result;
    }
    static void Effects(Snapshot s,string endpoint,string flow){
        var suffix=endpoint[(endpoint.LastIndexOf('.')+1)..];
        if(!Guid.TryParse(suffix,out var device))return;
        using var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        string path=@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\"+flow+@"\"+device.ToString("B")+@"\FxProperties";
        using var fx=machine.OpenSubKey(path);
        if(fx==null)return;
        foreach(var property in fx.GetValueNames()){
            var pair=property.Split(',');
            if(pair.Length!=2 || !pair[0].Equals("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}",StringComparison.OrdinalIgnoreCase))continue;
            var slot=pair[1] switch {"1"=>"LFX","2"=>"GFX","5"=>"SFX","6"=>"MFX","7"=>"EFX","8"=>"Keyword SFX","9"=>"Keyword MFX","10"=>"Keyword EFX","11"=>"Offload SFX","12"=>"Offload MFX",_=>null};
            if(slot==null)continue;
            if(fx.GetValue(property) is not string raw || !Guid.TryParse(raw,out var clsid)){s.Problems.Add(path+" · Unsupported assignment encoding: "+property);continue;}
            string id=clsid.ToString("B");
            using var registration=machine.OpenSubKey(@"SOFTWARE\Classes\CLSID\"+id);
            using var server=registration?.OpenSubKey("InprocServer32");
            string? dll=server?.GetValue(null) as string;
            string name=registration?.GetValue(null) as string ?? Path.GetFileName(dll) ?? "Unnamed APO";
            string key=endpoint+"/"+slot+"/"+id;
            string evidence=path+" · "+property+" · "+id+" · "+(dll??"Machine COM server unavailable");
            string state="Configured";
            if(dll!=null && Path.IsPathFullyQualified(dll)){
                try{File.GetAttributes(dll);}
                catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){state="Missing DLL";s.Problems.Add(name+" · Registered DLL missing: "+dll+" · Verify driver installation. Activation unknown.");}
                catch(Exception e){s.Problems.Add(name+" · File check unavailable: "+e.Message);}
            }
            s.Add(new(key,"APO",slot+" · "+name,state,"FxProperties / machine COM (64-bit)",evidence));
            s.Edges.Add(new(key,endpoint,"Configured assignment"));
        }
    }
}
