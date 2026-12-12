using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioInspector;
internal static class VendorEvidence {
    [StructLayout(LayoutKind.Sequential)] struct Unicode {
        public ushort Length,Maximum; public IntPtr Buffer;
        public override string ToString()=>Marshal.PtrToStringUni(Buffer,Length/2)??"";
    }
    [StructLayout(LayoutKind.Sequential)] struct Attributes {
        public int Length; public IntPtr Root,Name; public uint Flags; public IntPtr Security,Quality;
    }
    [StructLayout(LayoutKind.Sequential)] struct Entry { public Unicode Name,Type; }
    [DllImport("ntdll")] static extern int NtOpenDirectoryObject(out IntPtr handle,uint access,ref Attributes attributes);
    [DllImport("ntdll")] static extern int NtQueryDirectoryObject(IntPtr handle,IntPtr buffer,uint size,byte single,byte restart,ref uint context,out uint used);
    [DllImport("ntdll")] static extern int NtClose(IntPtr handle);
    static void Sections(string path,VendorSample sample,string[] patterns){
        var name=new Unicode{Buffer=Marshal.StringToHGlobalUni(path),Length=(ushort)(2*path.Length),Maximum=(ushort)(2*(path.Length+1))};
        var descriptor=Marshal.AllocHGlobal(Marshal.SizeOf<Unicode>());
        var buffer=Marshal.AllocHGlobal(65536);
        IntPtr handle=IntPtr.Zero;
        try{
            Marshal.StructureToPtr(name,descriptor,false);
            var attr=new Attributes{Length=Marshal.SizeOf<Attributes>(),Name=descriptor,Flags=64};
            int status=NtOpenDirectoryObject(out handle,1,ref attr);
            if(status<0){sample.Errors.Add($"Sections {path}: unknown · NTSTATUS 0x{status:X8}");return;}
            uint context=0;
            do{
                status=NtQueryDirectoryObject(handle,buffer,65536,0,0,ref context,out var used);
                if(status<0 || status==unchecked((int)0x8000001A))break;
                for(int offset=0;offset+Marshal.SizeOf<Entry>()<=used;offset+=Marshal.SizeOf<Entry>()){
                    var entry=Marshal.PtrToStructure<Entry>(buffer+offset);
                    if(entry.Name.Buffer==IntPtr.Zero)break;
                    string candidate=entry.Name.ToString();
                    if(entry.Type.ToString()=="Section" && (candidate.StartsWith("MAPPING-FILE-",StringComparison.OrdinalIgnoreCase)
                        || candidate.EndsWith("-SOUND-RADAR",StringComparison.OrdinalIgnoreCase)
                        || patterns.Any(t=>candidate.Contains(t,StringComparison.OrdinalIgnoreCase))))
                        sample.Sections.Add(path+"\\"+candidate);
                }
            }while(status==0x105); // STATUS_MORE_ENTRIES
            if(status<0 && status!=unchecked((int)0x8000001A))sample.Errors.Add($"Sections {path}: unknown · NTSTATUS 0x{status:X8}");
        }finally{if(handle!=IntPtr.Zero)NtClose(handle);Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(descriptor);Marshal.FreeHGlobal(name.Buffer);}
    }
    internal static void Read(Snapshot s){
        using var services=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        var tokens=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Dolby","DAX3API"};
        foreach(var file in s.Effects.Values.Select(a=>a.Dll).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                var company=FileVersionInfo.GetVersionInfo(file).CompanyName;
                var token=company?.Split([' ', ',','.'],StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if(token?.Length>=3 && !token.Equals("Microsoft",StringComparison.OrdinalIgnoreCase))tokens.Add(token);
            }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
        }
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"DolbyDAXAPI"};
        int denied=0;
        if(services!=null)foreach(var key in services.GetSubKeyNames()){
            try{
                using var svc=services.OpenSubKey(key);
                var image=svc?.GetValue("ImagePath") as string;
                var type=svc?.GetValue("Type") as int?;
                if(image!=null && (type.GetValueOrDefault()&0x30)!=0 && tokens.Any(t=>(key+" "+image).Contains(t,StringComparison.OrdinalIgnoreCase)))
                    names.Add(key);
            }catch(UnauthorizedAccessException){denied++;}catch(System.Security.SecurityException){denied++;}
        }
        if(denied>0)s.VendorComponents.Add($"Service coverage incomplete · {denied} registrations inaccessible");
        foreach(var proc in Process.GetProcesses())using(proc){
            try{
                if(tokens.Any(t=>proc.ProcessName.Contains(t,StringComparison.OrdinalIgnoreCase)))
                    s.Vendor.Processes.Add($"{proc.ProcessName}.exe · PID {proc.Id}");
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        foreach(var name in names)s.Vendor.Services.Add(ServiceProbe.Read(name));
        s.Vendor=Refresh(s);
        s.VendorComponents.AddRange(Lines(s.Vendor));
    }
    internal static IEnumerable<string> Lines(VendorSample sample)=>
        sample.Services.Select(v=>$"{v.Name} · {v.State} · PID {v.Pid?.ToString()??"—"}")
        .Concat(sample.Processes).Concat(sample.Sections).Concat(sample.Errors);

    internal static VendorSample Refresh(Snapshot s){
        var sample=new VendorSample();
        sample.Processes.AddRange(s.Vendor.Processes);
        foreach(var service in s.Vendor.Services)sample.Services.Add(ServiceProbe.Read(service.Name));
        string[] patterns=s.Directions.Keys.Select(id=>id[(id.LastIndexOf('.')+1)..].Trim('{','}'))
            .Where(id=>id.Length>=8).Concat(["Dolby","DAX3API"]).ToArray();
        Sections(@"\BaseNamedObjects",sample,patterns);
        using var current=Process.GetCurrentProcess();
        if(current.SessionId!=0)Sections($@"\Sessions\{current.SessionId}\BaseNamedObjects",sample,patterns);
        foreach(var (id,flow) in s.Directions)
            if(flow=="Render")sample.Radar[id]=sample.Check(id);
        return sample;
    }
}
