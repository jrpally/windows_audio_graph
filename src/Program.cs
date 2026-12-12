using System.Windows;
namespace AudioInspector;
internal static class Program {
    [STAThread] public static int Main(string[] args){
        if(args.SequenceEqual(new[]{"--test-protocol"}))return ProtocolTests.Run();
        if(args.SequenceEqual(new[]{"--test-flow"}))return FlowTests.Run();
        if(args.SequenceEqual(new[]{"--test-layouts"}))return ChannelLayoutTests.Run();
        if(args.Length==2 && args[0] is "--snapshot" or "--diagnose"){
            var snapshot=Inventory.Read(CancellationToken.None).GetAwaiter().GetResult();
            var frame=args[0]=="--diagnose"?SnapshotExport.FirstFrame().GetAwaiter().GetResult():null;
            SnapshotExport.Write(args[1],snapshot,frame);
            return 0;
        }
        return new Application().Run(new Inspector(new NativeRouteSource()));
    }
}
