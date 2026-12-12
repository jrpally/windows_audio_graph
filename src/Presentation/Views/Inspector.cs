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
    readonly ListBox issues=new();
    readonly ListBox streams=new(){Background=Brushes.Black,Foreground=Brushes.LightSteelBlue};
    readonly TextBlock vendors=new(){Foreground=Brushes.LightSteelBlue,Width=195,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6)};
    Dictionary<string,Signal> signals=new();
    Snapshot? current;
    bool frozen, example, includeInactive;
    string? selection;
    internal Inspector(IRouteSource source){
        layout=new PipelineDiagram(graph,audioEvents);
        captureLayout=new PipelineDiagram(captureCanvas,audioEvents);
        Title="Windows Audio Pipeline Inspector | Live engine routes";Width=1150;Height=740;
        var root=new DockPanel{Background=Brushes.Black};Content=root; status.Foreground=Brushes.Gainsboro; details.Background=Brushes.Black; details.Foreground=Brushes.Silver; details.Height=55;
        var bar=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var freeze=new Button{Content="Freeze",Padding=new Thickness(12,5,12,5)};
        freeze.Click+=(_,_)=>{frozen=!frozen;if(frozen){layout.Pause();captureLayout.Pause();}freeze.Content=frozen?"Resume":"Freeze";};bar.Children.Add(freeze);
        var save=new Button{Content="Export JSON",Padding=freeze.Padding};bar.Children.Add(save);
        save.Click+=(_,_)=>{if(current==null)return;var dialog=new SaveFileDialog{Filter="JSON snapshot|*.json",FileName="audio-snapshot.json"};
            if(dialog.ShowDialog()==true)try{SnapshotExport.Write(dialog.FileName,current);}catch(Exception e){MessageBox.Show(e.Message);}};
        var preview=new CheckBox{Content="Reference example",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        preview.Checked+=(_,_)=>{example=true;Draw(current??new Snapshot());};preview.Unchecked+=(_,_)=>{example=false;Draw(current??new Snapshot());};bar.Children.Add(preview);
        var all=new CheckBox{Content="Include inactive endpoints",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        all.Checked+=(_,_)=>{includeInactive=true;Draw(current??new Snapshot());};all.Unchecked+=(_,_)=>{includeInactive=false;Draw(current??new Snapshot());};bar.Children.Add(all);
        var trace=new CheckBox{Content="Audio ETW",Foreground=Brushes.White,Margin=new Thickness(8)};
        trace.Checked+=(_,_)=>{audioEvents.Start();trace.ToolTip=audioEvents.Status;};
        trace.Unchecked+=(_,_)=>audioEvents.Dispose();bar.Children.Add(trace);
        bar.Children.Add(status);DockPanel.SetDock(details,Dock.Bottom);root.Children.Add(details);
        var tabs=new TabControl();root.Children.Add(tabs);
        
        var live=new LiveRoutes();tabs.Items.Add(new TabItem{Header="Live signal routes",Content=live});
        tabs.SelectionChanged+=(_,_)=>{details.Visibility=tabs.SelectedIndex==0?Visibility.Collapsed:Visibility.Visible;};
        live.Sampled+=frame=>{signals=frame;if(!example)layout.SignalFrame(frame);captureLayout.SignalFrame(frame);UpdateProblems();};
        details.Visibility=Visibility.Collapsed;
        preview.Checked+=(_,_)=>tabs.SelectedIndex=1;
        static ScrollViewer GraphView(Canvas surface)=>new(){Background=Brushes.Black,Content=surface,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var playback=new DockPanel{Background=Brushes.Black};
        var vendorBox=new StackPanel();
        vendorBox.Children.Add(new TextBlock{Text="Vendor components",Foreground=Brushes.White,Margin=new Thickness(6),FontWeight=FontWeights.Bold});
        vendorBox.Children.Add(new System.Windows.Shapes.Line{X1=5,X2=185,Y1=3,Y2=3,Stroke=Brushes.SlateGray,StrokeDashArray=new DoubleCollection{4,4}});
        vendorBox.Children.Add(vendors);
        var sidebar=new ScrollViewer{Content=vendorBox,Width=210};
        DockPanel.SetDock(sidebar,Dock.Right);playback.Children.Add(sidebar);playback.Children.Add(GraphView(graph));
        tabs.Items.Add(new TabItem{Header="Render graph",Content=playback});
        tabs.Items.Add(new TabItem{Header="Capture graph",Content=GraphView(captureCanvas)});
        tabs.SelectedIndex=1;
        tabs.Items.Add(new TabItem{Header="Problems",Content=issues});
        tabs.Items.Add(new TabItem{Header="Stream events",Content=streams});
        Closed+=(_,_)=>{stop.Cancel();audioEvents.Dispose();};
        Loaded+=async (_,_)=>{
            while(!stop.IsCancellationRequested){
                try{
                    await foreach(var frame in source.Read(stop.Token)){
                        if(!frozen)live.Paint(frame);
                    }
                }
                catch(Exception e){if(!stop.IsCancellationRequested)live.Disconnected(e.Message);}
                try{await Task.Delay(1500,stop.Token);}catch(OperationCanceledException){break;}
            }
        };
        Loaded+=async (_,_)=>{
            while(!stop.IsCancellationRequested){
                try{
                    if(!frozen){
                        var sample=await Task.Run(()=>Inventory.Read(stop.Token));
                        if(!frozen && !stop.IsCancellationRequested){
                            current=sample;Draw(sample);UpdateProblems();
                            status.Text=$"{sample.FinishedUtc:HH:mm:ss} UTC   ·   {sample.Nodes.Count} components   ·   {sample.Problems.Count} findings";
                        }
                    }
                }catch(Exception e){if(!stop.IsCancellationRequested)status.Text="Collection interrupted · "+e.Message;}
                try{await Task.Delay(3000,stop.Token);}catch(OperationCanceledException){break;}
            }
        };
    }
    void Draw(Snapshot s){

        streams.ItemsSource=audioEvents.StreamDetails();
        captureLayout.Live(s,includeInactive,id=>{selection=id;ShowDetails(s);},true);
        captureLayout.SignalFrame(signals);
        vendors.Text=string.Join("\n\n",s.VendorComponents.DefaultIfEmpty("No matching vendor components observed"));
        if(example){
            layout.Reference();
            details.Text="Reference example · Synthetic illustration. Switch off to inspect live observations.";
            return;
        }
        layout.Live(s,includeInactive,id=>{selection=id;ShowDetails(s);});
        layout.SignalFrame(signals);
        ShowDetails(s);
    }
    void UpdateProblems(){
        if(current==null)return;
        var baseIssues=audioEvents.Status.StartsWith("ETW unavailable")?current.Problems.Append(audioEvents.Status):current.Problems;
        var findings=baseIssues.Concat(layout.FormatFindings).Concat(captureLayout.FormatFindings).ToArray();
        if(issues.ItemsSource is not string[] last || !last.SequenceEqual(findings))issues.ItemsSource=findings;
    }
    void ShowDetails(Snapshot s){
        details.Text=selection!=null && s.Nodes.TryGetValue(selection,out var n)?n.Name+"\n"+n.Source+" · "+n.State+"\n"+n.Evidence:
            "Moving green dashes show session activity. Moving blue dashes trace the inferred engine and driver path. Each graph follows its own source-to-destination direction. Dotted gray lines show configuration.";
    }
}














