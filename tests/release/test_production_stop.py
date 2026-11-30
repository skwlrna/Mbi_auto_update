"""Verify the F10 cancellation wiring in the WinForms production entry points."""

from pathlib import Path
import re
import unittest


SOURCE = Path(__file__).resolve().parents[2] / "source" / "FishingAutomation"


def read(file_name):
    return (SOURCE / file_name).read_text(encoding="utf-8-sig")


class ProductionStopTests(unittest.TestCase):
    def test_f10_cancels_stock_lookup_before_production_worker_can_start(self):
        main = read("MainForm.cs")
        stop = main.split("private void StopSelected()", 1)[1].split("private void StopAll()", 1)[0]
        self.assertIn("_productionPreparationCts?.Cancel();", stop)

        for mode in ("Crafting", "Gathering", "Altering"):
            with self.subTest(mode=mode):
                source = read(f"MainForm.{mode}.cs")
                start = source.split(f"private async Task Start{mode}Async(", 1)[1]
                preparation, worker = start.split("_dungeonTask = Task.Run", 1)
                self.assertIn("_productionPreparationCts = preparation;", preparation)
                self.assertNotIn("CancellationToken.None", preparation)
                self.assertRegex(
                    preparation,
                    r"await \w+\.ItemCountAsync\([^\n;]+, prepareToken\);",
                )
                last_lookup = preparation.rindex(".ItemCountAsync(")
                last_cancel_check = preparation.rindex("prepareToken.ThrowIfCancellationRequested();")
                self.assertLess(last_lookup, last_cancel_check)
                self.assertNotIn("await ", preparation[last_cancel_check:])
                self.assertIn("catch (OperationCanceledException) when (prepareToken.IsCancellationRequested)", worker)

    def test_scheduler_stop_blocks_handoff_and_cancels_the_child(self):
        main = read("MainForm.cs")
        stop = main.split("private void StopSelected()", 1)[1].split("private void StopAll()", 1)[0]
        self.assertIn("_schedulerCts.Cancel();", stop)
        scheduler = read("MainForm.SchedulerRunner.cs")
        self.assertIn("await StartCraftingAsync(token, craftingPlans);", scheduler)
        handoff = scheduler.split("await craftingTask;", 1)[1].split("await StartMultiAlteringAsync(", 1)[0]
        self.assertIn("token.ThrowIfCancellationRequested();", handoff)
        self.assertRegex(
            handoff, r"if \(runAltering\)\s*\{\s*token\.ThrowIfCancellationRequested\(\);"
        )
        self.assertIn("parentToken: token", scheduler)
        crafting = read("MainForm.Crafting.cs")
        self.assertIn("_dungeonCts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);", crafting)
        batch = read("MainForm.MultiAltering.cs")
        self.assertIn("if (_multiAlteringRunning || parentToken.IsCancellationRequested)", batch)
        self.assertIn("_multiAlteringCts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);", batch)

    def test_phone_stop_retains_waiting_and_unconfirmed_orders(self):
        source = read("MainForm.PhoneAltering.cs")
        self.assertIn("_phoneAlteringRun?.Cancel();", read("MainForm.cs"))
        self.assertRegex(source, r'if \(command == "가공 정지"\)\s*\{[^}]*StopSelected\(\);')
        self.assertIn("while (!token.IsCancellationRequested)", source)
        self.assertIn("remoteOrder: true, parentToken: token", source)
        self.assertIn('completed || confirmedOrders.Contains(order.Number) ? "완료" : "확인 필요"', source)
        cleanup = source.rsplit("finally", 1)[1]
        self.assertRegex(
            cleanup,
            re.compile(r'SavePhoneAlteringStates\(running\.Values.*?State = "확인 필요"', re.S),
        )
        save = source.split("private void SavePhoneAlteringStates", 1)[1].split(
            "private string HandlePhoneAlteringCommand", 1
        )[0]
        self.assertIn("changed.TryGetValue(order.Number, out var replacement)", save)
        self.assertIn(": order).ToArray()", save)
