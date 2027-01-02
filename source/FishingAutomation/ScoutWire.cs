using System.Buffers.Binary;
using System.IO.Compression;

namespace FishingAutomation;

// Legacy receive format described in teto-ri/Mobinogi_Meter and pblyat/MabinogiTools.
// Not verified against the live client. Never authorizes input or party departure.
internal sealed class ScoutWire
{
    private readonly byte[] buffer = new byte[131072], plain = new byte[8192];
    private int used;
    private uint? next;
    internal int Gaps, Invalid, Hits;
    internal long Bytes, Candidates, LengthErrors, EncodingErrors, CompressionErrors, BodyErrors, Ignored, Dropped;
    internal bool Pending;
    internal DateTimeOffset? LastHit;
    internal string Diagnostics()
    {
        string last = LastHit?.ToString("HH:mm:ss") ?? "없음";
        return $"수신 {Bytes} B · 후보 {Candidates} · 타격 {Hits} · 마지막 검출 {last} · 수신 공백 {Gaps}\r\n" +
            $"길이 오류 {LengthErrors} · 미지원 인코딩 {EncodingErrors} · 압축 실패 {CompressionErrors} · 본문 오류 {BodyErrors}\r\n" +
            $"수신 처리 오류 {Invalid-BodyErrors-CompressionErrors} · 무효 피해 {Ignored} · 미완성 {(Pending?1:0)} · 중단 {Dropped}";
    }
    internal readonly Dictionary<(uint Actor,uint Target),long> Damage = new();
    private static uint U(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt32LittleEndian(s);
    internal void Push(uint seq, ReadOnlySpan<byte> payload)
    {
        if(payload.Length is 0 or >65535) return;
        int delta = unchecked((int)(seq-(next??seq)));
        if(delta<=-payload.Length) return;
        if(delta<0) payload=payload[-delta..];
        if(delta>0){if(Pending) Dropped++; used=0; Gaps++;}
        bool resume=Pending && delta<=0;
        Pending=false;
        next=unchecked(seq+(uint)(payload.Length+Math.Max(0,-delta)));
        Bytes+=payload.Length;
        payload.CopyTo(buffer.AsSpan(used));
        used+=payload.Length;
        int i=0;
        while(used-i>=9)
        {
            var s=buffer.AsSpan(i,used-i);
            if(U(s)!=1283){i++;continue;}
            if(!resume) Candidates++;
            resume=false;
            uint n=U(s[4..]);
            if(n==0 || n>8192){LengthErrors++;i++;continue;}
            if(s[8]>1){EncodingErrors++;i++;continue;}
            if(s.Length<9+n){Pending=true;break;}
            long failures=CompressionErrors;
            if(Parse(s.Slice(9,(int)n),s[8])) i+=9+(int)n;
            else {if(failures==CompressionErrors) BodyErrors++;Invalid++;i++;}
        }
        buffer.AsSpan(i,used-i).CopyTo(buffer);
        used-=i;
    }
    private bool Parse(ReadOnlySpan<byte> data, byte encoding)
    {
        if(encoding==1)
        {
            if(!BrotliDecoder.TryDecompress(data,plain,out int size)){CompressionErrors++;return false;}
            data=plain.AsSpan(0,size);
        }
        if(data.Length<24)return false;
        uint actor=U(data), target=U(data[8..]), len=U(data[16..]);
        if(actor==0||target==0||actor==target||len>512||data.Length<24+len)return false;
        uint damage=U(data[(20+(int)len)..]);
        if(damage is 0 or uint.MaxValue){Ignored++;return true;}
        var key=(actor,target);
        if(Damage.Count>=4096 && !Damage.ContainsKey(key))return false;
        Damage[key]=Damage.GetValueOrDefault(key)+damage;
        Hits++;
        LastHit=DateTimeOffset.Now;
        return true;
    }
}

internal sealed class ScoutJournal
{
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MabiAuto","ScoutDiagnostics");
    private readonly string file;
    private readonly Queue<string> recent = new();
    internal bool Failed { get; private set; }
    internal string Report => "MABI AUTO V3.3.93 · 최근 진단 기록\r\n"+string.Join("\r\n",recent);
    internal ScoutJournal(string? directory=null)
    {
        file=Path.Combine(directory??Folder,$"Scout-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.txt");
    }
    internal enum State { 시작, 대기, 연결, 오류, 초기화, 종료 }
    internal void Add(State state,int room,string counters)
    {
        string text=$"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} · {state} · {room}방 · {counters.Replace("\r\n"," · ")}";
        recent.Enqueue(text);
        while(recent.Count>65)recent.Dequeue();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.AppendAllText(file,text+Environment.NewLine);
            Failed=false;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Failed=true;}
    }
}
