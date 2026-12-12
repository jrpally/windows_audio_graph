using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Animation;

namespace AudioInspector;
internal sealed class PipelineDiagram(Canvas canvas){
    readonly Dictionary<string,(TextBlock text, ProgressBar bar)> meters=new();
    readonly Dictionary<string,ChannelPanel> channels=new();
    readonly Dictionary<string,List<(Polyline pulse,bool inferred)>> routes=new();
    readonly Dictionary<string,int> motion=new();
    public void Pause(){
        foreach(var group in routes.Values)
            foreach(var (pulse,_) in group){
                var offset=pulse.StrokeDashOffset;
                pulse.BeginAnimation(Shape.StrokeDashOffsetProperty,null);
                pulse.StrokeDashOffset=offset;
            }
        motion.Clear();
    }
    void Flow(string id,bool inferred,params Point[] points){
        var geometry=new PointCollection(points);
        var track=new Polyline{Points=geometry,Stroke=Brushes.SlateGray,StrokeThickness=1.5,IsHitTestVisible=false};
        if(inferred)track.StrokeDashArray=new DoubleCollection{2,4};
        canvas.Children.Add(track);
        var pulse=new Polyline{Points=geometry,Stroke=inferred?Brushes.DeepSkyBlue:Brushes.SpringGreen,
            StrokeThickness=3,StrokeDashArray=new DoubleCollection{3,7},Visibility=Visibility.Hidden,
            StrokeDashCap=PenLineCap.Round,IsHitTestVisible=false};
        canvas.Children.Add(pulse);
        if(!routes.TryGetValue(id,out var group))routes[id]=group=new();
        group.Add((pulse,inferred));
    }
    public void SignalFrame(IReadOnlyDictionary<string,Signal> frame){
        foreach(var (id,ui) in meters){
            frame.TryGetValue(id,out var signal);
            if(channels.TryGetValue(id,out var panel)){
                panel.Update(signal);panel.Measure(new Size(panel.Width,double.PositiveInfinity));
                canvas.Height=Math.Max(canvas.Height,Canvas.GetTop(panel)+panel.DesiredSize.Height+10);
            }
            var peak=signal?.Peak;
            var direction=signal?.Direction switch {"Playback"=>"↓ Playback","Capture"=>"↑ Capture",_=>"Signal"};
            ui.text.Text=direction+" · "+(peak.HasValue?(peak>0?$"{20*Math.Log10(peak.Value):F1} dBFS":"Silent"):"Unavailable");
            ui.bar.Value=peak>0?Math.Clamp(60+20*Math.Log10(peak.Value),0,60):0;
            int sign=peak>0?(signal?.Direction=="Capture"?1:-1):0;
            if(routes.TryGetValue(id,out var group) && (!motion.TryGetValue(id,out int previous)||previous!=sign)){
                motion[id]=sign;
                foreach(var (pulse,_) in group){
                    pulse.Visibility=sign==0?Visibility.Hidden:Visibility.Visible;
                    pulse.BeginAnimation(Shape.StrokeDashOffsetProperty,sign==0?null:new DoubleAnimation(0,sign*10,TimeSpan.FromMilliseconds(560)){RepeatBehavior=RepeatBehavior.Forever});
                }
            }
        }
    }
    const string Gray="#718096",Blue="#4985DF",Green="#259957",Red="#E34E53";
    readonly Dictionary<string,SolidColorBrush> palette=new();
    SolidColorBrush Ink(string hex){
        if(palette.TryGetValue(hex,out var cached))return cached;
        var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        palette.Add(hex,brush);
        return brush;
    }
    void Begin(double width,double height){
        Pause();channels.Clear();meters.Clear();routes.Clear();canvas.Children.Clear();canvas.Width=width;canvas.Height=height;
    }
    void Place(UIElement item,double x,double y){
        Canvas.SetLeft(item,x);Canvas.SetTop(item,y);canvas.Children.Add(item);
    }
    void Wire(double x,double y,double toX,double toY,bool dotted=false){
        var line=new Line{X1=x,Y1=y,X2=toX,Y2=toY,Stroke=Ink(Gray),StrokeThickness=1.5};
        if(dotted)line.StrokeDashArray=new DoubleCollection{4,4};
        canvas.Children.Add(line);
    }
    void Frame(double width,double top,double height,string title){
        Place(new Rectangle{Width=width-24,Height=height,RadiusX=14,RadiusY=14,Stroke=Ink("#96A2B2"),StrokeDashArray=new DoubleCollection{6,4},StrokeThickness=1.6},12,top);
        Place(new TextBlock{Text=title,Width=width,TextAlignment=TextAlignment.Center,Foreground=Brushes.White,FontSize=17,FontWeight=FontWeights.Bold},0,top+8);
    }
    void Card(double x,double y,double w,string title,string sub,string color=Gray,Action? click=null,string? tooltip=null){
        var inner=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,6,0)};
        foreach(var (label,size,weight) in new[]{(title,17d,FontWeights.SemiBold),(sub,14d,FontWeights.Normal)}){
            inner.Children.Add(new TextBlock{Text=label,TextAlignment=TextAlignment.Center,FontSize=size,FontWeight=weight,Foreground=Ink(size==14 && (color==Green||color==Red)?color:"#EBEFF4"),TextTrimming=TextTrimming.CharacterEllipsis});
        }
        var card=new Border{Width=w,Height=57,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1.7),BorderBrush=Ink(color),
            Background=Ink(color switch{Green=>"#07180E",Red=>"#200E10",Blue=>"#08111B",_=>"#0E1013"}),Child=inner,ToolTip=tooltip??(title+" · "+sub)};
        if(click!=null)card.MouseLeftButtonUp+=(_,_)=>click();
        Place(card,x-w/2,y);
    }
    public void Reference(){
        Begin(660,870);double mid=330;
        Frame(660,196,379,"audiodg.exe — Audio Engine");
        string[] names=["chrome.exe","Spotify.exe","Game.exe"];int[] pids=[12480,8204,9612];
        for(int i=0;i<3;i++){
            int x=120+210*i;Wire(x,69,x,114);Wire(x,171,x,241,true);
            Wire(x,298,x,320);Wire(x,320,mid,320);
            Card(x,12,190,names[i],"PID "+pids[i]);Card(x,114,190,"WASAPI Stream","",Blue);
            Card(x,241,178,"SFX APO",i==1?"Load failed":"Active",i==1?Red:Green);
        }
        Wire(mid,320,mid,817);
        Card(mid,336,292,"MFX — Mode Effects","Processing mode: Default",Green);
        Card(mid,414,292,"Audio Engine Mixer","");
        Card(mid,491,292,"EFX — Endpoint Effects","Active",Green);
        Card(mid,600,350,"Kernel Streaming / PortCls","Driver stack · KS filters · Pins");
        Card(mid,684,350,"Audio hardware driver","");
        Card(mid,768,350,"Physical Audio Endpoint","",Green);
        Place(new TextBlock{Text="REFERENCE EXAMPLE    •    Synthetic data",Foreground=Brushes.Silver,Width=660,TextAlignment=TextAlignment.Center},0,843);
    }
    public void Live(Snapshot s,bool all,Action<string> select){
        var nodes=s.Nodes.Values.OrderBy(n=>n.Name).ThenBy(n=>n.Id).ToArray();
        var endpoints=nodes.Where(n=>n.Kind=="Endpoint"&&(all||n.State=="Active")).ToArray();
        var ids=endpoints.Select(n=>n.Id).ToHashSet();
        var attached=s.Edges.Where(e=>ids.Contains(e.To)).Select(e=>e.From).ToHashSet();
        var sessions=nodes.Where(n=>n.Kind=="Session"&&attached.Contains(n.Id)).ToArray();
        var effects=nodes.Where(n=>n.Kind=="APO"&&attached.Contains(n.Id)).ToArray();
        var owners=s.Edges.Where(e=>attached.Contains(e.To)).Select(e=>e.From).ToHashSet();
        var processes=nodes.Where(n=>n.Kind=="Process"&&owners.Contains(n.Id)).ToArray();
        double width=Math.Max(660,224*Math.Max(Math.Max(processes.Length,sessions.Length),Math.Max(endpoints.Length,effects.Length)));
        Begin(width,850);double mid=width/2;
        Frame(width,192,365,"Windows audio engine (audiodg.exe) · schematic");
        var positions=new Dictionary<string,Point>();
        void Row(Node[] items,int y){
            for(int i=0;i<items.Length;i++)positions[items[i].Id]=new Point(width*(i+0.5)/items.Length,y);
        }
        Row(processes,8);Row(sessions,104);Row(effects,241);Row(endpoints,748);
        // Each endpoint gets a separate lane through the schematic engine and driver stages.
        // Session meters drive the upstream branches; endpoint meters drive only their own lane.
        var lanes=new Dictionary<string,double>();
        for(int i=0;i<endpoints.Length;i++){
            var endpoint=endpoints[i];var target=positions[endpoint.Id];
            var lane=mid-105+210.0*(i+0.5)/endpoints.Length;
            lanes[endpoint.Id]=lane;
            if(endpoint.State=="Active")
                Flow(endpoint.Id,true,new(lane,233),new(lane,717),new(target.X,738),new(target.X,target.Y));
        }
        foreach(var edge in s.Edges){
            if(!positions.TryGetValue(edge.From,out var a)||!positions.TryGetValue(edge.To,out var b))continue;
            if(edge.Relation=="Configured assignment"){
                double rail=width-6-3*Array.FindIndex(endpoints,n=>n.Id==edge.To);
                Wire(a.X,a.Y+57,rail,a.Y+67,true);Wire(rail,a.Y+67,rail,b.Y-12,true);Wire(rail,b.Y-12,b.X,b.Y,true);
            }else if(lanes.TryGetValue(edge.To,out double lane)){
                Flow(edge.From,true,new(a.X,a.Y+86),new(lane,233));
            }else{
                Flow(edge.To,false,new(a.X,a.Y+57),new(b.X,b.Y));
            }
        }
        foreach(var n in nodes.Where(n=>positions.ContainsKey(n.Id))){
            var p=positions[n.Id];Card(p.X,p.Y,208,n.Name,n.Kind+" · "+n.State,n.State=="Missing DLL"?Red:n.Kind=="Session"&&n.State=="Active"?Green:n.Kind=="Endpoint"&&n.State=="Active"?Green:Blue,()=>select(n.Id),n.Evidence);
        }
        foreach(var n in sessions.Concat(endpoints)){
            var p=positions[n.Id];
            var label=new TextBlock{Foreground=Brushes.White,Background=Brushes.Black,FontSize=14,TextAlignment=TextAlignment.Center,Width=200};
            var bar=new ProgressBar{Minimum=0,Maximum=60,Width=198,Height=6,Foreground=Brushes.MediumSeaGreen,Background=Brushes.DarkSlateGray};
            Place(label,p.X-100,p.Y+59);Place(bar,p.X-99,p.Y+80);
            meters[n.Id]=(label,bar);
            if(n.Kind=="Endpoint" && n.State=="Active"){
                var panel=new ChannelPanel();
                channels[n.Id]=panel;Place(panel,p.X-102,p.Y+90);
            }
        }
        if(processes.Length==0)Card(mid,8,300,"Source processes","No process association observed");
        if(sessions.Length==0)Card(mid,104,300,"WASAPI sessions","No session telemetry available");
        if(effects.Length==0)Card(mid,241,300,"SFX / MFX / EFX assignments","No readable assignments observed");
        Card(mid,347,300,"Shared-mode audio engine","Stream mode and host PID unverified");
        Card(mid,454,300,"Endpoint effects","Runtime processing unknown");
        Card(mid,580,350,"Kernel Streaming","Filter and pin topology unavailable");
        Card(mid,660,350,"Audio hardware driver","Endpoint binding unknown");
        if(endpoints.Length==0)Card(mid,748,350,"Audio endpoints","No matching endpoints");
    }
}





