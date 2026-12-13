namespace AudioInspector;
public record Node(string Id,string Kind,string Name,string State,string Source,string Evidence);
public record Edge(string From,string To,string Relation);
public record Assignment(string Endpoint,string Stage,string PathType,string Form,int Slot,string Clsid,string Name,string? Dll,string[] Modes,string Runtime);
public sealed class Snapshot {
    [System.Text.Json.Serialization.JsonIgnore] public List<MediaItem> MediaItems {get;}=[];
    public List<string> PlayingMediaApps {get;}=[];
    public string PlayerStatus {get;set;}="Windows media controls unavailable";
    public ChromeWindow[] ChromeWindows {get;set;}=[];
    public BrowserSample? ChromeTabs {get;set;}
    public Dictionary<string,PluginRegistration>? Plugins {get;set;}
    public Dictionary<string,int>? HostDlls {get;set;}
    public Dictionary<string,Dictionary<string,string>> Specifications {get;}=new();
    public Dictionary<string,string> Offload {get;}=new();
    public VendorSample Vendor {get;set;}=new();
    public Dictionary<string,string> Directions {get;}=new();
    public Dictionary<string,Assignment> Effects {get;}=new();
    public List<string> VendorComponents {get;}=new();
    public DateTime StartedUtc {get;} = DateTime.UtcNow;
    public DateTime FinishedUtc {get;set;}
    public string OS {get;} = Environment.OSVersion.VersionString;
    public Dictionary<string,Node> Nodes {get;} = new();
    public List<Edge> Edges {get;} = new();
    public Dictionary<string,LibraryInfo> Libraries {get;}=new();
    public List<Finding> Diagnostics {get;}=new();
    public List<string> Problems {get;} = new();
    public void Add(Node node) => Nodes[node.Id]=node;
}
