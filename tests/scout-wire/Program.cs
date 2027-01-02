using FishingAutomation;
using System.IO.Compression;
static byte[] Sample(bool compressed, uint actor=17, uint damage=900)
{
    var b=new byte[54];
    void Write(int i,uint n)=>BitConverter.GetBytes(n).CopyTo(b,i);
    Write(0,actor); Write(8,22); Write(16,8); Write(28,damage);
    if(compressed){
        using var m=new MemoryStream();
        using(var c=new BrotliStream(m,CompressionLevel.Fastest,true)) c.Write(b);
        b=m.ToArray();
    }
    return [3,5,0,0,..BitConverter.GetBytes(b.Length),(byte)(compressed?1:0),..b];
}
static void Check(bool ok){if(!ok)throw new Exception();}
byte[] bytes=[8,8,8,..Sample(false),..Sample(true,11,100),..Sample(true,11,uint.MaxValue)];
for(int i=1;i<bytes.Length;i++){
    var w=new ScoutWire();
    w.Push(0,bytes[..i]);w.Push(0,bytes[..i]);w.Push((uint)i,bytes[i..]);
    w.Push(0,bytes);
    Check(w.Hits==2&&w.Damage[(17,22)]==900&&w.Damage[(11,22)]==100&&w.Bytes==bytes.Length);
}
var wire=new ScoutWire();
wire.Push(100,bytes[..20]);wire.Push(115,bytes[15..]);
Check(wire.Hits==2);
wire.Push(500,[3,5,0,0,1,0,0,0,1,255,..Sample(false)]);
Check(wire.Gaps==1&&wire.Invalid==1&&wire.Hits==3);
Console.WriteLine($"PASS {bytes.Length-1} split positions, duplicate, overlap, gap, invalid Brotli, sentinel");
