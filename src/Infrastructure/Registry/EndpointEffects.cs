using System.IO;
using Microsoft.Win32;
namespace AudioInspector;
internal static class EndpointEffects {
    internal static void Read(Snapshot s,string endpoint,string flow){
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

