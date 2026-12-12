using System.Windows;

namespace AudioInspector;

internal record DiagramBox(string Id,string? EndpointId,string Title,string Detail,double X,double Y,double Width,double Height,string[] InventoryIds);
internal record DiagramLink(string From,string To,string Path,string Evidence,string? MeterId,bool UsesMeter,Point Start,Point End);
internal sealed class DiagramMap {
    readonly Dictionary<Point,string> ports=new();
    readonly List<DiagramBox> boxes=[];
    readonly List<Func<DiagramLink>> links=[];
    public string? Endpoint {get;set;}

    public void Box(double center,double top,double width,double height,string title,string detail,params string[] ids){
        string id="n"+boxes.Count;
        boxes.Add(new(id,Endpoint,title,detail,center-width/2,top,width,height,ids));
        foreach(double y in new[]{top,top+height/2,top+height})ports[new Point(center,y)]=id;
    }

    public void Port(Point port,Point card)=>ports[port]=ports[card];

    public void Link(Point start,Point end,string path,string evidence,string? meter,bool usesMeter,bool capture=false){
        if(capture)(start,end)=(end,start);
        links.Add(()=>new(ports[start],ports[end],path,evidence,meter,usesMeter,start,end));
    }

    internal IReadOnlyList<DiagramBox> Boxes=>boxes;
    internal DiagramLink[] Connections()=>links.Select(build=>build()).ToArray();

    public object Export(double width,double height)=>new{
        Width=width,Height=height,Units="WPF device-independent pixels",Nodes=boxes,Edges=Connections()
    };
}
