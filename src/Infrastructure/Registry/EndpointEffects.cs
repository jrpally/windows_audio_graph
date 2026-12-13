using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace AudioInspector;
internal sealed class AudioHostModules {
    readonly Dictionary<string,int> files=new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<(string Path,int Pid)> Observed=[];
    readonly List<string> gaps=new();
    public static AudioHostModules Inspect(){
        var result=new AudioHostModules();
        var hosts=Process.GetProcessesByName("audiodg");
        if(hosts.Length==0)result.gaps.Add("no audio host observed");
        foreach(var host in hosts){
            using(host)try{
                foreach(ProcessModule module in host.Modules)
                    {result.files[Path.GetFullPath(module.FileName)]=host.Id;result.Observed.Add((module.FileName,host.Id));}
            }catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException){
                result.gaps.Add($"PID {host.Id}: {e.Message}. Elevation may help; protected hosts can remain inaccessible");
            }
        }
        return result;
    }
    internal Dictionary<string,int>? CompleteModules => gaps.Count==0?files:null;
    public string Status(string? dll){
        if(string.IsNullOrWhiteSpace(dll)||!Path.IsPathFullyQualified(dll))return "Unknown · registered DLL path unavailable";
        if(files.TryGetValue(Path.GetFullPath(dll),out var pid))return $"Loaded · audiodg PID {pid} (DLL only)";
        return gaps.Count>0?"Unknown · "+string.Join("; ",gaps):"Configured · DLL not observed in audiodg";
    }
}
internal static class EndpointEffects {
    const string Fx="{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}";
    const string Modes="{d3993a3f-99c2-4402-b5ec-a92a0367664b}";
    internal static int BaseSlot(int slot)=>slot is >=13 and <=20?slot-8:slot;
    static string[] Values(object? value)=>value switch{string s=>[s],string[] a=>a,_=>[]};
    internal static string Mode(string value)=>value.Trim('{','}').ToUpperInvariant() switch{
        "C18E2F7E-933D-4965-B7D1-1EEF228D2AF3"=>"Default","9E90EA20-B493-4FD1-A1A8-7E1361A956CF"=>"Raw",
        "B26FEB0D-EC94-477C-9494-D1AB8E753F6E"=>"Movie","4780004E-7133-41D8-8C74-660DADD2C0EE"=>"Media",
        "98951333-B9CD-48B1-A0A3-FF40682D73F7"=>"Communications","FC1CFC9B-B9D6-4CFA-B5E0-4BB2166878B2"=>"Speech",
        "9CF2A70B-F377-403B-BD6B-360863E0355C"=>"Notification",_=>value};
    static (string? Name,string? Dll,string Source) Resolve(RegistryKey classes,RegistryKey machine,string id){
        static (string? Name,string? Dll) Registration(RegistryKey root,string prefix,string id){
            using var cls=root.OpenSubKey(prefix+@"CLSID\"+id);
            using var apo=root.OpenSubKey(@"AudioEngine\AudioProcessingObjects\"+id);
            using var server=cls?.OpenSubKey("InprocServer32");
            return (apo?.GetValue("FriendlyName") as string??cls?.GetValue(null) as string??apo?.GetValue(null) as string,
                server?.GetValue(null) as string);
        }
        var primary=Registration(classes,"",id);
        if(primary.Dll!=null)return(primary.Name,primary.Dll,"HKCR");
        using var drivers=machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}");
        var candidates=new Dictionary<string,(string? Name,string Source)>(StringComparer.OrdinalIgnoreCase);
        foreach(var number in drivers?.GetSubKeyNames()??[]){
            if(!int.TryParse(number,out _))continue;
            using var driver=drivers!.OpenSubKey(number);
            if(driver==null)continue;
            var found=Registration(driver,@"Classes\",id);
            if(found.Dll!=null)candidates[found.Dll]=(found.Name,driver.Name);
        }
        if(candidates.Count==1){
            var entry=candidates.First();
            return(primary.Name??entry.Value.Name,entry.Key,entry.Value.Source);
        }
        return(primary.Name,null,candidates.Count==0?"No readable class registration":"Multiple driver-local servers · binding unknown");
    }
    internal static void IncludeRegistryEndpoints(Snapshot s,AudioHostModules hosts){
        using var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        foreach(string flow in new[]{"Render","Capture"}){
            using var root=machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\"+flow);
            foreach(string suffix in root?.GetSubKeyNames()??[]){
                if(!Guid.TryParse(suffix,out var guid))continue;
                string id=(flow=="Render"?"{0.0.0.00000000}.":"{0.0.1.00000000}.")+guid.ToString("B");
                if(s.Directions.Keys.Contains(id,StringComparer.OrdinalIgnoreCase))continue;
                s.Directions[id]=flow;
                s.Add(new(id,"Endpoint",flow+" endpoint "+guid,"Unknown · registry only","MMDevices",root!.Name+"\\"+suffix));
                try{Read(s,id,flow,hosts);}catch(Exception e){s.Problems.Add(id+" · "+e.Message);}
            }
        }
    }
    internal static void Read(Snapshot s,string endpoint,string flow,AudioHostModules hosts){
        if(!Guid.TryParse(endpoint[(endpoint.LastIndexOf('.')+1)..],out var device))return;
        using var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        using var classes=RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot,RegistryView.Registry64);
        var path=@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\"+flow+@"\"+device.ToString("B")+@"\FxProperties";
        using var fx=machine.OpenSubKey(path);
        if(fx==null)return;
        if(fx.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5") is int flag){
            if(!s.Specifications.TryGetValue(endpoint,out var fields))s.Specifications[endpoint]=fields=new();
            fields["FxProperties Disable_SysFx"]=flag.ToString();
        }
        foreach(int slot in new[]{1,2}.Concat(Enumerable.Range(5,16))){
            int stage=BaseSlot(slot);
            var position=stage switch{1=>"LFX",2=>"GFX",5 or 8 or 11=>"SFX",6 or 9 or 12=>"MFX",_=>"EFX"};
            string branch=stage is 11 or 12?"Offload":stage is >=8 and <=10?"Keyword":"Software";
            var modes=Values(fx.GetValue($"{Modes},{stage}")).Select(Mode).ToArray();
            var value=fx.GetValue($"{Fx},{slot}");
            var entries=Values(value);
            if(value!=null && entries.Length==0)s.Problems.Add($"{endpoint} · unreadable or empty effect property {slot}");
            for(int i=0;i<entries.Length;i++){
                if(!Guid.TryParse(entries[i],out var clsid)){s.Problems.Add($"{endpoint} · invalid effect class in slot {slot}");continue;}
                var id=clsid.ToString("B");
                var registration=Resolve(classes,machine,id);
                var dll=registration.Dll;
                if(dll!=null)dll=Environment.ExpandEnvironmentVariables(dll.Trim('"'));
                string name=registration.Name??Path.GetFileName(dll)??"Unknown name · "+id;
                var runtime=hosts.Status(dll);
                string key=$"{endpoint}/fx/{slot}/{i}/{id}";
                var form=slot>=13?"Composite":"Classic";
                s.Effects[key]=new(endpoint,position,branch,form,slot,id,name,dll,modes,runtime);
                var evidence=$"{registration.Source}\n{fx.Name} · slot {slot} · {id}\n{dll??"Unknown DLL · no HKCR InprocServer32"}\nSupported modes: {(modes.Length==0?"unknown · list absent":string.Join(", ",modes))}\n{runtime}";
                s.Add(new(key,"APO",name,runtime,"FxProperties / HKCR / audiodg modules",evidence));
                s.Edges.Add(new(key,endpoint,"Configured assignment"));
                if(runtime.StartsWith("Configured"))s.Problems.Add($"{name} · {endpoint} · configured but DLL not loaded at sample time; applicability unknown");
                if(dll!=null && Path.IsPathFullyQualified(dll))try{File.GetAttributes(dll);}
                catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){s.Problems.Add($"{name} · Registered DLL missing: {dll}");}
                catch(UnauthorizedAccessException){s.Problems.Add($"{name} · DLL file access denied");}
            }
        }
        foreach(int slot in Enumerable.Range(5,8)){
            var matches=s.Effects.Values.Where(a=>a.Endpoint==endpoint && BaseSlot(a.Slot)==slot).ToArray();
            if(matches.Select(a=>a.Form).Distinct().Count()>1)s.Problems.Add($"{endpoint} · slot {slot}: classic and composite both set; possible double processing");
            if(matches.Length==0 && Values(fx.GetValue($"{Modes},{slot}")).Length>0)s.Problems.Add($"{endpoint} · mode list {slot} has no effect class");
        }
    }
}

