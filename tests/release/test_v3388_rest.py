import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'source' / 'FishingAutomation'


class AbyssLimit(unittest.TestCase):
    def test_limit_consistency(self):
        steps = json.loads((ROOT / 'abyss/config/scenario.json').read_text(encoding='utf-8-sig'))['Steps']
        combat, = [x for x in steps if x.get('Target') == 'abyss_touch_screen']
        self.assertEqual(combat['TimeoutSeconds'], 480)
        self.assertEqual(combat['TimeoutClickTarget'], 'abyss_leave_dungeon')
        self.assertEqual(combat['TimeoutFollowupClickTarget'], 'abyss_exit')
        runtime = (ROOT / 'dungeon/ScenarioEngine.cs').read_text(encoding='utf-8-sig')
        guard = (ROOT / 'dungeon/ScenarioEngine.AbyssTimeout.cs').read_text(encoding='utf-8-sig')
        self.assertIn('Steps[AbyssCombatStepIndex].TimeoutSeconds = FishingAutomation.RestProbe.LimitSeconds', runtime)
        self.assertIn('>= AbyssLimitSeconds * 1000L', runtime)
        self.assertIn('<= AbyssLimitSeconds * 1000L', runtime)
        self.assertIn('< AbyssLimitSeconds * 1000L', guard)
        self.assertNotIn('600_000', runtime + guard)
        self.assertIn('입장하기 화면 확인 -> 던전 퇴장 입력 금지', guard)
        self.assertIn('await WaitForAbyssHomeAfterNormalExitAsync(ct)', guard)
