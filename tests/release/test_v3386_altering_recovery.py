import unittest
from pathlib import Path

SRC = Path(__file__).resolve().parents[2] / "source" / "FishingAutomation"


class RecoveryContract(unittest.TestCase):
    def test_full_queue_defers_global_pass(self):
        code = (SRC / "MainForm.MultiAltering.cs").read_text(encoding="utf-8")
        guard = code.index("preflightWorks.GroupBy(x => x.FacilityName).Any(group => group.Count() >= 8)")
        branch = code.index("else if (initialShortages.Count > 0)", guard)
        self.assertLess(branch, code.index("await resolver.PreGatherKnownShortagesAsync(supported, token)"))

    def test_capacity_returns_to_altering_before_propagation(self):
        code = (SRC / "RecursiveAlteringSupplyResolver.cs").read_text(encoding="utf-8")
        paths = code.split("await coordinator.RunAsync(")[1:]
        self.assertEqual(len(paths), 3)
        for path in paths:
            handler = path.split("catch (GatheringBagCapacityException)", 1)[1].split("}", 1)[0]
            self.assertLess(handler.index("BeginStage(LifeSkillStage.Altering"), handler.index("throw;"))


if __name__ == "__main__":
    unittest.main()
