using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace AudioInspector;

internal sealed class NativeRouteSource : IRouteSource {
    public async IAsyncEnumerable<RouteFrame> Read([EnumeratorCancellation] CancellationToken cancellation){
        using var process=new Process {StartInfo=new(Path.Combine(AppContext.BaseDirectory,"collector.exe"),"--monitor"){
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,UseShellExecute=false,CreateNoWindow=true}};
        process.Start();
        try {
            var routes=new List<RouteSample>();
            var gaps=new List<string>();
            var notices=new List<EndpointNotice>();
            int tick=0;
            while(await process.StandardOutput.ReadLineAsync(cancellation) is string line){
                var fields=line.Split('\t').Select(Uri.UnescapeDataString).ToArray();
                switch(fields[0]){
                    case "event":
                        if(fields.Length==5 && long.TryParse(fields[4],out long stamp) && stamp>=0 && stamp<=DateTime.MaxValue.ToFileTimeUtc())
                            notices.Add(new(fields[1],fields[2],fields[3],DateTime.FromFileTimeUtc(stamp)));
                        break;
                    case "error":
                        gaps.Add(string.Join(" · ",fields.Skip(1)));
                        break;
                    case "route":
                        if(TryParse(fields,out var route))routes.Add(route!);
                        else gaps.Add("Malformed route sample");
                        break;
                    case "frame":
                        yield return new RouteFrame(routes.ToArray(),gaps.ToArray(),tick%8==0,notices.ToArray());
                        notices.Clear();
                        routes.Clear();
                        if(++tick%8==0)gaps.Clear();
                        break;
                }
            }
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("Live collector disconnected.");
        } finally {
            if(!process.HasExited)process.Kill();
        }
    }

    internal static bool TryParse(string[] f,out RouteSample? route){
        route=null;
        if(f.Length!=16 || !int.TryParse(f[10],out int channels) || channels<0 ||
           !uint.TryParse(f[11],out uint mask) || !int.TryParse(f[12],out int rate) || rate<0)return false;
        static bool Peak(string value,out double peak)=>
            double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out peak) && peak>=0 && peak<=1;
        double? level=null;
        if(f[8].Length>0){
            if(!Peak(f[8],out double peak))return false;
            level=peak;
        }
        var values=f[15].Length==0?Array.Empty<string>():f[15].Split(',');
        var peaks=new double[values.Length];
        for(int i=0;i<values.Length;i++)if(!Peak(values[i],out peaks[i]))return false;
        var signal=new Signal(f[3],level,channels,mask,rate,f[13],f[14],peaks);
        route=new RouteSample(f[1],f[2],f[4],f[5],f[6],f[7],f[9],signal);
        return true;
    }
}
