using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace AudioInspector;

// One zlib stream, split into PNG IDAT chunks as compressed bytes arrive.
internal sealed class PngChunks(Stream destination):Stream {
    static readonly uint[] crcTable=Enumerable.Range(0,256).Select(i=>{
        uint value=(uint)i;
        for(int bit=0;bit<8;bit++)value=(value>>1)^((value&1)==0?0:0xedb88320u);
        return value;
    }).ToArray();

    void Chunk(ReadOnlySpan<byte> tag,ReadOnlySpan<byte> data){
        Span<byte> word=stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word,data.Length);
        destination.Write(word);
        destination.Write(tag);
        destination.Write(data);
        uint crc=uint.MaxValue;
        foreach(byte b in tag)crc=crcTable[(crc^b)&255]^(crc>>8);
        foreach(byte b in data)crc=crcTable[(crc^b)&255]^(crc>>8);
        BinaryPrimitives.WriteUInt32BigEndian(word,~crc);
        destination.Write(word);
    }

    internal void Encode(int width,int height,double dpiX,double dpiY,Action<Stream> rows){
        destination.Write([137,80,78,71,13,10,26,10]);
        Span<byte> header=stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header,width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..],height);
        header[8..].Clear();
        header[8]=8;
        header[9]=6; // RGBA
        Chunk("IHDR"u8,header);
        BinaryPrimitives.WriteInt32BigEndian(header,(int)Math.Round(dpiX/0.0254));
        BinaryPrimitives.WriteInt32BigEndian(header[4..],(int)Math.Round(dpiY/0.0254));
        header[8]=1;
        Chunk("pHYs"u8,header[..9]);
        using(var z=new ZLibStream(this,CompressionLevel.Fastest,true))rows(z);
        Chunk("IEND"u8,[]);
    }
    public override void Write(byte[] buffer,int offset,int count)=>Chunk("IDAT"u8,buffer.AsSpan(offset,count));
    public override void Write(ReadOnlySpan<byte> data)=>Chunk("IDAT"u8,data);
    public override void Flush()=>destination.Flush();
    public override bool CanRead=>false;
    public override bool CanSeek=>false;
    public override bool CanWrite=>true;
    public override long Length=>throw new NotSupportedException();
    public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
}
