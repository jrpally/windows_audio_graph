using System.Runtime.InteropServices;
using System.Diagnostics;

namespace AudioInspector;

public record ServiceReading(string Name,string State,uint? Pid,DateTime? StartUtc=null,string? ImagePath=null,string? Version=null,string? Publisher=null);
public record ProcessInfo(int Pid,int Parent,int Session,string Name,DateTime? StartUtc,string? CommandLine,string? ImagePath,bool ServiceChild);
public record ImageInfo(string Name,string Path,string? Version,string? Publisher,int Pid=0);
public record KernelName(string Type,string Name);
public record Ownership(int Pid,string Process,string Type,string Name);
public record Relation(string Endpoint,string Text);
public record SectionChange(DateTime TimeUtc,string Action,string Section);
public sealed class VendorSample {
    public DateTime TimeUtc {get;}=DateTime.UtcNow;
    public List<ProcessInfo> Tree {get;}=[];
    public List<ImageInfo> Modules {get;}=[];
    public List<ImageInfo> EffectFiles {get;}=[];
    public List<KernelName> Objects {get;}=[];
    public List<Ownership> Handles {get;}=[];
    public Dictionary<int,string> Coverage {get;}=[];
    public List<Relation> Relations {get;}=[];
    public List<FeatureResult> Features {get;}=[];
    public Dictionary<string,string> VirtualEvidence {get;}=new();
    public bool ProcessComplete {get;set;}
    public string? ServiceError {get;set;}
    public bool ServiceComplete {get;set;}
    public bool ModuleComplete {get;set;}
    public bool AccessDenied {get;set;}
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
    internal Dictionary<string,string?>? Paths {get;private set;}
    readonly List<SectionChange> changes=[];
    internal void Saved(VendorSample sample){
        Paths=sample.Services.ToDictionary(s=>s.Name,s=>s.ImagePath,StringComparer.OrdinalIgnoreCase);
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

