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
    [DllImport("ntdll")] static extern int NtOpenSection(out IntPtr handle,uint access,ref Attributes attributes);
    static readonly HashSet<string> denied=new(StringComparer.OrdinalIgnoreCase);
    // Probe read permission only. Never map or inspect the contents.
    static void CheckAccess(VendorSample sample){
        lock(denied)foreach(var path in sample.Sections){
            if(denied.Contains(path)){sample.AccessDenied=true;continue;}
            if(path.Length>32766)continue;
            var name=new Unicode{Buffer=Marshal.StringToHGlobalUni(path),Length=(ushort)(2*path.Length),Maximum=(ushort)(2*(path.Length+1))};
            var descriptor=Marshal.AllocHGlobal(Marshal.SizeOf<Unicode>());
            try{
                Marshal.StructureToPtr(name,descriptor,false);
                var attr=new Attributes{Length=Marshal.SizeOf<Attributes>(),Name=descriptor};
                int status=NtOpenSection(out var handle,4,ref attr);
                if(status>=0)NtClose(handle);
                else if(status==unchecked((int)0xC0000022)){denied.Add(path);sample.AccessDenied=true;}
            }finally{Marshal.FreeHGlobal(descriptor);Marshal.FreeHGlobal(name.Buffer);}
        }
    }
    static void Sections(string path,VendorSample sample){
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
                    var kind=entry.Type.ToString();
                    if(kind is not ("Section" or "Event" or "Mutant" or "Semaphore"))continue;
                    var full=path+"\\"+candidate;
                    sample.Objects.Add(new(kind,full));
                    if(kind=="Section")sample.Sections.Add(full);
                }
            }while(status==0x105); // STATUS_MORE_ENTRIES
            if(status<0 && status!=unchecked((int)0x8000001A))sample.Errors.Add($"Sections {path}: unknown · NTSTATUS 0x{status:X8}");
        }finally{if(handle!=IntPtr.Zero)NtClose(handle);Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(descriptor);Marshal.FreeHGlobal(name.Buffer);}
    }
    internal static IEnumerable<string> Lines(VendorSample v)=>
        v.Services.Select(s=>$"{s.Name} · {s.State} · PID {s.Pid} · {s.Version}")
        .Concat(v.Processes).Concat(v.Relations.Select(r=>r.Text)).Concat(v.Errors);

    internal static void Read(Snapshot s,AudioHostModules hosts){
        var v=s.Vendor;
        v.ModuleComplete=hosts.CompleteModules!=null;
        foreach(var m in hosts.Observed)v.Modules.Add(SystemProbe.Image(m.Path) with{Pid=m.Pid});
        foreach(var path in s.Effects.Values.Select(a=>a.Dll).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            v.EffectFiles.Add(SystemProbe.Image(path));
        var profiles=Profiles.Load(s.Problems);
        // The service and process scan has joined the endpoint scan before this step.
        Sections(@"\BaseNamedObjects",v);
        using var self=Process.GetCurrentProcess();
        foreach(var id in v.Tree.Select(p=>p.Session).Append(self.SessionId).Where(i=>i>0).Distinct())
            Sections($@"\Sessions\{id}\BaseNamedObjects",v);
        if(!v.ProcessComplete || v.Tree.Any(p=>p.Session<0 && p.Pid>4))v.Errors.Add("Session directory coverage incomplete");
        var extra=profiles.SelectMany(p=>p.Features).SelectMany(f=>f.Needs).SelectMany(n=>n.Holders??[]).ToArray();
        var apps=s.Nodes.Values.Where(n=>n.Kind=="Process").Select(n=>n.Id).ToHashSet();
        foreach(var p in v.Tree.Where(p=>apps.Contains("pid:"+p.Pid) || p.ServiceChild || v.Services.Any(a=>a.Pid==p.Pid) || p.Name.Equals("audiodg.exe",StringComparison.OrdinalIgnoreCase) || extra.Any(n=>Profiles.Exe(n,p.Name))))
            HandleProbe.Scan(v,p);
        CheckAccess(v);
        Relations.Analyze(s);
        foreach(var profile in profiles)Profiles.Apply(s,profile);
        s.VendorComponents.AddRange(Lines(v));
    }
}
