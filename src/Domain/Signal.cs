namespace AudioInspector;
internal record Signal(string Direction,double? Peak,int Channels,uint Mask,int Rate,string Source,string Spatial,double[] Peaks);

