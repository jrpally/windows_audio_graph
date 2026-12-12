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
    readonly PipelineDiagram layout;
    Dictionary<string,Signal> signals=new();
    Snapshot? current;
    bool frozen, example, includeInactive;
    string? selection;
    [STAThread] public static int Main(string[] args){
        if(args.SequenceEqual(new[]{"--test-flow"}))return FlowTests.Run();
        if(args.SequenceEqual(new[]{"--test-layouts"}))return ChannelLayoutTests.Run();
        if(args.Length==2 && args[0]=="--snapshot"){
            var snapshot=Inventory.Read(CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText(args[1],JsonSerializer.Serialize(snapshot,new JsonSerializerOptions{WriteIndented=true}));
            return 0;
        }
        return new Application().Run(new Inspector());
    }
    Inspector(){
        layout=new PipelineDiagram(graph);
        Title="Windows Audio Pipeline Inspector | Live engine routes";Width=1150;Height=740;
        var root=new DockPanel{Background=Brushes.Black};Content=root; status.Foreground=Brushes.Gainsboro; details.Background=Brushes.Black; details.Foreground=Brushes.Silver; details.Height=55;
        var bar=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(bar,Dock.Top);root.Children.Add(bar);
        var freeze=new Button{Content="Freeze",Padding=new Thickness(12,5,12,5)};
        freeze.Click+=(_,_)=>{frozen=!frozen;if(frozen)layout.Pause();freeze.Content=frozen?"Resume":"Freeze";};bar.Children.Add(freeze);
        var save=new Button{Content="Export JSON",Padding=freeze.Padding};bar.Children.Add(save);
        save.Click+=(_,_)=>{if(current==null)return;var dialog=new SaveFileDialog{Filter="JSON snapshot|*.json",FileName="audio-snapshot.json"};
            if(dialog.ShowDialog()==true)try{File.WriteAllText(dialog.FileName,JsonSerializer.Serialize(current,new JsonSerializerOptions{WriteIndented=true}));}catch(Exception e){MessageBox.Show(e.Message);}};
        var preview=new CheckBox{Content="Reference example",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        preview.Checked+=(_,_)=>{example=true;Draw(current??new Snapshot());};preview.Unchecked+=(_,_)=>{example=false;Draw(current??new Snapshot());};bar.Children.Add(preview);
        var all=new CheckBox{Content="Include inactive endpoints",Foreground=Brushes.White,Margin=new Thickness(10),VerticalAlignment=VerticalAlignment.Center};
        all.Checked+=(_,_)=>{includeInactive=true;Draw(current??new Snapshot());};all.Unchecked+=(_,_)=>{includeInactive=false;Draw(current??new Snapshot());};bar.Children.Add(all);
        bar.Children.Add(status);DockPanel.SetDock(details,Dock.Bottom);root.Children.Add(details);
        var tabs=new TabControl();root.Children.Add(tabs);
        var live=new LiveRoutes();tabs.Items.Add(new TabItem{Header="Live signal routes",Content=live});
        tabs.SelectionChanged+=(_,_)=>{details.Visibility=tabs.SelectedIndex==0?Visibility.Collapsed:Visibility.Visible;};
        live.Sampled+=frame=>{signals=frame;if(!example)layout.SignalFrame(frame);};
        details.Visibility=Visibility.Collapsed;
        preview.Checked+=(_,_)=>tabs.SelectedIndex=1;
        tabs.Items.Add(new TabItem{Header="Unified graph",Content=new ScrollViewer{Background=Brushes.Black,Content=new Viewbox{Child=graph,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly},HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}});
        tabs.SelectedIndex=1;
        var issues=new ListBox();tabs.Items.Add(new TabItem{Header="Problems",Content=issues});
        Closed+=(_,_)=>stop.Cancel();
        Loaded+=async (_,_)=>{
            while(!stop.IsCancellationRequested){
                try{await live.Watch(()=>frozen,stop.Token);}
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
                            current=sample;Draw(sample);issues.ItemsSource=sample.Problems;
                            status.Text=$"{sample.FinishedUtc:HH:mm:ss} UTC   ·   {sample.Nodes.Count} components   ·   {sample.Problems.Count} findings";
                        }
                    }
                }catch(Exception e){if(!stop.IsCancellationRequested)status.Text="Collection interrupted · "+e.Message;}
                try{await Task.Delay(3000,stop.Token);}catch(OperationCanceledException){break;}
            }
        };
    }
    void Draw(Snapshot s){

        if(example){
            layout.Reference();
            details.Text="Reference example · Synthetic illustration. Switch off to inspect live observations.";
            return;
        }
        layout.Live(s,includeInactive,id=>{selection=id;ShowDetails(s);});
        layout.SignalFrame(signals);
        ShowDetails(s);
    }
    void ShowDetails(Snapshot s){
        details.Text=selection!=null && s.Nodes.TryGetValue(selection,out var n)?n.Name+"\n"+n.Source+" · "+n.State+"\n"+n.Evidence:
            "Moving green dashes show session activity. Moving blue dashes trace the inferred engine and driver path. Playback flows down; capture flows up. Dotted gray lines show configuration.";
    }
}









