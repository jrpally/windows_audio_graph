using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace AudioInspector;

internal sealed class FeatureWindow:InspectorDialog {
    readonly StackPanel rows=new();
    readonly TextBox name=new(){Width=200,Margin=new Thickness(4),ToolTip="Feature name"};
    readonly ComboBox profiles=new(){Margin=new Thickness(4),MinWidth=160};
    readonly CheckBox glob=new(){Content="Glob other GUIDs",Foreground=Brushes.White,Margin=new Thickness(6)};
    readonly TextBlock message=new(){Foreground=Brushes.LightSteelBlue,Margin=new Thickness(8),TextWrapping=TextWrapping.Wrap};
    readonly Button capture=new(){Content="Capture",IsEnabled=false},preview=new(){Content="Preview JSON"},save=new(){Content="Save profile",IsEnabled=false};
    readonly CancellationTokenSource stop=new();
    Snapshot? first;
    readonly bool reverse;
    string? path,original,proposed;
    readonly List<(CheckBox Box,Need Need)> choices=[];
    sealed record Choice(Profile Profile,Feature Feature,string? Id,string Label){
        public override string ToString()=>Label;
    }
    internal FeatureWindow(Window owner,bool verify):base(owner){
        reverse=verify;Title=verify?"Verify feature":"Learn feature";
        Width=880;Height=620;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel{Background=Brushes.Black,Margin=new Thickness(10)};
        Background=Brushes.Black;Content=panel;
        var tools=new WrapPanel();
        DockPanel.SetDock(tools,Dock.Top);panel.Children.Add(tools);
        DockPanel.SetDock(message,Dock.Top);panel.Children.Add(message);
        panel.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        tools.Children.Add(profiles);
        if(!verify){
            tools.Children.Add(new TextBlock{Text="Name",Foreground=Brushes.White,Margin=new Thickness(5)});
            tools.Children.Add(name);tools.Children.Add(glob);
        }
        foreach(var button in verify?new[]{capture}:new[]{capture,preview,save}){
            button.Margin=new Thickness(4);button.Padding=new Thickness(8,3,8,3);tools.Children.Add(button);
        }
        preview.IsEnabled=false;
        Loaded+=async (_,_)=>await Take();
        Closed+=(_,_)=>stop.Cancel();
        capture.Click+=async (_,_)=>await Take();
        preview.Click+=(_,_)=>Preview();
        save.Click+=(_,_)=>Save();
        profiles.SelectionChanged+=(_,_)=>InvalidatePreview();
        name.TextChanged+=(_,_)=>InvalidatePreview();
        glob.Click+=(_,_)=>InvalidatePreview();
    }
    void InvalidatePreview(){save.IsEnabled=false;proposed=null;}
    void Line(string text,Brush? color=null)=>rows.Children.Add(new TextBlock{Text=text,Foreground=color??Brushes.White,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5)});
    async Task Take(){
        capture.IsEnabled=false;
        message.Text="Collecting evidence…";
        try{
            var sample=await Task.Run(()=>Inventory.Read(stop.Token));
            if(stop.IsCancellationRequested)return;
            if(first==null){
                first=sample;
                if(reverse){
                    var errors=new List<string>();
                    foreach(var p in Profiles.Load(errors))
                    foreach(var f in p.Features)
                    foreach(string? id in f.Scope=="system"?new string?[]{null}:sample.Directions.Keys.ToArray())
                        profiles.Items.Add(new Choice(p,f,id,$"{p.Vendor} · {f.Name} ({f.Confidence}) · {(id==null?"System":sample.Nodes[id].Name)}"));
                    foreach(var error in errors)Line(error);
                    if(profiles.Items.Count==0){message.Text="No valid features available to verify.";return;}
                }else{
                    profiles.Items.Add("learned.json");
                    if(Directory.Exists(Profiles.Folder))
                        foreach(var file in Directory.GetFiles(Profiles.Folder,"*.json").Select(Path.GetFileName))
                            if(!string.Equals(file,"learned.json",StringComparison.OrdinalIgnoreCase))profiles.Items.Add(file!);
                }
                profiles.SelectedIndex=0;
                message.Text=reverse?"Select the feature. Switch the feature off now, then press Capture":"Switch the feature on now, then press Capture";
                capture.IsEnabled=true;
                return;
            }
            rows.Children.Clear();
            if(reverse){
                var item=(Choice)profiles.SelectedItem;
                profiles.IsEnabled=false;
                Line(FeatureLearning.Verify(item.Profile,item.Feature,item.Id,first.Vendor,sample.Vendor));
                message.Text="Only met → not met counts as a confirmed change to red.";
                return;
            }
            choices.Clear();
            foreach(var group in FeatureLearning.Diff(first.Vendor,sample.Vendor).GroupBy(d=>d.Kind)){
                Line(group.Key,Brushes.LightSteelBlue);
                foreach(var delta in group){
                    var box=new CheckBox{Content=new TextBlock{Text=delta.Change+" · "+delta.Name,TextWrapping=TextWrapping.Wrap},
                        Foreground=Brushes.White,Margin=new Thickness(4),IsEnabled=delta.Requirement!=null};
                    rows.Children.Add(box);
                    if(delta.Requirement!=null)choices.Add((box,delta.Requirement));
                    box.Click+=(_,_)=>InvalidatePreview();
                }
            }
            foreach(var sampleData in new[]{first.Vendor,sample.Vendor}){
                if(sampleData.ServiceError!=null)Line(sampleData.ServiceError,Brushes.Silver);
                if(!sampleData.ModuleComplete)Line("Audio host module coverage incomplete.",Brushes.Silver);
            }
            foreach(var gap in first.Vendor.Errors.Concat(sample.Vendor.Errors).Distinct())Line(gap,Brushes.Silver);
            preview.IsEnabled=choices.Count>0;
            message.Text=choices.Count==0?"No comparable changes found.":"Select relevant changes only. A service row checks its state. PID and path changes alone do not prove a feature was enabled.";

            foreach(var id in sample.Directions.Keys)first.Directions.TryAdd(id,sample.Directions[id]);
        }catch(Exception e){message.Text=e.Message;capture.IsEnabled=first!=null;}
    }
    void Preview(){
        InvalidatePreview();
        try{
            if(string.IsNullOrWhiteSpace(name.Text)||!choices.Any(c=>c.Box.IsChecked==true))throw new InvalidOperationException("Enter a name and select at least one change.");
            path=Path.Combine(Profiles.Folder,(string)profiles.SelectedItem);
            original=File.Exists(path)?File.ReadAllText(path):null;
            proposed=FeatureLearning.Preview(original==null?null:Profiles.Parse(original),name.Text,
                choices.Where(c=>c.Box.IsChecked==true).Select(c=>c.Need),first!.Directions.Keys,glob.IsChecked==true);
            var text=new TextBox{Text=proposed,IsReadOnly=true,Background=Brushes.Black,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            new InspectorDialog(this){Title="Review claimed feature · "+path,Width=760,Height=540,Content=text,WindowStartupLocation=WindowStartupLocation.CenterOwner}.ShowDialog();
            save.IsEnabled=true;
            message.Text="Review complete. Save profile writes only the displayed profile file.";
        }catch(Exception e){message.Text=e.Message;}
    }
    void Save(){
        if(path==null||proposed==null)return;
        try{
            Directory.CreateDirectory(Profiles.Folder);
            if((File.Exists(path)?File.ReadAllText(path):null)!=original)throw new IOException("The profile changed. Preview it again.");
            SnapshotExport.Save(path,proposed);
            InvalidatePreview();message.Text="Profile saved. Matching features appear on the next inventory.";
        }catch(Exception e){message.Text=e.Message;}
    }
}
