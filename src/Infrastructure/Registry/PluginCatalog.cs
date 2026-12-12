using Microsoft.Win32;

namespace AudioInspector;

public record PluginRegistration(string Name,string Path,string Source,string ClassId);

internal static class PluginCatalog {
    internal static Dictionary<string,PluginRegistration> Read(){
        var entries=new Dictionary<string,PluginRegistration>(StringComparer.OrdinalIgnoreCase);
        void Scan(RegistryKey root,string prefix){
            using var list=root.OpenSubKey(@"AudioEngine\AudioProcessingObjects");
            foreach(var key in list?.GetSubKeyNames()??[]){
                if(!Guid.TryParse(key,out var guid))continue;
                using var item=list!.OpenSubKey(key)??throw new System.IO.IOException("Registration changed during scan");
                using var cls=root.OpenSubKey(prefix+@"CLSID\"+guid.ToString("B"));
                using var server=cls?.OpenSubKey("InprocServer32");
                var path=server?.GetValue(null) as string;
                var name=item.GetValue("FriendlyName") as string??cls?.GetValue(null) as string
                    ??item.GetValue(null) as string??System.IO.Path.GetFileName(path)??"Unnamed audio effect";
                entries[item.Name]=new(name,path??"DLL path unavailable",item.Name,guid.ToString("B"));
            }
        }
        using var classes=RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot,RegistryView.Registry64);
        Scan(classes,"");
        using var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        using var drivers=machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}");
        foreach(var number in drivers?.GetSubKeyNames()??[]){
            if(!int.TryParse(number,out _))continue;
            using var driver=drivers!.OpenSubKey(number);
            if(driver!=null)Scan(driver,@"Classes\");
        }
        return entries;
    }
}

