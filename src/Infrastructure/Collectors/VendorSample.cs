using System.Runtime.InteropServices;
using System.Diagnostics;

namespace AudioInspector;

public record ServiceReading(string Name,string State,uint? Pid);
public record SectionChange(DateTime TimeUtc,string Action,string Section);
public record RadarState(bool? Service,bool? SoundRadar,bool? Realtime){
    public bool Missing=>Service==true && (SoundRadar==false || Realtime==false);
}

public sealed class VendorSample {
    public DateTime TimeUtc {get;}=DateTime.UtcNow;
    public List<string> Sections {get;}=[];
    public List<string> Errors {get;}=[];
    public List<ServiceReading> Services {get;}=[];
    public List<string> Processes {get;}=[];
    public Dictionary<string,RadarState> Radar {get;}=new();
    public string[]? PreviousSections {get;set;}
    public string[]? LastExportSections {get;set;}
    public IEnumerable<string>? AddedSinceExport=>LastExportSections==null || Errors.Count>0?null:Sections.Except(LastExportSections);
    public IEnumerable<string>? RemovedSinceExport=>LastExportSections==null || Errors.Count>0?null:LastExportSections.Except(Sections);
    public List<SectionChange> Changes {get;set;}=[];
    public IEnumerable<string> Findings=>Radar.Where(p=>p.Value.Missing)
        .Select(p=>"RADAR-001: radar sections missing while the service runs · "+p.Key);

    internal RadarState Check(string id){
        var service=Services.FirstOrDefault(x=>x.Name.Equals("DolbyDAXAPI",StringComparison.OrdinalIgnoreCase));
        bool? running=service?.State switch{"Running"=>true,null or "Unknown"=>null,_=>false};
        bool? Present(Func<string,bool> match)=>Sections.Any(match)?true:Errors.Count==0?false:null;
        var suffix=id[(id.LastIndexOf('.')+1)..];
        return new(running,Present(n=>n.EndsWith("-SOUND-RADAR",StringComparison.OrdinalIgnoreCase)),
            Present(n=>new[]{id,suffix,"{"+id+"}"}.Any(key=>System.IO.Path.GetFileName(n).Equals($"MAPPING-FILE-{key}_REALTIME_HT",StringComparison.OrdinalIgnoreCase))));
    }
}

internal sealed class SectionHistory {
    string[]? previous,exported;
    readonly List<SectionChange> changes=[];
    internal void Saved(VendorSample sample){
        if(sample.Errors.Count==0)exported=sample.Sections.ToArray();
    }
    internal void Update(VendorSample sample){
        sample.PreviousSections=previous;
        sample.LastExportSections=exported;
        if(sample.Errors.Count==0){
            if(previous!=null){
                foreach(var name in sample.Sections.Except(previous))changes.Insert(0,new(sample.TimeUtc,"Appeared",name));
                foreach(var name in previous.Except(sample.Sections))changes.Insert(0,new(sample.TimeUtc,"Disappeared",name));
                if(changes.Count>200)changes.RemoveRange(200,changes.Count-200);
            }
            previous=sample.Sections.ToArray();
        }
        sample.Changes=[..changes];
    }
}

internal static class ServiceProbe {
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr OpenSCManager(string? machine,string? database,uint access);
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr OpenService(IntPtr manager,string name,uint access);
    [DllImport("advapi32")]
    static extern bool QueryServiceStatusEx(IntPtr service,int level,[Out] uint[] data,int size,out int needed);
    [DllImport("advapi32")]
    static extern bool CloseServiceHandle(IntPtr handle);

    internal static ServiceReading Read(string name){
        var manager=OpenSCManager(null,null,1);
        if(manager==IntPtr.Zero)return new(name,"Unknown",null);
        try{
            var service=OpenService(manager,name,4);
            if(service==IntPtr.Zero)return new(name,Marshal.GetLastWin32Error()==1060?"Absent":"Unknown",null);
            try{
                var data=new uint[9];
                if(!QueryServiceStatusEx(service,0,data,36,out _))return new(name,"Unknown",null);
                string[] states=["Unknown","Stopped","Starting","Stopping","Running","Resuming","Pausing","Paused"];
                return new(name,states[data[1]],data[7]==0?null:data[7]);
            }finally{CloseServiceHandle(service);}
        }finally{CloseServiceHandle(manager);}
    }
}
