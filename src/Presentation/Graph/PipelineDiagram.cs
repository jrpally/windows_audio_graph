using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Animation;

namespace AudioInspector;
internal sealed class PipelineDiagram(Canvas canvas,AudioEvents? events=null){
    readonly HashSet<string> expandedFeatures=new();
    readonly List<VendorPanel> vendorPanels=[];
    internal void UpdateVendor(VendorSample sample){
        foreach(var panel in vendorPanels){
            panel.Show(sample);
            panel.Measure(new Size(panel.Width,double.PositiveInfinity));
            canvas.Height=Math.Max(canvas.Height,Canvas.GetTop(panel)+panel.DesiredSize.Height+16);
        }
    }
    Action<IReadOnlyDictionary<string,Signal>>? resizeMeters;
    readonly Dictionary<string,int> meterRows=new();
    static int Rows(Signal? sample)=>sample==null?0:Math.Max(sample.Channels,sample.Peaks.Length);
    internal GraphAlerts Alerts {get;}=new();
    internal BlockLayout Blocks {get;}=new(canvas);
    DiagramMap map=new();
    internal DiagramMap Diagram=>map;
    public object Export()=>map.Export(canvas.Width,canvas.Height);
    readonly Dictionary<string,(string endpoint,TextBlock note,bool virtualizer)> transitions=new();
    public IEnumerable<string> FormatFindings {get;private set;}=[];
    readonly Dictionary<string,(TextBlock text, ProgressBar bar)> meters=new();
    readonly Dictionary<string,ChannelPanel> channels=new();
    readonly Dictionary<string,List<(Polyline pulse,bool inferred)>> routes=new();
    readonly Dictionary<string,int> motion=new();
    public event Action<string>? Explanation;
    readonly List<(Border card,Action open)> kernelCards=new();
    string context="";
    public void ShowKernel(double horizontalOffset){
        if(kernelCards.Count==0){Explanation?.Invoke("Kernel Streaming\nNo endpoint is visible in this graph.");return;}
        var target=kernelCards.MinBy(k=>Math.Abs(Canvas.GetLeft(k.card)-horizontalOffset));
        target.card.BringIntoView();
        target.open();
    }
    static void Inspectable(FrameworkElement card,string title,Action open){
        card.Focusable=true;
        card.Cursor=System.Windows.Input.Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(card,title);
        card.MouseLeftButtonUp+=(_,e)=>{open();e.Handled=true;};
        card.KeyDown+=(_,e)=>{
            if(e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space){open();e.Handled=true;}
        };
    }
    internal static string Meaning(string title)=>title switch{
        "SFX" or "SFX APO" or "LFX"=>"Stream effects work on one stream at a time. For example, an effect can adjust the volume of a single app before mixing.",
        "MFX" or "MFX — Mode Effects"=>"Mode effects treat streams grouped for the same purpose, such as speech during a call or music playback.",
        "EFX" or "EFX — Endpoint Effects" or "GFX"=>"Endpoint effects work on the device signal. Examples include speaker correction on playback and microphone processing on capture.",
        "WASAPI Stream"=>"A stream carries audio samples between an application and the Windows audio system.",
        "Physical Audio Endpoint"=>"This is the physical device where you hear the sound, such as speakers or headphones.",
        _ when title.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)=>"This program sends sound to Windows. Its process ID identifies the running copy.",
        "Kernel streaming" or "Kernel Streaming / PortCls"=>"Kernel Streaming carries audio between Windows and the device driver. Filters handle data and pins are their connection points. This box marks the driver boundary. The inspector has not queried this endpoint’s KS filters or pins.",
        "Driver / DSP" or "Audio hardware driver"=>"The driver moves sound between Windows and the hardware. A digital signal processor (DSP) is a chip that can apply effects on the device. The exact driver binding and DSP activity are unknown here.",
        "Mix per processing mode"=>"Windows can group streams that use the same processing mode before applying mode effects. The mode shown is based on correlated stream evidence when available.",
        "Mix" or "Audio Engine Mixer"=>"On playback, the mixer combines sounds from apps into one output. On capture, Windows can distribute the input to multiple apps. The graph shows the expected mixer position; meters cannot verify an individual mixer invocation.",
        _=>"This example illustrates how audio passes through Windows."
    };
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
        Panel.SetZIndex(track,-1);
        canvas.Children.Add(track);
        var pulse=new Polyline{Points=geometry,Stroke=inferred?Brushes.DeepSkyBlue:Brushes.SpringGreen,
            StrokeThickness=3,StrokeDashArray=new DoubleCollection{3,7},Visibility=Visibility.Hidden,
            StrokeDashCap=PenLineCap.Round,IsHitTestVisible=false};
        Panel.SetZIndex(pulse,-1);
        canvas.Children.Add(pulse);
        if(!routes.TryGetValue(id,out var group))routes[id]=group=new();
        group.Add((pulse,inferred));
    }
    public void SignalFrame(IReadOnlyDictionary<string,Signal> frame){
        if(resizeMeters!=null && meterRows.Any(pair=>frame.TryGetValue(pair.Key,out var sample) && Rows(sample)!=pair.Value))
            resizeMeters(frame);
        var findings=new List<string>();
        foreach(var (id,check) in transitions){
            var facts=events?.Find(id["session:".Length..]);
            int input=facts?.Channels??0;
            if(input==0 && frame.TryGetValue(id,out var stream))input=stream.Channels;
            bool reduced=frame.TryGetValue(check.endpoint,out var device)&&device.Direction=="Playback"&&device.Channels>0&&input>device.Channels;
            check.note.Visibility=reduced?Visibility.Visible:Visibility.Collapsed;
            check.note.Text=reduced?$"{input} → {device!.Channels} ch, stage unknown":"";
            if(reduced&&!check.virtualizer)findings.Add($"{id} · {check.note.Text}. No virtualizer APO identified by registration name; capability unknown.");
        }
        FormatFindings=findings;
        foreach(var (id,ui) in meters){
            frame.TryGetValue(id,out var signal);
            if(channels.TryGetValue(id,out var panel)){
                if(id.StartsWith("session:")){panel.Facts=events?.Find(id[8..]);panel.Reason=events?.Status??"no correlated stream event";}
                // The fixed-height meter viewer owns its content layout.
                panel.Update(signal);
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
        resizeMeters=null;
        Alerts.Begin();
        meterRows.Clear();
        Blocks.Begin();
        vendorPanels.Clear();map=new DiagramMap();
        Pause();kernelCards.Clear();transitions.Clear();channels.Clear();meters.Clear();routes.Clear();canvas.Children.Clear();canvas.Width=width;canvas.Height=height;
    }
    void Place(UIElement item,double x,double y){
        Canvas.SetLeft(item,x);Canvas.SetTop(item,y);canvas.Children.Add(item);
    }
    void Wire(double x,double y,double toX,double toY,bool dotted=false){
        var line=new Line{X1=x,Y1=y,X2=toX,Y2=toY,StrokeThickness=1,Stroke=Brushes.Gray};
        if(dotted)line.StrokeDashArray=new DoubleCollection{4,4};
        line.IsHitTestVisible=false;
        Panel.SetZIndex(line,-1);
        canvas.Children.Add(line);
    }
    void Frame(double width,double top,double height,string title){
        Place(new Rectangle{Width=width-24,Height=height,RadiusX=14,RadiusY=14,Stroke=Ink("#96A2B2"),StrokeDashArray=new DoubleCollection{6,4},StrokeThickness=1.6},12,top);
        Place(new TextBlock{Text=title,Width=width,TextAlignment=TextAlignment.Center,Foreground=Brushes.White,FontSize=17,FontWeight=FontWeights.Bold},0,top+8);
    }
    void Card(double x,double y,double w,string title,string sub,string color=Gray,Action? click=null,string? tooltip=null,string? key=null,params string[] inventoryIds){
        map.Box(x,y,w,57,title,sub,inventoryIds);
        var inner=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,6,0)};
        foreach(var (label,size,weight) in new[]{(title,17d,FontWeights.SemiBold),(sub,14d,FontWeights.Normal)}){
            inner.Children.Add(new TextBlock{Text=label,TextAlignment=TextAlignment.Center,FontSize=size,FontWeight=weight,Foreground=Ink(size==14 && (color==Green||color==Red)?color:"#EBEFF4"),TextWrapping=TextWrapping.Wrap});
        }
        var card=new Border{Width=w,Height=57,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1.7),BorderBrush=Ink(color),
            Background=Ink(color switch{Green=>"#07180E",Red=>"#200E10",Blue=>"#08111B",_=>"#0E1013"}),Child=inner,ToolTip=tooltip??(title+" · "+sub)};
        string scope=context;
        Action open=click??(()=>Explanation?.Invoke($"{title}\n{Meaning(title)}\n{scope}\n{sub}"));
        Inspectable(card,title,open);
        if(title.StartsWith("Kernel",StringComparison.Ordinal))kernelCards.Add((card,open));
        Place(card,x-w/2,y);
        if(map.Endpoint is string device && inventoryIds.Contains(device))Alerts.Mark(card,device);
        Blocks.Attach(key??$"{map.Endpoint}|{title}|{sub}",card);
    }
    public void Reference(){
        context="Synthetic reference example";Begin(660,870);double mid=330;
        Frame(660,196,379,"audiodg.exe — Audio Engine");
        string[] names=["chrome.exe","Spotify.exe","Game.exe"];int[] pids=[12480,8204,9612];
        void ExampleLink(double x,double y,double tx,double ty,string from,string to,bool dotted=false){
            map.Link(new(x,y),new(tx,ty),"Reference","Synthetic",null,false);
            Wire(x,y,tx,ty,dotted);
            var hit=new Line{X1=x,Y1=y,X2=tx,Y2=ty,Stroke=Brushes.Transparent,StrokeThickness=14,ToolTip=$"{from} → {to}"};
            Inspectable(hit,$"{from} → {to}",()=>Explanation?.Invoke($"Audio connection\nFrom: {from}\nTo: {to}\nEvidence: Synthetic reference example"));
            canvas.Children.Add(hit);
        }
        for(int i=0;i<3;i++){
            int x=120+210*i;
            map.Box(x,320,0,0,"Junction","Synthetic");
            ExampleLink(x,69,x,114,names[i],"WASAPI stream");
            ExampleLink(x,171,x,241,"WASAPI stream · "+names[i],"SFX",true);
            ExampleLink(x,298,x,320,"SFX · "+names[i],"MFX");
            if(x!=mid)ExampleLink(x,320,mid,320,"SFX · "+names[i],"MFX");
            Card(x,12,190,names[i],"PID "+pids[i]);Card(x,114,190,"WASAPI Stream","",Blue);
            Card(x,241,178,"SFX APO",i==1?"Load failed":"Active",i==1?Red:Green);
        }
        ExampleLink(mid,320,mid,336,"SFX","MFX");
        ExampleLink(mid,393,mid,414,"MFX","Audio engine mixer");
        ExampleLink(mid,471,mid,491,"Audio engine mixer","EFX");
        ExampleLink(mid,548,mid,600,"EFX","Kernel streaming");
        ExampleLink(mid,657,mid,684,"Kernel streaming","Audio hardware driver");
        ExampleLink(mid,741,mid,768,"Audio hardware driver","Physical endpoint");
        Card(mid,336,292,"MFX — Mode Effects","Processing mode: Default",Green);
        Card(mid,414,292,"Audio Engine Mixer","");
        Card(mid,491,292,"EFX — Endpoint Effects","Active",Green);
        Card(mid,600,350,"Kernel Streaming / PortCls","Driver stack · KS filters · Pins");
        Card(mid,684,350,"Audio hardware driver","");
        Card(mid,768,350,"Physical Audio Endpoint","",Green);
        Place(new TextBlock{Text="REFERENCE EXAMPLE    •    Synthetic data",Foreground=Brushes.Silver,Width=660,TextAlignment=TextAlignment.Center},0,843);
        Blocks.Complete(map);
    }

    int BrowserRows(Snapshot s,double center,int top){
        const string hint="Chrome can mix several tabs into one Windows session. The Windows meter belongs to the whole session. Individual tab routing is unverified. Indicators may linger briefly.";
        var captions=new Dictionary<string,string>();
        var rows=new List<(string Title,string State,string Key,bool Audio,string Detail)>();
        if(s.ChromeTabs is {} sample){
            foreach(var t in sample.Tabs)
                rows.Add(($"Tab {t.TabId}",t.Muted switch{true=>"Muted",false=>"Recent audio",_=>"Mute unknown"},
                    $"tab:{t.TabId}",t.Muted==false,$"Chrome helper · window {t.WindowId}"));
        }else{
            foreach(var w in s.ChromeWindows)
                foreach(int pos in w.PlayingPositions){
                    captions[$"{w.Handle}:{pos}"]=w.TabTitles.GetValueOrDefault(pos)??"";
                    rows.Add(($"Tab {pos}",$"Window {w.Handle:X}",$"{w.Handle}:{pos}",true,
                        $"Audio indicator · browser PID {w.BrowserPid} · position {pos}\nWindow title: {w.WindowTitle}"));
                }
        }
        if(rows.Count==0)return 0;
        var heading=$"Chrome · {rows.Count(r=>r.Audio)} audio indicators · route unverified";
        Place(new TextBlock{Text=heading,Width=352,TextAlignment=TextAlignment.Center,
            Foreground=Brushes.LightSteelBlue,FontSize=14,ToolTip=hint},center-176,top);
        int y=24;
        foreach(var pair in rows.Chunk(2)){
            int height=57;
            for(int i=0;i<pair.Length;i++){
                var r=pair[i];
                double px=center+(pair.Length==1?0:i==0?-90:90);
                double width=pair.Length==1?352:172;
                string? caption=captions.GetValueOrDefault(r.Key);
                string details=$"Chrome · {r.Title}\n{caption}\n{r.State}\n{r.Detail}\n{hint}";
                var body=new StackPanel{Margin=new Thickness(6),VerticalAlignment=VerticalAlignment.Center};
                body.Children.Add(new TextBlock{Text=string.IsNullOrWhiteSpace(caption)?r.Title:caption,
                    TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Foreground=Brushes.White,
                    FontWeight=FontWeights.SemiBold,FontSize=14,LineHeight=19,MaxHeight=76,TextTrimming=TextTrimming.CharacterEllipsis});
                body.Children.Add(new TextBlock{Text=string.IsNullOrWhiteSpace(caption)?r.State:$"{r.Title} · {r.State}",
                    TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,FontSize=12,
                    Foreground=r.Audio?Brushes.LightGreen:Brushes.LightSteelBlue});
                var card=new Border{Width=width,MinHeight=57,BorderBrush=Ink(r.Audio?Green:Gray),BorderThickness=new Thickness(1.7),
                    CornerRadius=new CornerRadius(8),Background=Ink(r.Audio?"#07180E":"#0E1013"),Child=body,ToolTip=details};
                card.Measure(new Size(width,double.PositiveInfinity));
                card.Height=Math.Ceiling(card.DesiredSize.Height);
                height=Math.Max(height,(int)card.Height);
                map.Box(px,top+y,width,card.Height,r.Title,r.State);
                Inspectable(card,r.Title,()=>Explanation?.Invoke(details));
                Place(card,px-width/2,top+y);
                Blocks.Attach("browser:"+r.Key,card);
            }
            y+=height+9;
        }
        return y+4;
    }
    public void Live(Snapshot s,bool all,Action<string> select,bool capture=false,IReadOnlyDictionary<string,Signal>? samples=null){
        var endpoints=s.Nodes.Values.Where(n=>n.Kind=="Endpoint" && (all||n.State=="Active")
            && (s.Directions.GetValueOrDefault(n.Id)=="Capture")==capture).OrderBy(n=>n.Name).ToArray();
        Begin(760,1000);
        // Only align browser evidence when exactly one active Chrome lane is visible.
        var visible=endpoints.Select(e=>e.Id).ToHashSet();
        var chrome=s.Edges.Where(e=>s.Nodes[e.From].Kind=="Process" &&
            s.Nodes[e.From].Name.Split(' ')[0].Equals("chrome",StringComparison.OrdinalIgnoreCase))
            .Select(e=>e.To).ToHashSet();
        var candidates=s.Edges.Where(e=>visible.Contains(e.To)&&chrome.Contains(e.From)&&
            s.Nodes[e.From].State=="Active").Select(e=>e.From).Distinct().ToArray();
        int globalTop=!capture&&candidates.Length!=1?BrowserRows(s,202,2):0;
        canvas.Height+=globalTop;
        var handles=new HostHandles(s.Vendor);
        resizeMeters=frame=>Live(s,all,select,capture,frame);
        double x=12;
        foreach(var endpoint in endpoints){
            map.Endpoint=endpoint.Id;
            var policy=Enhancements.Guidance(s,endpoint.Id);
            context=(capture?"Capture device: ":"Playback device: ")+endpoint.Name+"\n"+policy;
            var attached=s.Edges.Where(e=>e.To==endpoint.Id).Select(e=>s.Nodes[e.From]).ToArray();
            var sessions=attached.Where(n=>n.Kind=="Session"&&(all||n.State is not ("Inactive" or "Expired"))).ToArray();
            var effects=s.Effects.Where(p=>p.Value.Endpoint==endpoint.Id).ToArray();
            bool keyword=effects.Any(p=>p.Value.PathType=="Keyword");
            string capability=s.Offload.GetValueOrDefault(endpoint.Id)??"unknown (no device query)";
            bool offload=!capture && capability=="supported";
            double TextWidth(string value){
                var label=new TextBlock{Text=value,FontSize=17,FontWeight=FontWeights.SemiBold};
                label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                return Math.Ceiling(label.DesiredSize.Width)+36;
            }
            double lane=Math.Max(370,effects.Select(a=>TextWidth(a.Value.Name+" · 12345678")).DefaultIfEmpty().Max());
            foreach(var session in sessions)
                lane=Math.Max(lane,TextWidth(string.Join(", ",s.Edges.Where(e=>e.To==session.Id).Select(e=>s.Nodes[e.From].Name))));
            foreach(var session in sessions)
                if(events?.Find(session.Id[8..])?.Mode is string modeName)lane=Math.Max(lane,TextWidth(modeName));
            double extra=(keyword?lane:0)+(offload?lane:0);
            double swWidth=Math.Max(Math.Max(760,TextWidth(endpoint.Name)+420),sessions.Length*(lane+32));
            int offset=globalTop;
            if(!capture&&candidates.Length==1){
                int index=Array.FindIndex(sessions,n=>n.Id==candidates[0]);
                if(index>=0){
                    map.Endpoint=null;
                    offset=BrowserRows(s,x+swWidth*(index+.5)/sessions.Length,30);
                    map.Endpoint=endpoint.Id;
                }
            }
            if(!capture){
                foreach(var item in s.MediaItems){
                    var owners=s.Edges.Where(e=>s.Nodes[e.From].Kind=="Process"&&item.Matches(s.Nodes[e.From].Name))
                        .Select(e=>e.To).ToHashSet();
                    var routes=s.Edges.Where(e=>visible.Contains(e.To)&&owners.Contains(e.From)&&
                        (item.State=="Playing"?s.Nodes[e.From].State=="Active":s.Nodes[e.From].State=="Inactive"))
                        .Select(e=>e.From).Distinct().ToArray();
                    if(routes.Length!=1||s.MediaItems.Count(m=>m.App==item.App&&m.State==item.State)!=1)continue;
                    int index=Array.FindIndex(sessions,n=>n.Id==routes[0]);
                    if(index<0)continue;
                    var (kind,text)=item.Caption();
                    string detail=$"{kind} · {item.State}\n{text}\nWindows media controls · {item.App}\nMatched by application. Windows does not verify the file path or audio session.";
                    double px=x+swWidth*(index+.5)/sessions.Length;
                    var body=new StackPanel{Margin=new Thickness(8)};
                    body.Children.Add(new TextBlock{Text=kind+" · "+item.State,Foreground=Brushes.LightSteelBlue,TextAlignment=TextAlignment.Center});
                    body.Children.Add(new TextBlock{Text=text,Foreground=Brushes.White,FontSize=15,FontWeight=FontWeights.SemiBold,
                        TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,LineHeight=20,MaxHeight=60,TextTrimming=TextTrimming.CharacterEllipsis});
                    var card=new Border{Width=lane-18,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1.7),
                        BorderBrush=Ink(item.State=="Playing"?Green:Gray),Background=Ink("#08111B"),ToolTip=detail,Child=body};
                    card.Measure(new Size(card.Width,double.PositiveInfinity));
                    card.Height=Math.Ceiling(card.DesiredSize.Height);
                    map.Box(px,globalTop+30,card.Width,card.Height,kind,item.State);
                    Inspectable(card,kind,()=>Explanation?.Invoke(detail));
                    Place(card,px-card.Width/2,globalTop+30);
                    Blocks.Attach("media:"+routes[0],card);
                    offset=Math.Max(offset,globalTop+(int)card.Height+10);
                }
            }
            double width=swWidth+extra;
            canvas.Width=Math.Max(canvas.Width,x+width+10);
            double center=x+swWidth/2,branch=x+swWidth+lane/2;
            int count=effects.GroupBy(a=>(a.Value.PathType,Stage:a.Value.Stage switch{"LFX"=>"SFX","GFX"=>"EFX",_=>a.Value.Stage})).Select(g=>g.Count()).DefaultIfEmpty().Max();
            int stageHeight=Math.Max(80,40+count*54);
            int growth=stageHeight-80;
            int meterHeight=44;
            foreach(var session in sessions){
                var preview=new ChannelPanel(true){Facts=events?.Find(session.Id[8..]),Reason=events?.Status??"ETW disabled"};
                var signal=samples?.GetValueOrDefault(session.Id);
                meterRows[session.Id]=Rows(signal);
                preview.Update(signal);
                preview.Measure(new Size(310,double.PositiveInfinity));
                meterHeight=Math.Max(meterHeight,(int)Math.Ceiling(preview.DesiredSize.Height)+6);
            }
            int sessionSpan=88+meterHeight;
            int Y(int row){
                if(capture && row==1160)return 38;
                int y=row+80+growth*((row>440?1:0)+(row>650?1:0)+(row>880?1:0));
                if(!capture)return offset+y+sessionSpan-322;
                return 1606+3*growth-y-(row is 440 or 650 or 880?growth:0);
            }
            int engineTop=Math.Min(Y(440),Y(880))-64;
            var engineArea=new Rectangle{Fill=Brushes.Transparent,Width=width-12,Height=591+3*growth,RadiusX=12,RadiusY=12,Stroke=Brushes.SlateGray,StrokeDashArray=new DoubleCollection{6,4}};
            Panel.SetZIndex(engineArea,-2);
            Place(engineArea,x,engineTop);
            var kernelBand=new Border{
                Width=width-12,Height=Math.Abs(Y(982)-Y(1060))+75,
                Background=Ink("#101322"),BorderBrush=Ink("#8774C2"),BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(10),
                Child=new TextBlock{Text="KERNEL MODE\nKS / driver stack",Foreground=Brushes.Plum,
                    Margin=new Thickness(12),VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold}};
            Inspectable(kernelBand,"Kernel mode",()=>Explanation?.Invoke(endpoint.Name+"\n"+Meaning("Kernel streaming")+"\n"+Meaning("Driver / DSP")));
            Panel.SetZIndex(kernelBand,-3);
            Place(kernelBand,x,Math.Min(Y(982),Y(1060))-9);
            var engineHeading=new TextBlock{Text="USER MODE · "+handles.Title+"\nEndpoint link unknown",ToolTip="Schematic · host to endpoint association unverified",Foreground=Brushes.White,Background=Brushes.Black,FontWeight=FontWeights.SemiBold};
            var link=new TextBlock{Text=$"Named handles ({handles.Rows.Length})",TextDecorations=TextDecorations.Underline,Foreground=Brushes.DeepSkyBlue,Background=Brushes.Black,ToolTip=handles.Coverage};
            var previewLine=new TextBlock{Text=handles.Preview,Foreground=Brushes.LightSteelBlue,Background=Brushes.Black,ToolTip=handles.Coverage};
            foreach(var item in new[]{link,previewLine}){
                Inspectable(item,"Inspect audiodg named handles",()=>{if(Window.GetWindow(canvas) is Window window)handles.Open(window);else Explanation?.Invoke(handles.Coverage);});
                Panel.SetZIndex(item,5);
            }
            Place(link,x+width-162,engineTop+13);
            Place(previewLine,x+width-162,engineTop+33);
            Action inspectEngine=()=>Explanation?.Invoke($"Windows audio engine\nWindows can host software audio effects inside audiodg.exe. The dashed frame groups the stream, mode and endpoint stages for {endpoint.Name}.\n{policy}\n\nEvidence\nEndpoint meters measure signal at the device. Those readings do not identify which audio engine process handled this stream.");
            Inspectable(engineArea,"Audio engine frame",inspectEngine);
            Inspectable(engineHeading,"Windows audio engine details",inspectEngine);
            Panel.SetZIndex(engineHeading,5);
            Place(engineHeading,x+8,engineTop+13);
            Place(new TextBlock{Text=(capture?"Capture · ":"Render · ")+endpoint.Name+(capture?"    EFX → MFX → SFX":"    SFX → mode mix → MFX → mix → EFX"),FontSize=17,Foreground=Brushes.White},x+8,globalTop);
            void Meter(Node node,double px,int y,bool stream){
                var label=new TextBlock{Width=218,Background=Brushes.Black,Foreground=Brushes.White,TextAlignment=TextAlignment.Center};
                var bar=new ProgressBar{Minimum=0,Maximum=60,Width=212,Height=5,Foreground=Brushes.MediumSeaGreen};
                meters[node.Id]=(label,bar);
                Place(label,px-109,y+58);Place(bar,px-106,y+78);
                var panel=new ChannelPanel(stream);
                channels[node.Id]=panel;
                var viewer=new ScrollViewer{Content=panel,Width=330,Height=stream?meterHeight:240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                Action inspectMeter=()=>Explanation?.Invoke($"{node.Name} — signal meter\nDevice: {endpoint.Name}\n{(stream?"This meter measures the session.":"This meter measures the whole endpoint.")} A silent sample means Windows reported zero peak during this measurement. An unavailable reading means no measurement was returned.\n\nReading at selection\n{label.Text}\n{panel.Describe()}");
                Inspectable(label,"Peak reading",inspectMeter);Inspectable(bar,"Peak meter",inspectMeter);
                Inspectable(panel,"Channel and format details",inspectMeter);
                Place(viewer,px-165,y+88);
                Blocks.Attach("meter:"+node.Id,label,bar,viewer);
            }
            void Stage(string stage,int y,double px,string path,double widthHint,bool inactive=false,string? laneId=null){
                widthHint=lane-18;
                var items=effects.Where(p=>p.Value.PathType==path &&
                    (p.Value.Stage==stage || stage=="SFX"&&p.Value.Stage=="LFX" || stage=="EFX"&&p.Value.Stage=="GFX")).ToArray();
                var stack=new StackPanel();
                stack.Children.Add(new TextBlock{Text=(stage switch{"SFX"=>"SFX — Stream effects","MFX"=>"MFX — Mode effects",_=>"EFX — Endpoint effects"})+" · "+path,FontWeight=FontWeights.Bold,Foreground=Brushes.White});
                if(inactive)stack.Children.Add(new TextBlock{Text="no stream, no instance",Foreground=Brushes.White});
                else if(items.Length==0)stack.Children.Add(new TextBlock{Text="No assignment observed",Foreground=Brushes.Silver});
                foreach(var (key,a) in items.Where(_=>!inactive)){
                    string shortId=a.Clsid.Trim('{','}').Split('-')[0].ToUpperInvariant();
                    string status=a.Runtime.Split('·')[0].Trim();
                    var text=new TextBlock{Text=$"{a.Name} · {shortId}\nSlot {a.Slot} · {a.Form} · {status}",Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,3)};
                    Inspectable(text,a.Name,()=>select(key));stack.Children.Add(text);
                }
                var border=new Border{Width=widthHint,Height=stageHeight,Opacity=inactive?0.48:1,ToolTip=string.Join("\n",items.Select(a=>System.IO.Path.GetFileName(a.Value.Dll)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)),BorderBrush=Ink(Blue),BorderThickness=new Thickness(1.5),CornerRadius=new CornerRadius(8),Background=Ink("#08111B"),Padding=new Thickness(6),
                    Child=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
                var role=Meaning(stage)+" "+(path switch{
                    "Offload"=>"The device can handle some processing in hardware. A supported path may be idle.",
                    "Keyword"=>"This path supports listening for a wake word.",
                    _=>"Windows handles this stage in software."
                });
                if(inactive)role+=" This lane has no active stream. The assignments below describe the device configuration.";
                Inspectable(border,stage+" "+path,()=>Explanation?.Invoke($"{stage} · {path}\n{role}\nDevice: {endpoint.Name}\n{policy}\n"+
                    (items.Length==0?"No effect assignment was observed for this stage.":string.Join("\n",items.Select(p=>Enhancements.Describe(p.Value))))));
                map.Box(px,y,widthHint,stageHeight,stage,inactive?path+" · no stream, no instance":path,items.Select(p=>p.Key).ToArray());
                Alerts.Mark(border,endpoint.Id,path,stage);
                Place(border,px-widthHint/2,y);
                Blocks.Attach($"{endpoint.Id}|{path}|{stage}|{laneId}",border);
            }
            var endY=Y(1160);var sessionY=capture?Y(440)+stageHeight+60:115+offset;var procY=capture?sessionY+sessionSpan+22:32+offset;
            void Connect(string meter,string from,string to,Point start,Point end,string path,bool observed=false,bool animate=true){
                map.Link(start,end,path,observed?"Observed association":"Inferred topology",meter,animate,capture);
                if(animate)Flow(meter,!observed,start,end);
                else Wire(start.X,start.Y,end.X,end.Y,true);
                string source=capture?to:from;
                string destination=capture?from:to;
                string title=$"{source} → {destination}";
                var hit=new Line{X1=start.X,Y1=start.Y,X2=end.X,Y2=end.Y,
                    Stroke=Brushes.Transparent,StrokeThickness=14,ToolTip=title};
                Panel.SetZIndex(hit,-1);
                Inspectable(hit,title,()=>{
                    var reading=meters.TryGetValue(meter,out var ui) && !string.IsNullOrWhiteSpace(ui.text.Text)
                        ? ui.text.Text : "Unknown (no meter reading)";
                    var evidence=observed?"Windows reported this process and session association."
                        :"Inferred from the pipeline layout. Processing on this link is unverified.";
                    var level=meter==endpoint.Id?"Device meter":"Session meter";
                    Explanation?.Invoke($"Audio connection\nFrom: {source}\nTo: {destination}\nDirection: {(capture?"Capture":"Playback")}\nDevice: {endpoint.Name}\nPath: {path}\nEvidence: {evidence}\n{level}: {reading}\nMeasurement: The meter shows activity at its source. Individual connectors have no independent meter.");
                });
                canvas.Children.Add(hit);
            }
            Point StagePoint(double px,int row,int height=0)=>new(px,Y(row)+(height==0?stageHeight:height)/2.0);
            var mix=StagePoint(center,765,57);
            var efx=StagePoint(center,880);
            var kernel=StagePoint(center,982,57);
            var driver=StagePoint(center,1060,57);
            bool software=sessions.Length==0 || sessions.Any(n=>n.State=="Active" && !Offloaded(n));
            Connect(endpoint.Id,"Mix","EFX",mix,efx,"Software",animate:software);
            Connect(endpoint.Id,"EFX","Kernel streaming",efx,kernel,"Software",animate:software);
            Connect(endpoint.Id,"Kernel streaming","Driver / DSP",kernel,driver,"Software",animate:software);
            Connect(endpoint.Id,"Driver / DSP",endpoint.Name,driver,StagePoint(center,1160,57),"Device");
            var offloadSfx=StagePoint(branch,440);
            var offloadMfx=StagePoint(branch,650);
            var offloadJoin=new Point(branch,driver.Y);
            if(offload)map.Box(branch,driver.Y,0,0,"Offload junction","Routing bend");
            void OffloadBranch(string id,bool animate){
                Connect(id,"Offload SFX","Offload MFX",offloadSfx,offloadMfx,"Offload",animate:animate);
                Connect(id,"Offload MFX","Driver / DSP",offloadMfx,offloadJoin,"Offload",animate:animate);
                Connect(id,"Offload MFX","Driver / DSP",offloadJoin,driver,"Offload",animate:animate);
            }

            StreamFacts? Facts(Node n)=>events?.Find(n.Id[8..]);
            bool Offloaded(Node n)=>offload && n.State=="Active" && Facts(n)?.Offload is ("1" or "True" or "true");
            string Mode(Node n)=>Facts(n)?.Mode is {Length:>0} m?m:"Unknown · no stream mode evidence";
            var modes=sessions.Where(n=>!Offloaded(n)).Select(Mode).Distinct().DefaultIfEmpty("Unknown · no stream mode evidence").ToArray();
            double ModeX(string m)=>x+swWidth*(Array.IndexOf(modes,m)+.5)/modes.Length;
            for(int i=0;i<Math.Max(1,sessions.Length);i++){
                double px=x+swWidth*(i+.5)/Math.Max(1,sessions.Length);
                if(i<sessions.Length){
                    var session=sessions[i];
                    var owners=s.Edges.Where(e=>e.To==session.Id).Select(e=>s.Nodes[e.From].Name);
                    string app=string.Join(", ",owners.DefaultIfEmpty("Unknown owner"));
                    string stream=$"{app} · {session.Name}";
                    var sessionPort=new Point(px,sessionY+(capture?sessionSpan:0));
                    Connect(session.Id,app,session.Name,new(px,procY+(capture?0:57)),sessionPort,"Session ownership",true,session.State=="Active");
                    var entry=new Point(px,sessionY+(capture?0:sessionSpan));
                    if(Offloaded(session)){
                        Connect(session.Id,stream,"Offload SFX",entry,offloadSfx,"Offload");
                        OffloadBranch(session.Id,true);
                    }else{
                        var sfx=StagePoint(px,440);
                        string mode=Mode(session);
                        Connect(session.Id,stream,"SFX",entry,sfx,"Software",animate:session.State=="Active");
                        Connect(session.Id,$"SFX · {app}","Mix per processing mode",sfx,StagePoint(ModeX(mode),550,57),$"Software · {mode}",animate:session.State=="Active");
                    }
                    var owner=s.Edges.FirstOrDefault(e=>e.To==session.Id);
                    string pid=owner?.From.StartsWith("pid:")==true?"PID "+owner.From[4..]:"Session owner";
                    string process=owner?.From.StartsWith("pid:")==true && app.EndsWith(" · "+owner.From[4..])?app.Split(" · ")[0]:app;
                    if(!capture&&chrome.Contains(session.Id))process="Chrome · Windows audio";
                    if(process.StartsWith("PID ")&&int.TryParse(owner?.From.Replace("pid:",""),out var ownerPid))
                        process=s.Vendor.Tree.FirstOrDefault(p=>p.Pid==ownerPid)?.Name??"Process name unavailable";
                    Card(px,procY,lane-18,process,pid,Gray,()=>select(owner?.From??session.Id),key:"process:"+session.Id,inventoryIds:s.Edges.Where(e=>e.To==session.Id).Select(e=>e.From).ToArray());
                    int observed=events?.ObservedCount(session.Id[8..])??0;
                    bool shared=owner?.Relation.Contains("shared",StringComparison.OrdinalIgnoreCase)==true;
                    string association=shared?"Multiple processes · initial PID":observed>0?$"{observed} ETW stream IDs":"Windows session · sources unknown";
                    Card(px,sessionY,lane-18,session.Name,association,Blue,()=>select(session.Id),key:"meter:"+session.Id,inventoryIds:[session.Id]);
                    map.Port(entry,new Point(px,sessionY));
                    map.Port(sessionPort,new Point(px,sessionY));
                    Meter(session,px,sessionY,true);
                    var note=new TextBlock{Visibility=Visibility.Collapsed,Foreground=Brushes.Orange,Background=Ink("#241B10"),Padding=new Thickness(6,1,6,1)};
                    Inspectable(note,"Channel conversion details",()=>Explanation?.Invoke(note.Text+"\nThe session exposes more channels than the endpoint mix. Windows may combine or virtualize those channels. Meter readings alone cannot identify the component performing the conversion."));
                    Place(note,px-72,engineTop-10);
                    transitions[session.Id]=(endpoint.Id,note,effects.Any(p=>p.Value.Name.Contains("virtualiz",StringComparison.OrdinalIgnoreCase)));
                }
                if(i>=sessions.Length||!Offloaded(sessions[i]))Stage("SFX",Y(440),px,"Software",230,i>=sessions.Length || sessions[i].State!="Active",i<sessions.Length?sessions[i].Id:null);
            }
            foreach(var mode in modes){
                double mx=ModeX(mode);
                var mfx=StagePoint(mx,650);
                Connect(endpoint.Id,"Mix per processing mode","MFX",StagePoint(mx,550,57),mfx,$"Software · {mode}",animate:software);
                Connect(endpoint.Id,"MFX","Mix",mfx,mix,$"Software · {mode}",animate:software);
                Card(mx,Y(550),lane-18,"Mix per processing mode",mode);
                Stage("MFX",Y(650),mx,"Software",246,laneId:mode);
            }
            Card(center,Y(765),300,"Mix","Inferred · Enhancements: "+Enhancements.State(s,endpoint.Id),key:endpoint.Id+"|shared-mix");
            Stage("EFX",Y(880),center,"Software",250);
            if(offload){
                if(!sessions.Any(Offloaded))OffloadBranch(endpoint.Id,false);
                Stage("SFX",Y(440),branch,"Offload",235);Stage("MFX",Y(650),branch,"Offload",235);
            }
            if(keyword)
                foreach(var (stage,y) in new[]{("SFX",440),("MFX",650),("EFX",880)})Stage(stage,Y(y),branch+(offload?lane:0),"Keyword",230);
            Card(center,Y(982),260,"Kernel streaming","Unknown · pins not observed");
            Card(center,Y(1060),260,"Driver / DSP","Unknown · binding not observed");
            Card(center,endY,Math.Max(350,TextWidth(endpoint.Name)),endpoint.Name,endpoint.State+" · Enhancements: "+Enhancements.State(s,endpoint.Id),endpoint.State=="Active"?Green:Gray,()=>select(endpoint.Id),key:"meter:"+endpoint.Id,inventoryIds:[endpoint.Id]);
            Meter(endpoint,center,endY,false);
            canvas.Height=Math.Max(canvas.Height,capture?procY+90:endY+380);
            {
                if(!capture && !offload){
                    var note=new TextBlock{Text="Offload: "+capability,Foreground=Brushes.LightSteelBlue};
                    Place(note,center-160,endY+334);
                    Blocks.Attach("meter:"+endpoint.Id,note);
                }
                var vendor=new VendorPanel(endpoint.Id,width-16,expandedFeatures);
                vendor.SizeChanged+=(_,_)=>canvas.Height=Math.Max(canvas.Height,Canvas.GetTop(vendor)+vendor.ActualHeight+16);
                vendorPanels.Add(vendor);
                Place(vendor,x,capture?procY+100:endY+365);
                vendor.Background=Brushes.Transparent;
                Inspectable(vendor,"Related components",()=>Explanation?.Invoke($"Related components\nThese services, programs and shared memory names may help control device features. They are listed separately because a name match alone cannot prove they process sound.\nDevice: {endpoint.Name}\n{policy}\n"+string.Join("\n",VendorEvidence.Lines(s.Vendor).Where(line=>s.Vendor.Related(endpoint.Id,line)))));
                Blocks.Attach("vendor:"+endpoint.Id,vendor);
            }
            x+=width+24;
        }
        Alerts.Show();
        if(endpoints.Length==0)Card(220,40+globalTop,360,capture?"Capture":"Render","No matching endpoint observed");
        UpdateVendor(s.Vendor);
        Blocks.Complete(map);
    }
}
