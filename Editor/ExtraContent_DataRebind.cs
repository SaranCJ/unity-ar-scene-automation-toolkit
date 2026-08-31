using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ExcelObjectGenerator
{
    // Rebinds already-created Extra Content step GameObjects to existing SequenceDataSource data.
    // Non-destructive alternative to ExtraContent_DataStitch: no Excel parsing, no GameObject creation.
    //
    // Hierarchy this expects:
    //
    //   Source/Extra content/<Sequence>/
    //       Remove/
    //           MT R(02-04) I(04-06)      <- MT holder, NOT a step
    //           MT R(02,04,06) I(04,06)   <- MT holder, NOT a step
    //           01 Lock                   <- remove 1
    //           02 06 Latch               <- remove 2, install 6   (shared)
    //           03 05 Screw               <- remove 3, install 5   (shared)
    //           04 04 Latch               <- remove 4, install 4   (shared)
    //           05 Part                   <- remove 5
    //           06 Part                   <- remove 6
    //       Install/
    //           02 Latch  03 Part  04 Latch  05 Screw  06 Latch
    //
    // ── Step object names ────────────────────────────────────────────────────
    //   <removeSpec> [<installSpec>] <Label>      (children of Remove)
    //   <installSpec> <Label>                     (children of Install)
    //
    //   A second numeric group means the object is SHARED: the Install sequence
    //   binds to this Remove GameObject instead of its own Install child.
    //   "04 04 Latch"      -> remove {4},   install {4}
    //   "02 06 Latch"      -> remove {2},   install {6}
    //   "04,05 04,06 Latch"-> remove {4,5}, install {4,6}
    //   "01 Lock"          -> remove {1}    (remove only)
    //
    // ── MT holder names ──────────────────────────────────────────────────────
    //   MT                              bare name: belongs to EVERY step, both sides
    //   MT R(<spec>) I(<spec>)          either side may be omitted
    //   <spec> = comma separated tokens, each NN or NN-NN (inclusive range)
    //   e.g. R(02-04)  R(02,04,06)  R(02-04,06)  I(02,04-06)
    //
    //   A holder named just "MT" (no R(..)/I(..) group) is attached to every Remove
    //   step and every Install step of its sequence - use it for a part that is on
    //   screen for the whole procedure. "MT 01 Part" still reads as step 01, not a
    //   holder, so numbered names never get swallowed.
    //
    // ── Binding rule ─────────────────────────────────────────────────────────
    // For logical step N of a sequence side, Show Clone Content is rebuilt as:
    //   [0] the step object owning N on that side
    //         Remove side : Remove child whose removeSpec contains N
    //         Install side: Remove child whose installSpec contains N   (shared wins)
    //                       else Install child whose spec contains N
    //   [1..] every MT holder whose matching side lists N (a bare "MT" always
    //         matches), in hierarchy order
    //
    // So remove step 4 gets   [04 04 Latch, MT R(02-04) I(04-06), MT R(02,04,06) I(04,06)]
    // and install step 4 gets [04 04 Latch, MT R(02-04) I(04-06), MT R(02,04,06) I(04,06)]
    //
    // N is a running logical step counter over the SequenceData contentList; a parent
    // with nested children owns no step of its own and its children take one each.
    //
    // Containers whose children carry no numbers at all fall back to plain positional
    // binding, so sequences that never adopted the convention keep working.

    public static class ExtraContent_DataRebind
    {
        private enum RebindMode { All, MtOnly }

        private static RebindMode _mode = RebindMode.All;
        private static List<int> _targetSequenceIds;

        // Name must start with "MT" to be considered a holder at all.
        private static readonly Regex MtPrefixPattern =
            new Regex(@"^\s*MT\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Captures each  R(...)  /  I(...)  group.
        private static readonly Regex MtSidePattern =
            new Regex(@"(?<side>[RI])\s*\(\s*(?<spec>[^)]*)\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Leading numeric groups of a step name: "04,05 04,06 Latch" -> g1="04,05" g2="04,06"
        private static readonly Regex StepNamePattern = new Regex(
            @"^\s*(?<g1>\d+(?:\s*[-,]\s*\d+)*)(?:\s+(?<g2>\d+(?:\s*[-,]\s*\d+)*))?(?=\s|$)",
            RegexOptions.Compiled);

        // A single spec token:  02  or  02-04
        private static readonly Regex SpecTokenPattern =
            new Regex(@"^(?<from>\d+)\s*(?:-\s*(?<to>\d+))?$", RegexOptions.Compiled);

        #region Menu entries

        [MenuItem("Automate_/Extra Content Rebind Data/Stitch All Steps", false, 50)]
        public static void RunAll()
        {
            _mode = RebindMode.All;
            _targetSequenceIds = null;
            RunInternal();
        }

        [MenuItem("Automate_/Extra Content Rebind Data/Stitch MT Steps Only", false, 51)]
        public static void RunMtOnly()
        {
            _mode = RebindMode.MtOnly;
            _targetSequenceIds = null;
            RunInternal();
        }

        [MenuItem("Automate_/Extra Content Rebind Data/Stitch Selected Sequences", false, 52)]
        public static void RunSelectedParams()
        {
            SequenceInputWindow.ShowWindow();
        }

        public static void RunSelected(List<int> ids)
        {
            _mode = RebindMode.All;
            _targetSequenceIds = ids;
            try { RunInternal(); }
            finally { _targetSequenceIds = null; }
        }

        #endregion

        private static void RunInternal()
        {
            try
            {
                var dataSource = UnityEngine.Object.FindObjectOfType<SequenceDataSource>();
                if (dataSource == null)
                {
                    Debug.LogError("[ExtraContent Rebind] SequenceDataSource not found in scene.");
                    return;
                }

                var extraRoot = FindExistingExtraRoot();
                if (extraRoot == null)
                {
                    var scene = SceneManager.GetActiveScene();
                    var rootNames = string.Join(", ", scene.GetRootGameObjects().Select(g => g.name));
                    Debug.LogError("[ExtraContent Rebind] Could not locate 'Source/Extra content' hierarchy (searched flexible variants). Root objects: " + rootNames + ". Rename or create: Source/Extra content (or ExtraContent / Extra Content) and try again.");
                    return;
                }

                Undo.RecordObject(dataSource, "Extra Content MT Rebind");

                int sequencesProcessed = 0;
                int sequencesBound = 0;
                int sequencesSkippedNoMt = 0;
                int totalAssignments = 0;
                int mtAssignments = 0;

                var log = new StringBuilder();

                foreach (Transform seqT in extraRoot.transform)
                {
                    if (seqT == null) continue;
                    sequencesProcessed++;

                    var sp = seqT.GetComponent<SequenceProperty>();
                    if (sp == null)
                    {
                        Debug.LogWarning($"[ExtraContent Rebind] No SequenceProperty on '{seqT.name}'. Skipping.");
                        continue;
                    }

                    int seqId = sp.sequenceID;
                    if (_targetSequenceIds != null && !_targetSequenceIds.Contains(seqId)) continue;

                    var allForId = dataSource.sequenceList != null
                        ? dataSource.sequenceList.Where(s => s != null && s.sequenceID == seqId).ToList()
                        : new List<SequenceData>();
                    if (allForId.Count == 0)
                    {
                        Debug.LogWarning($"[ExtraContent Rebind] No SequenceData entries found for ID {seqId} ('{seqT.name}').");
                        continue;
                    }

                    var removeData = allForId.FirstOrDefault(s => s.sequenceName.ToString().StartsWith("Remove"));
                    var installData = allForId.FirstOrDefault(s => s.sequenceName.ToString().StartsWith("Install"));

                    Transform removeT = seqT.Find("Remove");
                    Transform installT = seqT.Find("Install");

                    // MT holders may sit under either container; a holder's I(..) side drives Install
                    // even when the holder itself lives under Remove (which is the normal layout).
                    var holders = new List<MtHolder>();
                    var removeSteps = ScanContainer(removeT, true, holders);
                    var installSteps = ScanContainer(installT, false, holders);

                    if (_mode == RebindMode.MtOnly && holders.Count == 0 && _targetSequenceIds == null)
                    {
                        sequencesSkippedNoMt++;
                        continue;
                    }

                    var seqLog = new StringBuilder();
                    seqLog.AppendLine($"  SeqID {seqId}  '{seqT.name}'  ({holders.Count} MT holder(s))");

                    int before = totalAssignments;
                    int beforeMt = mtAssignments;

                    if (removeData != null && removeSteps.Count > 0)
                    {
                        seqLog.AppendLine("    [Remove]");
                        totalAssignments += BindContainer(removeData, false, removeSteps, installSteps, holders, seqT.name, seqLog, ref mtAssignments);
                    }

                    if (installData != null && (installSteps.Count > 0 || removeSteps.Any(s => s.InstallNumbers.Count > 0)))
                    {
                        seqLog.AppendLine("    [Install]");
                        totalAssignments += BindContainer(installData, true, removeSteps, installSteps, holders, seqT.name, seqLog, ref mtAssignments);
                    }

                    StripNullShowCloneRefs(removeData);
                    StripNullShowCloneRefs(installData);

                    if (totalAssignments > before)
                    {
                        sequencesBound++;
                        if (mtAssignments > beforeMt) log.Append(seqLog);
                    }
                }

                EditorUtility.SetDirty(dataSource);

                if (log.Length > 0)
                    Debug.Log("[ExtraContent Rebind] MT bindings applied:\n" + log);

                Debug.Log($"[ExtraContent Rebind] Mode={_mode} complete. Sequences scanned: {sequencesProcessed}, bound: {sequencesBound}, skipped (no MT holder): {sequencesSkippedNoMt}, entries bound: {totalAssignments}, MT references added: {mtAssignments}.");
            }
            catch (Exception ex)
            {
                Debug.LogError("[ExtraContent Rebind] Failed: " + ex);
            }
        }

        #region Scene scanning

        private sealed class MtHolder
        {
            public GameObject Go;

            // Set for a holder named plainly "MT": it belongs to every step of the
            // sequence on both sides, so the numbered sets stay empty.
            public bool AllSteps;

            public readonly HashSet<int> RemoveSteps = new HashSet<int>();
            public readonly HashSet<int> InstallSteps = new HashSet<int>();

            public HashSet<int> Side(bool isInstall) => isInstall ? InstallSteps : RemoveSteps;

            public bool Matches(bool isInstall, int number) =>
                AllSteps || Side(isInstall).Contains(number);
        }

        private sealed class StepObject
        {
            public GameObject Go;
            public readonly HashSet<int> RemoveNumbers = new HashSet<int>();
            public readonly HashSet<int> InstallNumbers = new HashSet<int>();

            public bool HasNumbers => RemoveNumbers.Count > 0 || InstallNumbers.Count > 0;
        }

        // Walks one container's direct children, splitting them into MT holders (appended to
        // `holders`) and step objects (returned, in hierarchy order).
        private static List<StepObject> ScanContainer(Transform container, bool isRemoveContainer, List<MtHolder> holders)
        {
            var steps = new List<StepObject>();
            if (container == null) return steps;

            for (int i = 0; i < container.childCount; i++)
            {
                var child = container.GetChild(i);
                var go = child != null ? child.gameObject : null;
                if (go == null) continue;

                if (TryParseMtHolder(go, out var holder))
                {
                    holders.Add(holder);
                    continue;
                }

                steps.Add(ParseStepObject(go, isRemoveContainer));
            }
            return steps;
        }

        private static bool TryParseMtHolder(GameObject go, out MtHolder holder)
        {
            holder = null;
            string name = go != null ? go.name : null;
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (!MtPrefixPattern.IsMatch(name)) return false;

            var sides = MtSidePattern.Matches(name);
            if (sides.Count == 0)
            {
                // A numbered name such as "MT 01 Part" is a step that happens to start
                // with MT - only an unnumbered one is the all-steps holder.
                if (StepNamePattern.IsMatch(StripMtPrefix(name))) return false;

                holder = new MtHolder { Go = go, AllSteps = true };
                return true;
            }

            var parsed = new MtHolder { Go = go };
            foreach (Match side in sides)
            {
                bool isInstall = string.Equals(side.Groups["side"].Value, "I", StringComparison.OrdinalIgnoreCase);
                ParseSpec(side.Groups["spec"].Value, parsed.Side(isInstall), name);
            }

            if (parsed.RemoveSteps.Count == 0 && parsed.InstallSteps.Count == 0)
            {
                Debug.LogWarning($"[ExtraContent Rebind] '{name}' declares R(..)/I(..) but no usable step numbers - falling back to every step on both sides.");
                parsed.AllSteps = true;
            }

            holder = parsed;
            return true;
        }

        // "MT 01 Part" -> "01 Part";  "MT" -> ""
        private static string StripMtPrefix(string name) =>
            MtPrefixPattern.Replace(name ?? string.Empty, string.Empty, 1).TrimStart();

        // "04 04 Latch" under Remove  -> remove {4}, install {4}
        // "05 Part"     under Remove  -> remove {5}
        // "04 Latch"    under Install -> install {4}
        private static StepObject ParseStepObject(GameObject go, bool isRemoveContainer)
        {
            var step = new StepObject { Go = go };
            var m = StepNamePattern.Match(go.name ?? string.Empty);
            if (!m.Success) return step;

            if (isRemoveContainer)
            {
                ParseSpec(m.Groups["g1"].Value, step.RemoveNumbers, go.name);
                if (m.Groups["g2"].Success)
                    ParseSpec(m.Groups["g2"].Value, step.InstallNumbers, go.name);
            }
            else
            {
                // Under Install the leading group is the install number; a second group is ignored.
                ParseSpec(m.Groups["g1"].Value, step.InstallNumbers, go.name);
            }
            return step;
        }

        // "02-04,06" -> { 2, 3, 4, 6 }
        private static void ParseSpec(string spec, HashSet<int> into, string ownerName)
        {
            if (string.IsNullOrWhiteSpace(spec)) return;

            foreach (var raw in spec.Split(','))
            {
                var token = raw.Trim();
                if (token.Length == 0) continue;

                var m = SpecTokenPattern.Match(token);
                if (!m.Success)
                {
                    Debug.LogWarning($"[ExtraContent Rebind] Unreadable step token '{token}' in '{ownerName}'. Expected NN or NN-NN.");
                    continue;
                }

                int from = int.Parse(m.Groups["from"].Value);
                if (!m.Groups["to"].Success)
                {
                    into.Add(from);
                    continue;
                }

                int to = int.Parse(m.Groups["to"].Value);
                if (to < from) { int swap = from; from = to; to = swap; }
                for (int v = from; v <= to; v++) into.Add(v);
            }
        }

        #endregion

        #region Binding

        private static int BindContainer(
            SequenceData data,
            bool isInstall,
            List<StepObject> removeSteps,
            List<StepObject> installSteps,
            List<MtHolder> holders,
            string sequenceName,
            StringBuilder log,
            ref int mtAssignments)
        {
            if (data?.contentList == null) return 0;

            // Number-driven binding needs numbers. A container that never adopted the
            // convention falls back to plain positional binding instead.
            var ownSteps = isInstall ? installSteps : removeSteps;
            bool useNumbers = isInstall
                ? removeSteps.Any(s => s.InstallNumbers.Count > 0) || installSteps.Any(s => s.InstallNumbers.Count > 0)
                : removeSteps.Any(s => s.RemoveNumbers.Count > 0);

            int assigned = 0;
            int number = 0;   // running logical step number
            int cursor = 0;   // positional fallback cursor

            for (int i = 0; i < data.contentList.Count; i++)
            {
                var c = data.contentList[i];
                if (c == null) continue;

                // A parent that has nested children owns no step itself; each nested child takes one.
                if (c.nestedContentList != null && c.nestedContentList.Count > 0)
                {
                    c.ShowCloneContent = new List<GameObject>();
                    for (int d = 0; d < c.nestedContentList.Count; d++)
                    {
                        var nc = c.nestedContentList[d];
                        number++;
                        var nestedGo = ResolveOwner(number, isInstall, useNumbers, removeSteps, installSteps, ownSteps, ref cursor, nc, sequenceName);
                        if (nc != null) assigned += Bind(nc, nestedGo, number, holders, isInstall, log, ref mtAssignments);
                    }
                    continue;
                }

                number++;
                var stepGo = ResolveOwner(number, isInstall, useNumbers, removeSteps, installSteps, ownSteps, ref cursor, c, sequenceName);
                assigned += Bind(c, stepGo, number, holders, isInstall, log, ref mtAssignments);
            }

            return assigned;
        }

        // Finds the GameObject that owns logical step `number` on the requested side.
        private static GameObject ResolveOwner(
            int number,
            bool isInstall,
            bool useNumbers,
            List<StepObject> removeSteps,
            List<StepObject> installSteps,
            List<StepObject> ownSteps,
            ref int cursor,
            Content entry,
            string sequenceName)
        {
            if (!useNumbers)
            {
                var positional = cursor < ownSteps.Count ? ownSteps[cursor].Go : null;
                cursor++;
                return positional;
            }

            if (!isInstall)
            {
                var owner = removeSteps.FirstOrDefault(s => s.RemoveNumbers.Contains(number));
                if (owner != null) return owner.Go;
            }
            else
            {
                // A Remove object that declares an install number is SHARED and wins over
                // the Install container's own child for that step.
                var shared = removeSteps.FirstOrDefault(s => s.InstallNumbers.Contains(number));
                if (shared != null) return shared.Go;

                var own = installSteps.FirstOrDefault(s => s.InstallNumbers.Contains(number));
                if (own != null) return own.Go;

                // Lock steps exist only under Remove; match them by their remove number.
                if (IsLockEntry(entry))
                {
                    var lockGo = removeSteps.FirstOrDefault(s => s.RemoveNumbers.Contains(number));
                    if (lockGo != null) return lockGo.Go;
                }
            }

            Debug.LogWarning($"[ExtraContent Rebind] '{sequenceName}' {(isInstall ? "Install" : "Remove")} step {number:00} has no step GameObject claiming that number. Leaving its own reference empty.");
            return null;
        }

        // Rebuilds one entry's Show Clone Content: own step first, then every matching MT holder.
        private static int Bind(
            Content entry,
            GameObject stepGo,
            int number,
            List<MtHolder> holders,
            bool isInstall,
            StringBuilder log,
            ref int mtAssignments)
        {
            if (entry == null) return 0;

            var list = new List<GameObject>();
            if (stepGo != null) list.Add(stepGo);

            foreach (var h in holders)
            {
                if (h.Go == null) continue;
                if (!h.Matches(isInstall, number)) continue;
                if (list.Contains(h.Go)) continue;
                list.Add(h.Go);
                mtAssignments++;
            }

            entry.ShowCloneContent = list;

            if (list.Count > 1 && log != null)
                log.AppendLine($"      step {number:00} -> {string.Join("  +  ", list.Select(g => g.name))}");

            return list.Count > 0 ? 1 : 0;
        }

        private static bool IsLockEntry(Content c)
        {
            if (c == null) return false;
            if (c.stepsInfo == SequenceSteps.Lock) return true;
            return !string.IsNullOrEmpty(c.stepInfoVal)
                && string.Equals(c.stepInfoVal.Trim(), "Lock", StringComparison.OrdinalIgnoreCase);
        }

        #endregion

        #region Cleanup

        private static void StripNullShowCloneRefs(SequenceData data)
        {
            if (data?.contentList == null) return;
            foreach (var c in data.contentList) StripNullShowCloneRefs(c);
        }

        private static void StripNullShowCloneRefs(Content c)
        {
            if (c == null) return;
            c.ShowCloneContent?.RemoveAll(go => go == null);
            if (c.nestedContentList != null)
                foreach (var n in c.nestedContentList) StripNullShowCloneRefs(n);
            if (c.componetConentList != null)
                foreach (var n in c.componetConentList) StripNullShowCloneRefs(n);
        }

        #endregion

        #region Hierarchy discovery

        private static GameObject FindExistingExtraRoot()
        {
            // Accept variants: "Extra content", "Extra Content", "ExtraContent", "extra content", "Extra_contents" etc.
            string[] acceptableNames = { "Extra content", "Extra Content", "ExtraContent", "extra content", "extracontent" };
            var scene = SceneManager.GetActiveScene();

            GameObject sourceRoot = null;
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go == null) continue;
                if (string.Equals(go.name, "Source", StringComparison.OrdinalIgnoreCase))
                {
                    sourceRoot = go;
                    break;
                }
            }

            if (sourceRoot != null)
            {
                foreach (Transform child in sourceRoot.transform)
                {
                    if (child == null) continue;
                    string norm = child.name.Replace(" ", string.Empty).Replace("_", string.Empty);
                    foreach (var acc in acceptableNames)
                    {
                        var normAcc = acc.Replace(" ", string.Empty).Replace("_", string.Empty);
                        if (string.Equals(norm, normAcc, StringComparison.OrdinalIgnoreCase))
                            return child.gameObject;
                    }
                }
            }

            // Heuristic fallback: any transform whose name loosely matches.
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go == null) continue;
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    string condensed = t.name.Replace(" ", string.Empty).Replace("_", string.Empty);
                    if (acceptableNames.Any(acc => string.Equals(condensed, acc.Replace(" ", string.Empty).Replace("_", string.Empty), StringComparison.OrdinalIgnoreCase)))
                        return t.gameObject;
                }
            }

            // Deep heuristic: an object under Source whose children each have a Remove or Install child.
            if (sourceRoot != null)
            {
                foreach (Transform child in sourceRoot.transform)
                {
                    if (child == null) continue;
                    foreach (Transform maybeSeq in child)
                    {
                        if (maybeSeq == null) continue;
                        if (maybeSeq.Find("Remove") != null || maybeSeq.Find("Install") != null)
                            return child.gameObject;
                    }
                }
            }

            return null;
        }

        #endregion
    }

    public class SequenceInputWindow : EditorWindow
    {
        private string _input = "";

        public static void ShowWindow()
        {
            var win = GetWindow<SequenceInputWindow>("Stitch Selected");
            win.minSize = new Vector2(300, 150);
            win.Show();
        }

        private void OnGUI()
        {
            GUILayout.Space(10);
            GUILayout.Label("Enter Sequence IDs (comma separated):", EditorStyles.boldLabel);
            GUILayout.Space(5);

            _input = EditorGUILayout.TextArea(_input, GUILayout.Height(60));
            GUILayout.Space(10);

            if (GUILayout.Button("Stitch Selected Sequences", GUILayout.Height(30)))
            {
                var ids = ParseIds(_input);
                if (ids.Count > 0)
                {
                    ExtraContent_DataRebind.RunSelected(ids);
                    Close();
                }
                else
                {
                    EditorUtility.DisplayDialog("Invalid Input", "Please enter valid numeric Sequence IDs.\nExample: 15, 32, 21", "OK");
                }
            }
        }

        private List<int> ParseIds(string text)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(text)) return list;

            var parts = text.Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts)
            {
                var match = Regex.Match(part.Trim(), @"-?\d+");
                if (match.Success && int.TryParse(match.Value, out int id))
                {
                    if (!list.Contains(id)) list.Add(id);
                }
            }
            return list;
        }
    }
}
