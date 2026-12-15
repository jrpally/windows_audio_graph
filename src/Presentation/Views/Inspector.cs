using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
namespace AudioInspector;
public sealed class Inspector : Window {
    readonly Canvas graph=new(){Background=Brushes.Black};
    readonly TextBox details=new(){IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=92,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly TextBlock status=new(){Margin=new Thickness(10)};
    readonly CancellationTokenSource stop=new();
    readonly PipelineDiagram layout,captureLayout;
    readonly Canvas captureCanvas=new(){Background=Brushes.Black};
    readonly AudioEvents audioEvents=new();
    readonly TrafficView traffic=new();
    readonly ListBox issues=new();
    readonly ListBox streams=new(){Background=Brushes.Black,Foreground=Brushes.LightSteelBlue};
    Dictionary<string,Signal> signals=new();
    Snapshot? current;
    bool frozen, example, includeInactive, exporting;
    internal CancellationToken Lifetime=>stop.Token;
    internal bool BeginImage(){
        if(exporting||stop.IsCancellationRequested)return false;
        exporting=true;
        layout.Pause();
        captureLayout.Pause();
        ((UIElement)Content).IsHitTestVisible=false;
        status.Text="Exporting image…";
        return true;
    }
    internal void EndImage(){
        exporting=false;
        if(stop.IsCancellationRequested)return;
        ((UIElement)Content).IsHitTestVisible=true;
        status.Text=frozen?"Frozen":"Monitoring";
    }
    string? selection,explanation;

    readonly ComponentInspector componentText=new();
    void OpenComponent(){
        componentText.ShowReport(InspectorReport.Create(current,selection,details.Text,signals));
        InspectorDialog.Present(this,DetailKind.Component,"Component details",componentText,740,540);
    }
    internal Inspector(IRouteSource source){
        layout=new PipelineDiagram(graph,audioEvents);
        captureLayout=new PipelineDiagram(captureCanvas,audioEvents);
        void Explain(string message){selection=null;explanation=message;details.Text=message;OpenComponent();}
        layout.Explanation+=Explain;captureLayout.Explanation+=Explain;
        Title=$"Windows Audio Pipeline Inspector | Live engine routes | {typeof(Inspector).Assembly.GetName().Version?.ToString(3)}";Width=1150;Height=740;
        var root=new DockPanel{Background=Brushes.Black};Content=root; status.Foreground=Brushes.Gainsboro; details.Background=Brushes.Black; details.Foreground=Brushes.Silver; details.Height=115;details.Padding=new Thickness(9,5,9,5);
        var bar=new WrapPanel();DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var freeze=new Button{Content="Freeze",Padding=new Thickness(12,5,12,5)};
        freeze.Click+=(_,_)=>{frozen=!frozen;traffic.Pause(frozen);if(frozen){layout.Pause();captureLayout.Pause();}freeze.Content=frozen?"Resume":"Freeze";};bar.Children.Add(freeze);
        var sections=new SectionHistory();
        var audit=new AuditView();
        audit.Changed+=(before,after,changes)=>{
            layout.Alerts.Update(before,after,changes,"Render");
            captureLayout.Alerts.Update(before,after,changes,"Capture");
        };
        audit.ReportSaved+=sections.Saved;
        DateTime? sampledUtc=null;
        var graphText=new Button{Content="Export Graph (.txt)",Padding=freeze.Padding,ToolTip="Save the entire render and capture diagrams as readable text"};
        bar.Children.Add(graphText);
        graphText.Click+=(_,_)=>ExportPipeline(false);
        void ExportPipeline(bool captureFirst){
            if(current==null){MessageBox.Show(this,"Wait for the first inventory sample.");return;}
            try{
                var exported=current.Vendor;
                var report=GraphText.FullPipeline(current,signals,audioEvents,sampledUtc,frozen,captureFirst);
                var dialog=new SaveFileDialog{Filter="Plain text (*.txt)|*.txt",DefaultExt=".txt",FileName=$"AudioGraph-{DateTime.Now:yyyyMMdd-HHmmss}.txt"};
                if(dialog.ShowDialog(this)==true){SnapshotExport.Save(dialog.FileName,report);sections.Saved(exported);}
            }catch(Exception e){MessageBox.Show(this,e.Message,"Graph export failed");}
        }
        var save=new Button{Content="Export AI JSON",ToolTip="Includes service child command lines, file paths and object names. Review for sensitive data before sharing.",Padding=freeze.Padding};bar.Children.Add(save);
        save.Click+=(_,_)=>{
            if(current==null){MessageBox.Show(this,"Wait for the first inventory sample.");return;}
            try{
                var exported=current.Vendor;
                var json=SnapshotExport.Create(current,layout,captureLayout,signals,audioEvents,audit.Export(),example,includeInactive,sampledUtc,frozen,traffic.Report());
                var dialog=new SaveFileDialog{Filter="Audio diagnostics JSON|*.json",FileName=$"AudioGraph-AI-{DateTime.Now:yyyyMMdd-HHmmss}.json"};
                if(dialog.ShowDialog(this)==true){SnapshotExport.Save(dialog.FileName,json);sections.Saved(exported);}
            }catch(Exception e){MessageBox.Show(this,e.Message,"JSON export failed");}
        };
        var preview=new CheckBox{Content="Reference example",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        preview.Checked+=(_,_)=>{example=true;Draw(current??new Snapshot());};preview.Unchecked+=(_,_)=>{example=false;Draw(current??new Snapshot());};bar.Children.Add(preview);
        var all=new CheckBox{Content="Include inactive endpoints and sessions",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        all.Checked+=(_,_)=>{includeInactive=true;Draw(current??new Snapshot());};all.Unchecked+=(_,_)=>{includeInactive=false;Draw(current??new Snapshot());};bar.Children.Add(all);
        var trace=new CheckBox{Content="Enable ETW",ToolTip="Audio tracing requires elevation. Start before opening the stream.",Foreground=Brushes.White,Margin=new Thickness(8)};
        trace.Checked+=(_,_)=>{audioEvents.Start();trace.ToolTip="Requires elevation. "+audioEvents.Status;};
        trace.Unchecked+=(_,_)=>audioEvents.Dispose();bar.Children.Add(trace);
        foreach(bool verify in new[]{false,true}){
            var action=new Button{Content=verify?"Verify feature":"Learn feature",Padding=freeze.Padding};
            action.Click+=(_,_)=>new FeatureWindow(this,verify).ShowDialog();
            bar.Children.Add(action);
        }
        bar.Children.Add(status);DockPanel.SetDock(details,Dock.Bottom);root.Children.Add(details);
        var tabs=new TabControl();root.Children.Add(tabs);
        
        var live=new LiveRoutes();tabs.Items.Add(new TabItem{Header="Live signal routes",Content=live});
        tabs.SelectionChanged+=(_,_)=>{details.Visibility=tabs.SelectedIndex==0||ReferenceEquals((tabs.SelectedItem as TabItem)?.Content,traffic)?Visibility.Collapsed:Visibility.Visible;};
        live.Sampled+=frame=>{
            sampledUtc=DateTime.UtcNow;
            signals=frame;
            if(!example)layout.SignalFrame(frame);
            captureLayout.SignalFrame(frame);
        };
        details.Visibility=Visibility.Collapsed;
        preview.Checked+=(_,_)=>tabs.SelectedIndex=1;
        var render=new DockPanel();
        var players=new PlayerStrip();
        DockPanel.SetDock(players,Dock.Top);
        render.Children.Add(players);
        render.Children.Add(GraphView(graph,layout));
        preview.Checked+=(_,_)=>players.Visibility=Visibility.Collapsed;
        preview.Unchecked+=(_,_)=>players.Visibility=Visibility.Visible;
        tabs.Items.Add(new TabItem{Header="Render graph",Content=render});
        tabs.Items.Add(new TabItem{Header="Capture graph",Content=GraphView(captureCanvas,captureLayout,()=>ExportPipeline(true))});
        tabs.SelectedIndex=1;
        tabs.Items.Add(new TabItem{Header="Problems",Content=issues});
        tabs.Items.Add(new TabItem{Header="Stream events",Content=streams});

        audit.Inspect+=id=>{if(current==null)return;selection=id;explanation=null;ShowDetails(current);OpenComponent();};
        tabs.Items.Add(new TabItem{Header="Diagnostics",Content=audit});
        var ipc=new CheckBox{Content="audiodg traffic",Foreground=Brushes.White,Margin=new Thickness(8),VerticalAlignment=VerticalAlignment.Center,
            ToolTip="Optional ETW correlation for audiodg.exe only. Turning off stops the sessions and clears the traffic list."};
        var ipcTab=new TabItem{Header="audiodg traffic",Content=traffic,Visibility=Visibility.Collapsed};
        tabs.Items.Add(ipcTab);
        bar.Children.Insert(bar.Children.IndexOf(trace)+1,ipc);
        ipc.Checked+=(_,_)=>{
            try{traffic.Start(current?.Vendor);ipcTab.Visibility=Visibility.Visible;tabs.SelectedItem=ipcTab;}
            catch(Exception e){ipc.IsChecked=false;MessageBox.Show(this,e.Message,"Traffic unavailable");}
        };
        ipc.Unchecked+=(_,_)=>{
            if(tabs.SelectedItem==ipcTab)tabs.SelectedIndex=1;
            ipcTab.Visibility=Visibility.Collapsed;traffic.Dispose();
        };
        var eventLog=new Button{Content="Event history",Padding=freeze.Padding};
        bar.Children.Add(eventLog);
        eventLog.Click+=(_,_)=>{tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(t=>t.Content==audit);audit.ShowTimeline();};
        RouteFrame? latestFrame=null;
        var wake=new SemaphoreSlim(0,1);
        Closing+=(_,_)=>{
            stop.Cancel();
            layout.Pause();
            captureLayout.Pause();
        };
        Closed+=(_,_)=>{traffic.Dispose();audioEvents.Dispose();};
        bool listening=false,collecting=false;
        Loaded+=async (_,_)=>{
            if(listening)return;
            listening=true;
            while(!stop.IsCancellationRequested){
                try{
                    await foreach(var frame in source.Read(stop.Token)){
                        // A buffered pipe can return synchronous frames indefinitely.
                        // Let input, closing and painting run ahead of another frame.
                        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                        if(stop.IsCancellationRequested)return;
                        if(frame.Notices is {Length:>0} notices){
                            audit.Register(notices);
                            if(wake.CurrentCount==0)wake.Release();
                        }
                        if(!frozen&&!exporting){
                            latestFrame=frame;
                            live.Paint(frame,includeInactive);
                            if(current!=null&&SessionEvidence.Reconcile(current,frame,audit.SessionChanged)){
                                Draw(current);
                                if(wake.CurrentCount==0)wake.Release();
                            }
                        }
                    }
                }
                catch(Exception e){latestFrame=null;if(!stop.IsCancellationRequested)live.Disconnected(e.Message);}
                try{await Task.Delay(1500,stop.Token);}catch(OperationCanceledException){break;}
            }
        };
        Loaded+=async (_,_)=>{
            if(collecting)return;
            collecting=true;
            while(!stop.IsCancellationRequested){
                try{
                    if(!frozen&&!exporting){
                        var sample=await Task.Run(()=>Inventory.Read(stop.Token));
                        if(!frozen && !exporting && !stop.IsCancellationRequested){
                            if(DateTime.UtcNow-sampledUtc<TimeSpan.FromSeconds(2)){
                                if(latestFrame!=null)SessionEvidence.Reconcile(sample,latestFrame);
                                Relations.Playback(sample,signals);
                            }
                            Relations.SinceExport(sample,sections.Paths);
                            players.Update(sample);
                            traffic.Update(sample.Vendor);sections.Update(sample.Vendor);current=sample;audit.Update(sample,signals,audioEvents);Draw(sample);UpdateProblems();
                            status.Text=$"{sample.FinishedUtc:HH:mm:ss} UTC   ·   {sample.Nodes.Count} components   ·   {issues.Items.Count} findings";
                        }
                    }
                }catch(Exception e){if(!stop.IsCancellationRequested)status.Text="Collection interrupted · "+e.Message;}
                try{
                    if(await wake.WaitAsync(3000,stop.Token))await Task.Delay(350,stop.Token);
                }catch(OperationCanceledException){break;}
            }
        };
    }
    internal static DockPanel GraphView(Canvas surface,PipelineDiagram diagram,Action? exportPipeline=null){
        var host=new DockPanel{Background=Brushes.Black};
        var scroll=new GraphViewport(surface){Blocks=diagram.Blocks};
        var jump=new Button{Content="Show Kernel Streaming",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(6,3,6,3),Padding=new Thickness(8,3,8,3)};
        jump.Click+=(_,_)=>diagram.ShowKernel(scroll.HorizontalOffset);
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        var pan=new System.Windows.Controls.Primitives.ToggleButton{Content="Pan (drag)",Margin=jump.Margin,Padding=jump.Padding,ToolTip="Grab anywhere on the graph. Turn off to inspect cards."};
        var layer=new Grid();layer.Children.Add(scroll);
        pan.Checked+=(_,_)=>scroll.PanOnly=true;
        pan.Unchecked+=(_,_)=>scroll.PanOnly=false;
        var zoom=new ComboBox{ItemsSource=new[]{"100%","75%","50%","Fit graph"},SelectedIndex=0,Margin=jump.Margin,ToolTip="Graph zoom"};
        void Scale(){
            double factor=zoom.SelectedIndex switch{1=>0.75,2=>0.5,3=>Math.Min(1,Math.Min(scroll.ViewportWidth/Math.Max(1,surface.ActualWidth),scroll.ViewportHeight/Math.Max(1,surface.ActualHeight))),_=>1};
            if(double.IsFinite(factor)&&factor>0)surface.LayoutTransform=new ScaleTransform(factor,factor);
        }
        zoom.SelectionChanged+=(_,_)=>Scale();
        surface.SizeChanged+=(_,_)=>{if(zoom.SelectedIndex==3)Scale();};
        scroll.SizeChanged+=(_,_)=>{if(zoom.SelectedIndex==3)Scale();};
        var position=new TextBlock{Foreground=Brushes.LightSteelBlue,VerticalAlignment=VerticalAlignment.Center,Margin=jump.Margin};
        scroll.ScrollChanged+=(_,_)=>position.Text=scroll.ScrollableHeight>0
            ? $"Drag up or down  {scroll.VerticalOffset/scroll.ScrollableHeight:P0}"
            : "Full height visible";
        tools.Children.Add(zoom);tools.Children.Add(pan);tools.Children.Add(jump);
        var export=new Button{Content="Export graph",Margin=jump.Margin,Padding=jump.Padding};
        var menu=new ContextMenu{PlacementTarget=export,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        void External(string title,string extension){
            var option=new MenuItem{Header=title};
            menu.Items.Add(option);
            option.Click+=async (_,_)=>{
                var owner=Window.GetWindow(scroll);
                try{
                    var app=owner as Inspector;
                    bool reference=app?.example==true&&diagram==app.layout;
                    string name=reference?"Reference":exportPipeline==null?"Render":"Capture";
                    var data=ExternalGraph.Capture(name,diagram.Diagram,reference?null:app?.current);
                    if(data.Boxes.Length==0){MessageBox.Show(owner,"Wait for the first graph sample.");return;}
                    var dialog=new SaveFileDialog{FileName=$"AudioGraph-{name}-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}",
                        Filter=$"{title}|*.{extension}",DefaultExt="."+extension};
                    if(dialog.ShowDialog(owner)!=true)return;
                    string path=dialog.FileName;
                    await Task.Run(()=>SnapshotExport.Save(path,extension=="drawio"?data.DrawIo():data.GraphML()));
                }catch(Exception error){if(owner?.IsVisible==true)MessageBox.Show(owner,error.Message,"Graph export failed");}
            };
        }
        External("Editable diagram (.drawio)","drawio");
        External("Directed graph (.graphml)","graphml");
        menu.Items.Add(new Separator());
        var currentView=new MenuItem{Header="PNG / JPG - Current view"};
        var fullGraph=new MenuItem{Header="PNG / JPG - Full graph"};
        currentView.Click+=async (_,_)=>await GraphImage.Save(surface,scroll,false);
        fullGraph.Click+=async (_,_)=>await GraphImage.Save(surface,scroll,true);
        menu.Items.Add(currentView);
        menu.Items.Add(fullGraph);
        export.Click+=(_,_)=>menu.IsOpen=true;
        tools.Children.Add(export);
        if(exportPipeline!=null){
            var txt=new Button{Content="Export pipeline (.txt)",Margin=jump.Margin,Padding=jump.Padding,
                ToolTip="Capture first, then playback. Includes inactive devices, sessions, paths and identifiers. Review before sharing."};
            txt.Click+=(_,_)=>exportPipeline();
            tools.Children.Add(txt);
        }
        var reset=new Button{Content="Reset layout",Margin=jump.Margin,Padding=jump.Padding};
        reset.Click+=(_,_)=>diagram.Blocks.Reset();
        tools.Children.Add(reset);
        tools.Children.Add(position);DockPanel.SetDock(tools,Dock.Top);host.Children.Add(tools);
        DockPanel.SetDock(diagram.Alerts.Panel,Dock.Top);
        host.Children.Add(diagram.Alerts.Panel);
        host.Children.Add(layer);
        return host;
    }
    void Draw(Snapshot s){

        streams.ItemsSource=audioEvents.StreamDetails();
        captureLayout.Live(s,includeInactive,id=>{explanation=null;selection=id;ShowDetails(s);OpenComponent();},true,signals);
        captureLayout.SignalFrame(signals);
        if(example){
            layout.Reference();
            details.Text=explanation??"Reference example · Synthetic illustration. Switch off to inspect live observations.";
            return;
        }
        layout.Live(s,includeInactive,id=>{explanation=null;selection=id;ShowDetails(s);OpenComponent();},false,signals);
        layout.SignalFrame(signals);
        ShowDetails(s);
    }
    void UpdateProblems(){
        if(current==null)return;
        var baseIssues=audioEvents.Status.StartsWith("ETW unavailable")?current.Problems.Append(audioEvents.Status):current.Problems;
        var findings=baseIssues.Concat(current.Diagnostics.Select(f=>$"{f.Severity} · {f.Rule} · {f.Device} · {f.Component} · {f.Evidence} · {f.NextCheck}")).Concat(layout.FormatFindings).Concat(captureLayout.FormatFindings).ToArray();
        if(issues.ItemsSource is not string[] last || !last.SequenceEqual(findings))issues.ItemsSource=findings;
    }
    void ShowDetails(Snapshot s){
        if(explanation!=null){details.Text=explanation;return;}
        if(selection==null || !s.Nodes.TryGetValue(selection,out var n)){
            details.Text="Select a graph box to inspect it. Use Show Kernel Streaming to jump to the driver boundary.";return;
        }
        var meaning=n.Kind switch{
            "Process"=>"This application owns or participates in the audio session connected to it.",
            "Session"=>"Windows groups related audio streams into a session. An active session can still have silent samples.",
            "Endpoint"=>"Windows exposes this device as a playback destination or capture source. Its mix format describes the device side.",
            "APO"=>"Windows has an audio effect configured here. A DLL observed in an audio host establishes module presence; processing requires separate evidence.",
            _=>"This component was discovered during audio inventory."};
        if(s.Effects.TryGetValue(n.Id,out var effect)){
            string device=s.Nodes.GetValueOrDefault(effect.Endpoint)?.Name??effect.Endpoint;
            var role=effect.Stage switch{"SFX"=>"processes an individual stream","MFX"=>"processes audio grouped by processing mode","EFX"=>"processes the endpoint mix",_=>"is assigned to a legacy effect stage"};
            var modes=effect.Modes.Length==0?"Windows did not list any supported modes.":string.Join(", ",effect.Modes);
            details.Text=$"{effect.Name}\nThis Windows audio effect {role}.\n\nWhere it is configured\n{device} · {effect.Stage} · {effect.PathType} path · {effect.Form} assignment\nSupported modes: {modes}\n\nWhat Windows reported\n{effect.Runtime}\nConfiguration alone cannot establish that the effect processed this audio.\n\nTechnical details\nEffect library: {effect.Dll??"Unknown — no readable server registration"}\nClass ID: {effect.Clsid}\nRegistry slot: {effect.Slot}\n{n.Evidence}";
            return;
        }
        var related=s.Edges.Where(e=>e.From==n.Id||e.To==n.Id).Select(e=>s.Nodes.GetValueOrDefault(e.From==n.Id?e.To:e.From)?.Name).OfType<string>().Distinct();
        details.Text=$"{n.Name}\n{meaning}\nStatus: {n.State}\nConnected components: {string.Join(", ",related.DefaultIfEmpty("none observed"))}\nEvidence from {n.Source}\n{n.Evidence}";
    }
}
