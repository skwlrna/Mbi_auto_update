using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishingAutomation;

// Observations never control input or the combat timeout.
internal static class RestProbe
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "MabiAuto");
    private static string Setting => Path.Combine(Root, "abyss-limit.txt");
    private static int ReadLimit()
    {
        try { if (int.TryParse(File.ReadAllText(Setting), out int n) && n is >= 180 and <= 1200) return n; }
        catch (Exception) { }
        return 480;
    }
    private static volatile int limit = ReadLimit();
    internal static int LimitSeconds => limit;
    internal static void SaveLimit(int seconds)
    {
        if (seconds is < 180 or > 1200) throw new ArgumentOutOfRangeException(nameof(seconds));
        Directory.CreateDirectory(Root);
        File.WriteAllText(Setting + ".tmp", seconds.ToString());
        File.Move(Setting + ".tmp", Setting, true);
        limit = seconds;
    }

    private static volatile string status = "조회 대기";
    internal static string Detail => $"━━ 휴게보너스 진단 ━━\n배율 미확인 · {status}\n어비스 설정 {limit}초";
    private static MabinogiMobileCli? client;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static int generation;
    private static bool inspected;
    private static volatile bool empty;
    private static string? current;
    private static readonly Dictionary<string, decimal> previous = new();
    private static readonly Dictionary<string, decimal> baseline = new();
    private static readonly HashSet<string> counted = new();
    private static readonly Dictionary<string, Evidence> evidence = new();
    internal sealed class Evidence
    {
        private decimal? rate;
        private DateTimeOffset? lastIncrease;
        private int decreases;
        private bool proportional, hourly, unchanged;
        internal void Clear(decimal consumption, long? seconds)
        {
            if (consumption <= 0) return;
            decreases++;
            if (seconds is not > 0) return;
            decimal next = consumption / seconds.Value;
            if (rate.HasValue && Math.Abs(next - rate.Value) <= rate.Value / 10) proportional = true;
            rate = next;
        }
        internal void Increase(DateTimeOffset at)
        {
            if (lastIncrease.HasValue && (at - lastIncrease.Value).TotalMinutes is >= 55 and <= 65) hourly = true;
            lastIncrease = at;
        }
        internal void Exit(bool same) => unchanged = same;
        // No hunting or confirmed multiplier points without independent evidence.
        internal int Score => (decreases >= 2 ? 30 : 0) + (proportional ? 20 : 0)
            + (hourly ? 20 : 0) + (unchanged ? 10 : 0);
    }
    private static int rounds;
    private static int hints;
    private static readonly Regex Hint = new("휴게|휴식|rest(ed|ing)?[_ ]?(bonus|point|time|gauge|reward|rate|exp)|fatigue|stamina|multiplier|bonusrate", RegexOptions.IgnoreCase);
    private static readonly Regex SafeName = new("^[A-Za-z_][A-Za-z0-9_]{0,48}$");
    private static readonly Regex Private = new("id$|account|name|server|realm|code|uid|phone|token|password|secret|address|email|nickname|characterid|playerid", RegexOptions.IgnoreCase);

    internal static void Start(MabinogiMobileCli cli)
    {
        client = cli;
        _ = Task.Run(async () =>
        {
            Sample("초기");
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
            while (await timer.WaitForNextTickAsync())
                if (!empty) Sample("주기");
        });
    }

    internal static void Sample(string reason, long? seconds = null)
    {
        if (client is not { } cli || empty) return;
        int epoch = reason is "전투 시작" or "입장 전" or "클리어" or "시간 초과 퇴장"
            ? Interlocked.Increment(ref generation) : Volatile.Read(ref generation);
        // Do not inherit an automation task's modal-handling AsyncLocal callbacks.
        using IDisposable? flow = ExecutionContext.IsFlowSuppressed() ? null : ExecutionContext.SuppressFlow();
        foreach (int delay in reason == "클리어" ? new[] { 0, 10, 30, 60 } : new[] { 0 })
            _ = Task.Run(async () =>
            {
                if (delay > 0) await Task.Delay(delay * 1000);
                if (epoch != Volatile.Read(ref generation) || !await Gate.WaitAsync(8500)) return;
                try
                {
                    if (epoch != Volatile.Read(ref generation) || empty) return;
                    using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    await Observe(cli, reason, seconds, delay, epoch, stop.Token);
                }
                catch (Exception) { status = "조회 불가 · 다음 관측 시 재시도"; }
                finally { Gate.Release(); }
            });
    }

    internal static Dictionary<string, decimal> Extract(string command, JsonElement root)
    {
        var result = new Dictionary<string, decimal>();
        void Visit(JsonElement node, string path, int level)
        {
            if (level > 6 || result.Count >= 96) return;
            if (node.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in node.EnumerateObject())
                    if ((SafeName.IsMatch(p.Name) || Regex.IsMatch(p.Name, "^(휴게|휴식)[가-힣_]{1,15}$")) && !Private.IsMatch(p.Name))
                        Visit(p.Value, path + "." + p.Name, level + 1);
            }
            else if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray().Take(256))
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    foreach (var field in item.EnumerateObject())
                    {
                        if (!(field.Name.Equals("DisplayName", StringComparison.OrdinalIgnoreCase) ||
                              field.Name.Equals("Name", StringComparison.OrdinalIgnoreCase))) continue;
                        if (field.Value.ValueKind != JsonValueKind.String) continue;
                        string name = field.Value.GetString()!;
                        if (Hint.IsMatch(name))
                            Visit(item, path + ".Rest_" + Hash(name), level + 1);
                        break;
                    }
                }
            }
            else if (node.ValueKind is JsonValueKind.Number or JsonValueKind.String &&
                     decimal.TryParse(node.ToString(), System.Globalization.NumberStyles.Float,
                         System.Globalization.CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 10000000)
                result[path] = n;
        }
        Visit(root, command, 0);
        return result;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];

    private static async Task Observe(MabinogiMobileCli cli, string reason, long? seconds, int delay, int epoch, CancellationToken ct)
    {
        if (!inspected)
        {
            var caps = await cli.CapabilitiesAsync(ct);
            if (caps.Success && caps.Data is JsonElement info)
            {
                hints = Hint.Matches(info.GetRawText()).Count;
                inspected = true;
            }
        }
        var me = await cli.GetMyInfoAsync(ct);
        var identity = CliAutomationGuards.ParseIdentity(me);
        if (!identity.HasDurableMultiIdentity) { status = "캐릭터 구분 불가"; return; }
        string key = Hash(JsonSerializer.Serialize(identity));
        var values = Extract(me.Command, me.Data!.Value);
        bool complete = true;
        foreach (string cmd in new[] { "get_currencies", "get_activity", "get_current_environment" })
        {
            var response = await cli.QueryAsync(cmd, ct);
            if (!response.Success || response.Data is not JsonElement data) { complete = false; continue; }
            foreach (var pair in Extract(cmd, data)) values[pair.Key] = pair.Value;
        }
        if (CliAutomationGuards.ParseIdentity(await cli.GetMyInfoAsync(ct)) != identity ||
            epoch != Volatile.Read(ref generation)) return;
        if (key != current)
        {
            if (delay > 0) return;
            current = key;
            previous.Clear(); baseline.Clear(); evidence.Clear(); counted.Clear(); rounds = 0;
        }
        if (values.Count == 0)
        {
            empty = inspected && complete;
            status = empty ? $"비교할 수치 없음 · 수집 중지 (명령 설명 단서 {hints}건)" : "응답 불완전 · 재시도 대기";
            return;
        }
        if (reason is "전투 시작" or "입장 전")
        {
            baseline.Clear(); counted.Clear();
            foreach (var pair in values) baseline[pair.Key] = pair.Value;
        }
        if (reason == "클리어" && delay == 0) rounds++;
        foreach (var (field, value) in values)
        {
            if (!evidence.TryGetValue(field, out var item)) evidence[field] = item = new Evidence();
            if (previous.TryGetValue(field, out var prior) && value > prior) item.Increase(DateTimeOffset.UtcNow);
            if (!baseline.TryGetValue(field, out var start)) continue;
            if (reason == "클리어" && value < start && counted.Add(field)) item.Clear(start - value, seconds);
            if (reason == "시간 초과 퇴장") item.Exit(start == value);
        }
        var changes = values.Where(p => !previous.TryGetValue(p.Key, out var old) || old != p.Value)
            .ToDictionary(p => p.Key, p => p.Value);
        var scores = values.Keys.Where(k => Hint.IsMatch(k) || k.Contains(".Rest_") || evidence[k].Score >= 30)
            .ToDictionary(k => k, k => evidence[k].Score);
        int candidates = scores.Count;
        int top = scores.Values.DefaultIfEmpty().Max();
        status = $"관측 {rounds}판 · 후보 {candidates}개 (최고 {top}점) · {DateTime.Now:HH:mm} 확인" + (complete ? "" : " (일부 응답)");
        string folder = Path.Combine(Root, "rest-probe", key);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, DateTime.Today.ToString("yyyyMMdd") + ".jsonl");
        if (!File.Exists(file)) changes = values;
        if (changes.Count == 0 && reason == "주기") return;
        if (File.Exists(file) && new FileInfo(file).Length >= 4194304) { status = "일일 기록 한도 도달"; return; }
        var line = new { at = DateTimeOffset.Now, reason, seconds, delay, complete, hints, candidates, scores, changes };
        File.AppendAllText(file, JsonSerializer.Serialize(line) + Environment.NewLine);
        foreach (var pair in values) previous[pair.Key] = pair.Value;
        foreach (var old in Directory.EnumerateFiles(folder, "????????.jsonl"))
            if (File.GetLastWriteTime(old) < DateTime.Today.AddDays(-7)) File.Delete(old);
    }
}
