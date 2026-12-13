using System.IO;
using System.Text.Json;

namespace AudioInspector;
public record BrowserTab(int TabId,int WindowId,bool? Muted);
public record BrowserSample(string Schema,DateTime Utc,BrowserTab[] Tabs){
    internal static BrowserSample Read(string path,DateTime now){
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(file.Length>65536)throw new InvalidDataException("Unexpected file size");
        var data=JsonSerializer.Deserialize<BrowserSample>(file);
        if(data?.Schema!="GraphAudioTabs/1"||data.Tabs==null||data.Tabs.Any(t=>t==null||t.TabId<=0||t.WindowId<=0)
            ||data.Tabs.DistinctBy(t=>t.TabId).Count()!=data.Tabs.Length)throw new InvalidDataException("Invalid Chrome tab sample");
        if(data.Utc.Kind!=DateTimeKind.Utc||data.Utc>now.AddSeconds(1)||now-data.Utc>TimeSpan.FromSeconds(8))
            throw new InvalidDataException("Sample expired. Check the helper page.");
        return data;
    }
}
