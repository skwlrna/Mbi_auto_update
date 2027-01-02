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
    internal long Bytes;
    internal readonly Dictionary<(uint Actor,uint Target),long> Damage = new();
    private static uint U(ReadOnlySpan<byte> s) => BinaryPrimitives.ReadUInt32LittleEndian(s);
    internal void Push(uint seq, ReadOnlySpan<byte> payload)
    {
        if(payload.Length is 0 or >65535) return;
        int delta = unchecked((int)(seq-(next??seq)));
        if(delta<=-payload.Length) return;
        if(delta<0) payload=payload[-delta..];
        if(delta>0){used=0; Gaps++;}
        next=unchecked(seq+(uint)(payload.Length+Math.Max(0,-delta)));
        Bytes+=payload.Length;
        payload.CopyTo(buffer.AsSpan(used));
        used+=payload.Length;
        int i=0;
        while(used-i>=9)
        {
            var s=buffer.AsSpan(i,used-i);
            if(U(s)!=1283){i++;continue;}
            uint n=U(s[4..]);
            if(n==0 || n>8192 || s[8]>1){i++;continue;}
            if(s.Length<9+n)break;
            if(Parse(s.Slice(9,(int)n),s[8])) i+=9+(int)n;
            else {Invalid++;i++;}
        }
        buffer.AsSpan(i,used-i).CopyTo(buffer);
        used-=i;
    }
    private bool Parse(ReadOnlySpan<byte> data, byte encoding)
    {
        if(encoding==1)
        {
            if(!BrotliDecoder.TryDecompress(data,plain,out int size)) return false;
            data=plain.AsSpan(0,size);
        }
        if(data.Length<24)return false;
        uint actor=U(data), target=U(data[8..]), len=U(data[16..]);
        if(actor==0||target==0||actor==target||len>512||data.Length<24+len)return false;
        uint damage=U(data[(20+(int)len)..]);
        if(damage is 0 or uint.MaxValue)return true;
        var key=(actor,target);
        if(Damage.Count>=4096 && !Damage.ContainsKey(key))return false;
        Damage[key]=Damage.GetValueOrDefault(key)+damage;
        Hits++;
        return true;
    }
}
