namespace FishingAutomation;

public sealed partial class MainForm
{
    private async Task<string> HandleTelegramCommandAsync(string command, string messageKey)
    {
        if (command.StartsWith("가공 ", StringComparison.Ordinal))
        {
            try
            {
                return InvokeRequired
                    ? (string)Invoke(new Func<string>(() => HandlePhoneAlteringCommand(command, messageKey)))
                    : HandlePhoneAlteringCommand(command, messageKey);
            }
            catch (Exception ex)
            {
                _log.Write("[휴대폰 가공] 명령 처리 실패: " + ex.GetType().Name);
                return "가공 요청을 처리하지 못했습니다. PC의 작업 기록을 확인하세요.";
            }
        }
        switch (command)
        {
            case "/detail":
            case "/status":
            case "상태":
                string extra = command == "/detail" ? "\n\n" + AbyssRoundHistory.Statistics() + "\n" + RestProbe.Detail : "";
                string live = await GetMultiAlteringTelegramDetailsAsync(command != "/detail");
                if (!string.IsNullOrEmpty(live)) return $"MABI AUTO {UpdateManager.CurrentVersion}\n" + live + extra;
                if (command != "/detail")
                {
                    string? compact = GetCompactAlteringStatus();
                    if (compact is not null) return compact;
                }
                string summary = GetRemoteStatus() + extra;
                if (GetCompactAlteringStatus() is not null) return summary;
                string craftingDetail = GetCraftingTelegramDetails();
                string[] rounds = AbyssRoundHistory.Latest(3);
                string abyssHistory = rounds.Length == 0 ? "" : "최근 어비스 기록\n" + string.Join("\n", rounds);
                string detail = string.Join("\n\n",
                    new[] { craftingDetail, abyssHistory }
                        .Where(x => !string.IsNullOrWhiteSpace(x)));
                return string.IsNullOrWhiteSpace(detail)
                    ? summary
                    : summary + "\n\n" + detail;

            case "/item":
                return LootStats.GetTelegramReport();

            case "/itemreset":
                return LootStats.ResetLifetime();

            case "/stop":
                Ui(StopSelected);
                await Task.Delay(300);
                return "⏹ MABI AUTO 정지 요청 완료\n" + GetRemoteStatus();

            case "/restart":
                Ui(StopSelected);
                for (int i = 0; i < 20; i++)
                {
                    await Task.Delay(500);
                    if (!AnyRunning) break;
                }
                if (AnyRunning) return "⚠️ 기존 작업이 아직 종료되지 않아 재시작하지 않았습니다.";
                Ui(StartSelected);
                await Task.Delay(500);
                return "🔄 MABI AUTO 재시작 요청 완료\n" + GetRemoteStatus();

            default:
                return "지원하지 않는 명령입니다. /help 를 입력하세요.";
        }
    }

    private string GetRemoteStatus()
    {
        if (InvokeRequired)
            return (string)Invoke(new Func<string>(GetRemoteStatus));

        string mode = _activeMode ?? SelectedMode;
        string running = AnyRunning ? "실행 중" : "대기 중";
        string dungeon = mode == "어비스" ? $"\n던전: {SelectedAbyssDungeon}" : "";
        string started = mode is "던전" or "어비스" or "가공" or "제작"
            ? _dungeonStartedAt?.ToString("HH:mm:ss") ?? "—"
            : _fishingStartedAt?.ToString("HH:mm:ss") ?? "—";
        string altering = mode == "가공" ? GetAlteringRemoteStatus() : "";
        string alteringBlock = string.IsNullOrWhiteSpace(altering) ? "" : $"\n{altering}";

        string? wait = ActiveAbyssWait ?? ActiveAlteringWait;
        string waitBlock = wait is null ? "" : $"\n진행 상세: {wait}";
        return $"MABI AUTO {UpdateManager.CurrentVersion}\n상태: {running}\n모드: {mode}{dungeon}\n화면 상태: {_statusValue.Text}{waitBlock}{alteringBlock}\n시작: {started}\n성공: {_successValue.Text} / 진행: {_roundValue.Text}\n실패: {_failureValue.Text}";
    }
}
