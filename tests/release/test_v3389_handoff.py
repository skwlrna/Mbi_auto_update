from pathlib import Path
import unittest

root = Path(__file__).resolve().parents[2] / "source/FishingAutomation"

class Handoff(unittest.TestCase):
    def test_esc_guard(self):
        code = (root / 'dungeon/ProductionUiRuntime.cs').read_text(encoding="utf-8-sig")
        for key in ('0x11','0x12','0x10','0x5B','0x5C'):
            self.assertIn('GetAsyncKeyState(' + key + ') < 0', code)
        tap = code.split('internal void TapFresh(',1)[1].split('internal async Task',1)[0]
        self.assertLess(tap.index('EscapeBlock()'), tap.index('_input.TapScanCode'))
        exit = (root / 'dungeon/AlteringScreen.cs').read_text(encoding="utf-8-sig").split('public async Task ExitToFieldAsync',1)[1].split('public async Task RecoverStallAsync',1)[0]
        self.assertLess(exit.index('await _ui.WaitForFieldExitInputAsync(ct)'), exit.index('Capture(ct)'))
        self.assertIn('stableFieldFrames >= 2',exit)
        self.assertNotIn('TapFresh(0x39',exit)

    def test_safety_stop_and_incomplete_batch(self):
        batch = (root / 'MainForm.MultiAltering.cs').read_text(encoding="utf-8-sig")
        self.assertIn('catch (OperationCanceledException) when (token.IsCancellationRequested)',batch)
        self.assertIn('가공 안전 중단', batch)
        self.assertIn('MarkUncertain(workTicket',batch)
        runner = (root / 'MainForm.SchedulerRunner.cs').read_text(encoding="utf-8-sig").split('bool reachedTarget = await StartMultiAlteringAsync(',1)[1]
        self.assertLess(runner.index('token.ThrowIfCancellationRequested()'), runner.index('if (!reachedTarget)'))
        self.assertLess(runner.index('if (!reachedTarget)'),runner.index('schedulerOutcome = "completed"'))
