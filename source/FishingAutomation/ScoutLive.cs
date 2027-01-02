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
    private record Flow(IPAddress Local,int Port,IPAddress Remote,int RemotePort,int Pid)
    {
        public override string ToString() => $"원격 포트 {RemotePort} / 로컬 포트 {Port}";
    }
    private static Flow[] Game()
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
            if(GetExtendedTcpTable(ptr,ref size,false,2,5,0)!=0)
                throw new InvalidOperationException("게임 연결 조회 재시도");
            var found=new List<Flow>();
            for(int i=0;i<Marshal.ReadInt32(ptr);i++)
            {
                var row=ptr+4+i*24;
                int Port(int offset)=>Marshal.ReadByte(row,offset)*256+Marshal.ReadByte(row,offset+1);
                int pid=Marshal.ReadInt32(row,20);
                if(Marshal.ReadInt32(row)!=5||!ids.Contains(pid))continue;
                found.Add(new(new IPAddress((uint)Marshal.ReadInt32(row,4)),Port(8),new IPAddress((uint)Marshal.ReadInt32(row,12)),Port(16),pid));
            }
            return found.Distinct().OrderBy(f=>f.RemotePort).ThenBy(f=>f.Port).ToArray();
        }
        finally{Marshal.FreeHGlobal(ptr);}
    }
    private readonly object gate=new();
    private readonly System.Windows.Forms.Timer clock=new(){Interval=1000};
    private readonly Label status=new(){Dock=DockStyle.Top,Height=108};
    private readonly TextBox table=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
    private readonly ComboBox target=new(){Width=125,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly ComboBox me=new(){Width=125,DropDownStyle=ComboBoxStyle.DropDownList};
    private readonly CheckedListBox party=new(){Dock=DockStyle.Right,Width=155,CheckOnClick=true};
    private Flow? current, manual;
    private Flow[] available=[];
    private readonly Label routing=new(){Dock=DockStyle.Top,Height=43};
    private readonly Label referenceText=new(){Dock=DockStyle.Bottom,Height=57};
    private ScoutReference? reference;
    private long? lastVisibleDamage;
    private void SelectConnection()
    {
        try
        {
            var options=Game();
            using var dialog=new Form{Text="게임 TCP 연결 선택",ClientSize=new Size(480,315),StartPosition=FormStartPosition.CenterParent};
            using var list=new ListBox{Dock=DockStyle.Fill};
            list.Items.Add("자동 (기존 16000 연결이 한 개일 때)");
            list.Items.AddRange(options.Cast<object>().ToArray());
            list.SelectedIndex=0;
            var notice=new Label{Dock=DockStyle.Top,Height=76,Text="게임이 소유한 IPv4 TCP 연결만 표시합니다. 다른 포트는 전투용 연결임을 확인한 경우에만 선택하세요. 기존 공개 피해 규격만 검사하며 원본 데이터는 저장하지 않습니다."};
            var apply=new Button{Dock=DockStyle.Bottom,Text="적용",Height=35,DialogResult=DialogResult.OK};
            dialog.Controls.AddRange([list,notice,apply]);
            dialog.AcceptButton=apply;
            if(dialog.ShowDialog(this)!=DialogResult.OK || list.SelectedIndex<0)return;
            var picked=list.SelectedItem as Flow;
            if(picked is {RemotePort:not 16000} && MessageBox.Show(this,"전투용 연결임을 확인했나요? 확인되지 않은 연결은 선택하지 마세요.","전투 연결 확인",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            Disconnect();
            manual=picked;
            ClearRoom(1);
            RefreshFeed();
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message);}
    }
    private void LoadReference()
    {
        using var open=new OpenFileDialog{Filter="모비스카우터 전투 기록 (*.json)|*.json",CheckFileExists=true};
        if(open.ShowDialog(this)!=DialogResult.OK)return;
        try
        {
            reference=ScoutReference.Open(open.FileName);
            UpdateReference(lastVisibleDamage);
        }
        catch(Exception ex){MessageBox.Show(this,"기록 읽기 실패: "+ex.Message);}
    }
    private void UpdateReference(long? damage=null)
    {
        if(reference==null){referenceText.Text="";return;}
        if(damage==null)
        {
            referenceText.Text=$"저장 기록 · 피해 {reference.Damage:N0} · 타격 {reference.Hits:N0} · {reference.Seconds:F2}초 · 현재 측정 대기";
            return;
        }
        lock(gate)referenceText.Text=reference.Compare(damage.Value,wire.Hits);
    }
    private ILiveDevice? device;
    private ScoutWire wire=new();
    private int room=1;
    private readonly ScoutJournal journal=new();
    private ScoutJournal.State state=ScoutJournal.State.시작;
    private void Record(ScoutJournal.State step)
    {
        string counters;
        lock(gate) counters=wire.Diagnostics();
        journal.Add(step,room,counters+$" · 연결수 {available.Length} · 선택 포트 {current?.RemotePort.ToString()??"없음"}");
        if(journal.Failed && !status.Text.Contains("저장 실패")) status.Text+="\r\n진단 저장 실패 · 복사는 가능합니다.";
    }
    internal ScoutLive()
    {
        Text="실시간 피해량 · 구버전 수신 규격 검증 · 자동 퇴장 없음";
        ClientSize=new Size(1050,650);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
        var reset=new Button{Text="다음 방",AutoSize=true};
        var restart=new Button{Text="새 전투",AutoSize=true};
        var copy=new Button{Text="진단 결과 복사",AutoSize=true};
        var folder=new Button{Text="진단 폴더 열기",AutoSize=true};
        folder.Click+=(_,_)=>{
            try
            {
                Directory.CreateDirectory(ScoutJournal.Folder);
                Process.Start(new ProcessStartInfo(ScoutJournal.Folder){UseShellExecute=true});
            }
            catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        var route=new Button{Text="연결 선택",AutoSize=true};
        var compare=new Button{Text="전투 JSON 대조",AutoSize=true};
        route.Click+=(_,_)=>SelectConnection();
        compare.Click+=(_,_)=>LoadReference();
        bar.Controls.AddRange([new Label{Text="대상",AutoSize=true},target,new Label{Text="본인",AutoSize=true},me,reset,restart,copy,folder,route,compare]);
        Controls.AddRange([table,party,status,routing,bar,referenceText,new Label{Dock=DockStyle.Bottom,Height=42,Text="오른쪽에서 본인을 포함한 파티 공격자만 체크하세요. 선택 전에는 모든 공격자가 표시됩니다.\r\n소환수 귀속과 보호막 구분은 미검증입니다. 방 이동 후 다음 방을 누르세요."}]);
        reset.Click+=(_,_)=>ClearRoom(room+1);
        restart.Click+=(_,_)=>ClearRoom(1);
        copy.Click+=(_,_)=>{try{Record(state);Clipboard.SetText(journal.Report);}catch(Exception ex){MessageBox.Show(ex.Message);}};
        clock.Tick+=(_,_)=>{RefreshFeed();Record(state);};
        Shown+=(_,_)=>{Record(state);RefreshFeed();Record(state);clock.Start();};
        FormClosed+=(_,_)=>{clock.Dispose();Disconnect();Record(ScoutJournal.State.종료);};
    }
    private void ClearRoom(int number)
    {
        Record(ScoutJournal.State.초기화);
        lock(gate)wire=new();
        room=number;
        target.Items.Clear();target.Items.Add("전체 대상");target.SelectedIndex=0;
        if(number==1){party.Items.Clear();me.Items.Clear();me.Items.Add("미지정");me.SelectedIndex=0;}
        table.Clear();
        lastVisibleDamage=null;UpdateReference();
    }
    private void Disconnect()
    {
        var old=device;device=null;lock(gate)current=null;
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
            if(ip?.PayloadPacket is not TcpPacket tcp)return;
            lock(gate)
            {
                if(current is not {} f || !ip.SourceAddress.Equals(f.Remote) ||
                   !ip.DestinationAddress.Equals(f.Local)||tcp.DestinationPort!=f.Port||tcp.SourcePort!=f.RemotePort)return;
                wire.Push(tcp.SequenceNumber,tcp.PayloadData);
            }
        }
        catch(Exception){lock(gate) wire.Invalid++;}
    }
    private void RefreshFeed()
    {
        try
        {
            available=Game();
            var legacy=available.Where(x=>x.RemotePort==16000).ToArray();
            if(manual!=null && !available.Contains(manual))
            {
                Disconnect();manual=null;ClearRoom(1);
            }
            var f=manual??(legacy.Length==1?legacy[0]:null);
            routing.Text=$"게임 IPv4 TCP 연결 {available.Length}개 · 포트 {string.Join(", ",available.Select(x=>x.RemotePort).Distinct().Take(12))} · "+(manual==null?"자동":"수동");
            if(current!=f) Disconnect();
            if(f==null){state=ScoutJournal.State.대기;table.Clear();lastVisibleDamage=null;UpdateReference();status.Text="자동으로 선택할 16000 연결이 없거나 여러 개입니다. 연결 선택에서 확인하세요.";return;}
            if(device==null)
            {
                var nic=NetworkInterface.GetAllNetworkInterfaces().First(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(f.Local)));
                device=CaptureDeviceList.Instance.FirstOrDefault(d=>d.Name.Contains(nic.Id,StringComparison.OrdinalIgnoreCase))
                    ??throw new InvalidOperationException("게임 네트워크 어댑터를 찾지 못했습니다.");
                device.Open(DeviceModes.None,250);
                device.Filter=$"tcp and src host {f.Remote} and src port {f.RemotePort} and dst host {f.Local} and dst port {f.Port}";
                ClearRoom(1);lock(gate)current=f;
                device.OnPacketArrival+=Receive;
                device.StartCapture();
            }
            state=ScoutJournal.State.연결;
            Dictionary<(uint Actor,uint Target),long> snapshot;
            string summary;
            lock(gate)
            {
                snapshot=new(wire.Damage);
                summary=$"연결 포트 {f.RemotePort} · {room}방 · {wire.Diagnostics()}";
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
            lastVisibleDamage=(long)sum;UpdateReference(lastVisibleDamage);
            table.Text=string.Join("\r\n",totals.Select(x=>$"{(Equals(me.SelectedItem,x.Actor)?"[나] ":"")}{x.Actor}     {x.Value:N0}     {100m*x.Value/sum:F2}%"));
        }
        catch(Exception ex)
        {
            state=ScoutJournal.State.오류;
            available=[];routing.Text="연결 조회 대기";
            Disconnect();
            table.Clear();lastVisibleDamage=null;UpdateReference();status.Text=ex.GetBaseException().Message;
            if(ex is not InvalidOperationException){status.Text="Npcap 설치 및 권한 확인 후 다시 열어 주세요. "+status.Text;}
        }
    }
}
