using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;

internal sealed class GraphAlerts {
    internal DockPanel Panel {get;}=new(){Background=new SolidColorBrush(Color.FromRgb(37,31,20)),Visibility=Visibility.Collapsed};
    readonly ComboBox entries=new(){Margin=new Thickness(5),DisplayMemberPath=nameof(Alert.Label)};
    readonly Button jump=new(){Content="Show change",Margin=new Thickness(5),Padding=new Thickness(8,2,8,2)};
    readonly List<Alert> recent=[];
    readonly Dictionary<Alert,Border> targets=new();
    sealed record Alert(Change Event,string? Endpoint,Assignment? Effect){
        public string Label=>$"{Event.TimeUtc:HH:mm:ss} UTC   {Event.Device}   ·   {Event.Summary}";
    }
    internal GraphAlerts(){
        Panel.Children.Add(new TextBlock{Text="Recent changes",Foreground=Brushes.Gold,Margin=new Thickness(8),VerticalAlignment=VerticalAlignment.Center});
        DockPanel.SetDock(jump,Dock.Right);
        Panel.Children.Add(jump);
        Panel.Children.Add(entries);
        entries.SelectionChanged+=(_,_)=>Describe();
        jump.Click+=(_,_)=>{
            if(entries.SelectedItem is Alert item && targets.TryGetValue(item,out var card))card.BringIntoView();
        };
    }
    void Describe(){
        if(entries.SelectedItem is not Alert item)return;
        jump.IsEnabled=targets.ContainsKey(item);
        entries.ToolTip=$"{item.Label}\nBefore: {item.Event.Before}\nAfter: {item.Event.After}\n{item.Event.Details}";
    }
    internal void Update(Snapshot before,Snapshot after,Change[] changes,string direction){
        recent.RemoveAll(a=>after.FinishedUtc-a.Event.TimeUtc>=TimeSpan.FromSeconds(30));
        var batch=new List<Alert>();
        foreach(var change in changes){
            void Add(string id,Assignment? effect){
                if((after.Directions.GetValueOrDefault(id)??before.Directions.GetValueOrDefault(id))==direction)
                    batch.Add(new(change,id,effect));
            }
            if(change.PluginId is string cls){
                var matches=after.Effects.Values.Concat(before.Effects.Values)
                    .Where(e=>e.Clsid.Equals(cls,StringComparison.OrdinalIgnoreCase))
                    .DistinctBy(e=>(e.Endpoint,e.PathType,e.Stage)).ToArray();
                if(matches.Length==0)batch.Add(new(change,null,null));
                foreach(var effect in matches)
                    AddPlugin(effect);
                void AddPlugin(Assignment effect){
                    var name=(after.Nodes.GetValueOrDefault(effect.Endpoint)??before.Nodes.GetValueOrDefault(effect.Endpoint))?.Name;
                    if((after.Directions.GetValueOrDefault(effect.Endpoint)??before.Directions.GetValueOrDefault(effect.Endpoint))==direction)
                        batch.Add(new(change with{Component=$"{change.Component} · {name} · {effect.Stage} · {effect.PathType}"},effect.Endpoint,effect));
                }
            }else if(change.EndpointId is string id && (change.Effect!=null ||
                change.Property is "Device connected" or "Device enabled" or "Device disabled" or "Device disconnected"
                    or "Endpoint first seen" or "Endpoint no longer observed" or "Media offload" or "Device name" or Enhancements.Label))
                Add(id,change.Effect);
        }
        recent.InsertRange(0,batch.OrderByDescending(a=>a.Event.Property=="Effect assigned"));
        if(recent.Count>200)recent.RemoveRange(200,recent.Count-200);
    }
    internal void Begin(){
        targets.Clear();
        Panel.Visibility=Visibility.Collapsed;
    }
    internal void Mark(Border card,string endpoint,string? path=null,string? stage=null){
        var matches=recent.Where(a=>a.Endpoint==endpoint && (stage==null ||
            (a.Effect?.PathType==path && (a.Effect?.Stage switch{"LFX"=>"SFX","GFX"=>"EFX",var value=>value})==stage))).ToArray();
        if(matches.Length==0)return;
        foreach(var item in matches){
            if(stage==null)targets.TryAdd(item,card);
            else if(!targets.TryGetValue(item,out var prior)||prior.Child is StackPanel)targets[item]=card;
        }
        card.BorderBrush=Brushes.Gold;
        card.ToolTip=string.Join("\n",matches.Take(5).Select(a=>a.Label))+"\n"+card.ToolTip;
    }
    internal void Show(){
        if(recent.Count==0)return;
        if(!entries.Items.Cast<Alert>().SequenceEqual(recent)){
            entries.ItemsSource=recent.ToArray();
            entries.SelectedIndex=0;
        }
        Describe();
        Panel.Visibility=Visibility.Visible;
    }
}
