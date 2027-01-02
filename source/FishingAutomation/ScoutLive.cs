using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using PacketDotNet;
using SharpPcap;

namespace FishingAutomation;

internal sealed class ScoutLive : Form
{
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int type,uint reserved);
    private record Flow(IPAddress Local,int Port,IPAddress Remote,int Pid);
    private static Flow? Game()
    {
        var ids=new HashSet<int>();
        foreach(var p in Process.GetProcessesByName("MabinogiMobile"))
            using(p) ids.Add(p.Id);
        if(ids.Count!=1) throw new InvalidOperationException("MabinogiMobile 게임을 한 개 실행하세요.");
        int size=0;
        GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,5,0);
        if(size<4)throw new InvalidOperationException("연결 조회 실패");
        var ptr=Marshal.AllocHGlobal(size);
        try
        {
            if(GetExtendedTcpTable(ptr,ref size,false,2,5,0)!=0)return null;
            Flow? found=null;
            for(int i=0;i<Marshal.ReadInt32(ptr);i++)
            {
                var row=ptr+4+i*24;
                int Port(int offset)=>Marshal.ReadByte(row,offset)*256+Marshal.ReadByte(row,offset+1);
                int pid=Marshal.ReadInt32(row,20);
                if(Marshal.ReadInt32(row)!=5||!ids.Contains(pid)||Port(16)!=16000)continue;
                if(found!=null) throw new InvalidOperationException("게임 연결이 여러 개라 측정을 보류합니다.");
                found=new(new IPAddress((uint)Marshal.ReadInt32(row,4)),Port(8),new IPAddress((uint)Marshal.ReadInt32(row,12)),pid);
            }
            return found;
        }
        finally{Marshal.FreeHGlobal(ptr);}
    }
    private readonly object gate=new();
    private readonly System.Windows.Forms.Timer clock=new(){Interval=1000};
    private readonly Label status=new(){Dock=DockStyle.Top,Height=52};
    private readonly TextBox table=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
    private readonly ComboBox target=new(){Width=125,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly ComboBox me=new(){Width=125,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly CheckedListBox party=new(){Dock=DockStyle.Right,Width=155,CheckOnClick=true};
    private Flow? current;
    private ILiveDevice? device;
    private ScoutWire wire=new();
    private int room=1;
    internal ScoutLive()
    {
        Text="실시간 피해량 · 구버전 수신 규격 검증 · 자동 퇴장 없음";
        ClientSize=new Size(810,470);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
        var reset=new Button{Text="다음 방",AutoSize=true};
        var restart=new Button{Text="새 전투",AutoSize=true};
        var copy=new Button{Text="결과 복사",AutoSize=true};
        bar.Controls.AddRange([new Label{Text="대상",AutoSize=true},target,new Label{Text="본인",AutoSize=true},me,reset,restart,copy]);
        Controls.AddRange([table,party,status,bar,new Label{Dock=DockStyle.Bottom,Height=42,Text="오른쪽에서 본인을 포함한 파티 공격자만 체크하세요. 선택 전에는 모든 공격자가 표시됩니다.\r\n소환수 귀속과 보호막 구분은 미검증입니다. 방 이동 후 다음 방을 누르세요."}]);
        reset.Click+=(_,_)=>ClearRoom(room+1);
        restart.Click+=(_,_)=>ClearRoom(1);
        copy.Click+=(_,_)=>{try{Clipboard.SetText(status.Text+Environment.NewLine+table.Text);}catch(Exception ex){MessageBox.Show(ex.Message);}};
        clock.Tick+=(_,_)=>RefreshFeed();
        Shown+=(_,_)=>{ClearRoom(1);clock.Start();};
        FormClosed+=(_,_)=>{clock.Dispose();Disconnect();};
    }
    private void ClearRoom(int number)
    {
        lock(gate)wire=new();
        room=number;
        target.Items.Clear();target.Items.Add("전체 대상");target.SelectedIndex=0;
        if(number==1){party.Items.Clear();me.Items.Clear();me.Items.Add("미지정");me.SelectedIndex=0;}
        table.Clear();
    }
    private void Disconnect()
    {
        var old=device;device=null;current=null;
        if(old==null)return;
        old.OnPacketArrival-=Receive;
        try{old.StopCapture();}catch{}
        old.Dispose();
    }
    private void Receive(object sender,PacketCapture e)
    {
        try
        {
            var raw=e.GetPacket();
            var ip=Packet.ParsePacket(raw.LinkLayerType,raw.Data).Extract<IPv4Packet>();
            if(ip?.PayloadPacket is not TcpPacket tcp || tcp.SourcePort!=16000)return;
            lock(gate)
            {
                if(current is not {} f || !ip.SourceAddress.Equals(f.Remote) ||
                   !ip.DestinationAddress.Equals(f.Local)||tcp.DestinationPort!=f.Port)return;
                wire.Push(tcp.SequenceNumber,tcp.PayloadData);
            }
        }
        catch(Exception){lock(gate) wire.Invalid++;}
    }
    private void RefreshFeed()
    {
        try
        {
            var f=Game();
            if(current!=f) Disconnect();
            if(f==null){table.Clear();status.Text="게임 연결 대기 · TCP 16000 수신 연결 없음";return;}
            if(device==null)
            {
                var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(f.Local)));
                device=CaptureDeviceList.Instance.FirstOrDefault(d=>d.Name.Contains(nic.Id,StringComparison.OrdinalIgnoreCase))
                    ??throw new InvalidOperationException("게임 네트워크 어댑터를 찾지 못했습니다.");
                device.Open(DeviceModes.None,250);
                device.Filter=$"tcp and src host {f.Remote} and src port 16000 and dst host {f.Local} and dst port {f.Port}";
                ClearRoom(1);current=f;
                device.OnPacketArrival+=Receive;
                device.StartCapture();
            }
            Dictionary<(uint Actor,uint Target),long> snapshot;
            string summary;
            lock(gate)
            {
                snapshot=new(wire.Damage);
                summary=$"{room}방 · 수신 {wire.Bytes:N0} B · 타격 {wire.Hits} · 형식 오류 {wire.Invalid} · 수신 공백 {wire.Gaps}";
                if(wire.Hits==0)summary+=wire.Bytes==0?" · 수신 대기":" · 피해량 미검출";
            }
            foreach(var k in snapshot.Keys)
            {
                if(!target.Items.Contains(k.Target))target.Items.Add(k.Target);
                if(!me.Items.Contains(k.Actor)){me.Items.Add(k.Actor);party.Items.Add(k.Actor);}
            }
            var selected=party.CheckedItems.Cast<uint>().ToHashSet();
            var totals=snapshot.Where(p=>(target.SelectedItem is not uint id||id==p.Key.Target) &&
                (selected.Count==0||selected.Contains(p.Key.Actor))).GroupBy(p=>p.Key.Actor)
                .Select(g=>(Actor:g.Key,Value:g.Sum(x=>x.Value))).OrderByDescending(x=>x.Value).ToList();
            decimal sum=totals.Sum(x=>(decimal)x.Value);
            status.Text=summary+"\r\n"+(selected.Count==0?"전체 공격자 비율 · 파티 미확인":"선택 공격자 합계 기준")+$" · 대상 {target.SelectedItem} · 피해량 {sum:N0}";
            table.Text=string.Join("\r\n",totals.Select(x=>$"{(Equals(me.SelectedItem,x.Actor)?"[나] ":"")}{x.Actor}     {x.Value:N0}     {100m*x.Value/sum:F2}%"));
        }
        catch(Exception ex)
        {
            Disconnect();
            table.Clear();status.Text=ex.GetBaseException().Message;
            if(ex is not InvalidOperationException){clock.Stop();status.Text="Npcap 설치 및 권한 확인 후 다시 열어 주세요. "+status.Text;}
        }
    }
}
