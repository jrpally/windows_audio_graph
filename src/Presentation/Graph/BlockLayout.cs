using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AudioInspector;

internal sealed class BlockLayout(Canvas canvas){
    readonly Dictionary<string,Vector> offsets=new();
    readonly Dictionary<string,List<FrameworkElement>> groups=new();
    readonly List<Action> redraw=[];
    double baseWidth,baseHeight;

    internal void Begin(){
        groups.Clear();
        redraw.Clear();
    }

    internal void Attach(string key,params FrameworkElement[] parts){
        if(!groups.TryGetValue(key,out var group))groups[key]=group=[];
        foreach(var part in parts){
            part.Tag=key;
            group.Add(part);
        }
    }

    internal void Complete(DiagramMap map){
        baseWidth=canvas.Width;
        baseHeight=canvas.Height;
        foreach(var item in canvas.Children){
            if(item is Line line){
                var start=new Point(line.X1,line.Y1);
                var end=new Point(line.X2,line.Y2);
                redraw.Add(()=>{
                    var a=map.Translate(start);
                    var b=map.Translate(end);
                    line.X1=a.X;line.Y1=a.Y;
                    line.X2=b.X;line.Y2=b.Y;
                });
            }else if(item is Polyline route){
                var points=route.Points.ToArray();
                redraw.Add(()=>route.Points=new PointCollection(points.Select(map.Translate)));
            }
        }
        foreach(var (key,parts) in groups){
            if(parts[0] is Border card)map.Bind(new Point(Canvas.GetLeft(card)+card.Width/2,Canvas.GetTop(card)),key,offsets);
            if(offsets.ContainsKey(key))Apply(key);
        }
        if(offsets.Count>0)UpdateLinks();
    }

    internal Action<Vector>? Grab(DependencyObject? target){
        while(target is Visual && target!=canvas){
            if(target is FrameworkElement {Tag:string key} && groups.TryGetValue(key,out var parts)){
                var start=offsets.GetValueOrDefault(key);
                double left=Canvas.GetLeft(parts[0]),top=Canvas.GetTop(parts[0]);
                return delta=>{
                    if(!groups.ContainsKey(key))return;
                    offsets[key]=new Vector(Math.Max(-left,start.X+delta.X),Math.Max(-top,start.Y+delta.Y));
                    Apply(key);
                    UpdateLinks();
                };
            }
            target=VisualTreeHelper.GetParent(target);
        }
        return null;
    }

    void Apply(string key){
        var distance=offsets.GetValueOrDefault(key);
        foreach(var part in groups[key]){
            part.RenderTransform=new TranslateTransform(distance.X,distance.Y);
            canvas.Width=Math.Max(canvas.Width,Canvas.GetLeft(part)+distance.X+(double.IsNaN(part.Width)?part.DesiredSize.Width:part.Width)+12);
            canvas.Height=Math.Max(canvas.Height,Canvas.GetTop(part)+distance.Y+(double.IsNaN(part.Height)?part.DesiredSize.Height:part.Height)+12);
        }
    }

    void UpdateLinks(){
        foreach(var update in redraw)update();
    }

    internal void Reset(){
        offsets.Clear();
        foreach(var key in groups.Keys)Apply(key);
        canvas.Width=baseWidth;
        canvas.Height=baseHeight;
        UpdateLinks();
    }
}
