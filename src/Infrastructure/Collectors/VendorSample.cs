using System.Runtime.InteropServices;
using System.Diagnostics;

namespace AudioInspector;

public record ServiceReading(string Name,string State,uint? Pid);
public record SectionChange(DateTime TimeUtc,string Action,string Section);
public sealed class VendorSample {
    public DateTime TimeUtc {get;}=DateTime.UtcNow;
    public List<string> Sections {get;}=[];
    public List<string> Errors {get;}=[];
    public List<ServiceReading> Services {get;}=[];
    public List<string> Processes {get;}=[];
    internal Dictionary<string,HashSet<string>> Matches {get;}=new();
    internal bool Related(string endpoint,string value)=>Matches.TryGetValue(endpoint,out var tokens) && tokens.Any(t=>value.Contains(t,StringComparison.OrdinalIgnoreCase));
    public string[]? PreviousSections {get;set;}
    public string[]? LastExportSections {get;set;}
    public IEnumerable<string>? AddedSinceExport=>LastExportSections==null || Errors.Count>0?null:Sections.Except(LastExportSections);
    public IEnumerable<string>? RemovedSinceExport=>LastExportSections==null || Errors.Count>0?null:LastExportSections.Except(Sections);
    public List<SectionChange> Changes {get;set;}=[];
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
