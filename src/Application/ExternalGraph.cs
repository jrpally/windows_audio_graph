using System.Xml.Linq;

namespace AudioInspector;

internal record ExternalGraph(string Name,DiagramBox[] Boxes,DiagramLink[] Links){
    internal static ExternalGraph Capture(string name,DiagramMap diagram,Snapshot? sample){
        var boxes=diagram.Positioned();
        if(sample!=null){
            for(int i=0;i<boxes.Length;i++){
                var b=boxes[i];
                var effects=b.InventoryIds.Select(id=>sample.Effects.GetValueOrDefault(id)).OfType<Assignment>()
                    .Select(a=>$"{a.Name} · slot {a.Slot} · {a.Form} · {a.Runtime}");
                boxes[i]=b with{Detail=string.Join("\n",effects.Prepend(b.Detail))};
            }
        }
        return new(name,boxes,diagram.Connections());
    }

    static XAttribute A(string key,object value)=>new(key,value);
    internal string DrawIo(){
        var root=new XElement("root",new XElement("mxCell",A("id",0)),new XElement("mxCell",A("id",1),A("parent",0)));
        foreach(var b in Boxes){
            bool joint=b.Width==0;
            var style=joint?"ellipse;fillColor=#94a3b8;":"rounded=1;whiteSpace=wrap;html=0;fillColor=#08111B;fontColor=#EBEFF4;strokeColor=#4985DF;fontSize=13;spacing=4;";
            root.Add(new XElement("mxCell",A("id",b.Id),A("parent",1),A("vertex",1),A("style",style),
                A("value",joint?"":b.Title+"\n"+b.Detail),
                new XElement("mxGeometry",A("as","geometry"),A("x",joint?b.X-3:b.X),A("y",joint?b.Y-3:b.Y),
                    A("width",joint?6:b.Width),A("height",joint?6:b.Height))));
        }
        int i=0;
        foreach(var link in Links){
            bool inferred=link.Evidence.StartsWith("Inferred");
            var style="endArrow=block;endFill=1;strokeWidth=2;html=0;"+(inferred?"dashed=1;strokeColor=#8494AB;":"strokeColor=#259957;");
            root.Add(new XElement("UserObject",A("id","e"+i++),A("label",""),A("tooltip",link.Path+" · "+link.Evidence),
                new XElement("mxCell",A("parent",1),A("edge",1),A("source",link.From),A("target",link.To),A("style",style),
                    new XElement("mxGeometry",A("as","geometry"),A("relative",1)))));
        }
        return new XElement("mxfile",new XElement("diagram",A("name",Name),
            new XElement("mxGraphModel",A("background","#000000"),A("page",0),root))).ToString();
    }

    internal string GraphML(){
        XNamespace ns="http://graphml.graphdrawing.org/xmlns";
        var root=new XElement(ns+"graphml");
        foreach(var key in new[]{"label","detail","endpoint","inventory","x","y","width","height","path","evidence","meter"})
            root.Add(new XElement(ns+"key",A("id",key),A("for",key is "path" or "evidence" or "meter"?"edge":"node"),
                A("attr.name",key),A("attr.type",key is "x" or "y" or "width" or "height"?"double":"string")));
        XElement D(string key,object? value)=>new(ns+"data",A("key",key),value);
        var graph=new XElement(ns+"graph",A("id",Name),A("edgedefault","directed"));
        root.Add(graph);
        foreach(var b in Boxes)
            graph.Add(new XElement(ns+"node",A("id",b.Id),D("label",b.Title),D("detail",b.Detail),D("endpoint",b.EndpointId),
                D("inventory",string.Join("\n",b.InventoryIds)),D("x",b.X),D("y",b.Y),D("width",b.Width),D("height",b.Height)));
        int i=0;
        foreach(var link in Links)
            graph.Add(new XElement(ns+"edge",A("id","e"+i++),A("source",link.From),A("target",link.To),
                D("path",link.Path),D("evidence",link.Evidence),D("meter",link.MeterId)));
        return root.ToString();
    }
}
