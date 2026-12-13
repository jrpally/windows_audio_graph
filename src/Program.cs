using System.Windows;
using System.Security.Principal;
namespace AudioInspector;
internal static class Program {
    [STAThread] public static int Main(string[] args){
        using var identity=WindowsIdentity.GetCurrent();
        if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)){
            const string message="Administrator access is required. Open AudioInspector.exe and approve the Windows prompt, or use an elevated terminal.";
            if(args.Length==0)MessageBox.Show(message,"Windows Audio Pipeline Inspector",MessageBoxButton.OK,MessageBoxImage.Information);
            else Console.Error.WriteLine(message);
            return 740;
        }
        if(args.SequenceEqual(new[]{"--test-protocol"}))return ProtocolTests.Run();
        if(args.SequenceEqual(new[]{"--test-flow"}))return FlowTests.Run();
        if(args.SequenceEqual(new[]{"--test-layouts"}))return ChannelLayoutTests.Run();
        if(args.Length==2 && args[0] is "--snapshot" or "--diagnose" or "--graph-text"){
            var snapshot=Inventory.Read(CancellationToken.None).GetAwaiter().GetResult();
            var frame=args[0]!="--snapshot"?SnapshotExport.FirstFrame().GetAwaiter().GetResult():null;
            SnapshotExport.Write(args[1],snapshot,frame,args[0]=="--graph-text");
            return 0;
        }
        return new Application{ShutdownMode=ShutdownMode.OnMainWindowClose}.Run(new Inspector(new NativeRouteSource()));
    }
}
