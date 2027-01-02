"""V3.2.99 recent-search Enter focus and unfiltered medicine click blocker."""
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ROOT / ".github/workflows/release-v3299-auto-update.yml"

class V3299RecentSearchPolicy(unittest.TestCase):
    def test_version_and_authorized_release(self):
        a = json.loads((ROOT / "source/V3.2.99_RELEASE_AUTHORIZATION.json").read_text(encoding="utf-8"))
        self.assertEqual(a["schema"], 1)
        self.assertEqual(a["version"], "V3.2.99")
        self.assertEqual(a["purpose"], "enter_focused_recent_search_medicine_crafting")
        self.assertEqual(a["sourcePullRequest"], 397)
        self.assertEqual(a["sourcePullRequests"], [397])
        self.assertIn("확인 했어", a["request"])
        self.assertFalse(a["realGameTested"])
        self.assertTrue(all(a[x] for x in ("mainCiRequired", "offlineRegressionRequired",
                                             "rollbackProvided", "postUpdateGameTestingPending")))
        # Historical V3.2.99 policy continues to guard the Enter-search flow
        # after a later version is built; never lock CI to a retired binary.
        current=(ROOT / "source/FishingAutomation/UpdateManager.cs").read_text(encoding="utf-8")
        self.assertTrue(any(f'CurrentVersion = "{v}"' in current for v in ("V3.2.99", "V3.3.00", "V3.3.01", "V3.3.02", "V3.3.03", "V3.3.04", "V3.3.05", "V3.3.06", "V3.3.07", "V3.3.08", "V3.3.09", "V3.3.10", "V3.3.11", "V3.3.12", "V3.3.13", "V3.3.14", "V3.3.15", "V3.3.16", "V3.3.17", "V3.3.18", "V3.3.19", "V3.3.20", "V3.3.21", "V3.3.22", "V3.3.23", "V3.3.24", "V3.3.25", "V3.3.26", "V3.3.27", "V3.3.28", "V3.3.29", "V3.3.30", "V3.3.31", "V3.3.32", "V3.3.33", "V3.3.34", "V3.3.35", "V3.3.36", "V3.3.37", "V3.3.38", "V3.3.39", "V3.3.40", "V3.3.41", "V3.3.42", "V3.3.43", "V3.3.44", "V3.3.45", "V3.3.46", "V3.3.47", "V3.3.48", "V3.3.49", "V3.3.50", "V3.3.51", "V3.3.52", "V3.3.53", "V3.3.54", "V3.3.55", "V3.3.56", "V3.3.57", "V3.3.58", "V3.3.59", "V3.3.60", "V3.3.65", "V3.3.66", "V3.3.67", "V3.3.68", "V3.3.69", "V3.3.70", "V3.3.71", "V3.3.72", "V3.3.73", "V3.3.74", "V3.3.75", "V3.3.76", "V3.3.77", "V3.3.78", "V3.3.79", "V3.3.80", "V3.3.81", "V3.3.82", "V3.3.83", "V3.3.84", "V3.3.85", "V3.3.86", "V3.3.87", "V3.3.88", "V3.3.89", "V3.3.90", "V3.3.91")))
        proj=(ROOT / "source/FishingAutomation/FishingAutomation.csproj").read_text(encoding="utf-8")
        for version,assembly in (("3.2.99","3.2.99.0"),("3.3.0","3.3.0.0"),("3.3.1","3.3.1.0"),("3.3.2","3.3.2.0"),("3.3.3","3.3.3.0"),("3.3.4","3.3.4.0"),("3.3.5","3.3.5.0"),("3.3.6","3.3.6.0"),("3.3.7","3.3.7.0"),("3.3.8","3.3.8.0"),("3.3.9","3.3.9.0"),("3.3.10","3.3.10.0"),("3.3.11","3.3.11.0"),("3.3.12","3.3.12.0"),("3.3.13","3.3.13.0"),("3.3.14","3.3.14.0"),("3.3.15","3.3.15.0"),("3.3.16","3.3.16.0"),("3.3.17","3.3.17.0"),("3.3.18","3.3.18.0"),("3.3.19","3.3.19.0"),("3.3.20","3.3.20.0"),("3.3.21","3.3.21.0"),("3.3.22","3.3.22.0"),("3.3.23","3.3.23.0"),("3.3.24","3.3.24.0"),("3.3.25","3.3.25.0"),("3.3.26","3.3.26.0"),("3.3.27","3.3.27.0"),("3.3.28","3.3.28.0"),("3.3.29","3.3.29.0"),("3.3.30","3.3.30.0"),("3.3.31","3.3.31.0"),("3.3.32","3.3.32.0"),("3.3.33","3.3.33.0"),("3.3.34","3.3.34.0"),("3.3.35","3.3.35.0"),("3.3.36","3.3.36.0"),("3.3.37","3.3.37.0"),("3.3.38","3.3.38.0"),("3.3.39","3.3.39.0"),("3.3.40","3.3.40.0"),("3.3.41","3.3.41.0"),("3.3.42","3.3.42.0"),("3.3.43","3.3.43.0"),("3.3.44","3.3.44.0"),("3.3.45","3.3.45.0"),("3.3.46","3.3.46.0"),("3.3.47","3.3.47.0"),("3.3.48","3.3.48.0"),("3.3.49","3.3.49.0"),("3.3.50","3.3.50.0"),("3.3.51","3.3.51.0"),("3.3.52","3.3.52.0"),("3.3.53","3.3.53.0"),("3.3.54","3.3.54.0"),("3.3.55","3.3.55.0"),("3.3.56","3.3.56.0"),("3.3.57","3.3.57.0"),("3.3.58","3.3.58.0"),("3.3.59","3.3.59.0"),("3.3.60","3.3.60.0"),("3.3.65","3.3.65.0"),("3.3.66","3.3.66.0"),("3.3.67","3.3.67.0"),("3.3.68","3.3.68.0"),("3.3.69","3.3.69.0"),("3.3.70","3.3.70.0"),("3.3.71","3.3.71.0"),("3.3.72","3.3.72.0"),("3.3.73","3.3.73.0"),("3.3.74","3.3.74.0"),("3.3.75","3.3.75.0"),("3.3.76","3.3.76.0"),("3.3.77","3.3.77.0"), ("3.3.78","3.3.78.0"), ("3.3.79","3.3.79.0"), ("3.3.80","3.3.80.0"), ("3.3.81","3.3.81.0"), ("3.3.82","3.3.82.0"), ("3.3.83","3.3.83.0"), ("3.3.84","3.3.84.0"), ("3.3.85","3.3.85.0"), ("3.3.86","3.3.86.0"), ("3.3.87","3.3.87.0"), ("3.3.88","3.3.88.0"), ("3.3.89","3.3.89.0"), ("3.3.90","3.3.90.0"), ("3.3.91","3.3.91.0")):
            if f"<Version>{version}</Version>" in proj:
                self.assertIn(f"<AssemblyVersion>{assembly}</AssemblyVersion>", proj)
                self.assertIn(f"<FileVersion>{assembly}</FileVersion>", proj)
                break
        else:
            self.fail("unexpected app version; historical release regression refuses it")

    def test_medicine_and_food_enter_focus_no_stale_click(self):
        med=(ROOT / "source/FishingAutomation/dungeon/AlteringScreen.cs").read_text(encoding="utf-8")
        food=(ROOT / "source/FishingAutomation/dungeon/CraftingScreen.cs").read_text(encoding="utf-8")
        m=med.split("private async Task<bool> TrySelectMedicineRecipeBySearchAsync(")[1].split("private async Task SelectRecipeAsync(")[0]
        f=food.split("private async Task SearchProductAsync(")[1].split("private async Task<bool> IsProductDetailStructureAsync(")[0]
        for code in (m,f):
            self.assertIn("_ui.TapFresh(0x1C, ct); // Enter: focus", code)
            self.assertTrue("_ui.PasteFresh(" in code or "_ui.ReplaceTextFresh(" in code)
            self.assertIn("_ui.TapFresh(0x39, ct)", code)
        self.assertNotIn("ClickFresh(AlteringRecipeLayout.ProcessingSearchInputPoint", m)
        self.assertNotIn("ClickFresh(CraftingHubLayout.ProductSearchInputPoint", f)
        self.assertIn("_ui.ClickFresh(AlteringRecipeLayout.ProcessingSearchFirstResultPoint", m)
        self.assertIn("_ui.ClickFresh(CraftingHubLayout.ProductFirstResultPoint", f)
        for marker in ("HasSingleMedicineSearchResultVisual(", "IsMedicineSearchApplyPopupVisible(",
                       "if (!firstOnly || popupVisible)", "if (!secondFirstOnly || secondPopupVisible)",
                       "await Task.Delay(180, ct)", "bool firstOnly", "bool secondFirstOnly"):
            self.assertIn(marker,m)
        self.assertNotIn("bool exactUnique",m)
        self.assertIn("2026-11-07 incident",med)
        self.assertIn("VerifyTwoFreshObservationsWithRetriesAsync",med)
        layout=(ROOT / "source/FishingAutomation/AlteringRecipeLayout.cs").read_text(encoding="utf-8")
        craftlayout=(ROOT / "source/FishingAutomation/CraftingHubLayout.cs").read_text(encoding="utf-8")
        self.assertIn("ProcessingSearchFirstResultPoint = new(218, 412)",layout)
        self.assertIn("ProductFirstResultPoint",craftlayout)
        self.assertIn("new(218, 613)",craftlayout)

    def test_public_release_gates(self):
        wf=WORKFLOW.read_text(encoding="utf-8")
        self.assertIn("      - '.github/workflows/release-v3299-auto-update.yml'",wf)
        self.assertIn("  workflow_dispatch:",wf)
        self.assertNotIn("  workflow_run:",wf)
        for marker in ("Require V3.2.99 Enter focus",
                       "Require V3.2.99 F07 fresh-pair",
                       "V3.2.97 managed receipt blocks stale",
                       "Main production CI did not pass; refuse release",
                       "No successful production CI for current main SHA",
                       "main changed since CI; abort release",
                       "Smoke test executable",
                       "Get-FileHash $zip -Algorithm SHA256",
                       "ROLLBACK_PREVIOUS.cmd",
                       "tools/RollbackPrevious.ps1",
                       "MabiAuto_V3.2.99_Windows_Lite.zip.sha256",
                       "MabiAuto_V3.2.99_Source.zip",
                       "gh release create V3.2.99",
                       "gh release edit V3.2.99 --draft=false",
                       "Published release missing asset"):
            self.assertIn(marker,wf)
        self.assertLess(wf.index("Smoke test executable"),wf.index("Publish public auto-update Release"))
        ci=(ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        self.assertIn("test_v3299_auto_update_policy.py",ci)
        self.assertIn("2026-11-07",(ROOT / "source/RELEASE_NOTES_V3.2.99.md").read_text(encoding="utf-8"))

if __name__=="__main__":
    unittest.main()
