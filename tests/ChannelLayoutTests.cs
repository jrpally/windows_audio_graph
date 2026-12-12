namespace AudioInspector;
internal static class ChannelLayoutTests {
    public static int Run(){
        foreach(var (layout,mask,expected) in new (string,uint,string)[]{
            ("Stereo",3,"FL FR"),("5.1 rear",0x3f,"FL FR FC LFE BL BR"),
            ("5.1 side",0x60f,"FL FR FC LFE SL SR"),("7.1 surround",0x63f,"FL FR FC LFE BL BR SL SR"),
            ("5.1.2",0x560f,"FL FR FC LFE SL SR TFL TFR"),("7.1.4",0x2d63f,"FL FR FC LFE BL BR SL SR TFL TFR TBL TBR")}){
            int count=expected.Split(' ').Length;
            if(ChannelPanel.Layout(count,mask)!=layout || string.Join(" ",ChannelPanel.Names(count,mask))!=expected)
                throw new InvalidOperationException("Channel mapping failed for "+layout);
        }
        foreach(uint mask in new uint[]{0,4,0xC0000000})
            if(!ChannelPanel.Names(2,mask).SequenceEqual(new[]{"Ch 1","Ch 2"}))
                throw new InvalidOperationException("Unknown channel mapping was labeled");
        return 0;
    }
}
