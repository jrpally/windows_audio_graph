using System.Runtime.InteropServices;
using System.Security.Principal;
namespace AudioInspector;

internal static class HandleProbe {
    // ProcessSnapshot.h, x64 PSS_HANDLE_ENTRY through ObjectName, followed by the type union.
    [StructLayout(LayoutKind.Sequential,Size=136)]
    struct Entry {
        public nint Handle;
        public uint Flags,Kind;
        public long Captured;
        public uint Attributes,Access,Count,References,Paged,NonPaged;
        public long Created;
        public ushort TypeLength;
        public nint Type;
        public ushort NameLength;
        public nint Name;
    }
    [DllImport("kernel32")] static extern nint OpenProcess(uint rights,bool inherit,int pid);
    [DllImport("kernel32")] static extern int PssCaptureSnapshot(nint process,uint flags,uint context,out nint snapshot);
    [DllImport("kernel32")] static extern int PssWalkMarkerCreate(nint allocator,out nint marker);
    [DllImport("kernel32")] static extern int PssWalkSnapshot(nint snapshot,int kind,nint marker,out Entry entry,int size);
    [DllImport("kernel32")] static extern int PssWalkMarkerFree(nint marker);
    [DllImport("kernel32")] static extern int PssFreeSnapshot(nint process,nint snapshot);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    internal static void Scan(VendorSample v,ProcessInfo p){
        using var identity=WindowsIdentity.GetCurrent();
        if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)){
            v.Coverage[p.Pid]="holders: unknown (run as Administrator)";return;
        }
        Walk(v,p);
    }
    internal static void Walk(VendorSample v,ProcessInfo p){
        v.Coverage[p.Pid]="holders: unknown (access denied or process exited)";
        if(!Environment.Is64BitProcess || p.Pid<=0)return;
        var process=OpenProcess(0x450,false,p.Pid);
        if(process==0)return;
        nint snapshot=0,marker=0;
        try{
            int rc=PssCaptureSnapshot(process,0x3C,0,out snapshot);
            if(rc==0)rc=PssWalkMarkerCreate(0,out marker);
            if(rc!=0){v.Coverage[p.Pid]=$"holders: unknown (Windows error {rc})";return;}
            var seen=new HashSet<string>();
            while(true){
                rc=PssWalkSnapshot(snapshot,2,marker,out var e,Marshal.SizeOf<Entry>());
                if(rc!=0)break;
                if(e.Name==0 || e.NameLength==0 )continue;
                string type=e.Kind switch{3=>"Mutant",4=>"Event",5=>"Section",6=>"Semaphore",_=>e.Type==0?"":Marshal.PtrToStringUni(e.Type,e.TypeLength/2)!.TrimEnd((char)0)};
                if(type is not ("Section" or "Mutant" or "Event" or "Semaphore"))continue;
                string name=Marshal.PtrToStringUni(e.Name,e.NameLength/2)!.TrimEnd((char)0);
                if(seen.Add(name))v.Handles.Add(new(p.Pid,p.Name,type,name));
            }
            v.Coverage[p.Pid]=rc==259?"Checked":$"holders: unknown (Windows error {rc})";
        }finally{
            if(marker!=0)PssWalkMarkerFree(marker);
            if(snapshot!=0)PssFreeSnapshot(-1,snapshot);
            CloseHandle(process);
        }
    }
}
