using System.Xml.Linq;

namespace AudioInspector;

internal record ExternalGraph(string Name,DiagramBox[] Boxes,DiagramLink[] Links){
    internal Dictionary<string,string> Info {get;}=new();
    internal Dictionary<string,string> Modes {get;}=new();
    internal string Host {get;private set;}="audiodg.exe";
    internal static ExternalGraph Capture(string name,DiagramMap diagram,Snapshot? sample){
        var graph=new ExternalGraph(name,diagram.Positioned(),diagram.Connections());
        if(sample!=null)graph.Host=new HostHandles(sample.Vendor).Title;
        var index=graph.Boxes.ToDictionary(b=>b.Id);
        for(int i=0;i<graph.Boxes.Length;i++){
            var b=graph.Boxes[i];
            var nodes=b.InventoryIds.Select(id=>sample?.Nodes.GetValueOrDefault(id)).OfType<Node>().ToArray();
            var process=nodes.FirstOrDefault(n=>n.Kind=="Process");
            var mode=b.Title switch{
                "Kernel streaming" or "Kernel Streaming / PortCls" or "Offload junction"=>"Kernel mode",
                "Driver / DSP" or "Audio hardware driver"=>"Kernel driver / device DSP",
                "Physical Audio Endpoint"=>"Device",
                _ when nodes.Any(n=>n.Kind=="Endpoint")=>"Device",
                _=>"User mode"
            };
            graph.Modes[b.Id]=mode;
            var explanation=process!=null?"Application associated with the Windows audio session. A PID may own several sessions.":
                nodes.Any(n=>n.Kind=="Session")?"Windows groups related streams in this session. Active sessions may be silent.":
                mode=="Device"?"Windows audio endpoint for playback or recording. Physical routing may be unknown.":
                b.Title.StartsWith("Tab ")?"Browser audio indicator. Assignment to a Windows session is unverified.":
                b.Title is "Reported filename" or "Media title" or "Media Player"?"Windows media controls report this item. Its association to a session is inferred.":
                b.Width==0?"Routing junction. No additional processing is implied.":
                PipelineDiagram.Meaning(b.Title);
            var lines=new List<string>{mode,explanation,b.Detail};
            if(b.EndpointId is string device && sample?.Nodes.GetValueOrDefault(device) is Node endpoint){
                lines.Add("Endpoint: "+endpoint.Name);
                lines.Add("Enhancements: "+Enhancements.Read(sample,device));
                lines.Add("Engine: "+graph.Host+" (endpoint association unknown)");
                if(mode=="Device")foreach(var pair in sample.Specifications.GetValueOrDefault(device)??new())
                    lines.Add(pair.Key+": "+pair.Value);
            }
            foreach(var n in nodes)lines.Add($"{n.Name} | {n.State} | {n.Source}\n{n.Id}");
            var effects=b.InventoryIds.Select(id=>sample?.Effects.GetValueOrDefault(id)).OfType<Assignment>().ToArray();
            foreach(var a in effects)
                lines.Add($"{a.Name} · slot {a.Slot} · {a.Form} · {a.PathType}\n{a.Runtime}\nModes: {(a.Modes.Length==0?"Unknown":string.Join(", ",a.Modes))}\n{a.Clsid}\n{a.Dll??"DLL unknown"}");
            if(effects.Length>0)lines.Add("DLL presence alone cannot confirm processing.");
            foreach(var edge in graph.Links.Where(e=>e.From==b.Id||e.To==b.Id))
                lines.Add($"{index[edge.From].Title} → {index[edge.To].Title} · {edge.Path} · {edge.Evidence}");
            graph.Info[b.Id]=string.Join("\n",lines);
            if(effects.Length>0)graph.Boxes[i]=b with{Detail=b.Detail+"\n"+string.Join("\n",effects.Select(a=>a.Name+" · "+a.Slot))};
        }
        return graph;
    }
    static XAttribute A(string key,object value)=>new(key,value);
    internal string DrawIo(){
        var root=new XElement("root",new XElement("mxCell",A("id",0)),new XElement("mxCell",A("id",1),A("parent",0)));
        var file=new XElement("mxfile",new XElement("diagram",A("id","overview"),A("name",Name),
            new XElement("mxGraphModel",A("background","#000000"),A("page",0))));
        file.Element("diagram")!.Element("mxGraphModel")!.Add(root);
        foreach(var b in Boxes){
            bool joint=b.Width==0;
            var style=joint?"ellipse;fillColor=#94a3b8;":"rounded=1;whiteSpace=wrap;html=0;fillColor=#08111B;fontColor=#EBEFF4;strokeColor=#4985DF;fontSize=13;spacing=4;";
            var mode=Modes[b.Id];
            if(mode.StartsWith("Kernel"))style+="fillColor=#19162B;strokeColor=#AF93E8;";
            string label=joint?"":b.Title+"\n"+b.Detail;
            if(b.Title is "Kernel streaming" or "Kernel Streaming / PortCls")label="KERNEL MODE · "+label;
            if(b.Title is "Mix" or "Audio Engine Mixer")label="USER MODE · "+Host+"\n"+label;
            string page="detail-"+b.Id;
            root.Add(new XElement("UserObject",A("id",b.Id),A("label",label),A("tooltip",Info[b.Id]),
                A("mode",mode),A("link","data:page/id,"+page),
                new XElement("mxCell",A("parent",1),A("vertex",1),A("style",style),
                new XElement("mxGeometry",A("as","geometry"),A("x",joint?b.X-3:b.X),A("y",joint?b.Y-3:b.Y),
                    A("width",joint?6:b.Width),A("height",joint?6:b.Height)))));
            var details=new XElement("root",new XElement("mxCell",A("id",0)),new XElement("mxCell",A("id",1),A("parent",0)));
            void Block(string id,string text,int y,int h,string? link=null){
                var obj=new XElement("UserObject",A("id",id),A("label",text));
                if(link!=null)obj.Add(A("link",link));
                obj.Add(new XElement("mxCell",A("parent",1),A("vertex",1),
                    A("style","whiteSpace=wrap;html=0;align=left;verticalAlign=top;spacing=14;fontSize=15;fillColor=#08111B;fontColor=#EBEFF4;strokeColor=#4985DF;"),
                    new XElement("mxGeometry",A("as","geometry"),A("x",20),A("y",y),A("width",780),A("height",h))));
                details.Add(obj);
            }
            Block("back","← Back to "+Name,20,52,"data:page/id,overview");
            Block("info",b.Title+"\n\n"+Info[b.Id],88,120+Info[b.Id].Split('\n').Sum(line=>24*(1+line.Length/70)));
            file.Add(new XElement("diagram",A("id",page),A("name",b.Id+" "+b.Title),new XElement("mxGraphModel",A("background","#000000"),A("page",0),details)));
        }
        int i=0;
        foreach(var link in Links){
            bool inferred=link.Evidence.StartsWith("Inferred");
            var style="endArrow=block;endFill=1;strokeWidth=2;html=0;"+(inferred?"dashed=1;strokeColor=#8494AB;":"strokeColor=#259957;");
            root.Add(new XElement("UserObject",A("id","e"+i++),A("label",""),A("tooltip",link.Path+" · "+link.Evidence),
                new XElement("mxCell",A("parent",1),A("edge",1),A("source",link.From),A("target",link.To),A("style",style),
                    new XElement("mxGeometry",A("as","geometry"),A("relative",1)))));
        }
        return file.ToString();
    }

    internal string GraphML(){
        XNamespace ns="http://graphml.graphdrawing.org/xmlns";
        XNamespace y="http://www.yworks.com/xml/graphml";
        var root=new XElement(ns+"graphml",new XAttribute(XNamespace.Xmlns+"y",y));
        root.Add(new XElement(ns+"key",A("id","graphics"),A("for","node"),A("yfiles.type","nodegraphics")));
        foreach(var key in new[]{"label","detail","description","mode","host","endpoint","inventory","x","y","width","height","path","evidence","meter"})
            root.Add(new XElement(ns+"key",A("id",key),A("for",key is "path" or "evidence" or "meter"?"edge":"node"),
                A("attr.name",key),A("attr.type",key is "x" or "y" or "width" or "height"?"double":"string")));
        XElement D(string key,object? value)=>new(ns+"data",A("key",key),value);
        var graph=new XElement(ns+"graph",A("id",Name),A("edgedefault","directed"));
        root.Add(graph);
        foreach(var b in Boxes){
            bool kernel=Modes[b.Id].StartsWith("Kernel");
            var label=b.Width==0?b.Title:b.Title+"\n"+b.Detail;
            if(kernel&&b.Width>0)label="KERNEL MODE · "+label;
            if(b.Title is "Mix" or "Audio Engine Mixer")label="USER MODE · "+Host+"\n"+label;
            var shape=new XElement(y+"ShapeNode",
                new XElement(y+"Geometry",A("x",b.X),A("y",b.Y),A("width",Math.Max(6,b.Width)),A("height",Math.Max(6,b.Height))),
                new XElement(y+"Fill",A("color",kernel?"#19162B":"#08111B"),A("transparent","false")),
                new XElement(y+"BorderStyle",A("color",kernel?"#AF93E8":"#4985DF"),A("type","line"),A("width",1)),
                new XElement(y+"NodeLabel",A("textColor","#EBEFF4"),A("alignment","center"),label),
                new XElement(y+"Shape",A("type",b.Width==0?"ellipse":"roundrectangle")));
            graph.Add(new XElement(ns+"node",A("id",b.Id),D("label",label),D("mode",Modes[b.Id]),D("host",Host+" (binding unknown)"),D("description",Info[b.Id]),D("detail",b.Detail),D("endpoint",b.EndpointId),
                D("inventory",string.Join("\n",b.InventoryIds)),D("x",b.X),D("y",b.Y),D("width",b.Width),D("height",b.Height),new XElement(ns+"data",A("key","graphics"),shape)));
        }
        int i=0;
        foreach(var link in Links)
            graph.Add(new XElement(ns+"edge",A("id","e"+i++),A("source",link.From),A("target",link.To),
                D("path",link.Path),D("evidence",link.Evidence),D("meter",link.MeterId)));
        return root.ToString();
    }
}
