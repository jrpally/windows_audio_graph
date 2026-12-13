using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Globalization;
namespace AudioInspector;

internal static class SystemProbe {
    static readonly Dictionary<string,(DateTime Stamp,ImageInfo Info)> cache=new(StringComparer.OrdinalIgnoreCase);
    internal static ImageInfo Image(string path){
        var info=new ImageInfo(Path.GetFileName(path),path,null,null);
        if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\")||path.StartsWith("//"))return info;
        try{
            var stamp=File.GetLastWriteTimeUtc(path);
            lock(cache)if(cache.TryGetValue(path,out var hit)&&stamp==hit.Stamp)return hit.Info;
            info=info with{Version=FileVersionInfo.GetVersionInfo(path).FileVersion};
#pragma warning disable SYSLIB0057, SYSLIB0026
            try{using var cert=X509Certificate.CreateFromSignedFile(path);info=info with{Publisher=cert.Subject};}
            catch(System.Security.Cryptography.CryptographicException){}
#pragma warning restore SYSLIB0057, SYSLIB0026
            lock(cache)cache[path]=(stamp,info);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception){}
        return info;
    }
    static string? Exe(string? raw){
        if(string.IsNullOrWhiteSpace(raw))return null;
        var value=Environment.ExpandEnvironmentVariables(raw.Trim());
        if(value.StartsWith('"'))return value.Split('"')[1];
        int i=value.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
        return i<0?value:value[..(i+4)];
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ProcessEntry {
        public uint Size,Usage;
        public int Pid;
        public nuint Heap;
        public uint Module,Threads;
        public int Parent,Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
    }
    [DllImport("kernel32")] static extern nint CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32",SetLastError=true)] static extern bool Process32FirstW(nint h,ref ProcessEntry entry);
    [DllImport("kernel32",SetLastError=true)] static extern bool Process32NextW(nint h,ref ProcessEntry entry);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32")] static extern bool ProcessIdToSessionId(int pid,out int session);
    [DllImport("kernel32")] static extern nint OpenProcess(uint rights,bool inherit,int pid);
    [DllImport("ntdll")] static extern int NtQueryInformationProcess(nint process,int kind,nint buffer,int size,out int used);
    [DllImport("advapi32")] static extern nint OpenSCManagerW(nint machine,nint database,int access);
    [DllImport("advapi32")] static extern bool CloseServiceHandle(nint h);
    [DllImport("advapi32",SetLastError=true)] static extern bool EnumServicesStatusExW(nint scm,int level,uint type,uint state,nint buffer,int size,out int needed,out int count,ref int resume,nint group);

    static string? Arguments(int pid){
        var h=OpenProcess(0x1000,false,pid);
        if(h==0)return null;
        var buffer=Marshal.AllocHGlobal(65568);
        try{
            if(NtQueryInformationProcess(h,60,buffer,65568,out int used)!=0||used<16)return null;
            int length=(ushort)Marshal.ReadInt16(buffer);
            var ptr=Marshal.ReadIntPtr(buffer,8);
            return ptr>=buffer && ptr+length<=buffer+used?Marshal.PtrToStringUni(ptr,length/2):null;
        }finally{Marshal.FreeHGlobal(buffer);CloseHandle(h);}
    }
    static void Services(VendorSample v,Dictionary<int,ProcessInfo> rows){
        var scm=OpenSCManagerW(0,0,4);
        if(scm==0){v.ServiceError="Service list inaccessible";return;}
        const int size=256*1024;
        var buffer=Marshal.AllocHGlobal(size);
        try{
            int resume=0;
            do{
                bool ok=EnumServicesStatusExW(scm,0,0x30,3,buffer,size,out _,out int count,ref resume,0);
                int error=Marshal.GetLastWin32Error();
                for(int i=0;i<count;i++){
                    var row=buffer+i*(IntPtr.Size==8?56:44);
                    var name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(row))!;
                    var status=row+2*IntPtr.Size;
                    int pid=Marshal.ReadInt32(status,28);
                    string[] states=["Unknown","Stopped","Starting","Stopping","Running","Resuming","Pausing","Paused"];
                    var proc=rows.GetValueOrDefault(pid);
                    string? path=null;
                    try{
                        using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+name);
                        path=Exe(key?.GetValue("ImagePath") as string);
                    }catch(Exception e) when(e is UnauthorizedAccessException or IOException or System.Security.SecurityException){}
                    path??=proc?.ImagePath;
                    var file=path==null?null:Image(path);
                    v.Services.Add(new(name,states[Marshal.ReadInt32(status,4)],pid==0?null:(uint)pid,pid==0?null:proc?.StartUtc,path,file?.Version,file?.Publisher));
                }
                if(ok){v.ServiceComplete=true;break;}
                if(error!=234||count==0){v.ServiceError=$"Service enumeration incomplete · Windows error {error}";break;}
            }while(true);
        }finally{CloseServiceHandle(scm);Marshal.FreeHGlobal(buffer);}
    }
    internal static void Inventory(VendorSample v){
        var rows=new Dictionary<int,ProcessInfo>();
        var h=CreateToolhelp32Snapshot(2,0);
        if(h!=-1)try{
            var entry=new ProcessEntry{Size=(uint)Marshal.SizeOf<ProcessEntry>()};
            for(bool more=Process32FirstW(h,ref entry);more;more=Process32NextW(h,ref entry)){
                DateTime? start=null;
                try{using var p=Process.GetProcessById(entry.Pid);start=p.StartTime.ToUniversalTime();}
                catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
                int session=ProcessIdToSessionId(entry.Pid,out var n)?n:-1;
                rows[entry.Pid]=new(entry.Pid,entry.Parent,session,entry.Name,start,null,null,false);
            }
            v.ProcessComplete=Marshal.GetLastWin32Error()==18;
        }finally{CloseHandle(h);}
        Services(v,rows);
        var roots=v.Services.Where(s=>s.Pid!=null).Select(s=>(int)s.Pid!.Value).ToHashSet();
        bool Child(ProcessInfo p){
            var seen=new HashSet<int>();
            while(p.Parent>0 && seen.Add(p.Parent) && rows.TryGetValue(p.Parent,out var parent)){
                if(parent.StartUtc>p.StartUtc)return false;
                if(roots.Contains(parent.Pid))return true;
                p=parent;
            }
            return false;
        }
        var children=rows.Values.Where(Child).Select(p=>p.Pid).ToHashSet();
        foreach(var p in rows.Values){
            var row=p;
            if(children.Contains(p.Pid)){
                string? path=null;
                try{using var proc=Process.GetProcessById(p.Pid);path=proc.MainModule?.FileName;}
                catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
                row=p with{ServiceChild=true,ImagePath=path,CommandLine=Arguments(p.Pid)};
                v.Processes.Add($"{p.Name} · PID {p.Pid} · parent {p.Parent}");
            }
            v.Tree.Add(row);
        }
    }
}