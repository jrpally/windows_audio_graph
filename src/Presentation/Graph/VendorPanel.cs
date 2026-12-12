using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AudioInspector;

internal sealed class VendorPanel : Grid {
    readonly StackPanel body=new(){Margin=new Thickness(12)};
    readonly string endpoint;
    string last="";
    public VendorPanel(string id,double width){
        endpoint=id;
        Width=width;
        Children.Add(new Rectangle{Stroke=Brushes.SlateGray,StrokeDashArray=new DoubleCollection{5,4},RadiusX=10,RadiusY=10});
        Children.Add(body);
    }

    public void Show(VendorSample sample){
        var lines=VendorEvidence.Lines(sample).Where(line=>sample.Related(endpoint,line)).ToList();
        if(sample.LastExportSections!=null && sample.Errors.Count==0){
            lines.AddRange(sample.Sections.Except(sample.LastExportSections).Where(n=>sample.Related(endpoint,n)).Select(n=>"+ Since export · "+n));
            lines.AddRange(sample.LastExportSections.Except(sample.Sections).Where(n=>sample.Related(endpoint,n)).Select(n=>"− Since export · "+n));
        }
        lines.AddRange(sample.Changes.Where(c=>sample.Related(endpoint,c.Section)).Take(6).Select(c=>$"{c.TimeUtc:HH:mm:ss.fff} UTC · {c.Action} · {c.Section}"));
        Visibility=lines.Count==0?Visibility.Collapsed:Visibility.Visible;
        string signature=string.Join("\n",lines);
        if(signature==last)return;
        last=signature;
        body.Children.Clear();
        body.Children.Add(new TextBlock{Text="Related components · name matches only",Foreground=Brushes.White,FontWeight=FontWeights.Bold});
        foreach(var line in lines)body.Children.Add(new TextBlock{Text=line,Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap});
    }
}
