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
        var state=sample.Radar.GetValueOrDefault(endpoint)??sample.Check(endpoint);
        var lines=VendorEvidence.Lines(sample).ToList();
        if(sample.LastExportSections!=null && sample.Errors.Count==0){
            lines.AddRange(sample.Sections.Except(sample.LastExportSections).Select(n=>"+ Since export · "+n));
            lines.AddRange(sample.LastExportSections.Except(sample.Sections).Select(n=>"− Since export · "+n));
        }
        lines.AddRange(sample.Changes.Take(6).Select(c=>$"{c.TimeUtc:HH:mm:ss.fff} UTC · {c.Action} · {c.Section}"));
        string signature=state+string.Join("\n",lines);
        if(signature==last)return;
        last=signature;
        body.Children.Clear();
        body.Children.Add(new TextBlock{Text="Vendor components (not in the audio flow)",Foreground=Brushes.White,FontWeight=FontWeights.Bold});
        var indicators=new WrapPanel();
        body.Children.Add(indicators);
        void Light(string name,bool? value){
            indicators.Children.Add(new TextBlock{
                Text=$"● {name} · "+(value switch{true=>"Yes",false=>"No",_=>"Unknown"}),
                Foreground=value switch{true=>Brushes.MediumSeaGreen,false=>Brushes.Salmon,_=>Brushes.LightGray},
                Margin=new Thickness(0,6,16,6)
            });
        }
        Light("DolbyDAXAPI running",state.Service);
        Light("SOUND-RADAR",state.SoundRadar);
        Light("REALTIME_HT",state.Realtime);
        foreach(var line in lines)body.Children.Add(new TextBlock{Text=line,Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap});
    }
}
