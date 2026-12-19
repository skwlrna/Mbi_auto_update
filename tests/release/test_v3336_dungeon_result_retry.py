import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENGINE = (ROOT / "source/FishingAutomation/dungeon/ScenarioEngine.cs").read_text(encoding="utf-8")


class DungeonRetryRegression(unittest.TestCase):
    def test_result_screen_and_center_button_are_required_without_exact_ocr(self):
        detector = ENGINE.split("private async Task<DetectionResult> FindDungeonResultRetryAsync", 1)[1]
        detector = detector.split("private async Task VerifyChallengeBeforeEntryAsync", 1)[0]
        self.assertIn("AbyssRewardVisualPolicy.TryDetect", detector)
        self.assertIn('DetectAsync("retry", frame, ct)', detector)
        self.assertIn("retryArea.Contains(retry.Center)", detector)
        self.assertIn("!AbyssRewardVisualPolicy.DungeonRestartNoticeBounds(frame).Contains(retry.Center)", detector)
        self.assertNotIn("retry_ocr_strict", ENGINE)

    def test_normal_step_revalidates_before_click_and_checks_screen_after(self):
        step = ENGINE.split('if (step.Target.Equals("retry",', 1)[1]
        step = step.split('if (step.Target.Equals("abyss_touch_screen"', 1)[0]
        ordered = [
            "TryDetectDungeon(frame",
            "RetryClickDelay.WaitAsync",
            "CaptureGameWindowAsync",
            "FindDungeonResultRetryAsync",
            "IntersectsWith(found.Bounds)",
            "retryGuardSelected.Found || retryGuardChallenge.Found || retryGuardEnter.Found",
            "_input.ClickClientPoint",
            "ObserveNormalRetryTransitionAsync",
            "throw new TimeoutException",
        ]
        positions = [step.index(item) for item in ordered]
        self.assertEqual(positions, sorted(positions))
        self.assertEqual(step.count("_input.ClickClientPoint"), 1)
        self.assertIn('FindDungeonStepIndex("retry")', ENGINE)

    def test_fast_exit_requires_positive_entry_evidence(self):
        observer = ENGINE.split("private async Task<(string? ResultProof, bool RestartNotice)> ObserveNormalRetryTransitionAsync", 1)[1]
        observer = observer.split("private static readonly Rectangle DungeonSelectedClickArea", 1)[0]
        self.assertIn("Math.Max(900, _settings.ClickSettleMs)", observer)
        self.assertIn("timer.ElapsedMilliseconds >= settleMs", observer)
        self.assertIn("!restartNotice && !resultVisible", observer)
        for target in ("enter_bottom", "selected_ocr_strict", "challenge_confirm_strict"):
            self.assertIn(f'DetectAsync("{target}", frame, ct)', observer)
        self.assertNotIn("_input.", observer)

    def test_verified_reward_never_escapes_on_unconfirmed_retry(self):
        recovery = ENGINE.split("private async Task<bool> TrySmartRecoveryAsync", 1)[1]
        recovery = recovery.split("private async Task<bool> TryAbyssInternalRecoveryAsync", 1)[0]
        self.assertLess(recovery.index("AbyssRewardVisualPolicy.TryDetectDungeon(beforeEscape"),
                        recovery.index("_input.TapScanCode(0x01)"))
        self.assertIn("결과 화면 확인 · 다시 하기 위치 미확인 -> ESC 생략", recovery)
