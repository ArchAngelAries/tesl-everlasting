using System;
using System.Collections.Generic;

namespace OfflineEngine
{
    // ENG-143: the F10 menu's deck and discard-pile pickers stepped one entry per click, so the copies of one card (which sit
    // together) showed the same label for several clicks. OfflineCheats.StepPick steps to the next entry of a different card,
    // wrapping both ways, and lands on the first copy of its run; Copies gives the "(x3)" count.
    public static class CheatPickerTests
    {
        public static void Run(Action<string, Action> test)
        {
            test("cheat-picker-all-different", delegate {
                int[] ids = { 5, 6, 7 };
                Steps(ids, 0, 1, new[] { 1, 2, 0 });
                Steps(ids, 0, -1, new[] { 2, 1, 0 });
                for (int i = 0; i < ids.Length; i++) Require(OfflineCheats.Copies(ids, i) == 1 && OfflineCheats.CopiesText(ids, i) == "", "All different: copies at " + i);
            });
            test("cheat-picker-runs-of-two-and-three", delegate {
                int[] ids = { 1, 1, 2, 3, 3, 3, 4 };   // runs start at 0, 2, 3, 6
                Steps(ids, 0, 1, new[] { 2, 3, 6, 0 });
                Steps(ids, 0, -1, new[] { 6, 3, 2, 0 });
                Require(OfflineCheats.StepPick(ids, 4, 1) == 6 && OfflineCheats.StepPick(ids, 5, -1) == 2, "From inside a run of three");
                Require(OfflineCheats.Copies(ids, 0) == 2 && OfflineCheats.Copies(ids, 3) == 3 && OfflineCheats.CopiesText(ids, 3) == "  (x3)"
                    && OfflineCheats.Copies(ids, 2) == 1, "Copies of the runs");
                Require(OfflineCheats.RunStart(ids, 5) == 3 && OfflineCheats.RunStart(ids, 1) == 0, "Run starts");
            });
            test("cheat-picker-one-card-type", delegate {
                int[] ids = { 9, 9, 9, 9 };
                Require(OfflineCheats.StepPick(ids, 0, 1) == 0 && OfflineCheats.StepPick(ids, 0, -1) == 0 && OfflineCheats.StepPick(ids, 2, 1) == 0, "One card type stays put");
                Require(OfflineCheats.Copies(ids, 0) == 4, "One card type: copies");
                Require(OfflineCheats.StepPick(new int[] { 9 }, 0, 1) == 0 && OfflineCheats.StepPick(new int[0], 0, 1) == -1, "One entry / empty");
            });
            test("cheat-picker-wraps-both-ways", delegate {
                int[] ids = { 1, 2, 2, 2 };
                Require(OfflineCheats.StepPick(ids, 1, 1) == 0 && OfflineCheats.StepPick(ids, 0, -1) == 1 && OfflineCheats.StepPick(ids, 3, 1) == 0, "Wrap");
                int[] split = { 4, 4, 5, 4 };   // a discard pile where one card's copies are not all together
                Require(OfflineCheats.StepPick(split, 2, 1) == 3 && OfflineCheats.StepPick(split, 3, 1) == 2 && OfflineCheats.StepPick(split, 0, -1) == 2, "Split runs");
            });
        }

        private static void Steps(int[] ids, int from, int dir, int[] expected)
        {
            int at = from; List<int> got = new List<int>();
            foreach (int e in expected) { at = OfflineCheats.StepPick(ids, at, dir); got.Add(at); }
            string g = string.Join(",", got.ConvertAll(delegate(int x) { return x.ToString(); }).ToArray());
            string w = string.Join(",", Array.ConvertAll(expected, delegate(int x) { return x.ToString(); }));
            Require(g == w, "Steps from " + from + " dir " + dir + ": got " + g + ", expected " + w);
        }

        private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    }
}
