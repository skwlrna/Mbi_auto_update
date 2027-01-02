"""V3.3.00: preserve verified medicine selection while removing redundant OCR,
and require 2+latest visual frames before food/item crafting Space."""
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
def read(path):
    return (ROOT / path).read_text(encoding="utf-8")

class V3300ProductionReleaseSafety(unittest.TestCase):
    def test_version_and_real_game_state_are_explicit(self):
        current = read("source/FishingAutomation/UpdateManager.cs")
        versions = {"V3.3.00": ("3.3.0", "3.3.0.0", "3.3.0.0"),
                    "V3.3.01": ("3.3.1", "3.3.1.0", "3.3.1.0"),
                    "V3.3.02": ("3.3.2", "3.3.2.0", "3.3.2.0"),
                    "V3.3.03": ("3.3.3", "3.3.3.0", "3.3.3.0"),
                    "V3.3.04": ("3.3.4", "3.3.4.0", "3.3.4.0"),
                    "V3.3.07": ("3.3.7", "3.3.7.0", "3.3.7.0"),
                    "V3.3.08": ("3.3.8", "3.3.8.0", "3.3.8.0"),
                    "V3.3.09": ("3.3.9", "3.3.9.0", "3.3.9.0"),
                    "V3.3.10": ("3.3.10", "3.3.10.0", "3.3.10.0"),
                    "V3.3.12": ("3.3.12", "3.3.12.0", "3.3.12.0"),
                    "V3.3.13": ("3.3.13", "3.3.13.0", "3.3.13.0"),
                    "V3.3.14": ("3.3.14", "3.3.14.0", "3.3.14.0"),
                    "V3.3.15": ("3.3.15", "3.3.15.0", "3.3.15.0"),
                    "V3.3.16": ("3.3.16", "3.3.16.0", "3.3.16.0"),
                    "V3.3.17": ("3.3.17", "3.3.17.0", "3.3.17.0"),
                    "V3.3.18": ("3.3.18", "3.3.18.0", "3.3.18.0"),
                    "V3.3.19": ("3.3.19", "3.3.19.0", "3.3.19.0"),
                    "V3.3.20": ("3.3.20", "3.3.20.0", "3.3.20.0"),
                    "V3.3.21": ("3.3.21", "3.3.21.0", "3.3.21.0"),
                    "V3.3.22": ("3.3.22", "3.3.22.0", "3.3.22.0"),
                    "V3.3.24": ("3.3.24", "3.3.24.0", "3.3.24.0"),
                    "V3.3.29": ("3.3.29", "3.3.29.0", "3.3.29.0"),
                    "V3.3.30": ("3.3.30", "3.3.30.0", "3.3.30.0"),
                    "V3.3.31": ("3.3.31", "3.3.31.0", "3.3.31.0"),
                    "V3.3.32": ("3.3.32", "3.3.32.0", "3.3.32.0"),
                    "V3.3.33": ("3.3.33", "3.3.33.0", "3.3.33.0"),
                    "V3.3.34": ("3.3.34", "3.3.34.0", "3.3.34.0"),
                    "V3.3.35": ("3.3.35", "3.3.35.0", "3.3.35.0"),
                    "V3.3.36": ("3.3.36", "3.3.36.0", "3.3.36.0"),
                    "V3.3.37": ("3.3.37", "3.3.37.0", "3.3.37.0"),
                    "V3.3.38": ("3.3.38", "3.3.38.0", "3.3.38.0"),
                    "V3.3.39": ("3.3.39", "3.3.39.0", "3.3.39.0"),
                    "V3.3.40": ("3.3.40", "3.3.40.0", "3.3.40.0"),
                    "V3.3.41": ("3.3.41", "3.3.41.0", "3.3.41.0"),
                    "V3.3.43": ("3.3.43", "3.3.43.0", "3.3.43.0"),
                    "V3.3.44": ("3.3.44", "3.3.44.0", "3.3.44.0"),
                    "V3.3.45": ("3.3.45", "3.3.45.0", "3.3.45.0"),
                    "V3.3.46": ("3.3.46", "3.3.46.0", "3.3.46.0"),
                    "V3.3.47": ("3.3.47", "3.3.47.0", "3.3.47.0"),
                    "V3.3.48": ("3.3.48", "3.3.48.0", "3.3.48.0"),
                    "V3.3.49": ("3.3.49", "3.3.49.0", "3.3.49.0"),
                    "V3.3.53": ("3.3.53", "3.3.53.0", "3.3.53.0"),
                    "V3.3.54": ("3.3.54", "3.3.54.0", "3.3.54.0"),
                    "V3.3.55": ("3.3.55", "3.3.55.0", "3.3.55.0"),
                    "V3.3.60": ("3.3.60", "3.3.60.0", "3.3.60.0"),
                    "V3.3.66": ("3.3.66", "3.3.66.0", "3.3.66.0"),
                    "V3.3.67": ("3.3.67", "3.3.67.0", "3.3.67.0"),
                    "V3.3.68": ("3.3.68", "3.3.68.0", "3.3.68.0"),
                    "V3.3.69": ("3.3.69", "3.3.69.0", "3.3.69.0"),
                    "V3.3.70": ("3.3.70", "3.3.70.0", "3.3.70.0"),
                    "V3.3.71": ("3.3.71", "3.3.71.0", "3.3.71.0"),
                    "V3.3.72": ("3.3.72", "3.3.72.0", "3.3.72.0"),
                    "V3.3.73": ("3.3.73", "3.3.73.0", "3.3.73.0"),
                    "V3.3.74": ("3.3.74", "3.3.74.0", "3.3.74.0"),
                    "V3.3.75": ("3.3.75", "3.3.75.0", "3.3.75.0"),
                    "V3.3.76": ("3.3.76", "3.3.76.0", "3.3.76.0"),
                    "V3.3.77": ("3.3.77", "3.3.77.0", "3.3.77.0"),
                    "V3.3.78": ("3.3.78", "3.3.78.0", "3.3.78.0"),
                    "V3.3.79": ("3.3.79", "3.3.79.0", "3.3.79.0"),
                    "V3.3.80": ("3.3.80", "3.3.80.0", "3.3.80.0"),
                    "V3.3.81": ("3.3.81", "3.3.81.0", "3.3.81.0"),
                    "V3.3.82": ("3.3.82", "3.3.82.0", "3.3.82.0"),
                    "V3.3.83": ("3.3.83", "3.3.83.0", "3.3.83.0"),
                    "V3.3.84": ("3.3.84", "3.3.84.0", "3.3.84.0"),
                    "V3.3.85": ("3.3.85", "3.3.85.0", "3.3.85.0"),
                    "V3.3.86": ("3.3.86", "3.3.86.0", "3.3.86.0"),
                    "V3.3.87": ("3.3.87", "3.3.87.0", "3.3.87.0"),
                    "V3.3.88": ("3.3.88", "3.3.88.0", "3.3.88.0"),
                    "V3.3.89": ("3.3.89", "3.3.89.0", "3.3.89.0"),
                    "V3.3.90": ("3.3.90", "3.3.90.0", "3.3.90.0"),
                    "V3.3.92": ("3.3.92", "3.3.92.0", "3.3.92.0"),
                    "V3.3.65": ("3.3.65", "3.3.65.0", "3.3.65.0"),
                    "V3.3.59": ("3.3.59", "3.3.59.0", "3.3.59.0"),
                    "V3.3.58": ("3.3.58", "3.3.58.0", "3.3.58.0"),
                    "V3.3.57": ("3.3.57", "3.3.57.0", "3.3.57.0"),
                    "V3.3.56": ("3.3.56", "3.3.56.0", "3.3.56.0"),
                    "V3.3.52": ("3.3.52", "3.3.52.0", "3.3.52.0"),
                    "V3.3.51": ("3.3.51", "3.3.51.0", "3.3.51.0"),
                    "V3.3.50": ("3.3.50", "3.3.50.0", "3.3.50.0"),
                    "V3.3.42": ("3.3.42", "3.3.42.0", "3.3.42.0"),
                    "V3.3.28": ("3.3.28", "3.3.28.0", "3.3.28.0"),
                    "V3.3.27": ("3.3.27", "3.3.27.0", "3.3.27.0"),
                    "V3.3.26": ("3.3.26", "3.3.26.0", "3.3.26.0"),
                    "V3.3.25": ("3.3.25", "3.3.25.0", "3.3.25.0"),
                    "V3.3.23": ("3.3.23", "3.3.23.0", "3.3.23.0"),
                    "V3.3.11": ("3.3.11", "3.3.11.0", "3.3.11.0"),
                    "V3.3.06": ("3.3.6", "3.3.6.0", "3.3.6.0"),
                    "V3.3.05": ("3.3.5", "3.3.5.0", "3.3.5.0")}
        active = next((v for v in versions if f'CurrentVersion = "{v}"' in current), None)
        self.assertIsNotNone(active)
        project = read("source/FishingAutomation/FishingAutomation.csproj")
        for key, value in zip(("Version","AssemblyVersion","FileVersion"), versions[active]):
            self.assertIn(f"<{key}>{value}</{key}>", project)
        auth = json.loads(read("source/V3.3.00_RELEASE_AUTHORIZATION.json"))
        self.assertEqual(auth["version"], "V3.3.00")
        self.assertEqual(auth["purpose"],
                         "medicine_verified_search_no_duplicate_title_ocr_and_crafting_visual_ready")
        self.assertIn("수정하고 배포해", auth["request"])
        self.assertGreater(auth["sourcePullRequest"], 0)
        self.assertFalse(auth["realGameTested"])
        for key in ("rollbackProvided","mainCiRequired","offlineRegressionRequired",
                    "postUpdateGameTestingPending"):
            self.assertTrue(auth[key], key)

    def test_medicine_search_authorizes_same_recipe_without_later_name_ocr(self):
        code = read("source/FishingAutomation/dungeon/AlteringScreen.cs")
        finder = code.split("private async Task<DetectionResult?> FindRecipeAsync")[1].split(
            "private async Task<bool> IsRecipeDetailStructureAsync")[0]
        search = code.split("private async Task<bool> TrySelectMedicineRecipeBySearchAsync")[1].split(
            "private async Task SelectRecipeAsync")[0]
        queue = code.split("public async Task QueueAsync")[1].split(
            "public async Task<bool> CollectAsyncAtBoundary")[0]
        self.assertLess(finder.index("_selectedMedicineSearchKey"), finder.index(
            "var exact = await FindAsync"))
        self.assertIn("TryFindFreeProcessButtonVisual(frame, out _)", finder)
        detail = code.split("private async Task<bool> IsRecipeDetailStructureAsync")[1].split(
            "private static bool TryFindFreeProcessButtonVisual")[0]
        self.assertLess(detail.index("_selectedMedicineSearchKey is not null"),
                        detail.index('FindAsync(frame, new(100, 690, 580, 200), "필요한 재료"'))
        self.assertIn("string.Equals(_selectedMedicineSearchKey, RecipeCacheKey(plan)", finder)
        for x in ("bool firstOnly = HasSingleMedicineSearchResultVisual",
                  "bool secondFirstOnly = HasSingleMedicineSearchResultVisual",
                  "if (!secondFirstOnly || secondPopupVisible)",
                  "_ui.ClickFresh(AlteringRecipeLayout.ProcessingSearchFirstResultPoint, ct)",
                  "if (!await IsRecipeDetailStructureAsync(popup, ct))",
                  "_selectedMedicineSearchKey = RecipeCacheKey(plan)"):
            self.assertIn(x, search)
        self.assertLess(search.index("if (!await IsRecipeDetailStructureAsync(popup, ct))"),
                        search.rindex("_selectedMedicineSearchKey = RecipeCacheKey(plan)"))
        self.assertIn("_selectedMedicineSearchKey = null", queue)
        for x in ("VerifyTwoFreshObservationsWithRetriesAsync",
                  "DetectRemoteProcessStateAsync",
                  "IsStableFreshFreeActionTarget",
                  "ClickVerifiedFreshAsync",
                  "HandleOptionalMaterialTransferPromptAsync"):
            self.assertIn(x, queue)

    def test_food_and_item_station_ready_has_no_text_ocr_hard_gate(self):
        code = read("source/FishingAutomation/dungeon/CraftingScreen.cs")
        return_path = code.split("public async Task ReturnToStationAndCraftAsync")[1].split(
            "private async Task FinishDirectCraftAsync")[0]
        direct_path = code.split("private async Task FinishDirectCraftAsync")[1].split(
            "private DetectionResult? FindQuestTitleCandidate")[0]
        self.assertIn("private static bool HasCraftReadyActionVisual(Bitmap frame)", code)
        self.assertIn("CraftingHubLayout.CraftActionButtonArea", code)
        self.assertIn("private async Task<bool> HasTwoFreshCraftReadyFramesAsync(", code)
        self.assertIn("private bool HasCraftReadyWithStationTransition(Bitmap frame)", code)
        self.assertIn("_directCraftBeforeTravel", code)
        self.assertIn("ProductDetailPanelArea) < 0.15", code)
        for part in (return_path, direct_path):
            self.assertIn("HasTwoFreshCraftReadyFramesAsync(frame, ct)", part)
            self.assertIn("using var immediate = Capture(ct)", part)
            self.assertIn("if (!HasCraftReadyWithStationTransition(immediate))", part)
            self.assertIn("_ui.ClickFresh(CraftingHubLayout.CraftGoButtonPoint, ct)", part)
            self.assertNotIn('"제작하기",', part)
            self.assertIn("InventoryOnlyCountAsync", part)
            self.assertIn("WaitForCompletionAsync", part)
        self.assertIn("new(218, 613)", read("source/FishingAutomation/CraftingHubLayout.cs"))
        self.assertIn("new(218, 412)", read("source/FishingAutomation/AlteringRecipeLayout.cs"))

    def test_ci_gated_one_shot_public_release_and_rollback(self):
        wf = read(".github/workflows/release-v3300-auto-update.yml")
        for marker in ("      - '.github/workflows/release-v3300-auto-update.yml'",
                       "  workflow_dispatch:",
                       "Require user-approved V3.3.00",
                       "Require V3.3.00 medicine F07 selection evidence",
                       "Require V3.3.00 food and item craft-ready",
                       "main changed since CI; abort release",
                       "Main production CI did not pass; refuse release",
                       "Smoke test executable",
                       "Get-FileHash $zip -Algorithm SHA256",
                       "RollbackPrevious.ps1",
                       "MabiAuto_V3.3.00_Windows_Lite.zip.sha256",
                       "MabiAuto_V3.3.00_Source.zip",
                       "gh release create V3.3.00",
                       "gh release edit V3.3.00 --draft=false",
                       "Published release missing asset"):
            self.assertIn(marker, wf)
        self.assertNotIn("  workflow_run:", wf)
        self.assertLess(wf.index("Smoke test executable"),
                        wf.index("Publish public auto-update Release"))
        self.assertIn("test_v3300_auto_update_policy.py", read(".github/workflows/ci.yml"))
        self.assertIn("2026-11-07", read("source/RELEASE_NOTES_V3.3.00.md"))

if __name__ == "__main__":
    unittest.main()
