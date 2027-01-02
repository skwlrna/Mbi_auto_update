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
Check(wire.CompressionErrors==1&&wire.BodyErrors==0&&wire.LastHit!=null);
var diag=new ScoutWire();
diag.Push(0,[3,5,0,0,0,0,0,0,0,3,5,0,0,1,0,0,0,9]);
Check(diag.LengthErrors==1&&diag.EncodingErrors==1&&diag.Candidates==2);
var hit=Sample(false,123456789);
diag.Push(18,hit[..15]);
Check(diag.Pending&&diag.Candidates==3);
diag.Push(33,hit[15..]);
Check(!diag.Pending&&diag.Candidates==3&&diag.Hits==1);
diag.Push(1000,[3,5,0,0,1,0,0,0,0,8,..Sample(false,17,0)]);
Check(diag.BodyErrors==1&&diag.Ignored==1);
var dir=Directory.CreateTempSubdirectory();
try
{
    var journal=new ScoutJournal(dir.FullName);
    for(int i=0;i<70;i++) journal.Add(ScoutJournal.State.연결,1,diag.Diagnostics());
    var file=dir.GetFiles().Single();
    Check(!journal.Failed&&File.ReadAllLines(file.FullName).Length==70);
    Check(!journal.Report.Contains("123456789")&&!File.ReadAllText(file.FullName).Contains("123456789"));
    Check(journal.Report.Split("\r\n").Length==66);
    var bad=new ScoutJournal(file.FullName);
    bad.Add(ScoutJournal.State.오류,1,diag.Diagnostics());
    Check(bad.Failed&&bad.Report.Contains("타격 1"));
}
finally{dir.Delete(true);}
Console.WriteLine("PASS diagnostic counters, split frame, private journal and copy fallback");
var tmp=Path.GetTempFileName();
try
{
    File.WriteAllText(tmp,"""{"format":"scouter-combat-export-v2","stats":{"totalDamage":6000000123,"hitCount":123,"combatTimeSec":30}}""");
    var reference=ScoutReference.Open(tmp);
    Check(reference.Damage==6000000123L&&reference.Hits==123&&reference.Seconds==30);
    Check(reference.Dps>200000000&&reference.Compare(0,0).Contains((-6000000123L).ToString("N0")));
    File.WriteAllText(tmp,"""{"format":"scouter-combat-export-v2","stats":{"totalDamage":-1,"hitCount":123,"combatTimeSec":30}}""");
    try{ ScoutReference.Open(tmp);throw new Exception("negative accepted"); }catch(InvalidDataException){}
    Console.WriteLine("PASS verified combat reference import and invalid total rejection");
}
finally{File.Delete(tmp);}
