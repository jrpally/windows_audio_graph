namespace AudioInspector;
internal static class ProtocolTests {
    public static int Run(){
        string[] fields=["route","endpoint","Speakers","Playback","session","42","Active","Session","0","0x0","2","3","48000","Shared mix","Off","0,0.5"];
        if(!NativeRouteSource.TryParse(fields,out var sample) || sample!.Signal.Peak!=0 || sample.Signal.Peaks[1]!=0.5)
            throw new InvalidOperationException("Valid stereo sample was lost.");
        fields[8]="";
        if(!NativeRouteSource.TryParse(fields,out sample) || sample!.Signal.Peak!=null)
            throw new InvalidOperationException("Unavailable level became silence.");
        foreach(var invalid in new[]{"bad","NaN","-1","1.1","0,"}){
            fields[15]=invalid;
            if(NativeRouteSource.TryParse(fields,out _))throw new InvalidOperationException("Invalid channel sample accepted.");
        }
        return 0;
    }
}
