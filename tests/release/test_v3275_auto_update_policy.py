"""V3.2.75 rollout gates. Static CI policy; no game-test fabrication."""
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ROOT / ".github/workflows/release-v3275-auto-update.yml"
AUTH = ROOT / "source/V3.2.75_RELEASE_AUTHORIZATION.json"
NOTES = ROOT / "source/RELEASE_NOTES_V3.2.75.md"
UPDATER = ROOT / "source/FishingAutomation/UpdateManager.cs"
PROJECT = ROOT / "source/FishingAutomation/FishingAutomation.csproj"
CI = ROOT / ".github/workflows/ci.yml"

class V3275ReleaseSafety(unittest.TestCase):
    def test_user_authorization_and_unverified_live_game_status(self):
        a = json.loads(AUTH.read_text(encoding="utf-8"))
        self.assertEqual(a["version"], "V3.2.75")
        self.assertEqual(a["purpose"], "f9_unified_scene_resume_stock_and_latency")
        self.assertEqual(a["sourcePullRequest"], 341)
        self.assertEqual(a["approvedBy"], "user_direct_request_in_chat")
        self.assertEqual(a["request"], "테스트는 다하고 자동업데이트 까지 진행해")
        self.assertIs(a["realGameTested"], False)
        self.assertIs(a["postUpdateGameTestingPending"], True)
        self.assertIs(a["rollbackProvided"], True)
        self.assertIs(a["mainCiRequired"], True)
        self.assertTrue(NOTES.exists())
        self.assertIn("77 not separately replayed", NOTES.read_text(encoding="utf-8"))

    def test_version_and_exact_merged_main_ci_gate(self):
        workflow = WORKFLOW.read_text(encoding="utf-8")
        for marker in (
            'workflows: ["Check V3 Production Engine"]',
            "types: [completed]", "branches: [main]",
            "workflow_run.conclusion == 'success'",
            "workflow_run.event == 'push'",
            "workflow_run.head_branch == 'main'",
            "workflow_run.repository.full_name == github.repository",
            "CI_HEAD_SHA", "main changed since CI; abort",
            "No successful production CI for current main SHA",
            'CurrentVersion = "V3.2.75"',
            "V3.2.75 tag already exists",
            "Release publication failed",
            "Published release missing asset",
        ):
            self.assertIn(marker, workflow)
        self.assertNotIn("  push:\\n", workflow)
        for exact in ("<Version>3.2.75</Version>",
                      "<AssemblyVersion>3.2.75.0</AssemblyVersion>",
                      "<FileVersion>3.2.75.0</FileVersion>",
                      "VersionInfo.FileVersion -ne '3.2.75.0'"):
            self.assertIn(exact, workflow,
                          f"V3.2.75 release workflow missing exact published version check: {exact}")
        self.assertNotIn("3.2.74", workflow,
                         "V3.2.75 workflow must never validate stale V3.2.74 binaries")
        # Historical V3.2.75 release remains immutable, while current source may
        # advance to a newer, separately authorized release.
        current = UPDATER.read_text(encoding="utf-8")
        project = PROJECT.read_text(encoding="utf-8")
        if 'CurrentVersion = "V3.3.91"' in current:
            for tag, version in [('Version', '3.3.91'),
                                 ('AssemblyVersion', '3.3.91.0'),
                                 ('FileVersion', '3.3.91.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3391-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.91_Windows_Lite.zip.sha256',
                          'gh release create V3.3.91',
                          'gh release edit V3.3.91 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.91_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'optional_first_room_scout')
            self.assertEqual(authorization['request'], '기본 OFF로 구현하고 테스트 후 자동 업데이트 배포')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.90"' in current:
            for tag, version in [('Version', '3.3.90'),
                                 ('AssemblyVersion', '3.3.90.0'),
                                 ('FileVersion', '3.3.90.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3390-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.90_Windows_Lite.zip.sha256',
                          'gh release create V3.3.90',
                          'gh release edit V3.3.90 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.90_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'attendance_reward_recovery')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.89"' in current:
            for tag, version in [('Version', '3.3.89'),
                                 ('AssemblyVersion', '3.3.89.0'),
                                 ('FileVersion', '3.3.89.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3389-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.89_Windows_Lite.zip.sha256',
                          'gh release create V3.3.89',
                          'gh release edit V3.3.89 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.89_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'scheduler_gathering_handoff')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.88"' in current:
            for tag, version in [('Version', '3.3.88'),
                                 ('AssemblyVersion', '3.3.88.0'),
                                 ('FileVersion', '3.3.88.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3388-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.88_Windows_Lite.zip.sha256',
                          'gh release create V3.3.88',
                          'gh release edit V3.3.88 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.88_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'abyss_rest_diagnostics')
            self.assertEqual(authorization['request'], '그것까지 같이 수정해서 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.87"' in current:
            for tag, version in [('Version', '3.3.87'),
                                 ('AssemblyVersion', '3.3.87.0'),
                                 ('FileVersion', '3.3.87.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3387-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.87_Windows_Lite.zip.sha256',
                          'gh release create V3.3.87',
                          'gh release edit V3.3.87 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.87_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'fishing_and_idle_optimization')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.69"' in current:
            for tag, version in [('Version', '3.3.69'),
                                 ('AssemblyVersion', '3.3.69.0'),
                                 ('FileVersion', '3.3.69.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3369-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.69_Windows_Lite.zip.sha256',
                          'gh release create V3.3.69',
                          'gh release edit V3.3.69 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.69_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mixed_resume_materials')
            self.assertEqual(authorization['request'], '전부다 수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.68"' in current:
            for tag, version in [('Version', '3.3.68'),
                                 ('AssemblyVersion', '3.3.68.0'),
                                 ('FileVersion', '3.3.68.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3368-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.68_Windows_Lite.zip.sha256',
                          'gh release create V3.3.68',
                          'gh release edit V3.3.68 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.68_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mixed_bulk_inventory')
            self.assertEqual(authorization['request'], '업데이트해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.67"' in current:
            for tag, version in [('Version', '3.3.67'),
                                 ('AssemblyVersion', '3.3.67.0'),
                                 ('FileVersion', '3.3.67.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3367-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.67_Windows_Lite.zip.sha256',
                          'gh release create V3.3.67',
                          'gh release edit V3.3.67 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.67_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'season3_production')
            self.assertEqual(authorization['request'], '진행해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.66"' in current:
            for tag, version in [('Version', '3.3.66'),
                                 ('AssemblyVersion', '3.3.66.0'),
                                 ('FileVersion', '3.3.66.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3366-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.66_Windows_Lite.zip.sha256',
                          'gh release create V3.3.66',
                          'gh release edit V3.3.66 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            self.assertIn("<ApplicationIcon>MabiAuto.ico</ApplicationIcon>", project)
            icon = (ROOT / 'source/FishingAutomation/MabiAuto.ico').read_bytes()
            self.assertEqual(icon[:4], b'\x00\x00\x01\x00')
            self.assertGreaterEqual(int.from_bytes(icon[4:6], 'little'), 2)
            start = (ROOT / 'source/START.cmd').read_text(encoding='utf-8')
            self.assertIn('if exist "%~dp0.update_pending" if exist', start)
            self.assertIn(r'start "" "%~dp0release\FishingAutomation.exe"', start)
            self.assertIn(r'start "" "%~dp0release\MabiAuto.exe"', start)
            self.assertIn("Legacy EXE alias differs", release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.66_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'item_status')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.60"' in current:
            for tag, version in [('Version', '3.3.60'),
                                 ('AssemblyVersion', '3.3.60.0'),
                                 ('FileVersion', '3.3.60.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3360-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.60_Windows_Lite.zip.sha256',
                          'gh release create V3.3.60',
                          'gh release edit V3.3.60 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.60_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'campfire_field_completion')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.59"' in current:
            for tag, version in [('Version', '3.3.59'),
                                 ('AssemblyVersion', '3.3.59.0'),
                                 ('FileVersion', '3.3.59.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3359-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.59_Windows_Lite.zip.sha256',
                          'gh release create V3.3.59',
                          'gh release edit V3.3.59 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.59_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'campfire_station_button')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.58"' in current:
            for tag, version in [('Version', '3.3.58'),
                                 ('AssemblyVersion', '3.3.58.0'),
                                 ('FileVersion', '3.3.58.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3358-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.58_Windows_Lite.zip.sha256',
                          'gh release create V3.3.58',
                          'gh release edit V3.3.58 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.58_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'craft_result_recovery')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.57"' in current:
            for tag, version in [('Version', '3.3.57'),
                                 ('AssemblyVersion', '3.3.57.0'),
                                 ('FileVersion', '3.3.57.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3357-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.57_Windows_Lite.zip.sha256',
                          'gh release create V3.3.57',
                          'gh release edit V3.3.57 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.57_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'production_time_priority')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.56"' in current:
            for tag, version in [('Version', '3.3.56'),
                                 ('AssemblyVersion', '3.3.56.0'),
                                 ('FileVersion', '3.3.56.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3356-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.56_Windows_Lite.zip.sha256',
                          'gh release create V3.3.56',
                          'gh release edit V3.3.56 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.56_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'gathering_dialogue_recovery')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.55"' in current:
            for tag, version in [('Version', '3.3.55'),
                                 ('AssemblyVersion', '3.3.55.0'),
                                 ('FileVersion', '3.3.55.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3355-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.55_Windows_Lite.zip.sha256',
                          'gh release create V3.3.55',
                          'gh release edit V3.3.55 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.55_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'macro_transition_and_f10_stop')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.54"' in current:
            for tag, version in [('Version', '3.3.54'),
                                 ('AssemblyVersion', '3.3.54.0'),
                                 ('FileVersion', '3.3.54.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3354-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.54_Windows_Lite.zip.sha256',
                          'gh release create V3.3.54',
                          'gh release edit V3.3.54 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.54_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'abyss_combat_potion_escape')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.53"' in current:
            for tag, version in [('Version', '3.3.53'),
                                 ('AssemblyVersion', '3.3.53.0'),
                                 ('FileVersion', '3.3.53.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3353-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.53_Windows_Lite.zip.sha256',
                          'gh release create V3.3.53',
                          'gh release edit V3.3.53 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.53_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'today_work_home')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.52"' in current:
            for tag, version in [('Version', '3.3.52'),
                                 ('AssemblyVersion', '3.3.52.0'),
                                 ('FileVersion', '3.3.52.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3352-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.52_Windows_Lite.zip.sha256',
                          'gh release create V3.3.52',
                          'gh release edit V3.3.52 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.52_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'abyss_status_and_round_history')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.51"' in current:
            for tag, version in [('Version', '3.3.51'),
                                 ('AssemblyVersion', '3.3.51.0'),
                                 ('FileVersion', '3.3.51.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3351-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.51_Windows_Lite.zip.sha256',
                          'gh release create V3.3.51',
                          'gh release edit V3.3.51 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.51_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'abyss_reward_screen_detection')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.50"' in current:
            for tag, version in [('Version', '3.3.50'),
                                 ('AssemblyVersion', '3.3.50.0'),
                                 ('FileVersion', '3.3.50.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3350-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.50_Windows_Lite.zip.sha256',
                          'gh release create V3.3.50',
                          'gh release edit V3.3.50 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.50_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'ui_execution_controls')
            self.assertEqual(authorization['request'], '전부다 수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.49"' in current:
            for tag, version in [('Version', '3.3.49'),
                                 ('AssemblyVersion', '3.3.49.0'),
                                 ('FileVersion', '3.3.49.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3349-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.49_Windows_Lite.zip.sha256',
                          'gh release create V3.3.49',
                          'gh release edit V3.3.49 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.49_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mobile_altering_batch')
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.48"' in current:
            for tag, version in [('Version', '3.3.48'),
                                 ('AssemblyVersion', '3.3.48.0'),
                                 ('FileVersion', '3.3.48.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3348-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.48_Windows_Lite.zip.sha256',
                          'gh release create V3.3.48',
                          'gh release edit V3.3.48 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.48_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mobile_altering_resume_diagnostics')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.47"' in current:
            for tag, version in [('Version', '3.3.47'),
                                 ('AssemblyVersion', '3.3.47.0'),
                                 ('FileVersion', '3.3.47.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3347-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.47_Windows_Lite.zip.sha256',
                          'gh release create V3.3.47',
                          'gh release edit V3.3.47 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.47_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mobile_catalog_queue_reset')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.46"' in current:
            for tag, version in [('Version', '3.3.46'),
                                 ('AssemblyVersion', '3.3.46.0'),
                                 ('FileVersion', '3.3.46.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3346-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.46_Windows_Lite.zip.sha256',
                          'gh release create V3.3.46',
                          'gh release edit V3.3.46 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.46_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'mobile_queue_control')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.45"' in current:
            for tag, version in [('Version', '3.3.45'),
                                 ('AssemblyVersion', '3.3.45.0'),
                                 ('FileVersion', '3.3.45.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3345-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.45_Windows_Lite.zip.sha256',
                          'gh release create V3.3.45',
                          'gh release edit V3.3.45 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.45_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'desktop_top_tab_workspace')
            self.assertEqual(authorization['request'], '배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.44"' in current:
            for tag, version in [('Version', '3.3.44'),
                                 ('AssemblyVersion', '3.3.44.0'),
                                 ('FileVersion', '3.3.44.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3344-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.44_Windows_Lite.zip.sha256',
                          'gh release create V3.3.44',
                          'gh release edit V3.3.44 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.44_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'browser_previous_batch_reset')
            self.assertEqual(authorization['request'], 'pr에 올려두고 바로 업데이트 할수 있게해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.43"' in current:
            for tag, version in [('Version', '3.3.43'),
                                 ('AssemblyVersion', '3.3.43.0'),
                                 ('FileVersion', '3.3.43.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3343-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.43_Windows_Lite.zip.sha256',
                          'gh release create V3.3.43',
                          'gh release edit V3.3.43 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.43_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'bento_ui_and_browser_control')
            self.assertEqual(authorization['request'], '정식배포까지 해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.42"' in current:
            for tag, version in [('Version', '3.3.42'),
                                 ('AssemblyVersion', '3.3.42.0'),
                                 ('FileVersion', '3.3.42.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3342-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.42_Windows_Lite.zip.sha256',
                          'gh release create V3.3.42',
                          'gh release edit V3.3.42 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.42_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'browser_altering_controls')
            self.assertEqual(authorization['request'], '일단 업데이트 해봐')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.41"' in current:
            for tag, version in [('Version', '3.3.41'),
                                 ('AssemblyVersion', '3.3.41.0'),
                                 ('FileVersion', '3.3.41.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3341-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.41_Windows_Lite.zip.sha256',
                          'gh release create V3.3.41',
                          'gh release edit V3.3.41 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.41_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'telegram_short_altering_commands')
            self.assertEqual(authorization['request'], '이렇게 바꿔서 업데이트 해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.40"' in current:
            for tag, version in [('Version', '3.3.40'),
                                 ('AssemblyVersion', '3.3.40.0'),
                                 ('FileVersion', '3.3.40.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3340-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.40_Windows_Lite.zip.sha256',
                          'gh release create V3.3.40',
                          'gh release edit V3.3.40 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.40_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'telegram_phone_altering_queue')
            self.assertEqual(authorization['request'], '업데이트해줘')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.39"' in current:
            for tag, version in [('Version', '3.3.39'),
                                 ('AssemblyVersion', '3.3.39.0'),
                                 ('FileVersion', '3.3.39.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3339-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.39_Windows_Lite.zip.sha256',
                          'gh release create V3.3.39',
                          'gh release edit V3.3.39 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.39_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'managed_field_workshop_k_glyph')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.38"' in current:
            for tag, version in [('Version', '3.3.38'),
                                 ('AssemblyVersion', '3.3.38.0'),
                                 ('FileVersion', '3.3.38.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3338-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.38_Windows_Lite.zip.sha256',
                          'gh release create V3.3.38',
                          'gh release edit V3.3.38 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.38_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'dungeon_reward_button_gap_contrast')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.37"' in current:
            for tag, version in [('Version', '3.3.37'),
                                 ('AssemblyVersion', '3.3.37.0'),
                                 ('FileVersion', '3.3.37.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3337-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.37_Windows_Lite.zip.sha256',
                          'gh release create V3.3.37',
                          'gh release edit V3.3.37 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.37_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'dungeon_selected_visual_confirmation')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.36"' in current:
            for tag, version in [('Version', '3.3.36'),
                                 ('AssemblyVersion', '3.3.36.0'),
                                 ('FileVersion', '3.3.36.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3336-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.36_Windows_Lite.zip.sha256',
                          'gh release create V3.3.36',
                          'gh release edit V3.3.36 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.36_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'dungeon_result_visual_retry')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.35"' in current:
            for tag, version in [('Version', '3.3.35'),
                                 ('AssemblyVersion', '3.3.35.0'),
                                 ('FileVersion', '3.3.35.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3335-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.35_Windows_Lite.zip.sha256',
                          'gh release create V3.3.35',
                          'gh release edit V3.3.35 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.35_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'leather_tannin_fresh_recipe_readiness_reconciliation')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.34"' in current:
            for tag, version in [('Version', '3.3.34'),
                                 ('AssemblyVersion', '3.3.34.0'),
                                 ('FileVersion', '3.3.34.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3334-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.34_Windows_Lite.zip.sha256',
                          'gh release create V3.3.34',
                          'gh release edit V3.3.34 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.34_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'leather_tannin_fresh_recipe_readiness_reconciliation')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.33"' in current:
            for tag, version in [('Version', '3.3.33'),
                                 ('AssemblyVersion', '3.3.33.0'),
                                 ('FileVersion', '3.3.33.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3333-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.33_Windows_Lite.zip.sha256',
                          'gh release create V3.3.33',
                          'gh release edit V3.3.33 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.33_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'verified_gathering_stop_actual_space_budget')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.32"' in current:
            for tag, version in [('Version', '3.3.32'),
                                 ('AssemblyVersion', '3.3.32.0'),
                                 ('FileVersion', '3.3.32.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3332-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.32_Windows_Lite.zip.sha256',
                          'gh release create V3.3.32',
                          'gh release edit V3.3.32 --draft=false',
                          'waitingForDependency.Remove'):
                if token == 'waitingForDependency.Remove':
                    self.assertIn(token, (ROOT / 'source/FishingAutomation/MultiAlteringCoordinator.cs').read_text(encoding='utf-8'))
                else:
                    self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.32_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'shared_intermediate_child_completion_clears_all_parent_waiters')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.31"' in current:
            for tag, version in [('Version', '3.3.31'),
                                 ('AssemblyVersion', '3.3.31.0'),
                                 ('FileVersion', '3.3.31.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3331-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.31_Windows_Lite.zip.sha256',
                          'gh release create V3.3.31',
                          'gh release edit V3.3.31 --draft=false',
                          'test_v3331_f9_verified_k_first_hub.py'):
                self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.31_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'f9_verified_k_first_hub_card_after_foreign_esc')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.30"' in current:
            # Preserve the historical immutable release contracts while accepting
            # the separately authorized newer stock-target gathering release.
            for tag, version in [('Version', '3.3.30'),
                                 ('AssemblyVersion', '3.3.30.0'),
                                 ('FileVersion', '3.3.30.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_path = ROOT / '.github/workflows/release-v3330-auto-update.yml'
            self.assertTrue(release_path.exists())
            release_text = release_path.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.30_Windows_Lite.zip.sha256',
                          'gh release create V3.3.30',
                          'gh release edit V3.3.30 --draft=false',
                          'tests/gathering/Regression.csproj'):
                self.assertIn(token, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.3.30_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['purpose'], 'standalone_five_item_total_stock_gathering')
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.75"' in current:
            for marker in ("<Version>3.2.75</Version>",
                           "<AssemblyVersion>3.2.75.0</AssemblyVersion>",
                           "<FileVersion>3.2.75.0</FileVersion>"):
                self.assertIn(marker, project)
        elif 'CurrentVersion = "V3.2.76"' in current:
            self.assertIn('CurrentVersion = "V3.2.76"', current)
            for marker in ("<Version>3.2.76</Version>",
                           "<AssemblyVersion>3.2.76.0</AssemblyVersion>",
                           "<FileVersion>3.2.76.0</FileVersion>"):
                self.assertIn(marker, project)
            self.assertTrue((ROOT / ".github/workflows/release-v3276-auto-update.yml").exists())
        elif 'CurrentVersion = "V3.2.77"' in current:
            self.assertIn('CurrentVersion = "V3.2.77"', current)
            for marker in ("<Version>3.2.77</Version>",
                           "<AssemblyVersion>3.2.77.0</AssemblyVersion>",
                           "<FileVersion>3.2.77.0</FileVersion>"):
                self.assertIn(marker, project)
            self.assertTrue((ROOT / ".github/workflows/release-v3277-auto-update.yml").exists())
            authorization = json.loads((ROOT / "source/V3.2.77_RELEASE_AUTHORIZATION.json").read_text(encoding="utf-8"))
            self.assertEqual(authorization["sourcePullRequest"], 344)
            self.assertEqual(authorization["request"], "진행해")
        elif 'CurrentVersion = "V3.2.78"' in current:
            self.assertIn('CurrentVersion = "V3.2.78"', current)
            for tag, version in [('Version', '3.2.78'), ('AssemblyVersion', '3.2.78.0'), ('FileVersion', '3.2.78.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3278-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.78_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 345)
            self.assertEqual(authorization['request'], '계속 진행해')
        elif 'CurrentVersion = "V3.2.80"' in current:
            for tag, version in [('Version', '3.2.80'), ('AssemblyVersion', '3.2.80.0'), ('FileVersion', '3.2.80.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3280-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.80_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 347)
            self.assertEqual(authorization['request'], '배포해')
        elif 'CurrentVersion = "V3.2.81"' in current:
            for tag, version in [('Version', '3.2.81'), ('AssemblyVersion', '3.2.81.0'), ('FileVersion', '3.2.81.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3281-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.81_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 349)
            self.assertEqual(authorization['request'], '계속 진행해')
        elif 'CurrentVersion = "V3.2.82"' in current:
            for tag, version in [('Version', '3.2.82'), ('AssemblyVersion', '3.2.82.0'), ('FileVersion', '3.2.82.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3282-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.82_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 351)
            self.assertEqual(authorization['request'], '배포까지 계속 진행해')
        elif 'CurrentVersion = "V3.2.83"' in current:
            for tag, version in [('Version', '3.2.83'), ('AssemblyVersion', '3.2.83.0'), ('FileVersion', '3.2.83.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3283-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.83_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 352)
            self.assertEqual(authorization['request'], '배포해')
        elif 'CurrentVersion = "V3.2.84"' in current:
            for tag, version in [('Version', '3.2.84'), ('AssemblyVersion', '3.2.84.0'), ('FileVersion', '3.2.84.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3284-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.84_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 353)
            self.assertEqual(authorization['request'], '배포해')
        elif 'CurrentVersion = "V3.2.85"' in current:
            for tag, version in [('Version', '3.2.85'), ('AssemblyVersion', '3.2.85.0'), ('FileVersion', '3.2.85.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_workflow = ROOT / '.github/workflows/release-v3285-auto-update.yml'
            self.assertTrue(release_workflow.exists())
            release_text = release_workflow.read_text(encoding='utf-8')
            for marker in (
                'workflow_run.conclusion == \'success\'',
                'CI_HEAD_SHA', 'main changed since CI; abort release',
                'ROLLBACK_PREVIOUS.cmd', 'Get-FileHash $zip -Algorithm SHA256',
                'MabiAuto_V3.2.85_Windows_Lite.zip.sha256',
                'gh release create V3.2.85',
                'gh release edit V3.2.85 --draft=false',
            ):
                self.assertIn(marker, release_text)
            authorization = json.loads((ROOT / 'source/V3.2.85_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 360)
            self.assertEqual(authorization['sourcePullRequests'], [354, 358, 359, 360, 361, 363])
            self.assertEqual(authorization['request'], '지금 최신 업데이트 이후 올라온 깃허브 pr 확인해보고 검증하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.86"' in current:
            for tag, version in [('Version', '3.2.86'), ('AssemblyVersion', '3.2.86.0'), ('FileVersion', '3.2.86.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_workflow = ROOT / '.github/workflows/release-v3286-auto-update.yml'
            self.assertTrue(release_workflow.exists())
            release_text = release_workflow.read_text(encoding='utf-8')
            self.assertIn("No successful production CI for current main SHA", release_text)
            self.assertIn("main changed since CI; abort release", release_text)
            self.assertIn("MabiAuto_V3.2.86_Windows_Lite.zip.sha256", release_text)
            self.assertIn("gh release create V3.2.86", release_text)
            self.assertIn("gh release edit V3.2.86 --draft=false", release_text)
            authorization = json.loads((ROOT / 'source/V3.2.86_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 370)
            self.assertEqual(authorization['request'], '이번꺼 까지 하고 정식배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.88"' in current:
            for tag, version in [('Version', '3.2.88'),
                                 ('AssemblyVersion', '3.2.88.0'),
                                 ('FileVersion', '3.2.88.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3288-auto-update.yml'
            self.assertTrue(release.exists())
            w = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.88_Windows_Lite.zip.sha256',
                          'gh release create V3.2.88',
                          'gh release edit V3.2.88 --draft=false'):
                self.assertIn(token, w)
            authorization = json.loads(
                (ROOT / 'source/V3.2.88_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 376)
            self.assertEqual(authorization['request'], '한번에 업데이트 하지')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.87"' in current:
            # Only the current release's exact-version policy controls V3.2.87.
            # Historical published V3.2.75 files still undergo immutable
            # authorization and original workflow checks above.
            for tag, version in [('Version', '3.2.87'), ('AssemblyVersion', '3.2.87.0'), ('FileVersion', '3.2.87.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release_workflow = ROOT / '.github/workflows/release-v3287-auto-update.yml'
            self.assertTrue(release_workflow.exists())
            release_text = release_workflow.read_text(encoding='utf-8')
            for marker in ('No successful production CI for current main SHA',
                           'main changed since CI; abort release',
                           'MabiAuto_V3.2.87_Windows_Lite.zip.sha256',
                           'gh release create V3.2.87',
                           'gh release edit V3.2.87 --draft=false'):
                self.assertIn(marker, release_text)
            authorization = json.loads(
                (ROOT / 'source/V3.2.87_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 371)
            self.assertEqual(authorization['request'], '진행해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.89"' in current:
            # Historical V3.2.75 publication contract remains unchanged. The
            # newest one-shot publisher owns the current binary version gate.
            for tag, version in [('Version', '3.2.89'),
                                 ('AssemblyVersion', '3.2.89.0'),
                                 ('FileVersion', '3.2.89.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3289-auto-update.yml'
            self.assertTrue(release.exists())
            w = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.89_Windows_Lite.zip.sha256',
                          'gh release create V3.2.89',
                          'gh release edit V3.2.89 --draft=false',
                          'Stop/UI CLI safe handoff and regression evidence missing'):
                self.assertIn(token, w)
            authorization = json.loads(
                (ROOT / 'source/V3.2.89_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 377)
            self.assertEqual(authorization['request'], '계속 진행해서 업데이트 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.90"' in current:
            # Preserve historical release contracts, while checking the
            # currently authorized schema-diagnostics publisher independently.
            for tag, version in [('Version', '3.2.90'),
                                 ('AssemblyVersion', '3.2.90.0'),
                                 ('FileVersion', '3.2.90.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3290-auto-update.yml'
            self.assertTrue(release.exists())
            w = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.90_Windows_Lite.zip.sha256',
                          'gh release create V3.2.90',
                          'gh release edit V3.2.90 --draft=false',
                          'get_activity schema diagnostics or fail-closed regression missing'):
                self.assertIn(token, w)
            authorization = json.loads(
                (ROOT / 'source/V3.2.90_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 379)
            self.assertEqual(authorization['request'], '배포 까지 계속 진행해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.91"' in current:
            # Historical release tests remain intact, but the newly
            # authorized binary must match the next one-shot publisher.
            for tag, version in [('Version', '3.2.91'),
                                 ('AssemblyVersion', '3.2.91.0'),
                                 ('FileVersion', '3.2.91.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3291-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.91_Windows_Lite.zip.sha256',
                          'gh release create V3.2.91',
                          'gh release edit V3.2.91 --draft=false',
                          'activity contract schema-only diagnosis or fail-closed regression missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.91_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 381)
            self.assertEqual(authorization['request'], '진행하고 배포까지 해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.92"' in current:
            for tag, version in [('Version', '3.2.92'),
                                 ('AssemblyVersion', '3.2.92.0'),
                                 ('FileVersion', '3.2.92.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3292-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.92_Windows_Lite.zip.sha256',
                          'gh release create V3.2.92',
                          'gh release edit V3.2.92 --draft=false',
                          'optional IsReviving only or unchanged safety guard regression missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.92_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 383)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.93"' in current:
            for tag, version in [('Version', '3.2.93'),
                                 ('AssemblyVersion', '3.2.93.0'),
                                 ('FileVersion', '3.2.93.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3293-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.93_Windows_Lite.zip.sha256',
                          'gh release create V3.2.93',
                          'gh release edit V3.2.93 --draft=false',
                          'verified herb bottom-row ROI or two-frame OCR+icon input gate missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.93_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 385)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.94"' in current:
            for tag, version in [('Version', '3.2.94'),
                                 ('AssemblyVersion', '3.2.94.0'),
                                 ('FileVersion', '3.2.94.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3294-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.94_Windows_Lite.zip.sha256',
                          'gh release create V3.2.94',
                          'gh release edit V3.2.94 --draft=false',
                          'native-color herb row verification or safe row rejection regression missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.94_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 387)
            self.assertEqual(authorization['request'], 'pr 387 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.95"' in current:
            for tag, version in [('Version', '3.2.95'),
                                 ('AssemblyVersion', '3.2.95.0'),
                                 ('FileVersion', '3.2.95.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3295-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.95_Windows_Lite.zip.sha256',
                          'gh release create V3.2.95',
                          'gh release edit V3.2.95 --draft=false',
                          'actual medicine first card center or unchanged crafting coordinate regression missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.95_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 389)
            self.assertEqual(authorization['request'], '진행해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.96"' in current:
            # Next authorized version must satisfy the same immutable
            # main-SHA CI release contract, not masquerade as V3.2.79.
            for tag, version in [('Version', '3.2.96'),
                                 ('AssemblyVersion', '3.2.96.0'),
                                 ('FileVersion', '3.2.96.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3296-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.96_Windows_Lite.zip.sha256',
                          'gh release create V3.2.96',
                          'gh release edit V3.2.96 --draft=false',
                          'actual medicine first card center or unchanged crafting coordinate regression missing'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.96_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 392)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.96"' in current:
            # V3.2.75 is historical; V3.2.96 has its own exact-SHA,
            # one-shot release gate and must not be mistaken for V3.2.79.
            for tag, version in [('Version', '3.2.96'),
                                 ('AssemblyVersion', '3.2.96.0'),
                                 ('FileVersion', '3.2.96.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            release = ROOT / '.github/workflows/release-v3296-auto-update.yml'
            self.assertTrue(release.exists())
            workflow = release.read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.96_Windows_Lite.zip.sha256',
                          'gh release create V3.2.96',
                          'gh release edit V3.2.96 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.96_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 392)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.97"' in current:
            for tag, version in [('Version', '3.2.97'),
                                 ('AssemblyVersion', '3.2.97.0'),
                                 ('FileVersion', '3.2.97.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3297-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.97_Windows_Lite.zip.sha256',
                          'gh release create V3.2.97',
                          'gh release edit V3.2.97 --draft=false',
                          'Require V3.2.97 managed receipt on-site proof'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.97_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 394)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.98"' in current:
            for tag, version in [('Version', '3.2.98'),
                                 ('AssemblyVersion', '3.2.98.0'),
                                 ('FileVersion', '3.2.98.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3298-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.98_Windows_Lite.zip.sha256',
                          'gh release create V3.2.98',
                          'gh release edit V3.2.98 --draft=false',
                          'Require V3.2.98 F07 fresh-pair identity'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.98_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 395)
            self.assertEqual(authorization['request'], '수정하고 배포해')
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.2.99"' in current:
            for tag, version in [('Version', '3.2.99'),
                                 ('AssemblyVersion', '3.2.99.0'),
                                 ('FileVersion', '3.2.99.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3299-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.2.99_Windows_Lite.zip.sha256',
                          'gh release create V3.2.99',
                          'gh release edit V3.2.99 --draft=false',
                          'Require V3.2.99 Enter focus'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.2.99_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 397)
            self.assertIn('확인 했어', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.00"' in current:
            # V3.2.75 remains a historical release contract; V3.3.00 has a
            # distinct numeric Windows version and a guarded one-shot release.
            for tag, version in [('Version', '3.3.0'),
                                 ('AssemblyVersion', '3.3.0.0'),
                                 ('FileVersion', '3.3.0.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3300-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.00_Windows_Lite.zip.sha256',
                          'gh release create V3.3.00',
                          'gh release edit V3.3.00 --draft=false',
                          'Require V3.3.00 medicine F07 selection evidence',
                          'Require V3.3.00 food and item craft-ready'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.00_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 399)
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.01"' in current:
            # V3.2.75 remains a historical release contract; V3.3.01 has a
            # distinct numeric Windows version and a guarded one-shot release.
            for tag, version in [('Version', '3.3.1'),
                                 ('AssemblyVersion', '3.3.1.0'),
                                 ('FileVersion', '3.3.1.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3301-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.01_Windows_Lite.zip.sha256',
                          'gh release create V3.3.01',
                          'gh release edit V3.3.01 --draft=false',
                          'Require V3.3.01 medicine F07 selection evidence',
                          'Require V3.3.01 food and item craft-ready'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.01_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 400)
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.02"' in current:
            for tag, version in [('Version', '3.3.2'),
                                 ('AssemblyVersion', '3.3.2.0'),
                                 ('FileVersion', '3.3.2.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3302-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.02_Windows_Lite.zip.sha256',
                          'gh release create V3.3.02',
                          'gh release edit V3.3.02 --draft=false',
                          'Require V3.3.02 medicine F07 selection evidence',
                          'Require V3.3.02 food and item craft-ready'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.02_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 401)
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.29"' in current:
            # Older release contracts remain immutable; check the exact
            # independently authorized CI-gated V3.3.29 publisher and artifacts.
            for tag, version in [('Version', '3.3.29'),
                                 ('AssemblyVersion', '3.3.29.0'),
                                 ('FileVersion', '3.3.29.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3329-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.29_Windows_Lite.zip.sha256',
                          'gh release create V3.3.29',
                          'gh release edit V3.3.29 --draft=false',
                          'V3.3.29 three-work leather mismatch independent F9 regression',
                          'tests/altering/Regression.csproj'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.29_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'f9_leather_material_mismatch_lane_yield')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.28"' in current:
            # Preserve the historical gates and verify the approved newest
            # release rather than accepting an obsolete fallback version.
            for tag, version in [('Version', '3.3.28'),
                                 ('AssemblyVersion', '3.3.28.0'),
                                 ('FileVersion', '3.3.28.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3328-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.28_Windows_Lite.zip.sha256',
                          'gh release create V3.3.28',
                          'gh release edit V3.3.28 --draft=false',
                          'test_v3328_clear_title_fallback.py',
                          'test_v3327_simple_abyss.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.28_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_clear_title_ocr_fallback')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.27"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.27'),
                                 ('AssemblyVersion', '3.3.27.0'),
                                 ('FileVersion', '3.3.27.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3327-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.27_Windows_Lite.zip.sha256',
                          'gh release create V3.3.27',
                          'gh release edit V3.3.27 --draft=false',
                          'test_v3327_simple_abyss.py',
                          'test_v3327_simple_abyss.py',
                          'test_v3327_simple_abyss.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.27_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_simple_clear_reward_flow')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.26"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.26'),
                                 ('AssemblyVersion', '3.3.26.0'),
                                 ('FileVersion', '3.3.26.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3326-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.26_Windows_Lite.zip.sha256',
                          'gh release create V3.3.26',
                          'gh release edit V3.3.26 --draft=false',
                          'test_v3321_clear_overlay_veto.py',
                          'test_v3322_combat_result_rescue.py',
                          'test_v3325_confirmed_result_visual_retry.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.26_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_post_touch_result_recognition')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.25"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.25'),
                                 ('AssemblyVersion', '3.3.25.0'),
                                 ('FileVersion', '3.3.25.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3325-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.25_Windows_Lite.zip.sha256',
                          'gh release create V3.3.25',
                          'gh release edit V3.3.25 --draft=false',
                          'test_v3321_clear_overlay_veto.py',
                          'test_v3322_combat_result_rescue.py',
                          'test_v3325_confirmed_result_visual_retry.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.25_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_confirmed_result_visual_retry')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.24"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.24'),
                                 ('AssemblyVersion', '3.3.24.0'),
                                 ('FileVersion', '3.3.24.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3324-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.24_Windows_Lite.zip.sha256',
                          'gh release create V3.3.24',
                          'gh release edit V3.3.24 --draft=false',
                          'test_v3321_clear_overlay_veto.py',
                          'test_v3322_combat_result_rescue.py',
                          'test_v3324_shared_clear_evidence.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.24_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_shared_clear_evidence')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.23"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.23'),
                                 ('AssemblyVersion', '3.3.23.0'),
                                 ('FileVersion', '3.3.23.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3323-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.23_Windows_Lite.zip.sha256',
                          'gh release create V3.3.23',
                          'gh release edit V3.3.23 --draft=false',
                          'test_v3321_clear_overlay_veto.py',
                          'test_v3322_combat_result_rescue.py',
                          'test_v3323_result_reward_timeout.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.23_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_0228_completed_reward_result_detection')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.22"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.22'),
                                 ('AssemblyVersion', '3.3.22.0'),
                                 ('FileVersion', '3.3.22.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3322-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.22_Windows_Lite.zip.sha256',
                          'gh release create V3.3.22',
                          'gh release edit V3.3.22 --draft=false',
                          'test_v3321_clear_overlay_veto.py',
                          'test_v3322_combat_result_rescue.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.22_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_combat_false_result_state_recovery')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.21"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.21'),
                                 ('AssemblyVersion', '3.3.21.0'),
                                 ('FileVersion', '3.3.21.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3321-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.21_Windows_Lite.zip.sha256',
                          'gh release create V3.3.21',
                          'gh release edit V3.3.21 --draft=false',
                          'test_v3321_clear_overlay_veto.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.21_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_clear_overlay_result_veto')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.20"' in current:
            # Keep historical release contracts; verify the newly approved
            # finished-result combat safety policy and exact release workflow.
            for tag, version in [('Version', '3.3.20'),
                                 ('AssemblyVersion', '3.3.20.0'),
                                 ('FileVersion', '3.3.20.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3320-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.20_Windows_Lite.zip.sha256',
                          'gh release create V3.3.20',
                          'gh release edit V3.3.20 --draft=false',
                          'test_v3320_combat_result_veto.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.20_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_combat_false_result_ocr_button_proof')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.19"' in current:
            # V3.2.75 historical release artifacts remain unchanged.
            # Validate the newest separately authorized, CI-gated release.
            for tag, version in [('Version', '3.3.19'),
                                 ('AssemblyVersion', '3.3.19.0'),
                                 ('FileVersion', '3.3.19.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3319-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.19_Windows_Lite.zip.sha256',
                          'gh release create V3.3.19',
                          'gh release edit V3.3.19 --draft=false',
                          'test_v3319_clear_touch_priority.py'):
                self.assertIn(token, workflow)
            auth = json.loads((ROOT / 'source/V3.3.19_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(auth['purpose'], 'abyss_clear_touch_precedence_guarded_result_recovery')
            self.assertIn('수정하고 배포해', auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
            self.assertTrue(auth['rollbackProvided'])
        elif 'CurrentVersion = "V3.3.18"' in current:
            for tag, version in [('Version', '3.3.18'),
                                 ('AssemblyVersion', '3.3.18.0'),
                                 ('FileVersion', '3.3.18.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow=(ROOT/'.github/workflows/release-v3318-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.18_Windows_Lite.zip.sha256',
                          'gh release create V3.3.18',
                          'gh release edit V3.3.18 --draft=false'):
                self.assertIn(token,workflow)
            auth=json.loads((ROOT/'source/V3.3.18_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해',auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
        elif 'CurrentVersion = "V3.3.17"' in current:
            for tag, version in [('Version', '3.3.17'),
                                 ('AssemblyVersion', '3.3.17.0'),
                                 ('FileVersion', '3.3.17.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow=(ROOT/'.github/workflows/release-v3317-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.17_Windows_Lite.zip.sha256',
                          'gh release create V3.3.17',
                          'gh release edit V3.3.17 --draft=false'):
                self.assertIn(token,workflow)
            auth=json.loads((ROOT/'source/V3.3.17_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해',auth['request'])
            self.assertIs(auth['realGameTested'],False)
            self.assertIs(auth['mainCiRequired'],True)
        elif 'CurrentVersion = "V3.3.16"' in current:
            for tag, version in [('Version', '3.3.16'),
                                 ('AssemblyVersion', '3.3.16.0'),
                                 ('FileVersion', '3.3.16.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow=(ROOT/'.github/workflows/release-v3316-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.16_Windows_Lite.zip.sha256',
                          'gh release create V3.3.16',
                          'gh release edit V3.3.16 --draft=false'):
                self.assertIn(token,workflow)
            auth=json.loads((ROOT/'source/V3.3.16_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해',auth['request'])
            self.assertIs(auth['realGameTested'],False)
            self.assertIs(auth['mainCiRequired'],True)
        elif 'CurrentVersion = "V3.3.15"' in current:
            for tag, version in [('Version', '3.3.15'),
                                 ('AssemblyVersion', '3.3.15.0'),
                                 ('FileVersion', '3.3.15.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow=(ROOT/'.github/workflows/release-v3315-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.15_Windows_Lite.zip.sha256',
                          'gh release create V3.3.15',
                          'gh release edit V3.3.15 --draft=false'):
                self.assertIn(token,workflow)
            auth=json.loads((ROOT/'source/V3.3.15_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해',auth['request'])
            self.assertFalse(auth['realGameTested'])
            self.assertTrue(auth['mainCiRequired'])
        elif 'CurrentVersion = "V3.3.14"' in current:
            for tag, version in [('Version', '3.3.14'),
                                 ('AssemblyVersion', '3.3.14.0'),
                                 ('FileVersion', '3.3.14.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3314-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.14_Windows_Lite.zip.sha256',
                          'gh release create V3.3.14',
                          'gh release edit V3.3.14 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.14_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('마우스 클릭을 스페이스로 바꿔', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.13"' in current:
            for tag, version in [('Version', '3.3.13'),
                                 ('AssemblyVersion', '3.3.13.0'),
                                 ('FileVersion', '3.3.13.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3313-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.13_Windows_Lite.zip.sha256',
                          'gh release create V3.3.13',
                          'gh release edit V3.3.13 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.13_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.12"' in current:
            for tag, version in [('Version', '3.3.12'),
                                 ('AssemblyVersion', '3.3.12.0'),
                                 ('FileVersion', '3.3.12.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3312-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.12_Windows_Lite.zip.sha256',
                          'gh release create V3.3.12',
                          'gh release edit V3.3.12 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.12_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.11"' in current:
            for tag, version in [('Version', '3.3.11'),
                                 ('AssemblyVersion', '3.3.11.0'),
                                 ('FileVersion', '3.3.11.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3311-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.11_Windows_Lite.zip.sha256',
                          'gh release create V3.3.11',
                          'gh release edit V3.3.11 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.11_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.10"' in current:
            for tag, version in [('Version', '3.3.10'),
                                 ('AssemblyVersion', '3.3.10.0'),
                                 ('FileVersion', '3.3.10.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3310-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.10_Windows_Lite.zip.sha256',
                          'gh release create V3.3.10',
                          'gh release edit V3.3.10 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.10_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.09"' in current:
            for tag, version in [('Version', '3.3.9'),
                                 ('AssemblyVersion', '3.3.9.0'),
                                 ('FileVersion', '3.3.9.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3309-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.09_Windows_Lite.zip.sha256',
                          'gh release create V3.3.09',
                          'gh release edit V3.3.09 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.09_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.08"' in current:
            for tag, version in [('Version', '3.3.8'),
                                 ('AssemblyVersion', '3.3.8.0'),
                                 ('FileVersion', '3.3.8.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3308-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.08_Windows_Lite.zip.sha256',
                          'gh release create V3.3.08',
                          'gh release edit V3.3.08 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.08_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.07"' in current:
            for tag, version in [('Version', '3.3.7'),
                                 ('AssemblyVersion', '3.3.7.0'),
                                 ('FileVersion', '3.3.7.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3307-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.07_Windows_Lite.zip.sha256',
                          'gh release create V3.3.07',
                          'gh release edit V3.3.07 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.07_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.06"' in current:
            for tag, version in [('Version', '3.3.6'),
                                 ('AssemblyVersion', '3.3.6.0'),
                                 ('FileVersion', '3.3.6.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3306-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.06_Windows_Lite.zip.sha256',
                          'gh release create V3.3.06',
                          'gh release edit V3.3.06 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.06_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertIn('수정하고 배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.05"' in current:
            for tag, version in [('Version', '3.3.5'),
                                 ('AssemblyVersion', '3.3.5.0'),
                                 ('FileVersion', '3.3.5.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3305-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.05_Windows_Lite.zip.sha256',
                          'gh release create V3.3.05',
                          'gh release edit V3.3.05 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.05_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 406)
            self.assertIn('진행해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.04"' in current:
            for tag, version in [('Version', '3.3.4'),
                                 ('AssemblyVersion', '3.3.4.0'),
                                 ('FileVersion', '3.3.4.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3304-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.04_Windows_Lite.zip.sha256',
                          'gh release create V3.3.04',
                          'gh release edit V3.3.04 --draft=false'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.04_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 404)
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        elif 'CurrentVersion = "V3.3.03"' in current:
            for tag, version in [('Version', '3.3.3'),
                                 ('AssemblyVersion', '3.3.3.0'),
                                 ('FileVersion', '3.3.3.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            workflow = (ROOT / '.github/workflows/release-v3303-auto-update.yml').read_text(encoding='utf-8')
            for token in ('No successful production CI for current main SHA',
                          'main changed since CI; abort release',
                          'MabiAuto_V3.3.03_Windows_Lite.zip.sha256',
                          'gh release create V3.3.03',
                          'gh release edit V3.3.03 --draft=false',
                          'Require V3.3.03 medicine F07 selection evidence',
                          'Require V3.3.03 food and item craft-ready'):
                self.assertIn(token, workflow)
            authorization = json.loads(
                (ROOT / 'source/V3.3.03_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertGreater(authorization['sourcePullRequest'], 0)
            self.assertIn('배포해', authorization['request'])
            self.assertIs(authorization['realGameTested'], False)
            self.assertIs(authorization['mainCiRequired'], True)
        else:
            self.assertIn('CurrentVersion = "V3.2.79"', current)
            for tag, version in [('Version', '3.2.79'), ('AssemblyVersion', '3.2.79.0'), ('FileVersion', '3.2.79.0')]:
                self.assertIn(f'<{tag}>{version}</{tag}>', project)
            self.assertTrue((ROOT / '.github/workflows/release-v3279-auto-update.yml').exists())
            authorization = json.loads((ROOT / 'source/V3.2.79_RELEASE_AUTHORIZATION.json').read_text(encoding='utf-8'))
            self.assertEqual(authorization['sourcePullRequest'], 346)
            self.assertEqual(authorization['request'], '계속 진행해')




    def test_no_unverified_shortcuts_and_required_package_guards(self):
        w = WORKFLOW.read_text(encoding="utf-8")
        for marker in (
            "source/V3.2.75_RELEASE_AUTHORIZATION.json",
            "F9 code, resume, safety, latency or historical regression guard missing",
            "tests/altering-screen-integration/Regression.csproj",
            "N02 deterministic batch persistence regressions",
            "Updater rollback regression tests",
            "Smoke test executable",
            "Get-FileHash $zip -Algorithm SHA256",
            "BUILD_COMMIT.txt",
            "ROLLBACK_PREVIOUS.cmd",
            "tools/RollbackPrevious.ps1",
            "MabiAuto_V3.2.75_Windows_Lite.zip.sha256",
            "MabiAuto_V3.2.75_Source.zip",
            "gh release create V3.2.75",
            "gh release edit V3.2.75 --draft=false",
            "main changed since CI; abort release",
        ):
            self.assertIn(marker, w)
        self.assertLess(w.index("Smoke test executable"),
                        w.index("Publish public auto-update Release"))
        self.assertIn("V3.2.74", (ROOT / ".github/workflows/release-v3274-auto-update.yml").read_text(encoding="utf-8"))
        c = CI.read_text(encoding="utf-8")
        for marker in ("tests/n02-resume/Regression.csproj",
                       "tests/f05-consumption/Regression.csproj",
                       "tests/altering-screen-integration/Regression.csproj",
                       "Updater.Tests.ps1"):
            self.assertIn(marker, c)

if __name__ == "__main__":
    unittest.main()
