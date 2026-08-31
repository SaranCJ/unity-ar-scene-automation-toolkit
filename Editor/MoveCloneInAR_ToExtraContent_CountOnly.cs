// MoveCloneInAR_ToExtraContent_CountOnly.cs
// Automate_ tool: moves the step content of the selected "AR Components" sequences into the
// matching "Extra content" sequences (matched by Sequence ID on the SequenceProperty script).
//
// Same as MoveCloneInAR_ToExtraContent, except step matching only compares STEP COUNTS -
// step names are not checked at all, steps are paired purely by position.
//
// Select the sequence GameObjects under "AR Components" and run
// Automate_/MoveCloneInAR_ToExtraContent (Count Only).
// For every selected sequence the tool:
//   1. Finds the Extra content sequence that has the same Sequence ID.
//   2. Verifies both sides share the same Remove/Install step COUNT (names are ignored and
//      steps are paired by position). A count mismatch stops the whole sequence: nothing is
//      unpacked, copied or moved.
//      Anything that does not line up is reported in a popup window and left untouched.
//   3. Unpacks the prefab of the sequence (outermost root only - NOT "unpack completely")
//      so its children are allowed to be re-parented.
//   4. Moves every step child into the same step under Extra content, except:
//        - everything inside a "Lock" step
//        - objects named like Tag / Tags / Flag / Animation / Animations / Animate / Arrow
//          (prefix or suffix allowed, e.g. "CableTag_M", "ScrewFlag_S", "Arrow_01")
//        - objects carrying an Animator on themselves or anywhere below them - the whole branch
//          stays in AR (e.g. "Test_" stays because its child "Animate" has an Animator)
//   5. Before moving, every renderer inside the objects that are about to leave is checked for a
//      material coming from Assets/Material (Yellow, Green, Dell_blue, REF/..., etc.). Each hit is
//      duplicated, the copy is parked directly under the AR step and switched on, and the original
//      is switched off and travels to Extra content with the rest.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AutomateTools
{
    public static class MoveCloneInAR_ToExtraContent_CountOnly
    {
        const string MenuPath = "Automate_/MoveCloneInAR_ToExtraContent (Count Only)";

        internal const string WindowTitle = "Move Clone To Extra Content (Count Only)";

        // Step containers compared and processed, in this order.
        static readonly string[] ContainerNames = { "Remove", "Install" };

        // Objects whose name contains one of these words are left behind in the source step.
        // Matching is done on name "words", so "CableTag_M", "ScrewTag_M (3)", "ScrewFlag_S",
        // "Animation", "Arrow_01" and "TagHolder" all match, while "Vantage" does not.
        static readonly HashSet<string> SkipWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tag", "tags",
            "flag", "flags",
            "animation", "animations", "animate", "animates", "animated",
            "arrow", "arrows"
        };

        // Steps named like "01 Lock" are never moved.
        static readonly HashSet<string> LockWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "lock", "locks"
        };

        // "Extra content" / "Extra Content" / "ExtraContent" all reduce to this key.
        const string ExtraContentKey = "extracontent";

        // Renderers using a material from this folder (subfolders like REF included) get a copy
        // left behind in the AR step. Lower case, forward slashes, trailing slash - see IsFolderMaterial.
        const string MaterialFolder = "assets/material/";

        [MenuItem(MenuPath, false, 56)]
        static void Run()
        {
            Execute();
        }

        [MenuItem(MenuPath, true)]
        static bool ValidateRun()
        {
            return Selection.gameObjects != null && Selection.gameObjects.Length > 0;
        }

        static void Execute()
        {
            var selected = new List<GameObject>();
            var withoutSequenceProperty = 0;

            var selection = Selection.gameObjects;
            if (selection != null)
            {
                foreach (var go in selection)
                {
                    if (go == null) continue;
                    if (go.GetComponent<SequenceProperty>() != null) selected.Add(go);
                    else withoutSequenceProperty++;
                }
            }

            if (selected.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    WindowTitle,
                    "Nothing to process.\n\nSelect the sequence GameObjects under 'AR Components' " +
                    "(the ones carrying the Sequence Property script) and run the menu again.",
                    "OK");
                return;
            }

            Transform extraRoot = FindExtraContentRoot(selected[0].transform);
            if (extraRoot == null)
            {
                EditorUtility.DisplayDialog(
                    WindowTitle,
                    "Could not find an 'Extra content' GameObject in the scene.\n\n" +
                    "Expected a GameObject named 'Extra content' (or 'Extra Content' / 'ExtraContent') " +
                    "next to 'AR Components'.",
                    "OK");
                return;
            }

            var targetsById = BuildTargetLookup(extraRoot);

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(WindowTitle);

            var results = new List<MoveCloneResultCountOnly>(selected.Count);
            foreach (var go in selected)
                results.Add(Process(go, extraRoot, targetsById));

            Undo.CollapseUndoOperations(undoGroup);

            bool anyChange = false;
            foreach (var r in results)
            {
                if (r.movedObjects > 0 || r.unpackedPrefabs > 0 || r.copiedMaterialObjects > 0) { anyChange = true; break; }
            }
            if (anyChange)
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            MoveCloneReportWindowCountOnly.Open(results, withoutSequenceProperty, extraRoot);
        }

        internal static MoveCloneResultCountOnly Process(GameObject sourceGO, Transform extraRoot,
            Dictionary<int, List<Transform>> targetsById)
        {
            var result = new MoveCloneResultCountOnly { source = sourceGO };

            var sequenceProperty = sourceGO.GetComponent<SequenceProperty>();
            result.sequenceID = sequenceProperty != null ? sequenceProperty.sequenceID : int.MinValue;

            if (IsSelfOrDescendantOf(sourceGO.transform, extraRoot))
            {
                result.errors.Add("This object is already inside '" + extraRoot.name +
                                  "'. Select the matching sequence under 'AR Components' instead.");
                return result;
            }

            List<Transform> matches;
            if (!targetsById.TryGetValue(result.sequenceID, out matches) || matches.Count == 0)
            {
                result.errors.Add("No sequence with Sequence ID " + result.sequenceID +
                                  " exists under '" + extraRoot.name + "'.");
                return result;
            }

            if (matches.Count > 1)
            {
                var names = new List<string>(matches.Count);
                foreach (var m in matches) names.Add("'" + m.name + "'");
                result.errors.Add(matches.Count + " sequences under '" + extraRoot.name +
                                  "' share Sequence ID " + result.sequenceID + " (" + string.Join(", ", names) +
                                  "). Fix the duplicate IDs first.");
                return result;
            }

            Transform target = matches[0];
            result.target = target.gameObject;

            // Check first - nothing is unpacked or moved unless the whole structure lines up.
            var pairs = BuildStepPairs(sourceGO.transform, target, result);

            if (result.errors.Count > 0) return result;

            if (pairs.Count == 0)
            {
                result.errors.Add("No 'Remove' or 'Install' steps found under '" + sourceGO.name + "'.");
                return result;
            }

            // Work out what would move before touching anything.
            foreach (var pair in pairs)
                PlanStep(pair, result);

            // Unity refuses to re-parent a GameObject that belongs to a prefab asset
            // ("Setting the parent of a transform which resides in a Prefab instance is not possible").
            // Only unpack when at least one object to move is actually blocked by that rule.
            int blocked = 0;
            foreach (var pair in pairs)
            {
                foreach (var child in pair.toMove)
                {
                    if (child != null && !CanReparent(child.gameObject)) blocked++;
                }
            }

            if (blocked > 0)
            {
                result.notes.Add(blocked + " object(s) belong to the prefab itself and cannot be re-parented as-is.");
                UnpackForRestructure(sourceGO, result);
            }
            else
            {
                result.notes.Add("No prefab unpacking was needed.");
            }

            foreach (var pair in pairs)
                ExecuteStep(pair, result);

            result.processed = true;
            return result;
        }

        // ---------------------------------------------------------------- structure comparison

        static List<MoveCloneStepPairCountOnly> BuildStepPairs(Transform source, Transform target, MoveCloneResultCountOnly result)
        {
            var pairs = new List<MoveCloneStepPairCountOnly>();

            foreach (var containerName in ContainerNames)
            {
                Transform sourceContainer = FindDirectChild(source, containerName);
                Transform targetContainer = FindDirectChild(target, containerName);

                if (sourceContainer == null && targetContainer == null) continue;

                if (sourceContainer == null)
                {
                    result.warnings.Add("'" + containerName + "' exists under Extra content '" + target.name +
                                        "' but not under '" + source.name + "' - nothing to move for it.");
                    continue;
                }

                if (targetContainer == null)
                {
                    result.errors.Add("'" + containerName + "' is missing under Extra content '" + target.name + "'.");
                    continue;
                }

                var sourceSteps = DirectChildren(sourceContainer);
                var targetSteps = DirectChildren(targetContainer);

                if (sourceSteps.Count != targetSteps.Count)
                {
                    result.errors.Add("'" + containerName + "' step count does not match - AR Components: " +
                                      sourceSteps.Count + " step(s), Extra content: " + targetSteps.Count + " step(s).");
                    continue;
                }

                // Step names are NOT compared here - steps are paired purely by position, as long
                // as both sides have the same step count under this container.
                for (int i = 0; i < sourceSteps.Count; i++)
                {
                    pairs.Add(new MoveCloneStepPairCountOnly
                    {
                        container = containerName,
                        source = sourceSteps[i],
                        target = targetSteps[i]
                    });
                }
            }

            return pairs;
        }

        // ---------------------------------------------------------------- moving

        /// <summary>Collects what this step would move, without changing anything.</summary>
        static void PlanStep(MoveCloneStepPairCountOnly pair, MoveCloneResultCountOnly result)
        {
            if (IsLockStep(pair.source.name) || IsLockStep(pair.target.name))
            {
                pair.isLockStep = true;
                result.skippedLockSteps++;
                return;
            }

            result.stepsProcessed++;

            var children = DirectChildren(pair.source);
            foreach (var child in children)
            {
                if (child == null) continue;

                if (ShouldSkipByName(child.name))
                {
                    result.skippedByName++;
                    continue;
                }

                // An Animator anywhere inside means the branch is animated in AR - it has to stay put,
                // even when the animated object is buried under a plain parent like "Test_".
                var animator = child.GetComponentInChildren<Animator>(true);
                if (animator != null)
                {
                    result.skippedByAnimator++;
                    result.notes.Add("'" + child.name + "' stays in AR - '" + animator.gameObject.name +
                                     "' has an Animator.");
                    continue;
                }

                pair.toMove.Add(child);
            }

            // Everything that is about to leave is scanned for Assets/Material materials.
            var seen = new HashSet<Transform>();
            foreach (var child in pair.toMove)
                CollectFolderMaterialObjects(child, pair.toDuplicate, seen);
        }

        static void ExecuteStep(MoveCloneStepPairCountOnly pair, MoveCloneResultCountOnly result)
        {
            if (pair.isLockStep) return;

            // Done first: the copies have to be made while the originals still sit in the AR step.
            foreach (var highlight in pair.toDuplicate)
                DuplicateIntoStep(highlight, pair, result);

            foreach (var child in pair.toMove)
            {
                if (child == null) continue;

                if (FindDirectChild(pair.target, child.name) != null)
                {
                    result.warnings.Add("'" + pair.container + " / " + pair.target.name +
                                        "' already contains an object named '" + child.name + "' - moved anyway.");
                }

                EnsureMovable(child.gameObject, result);
                Undo.SetTransformParent(child, pair.target, "Move Clone To Extra Content");

                // Unity only logs when it refuses a prefab restructure, so confirm the move landed.
                if (child.parent != pair.target)
                {
                    result.failures.Add("Unity refused to move '" + child.name + "' out of its prefab instance (" +
                                        pair.container + " / " + pair.source.name + ").");
                    continue;
                }

                result.movedObjects++;
            }
        }

        // ---------------------------------------------------------------- Assets/Material copies

        /// <summary>
        /// Walks <paramref name="root"/> and its children and collects every object that renders a
        /// material stored in Assets/Material. Tag / Flag / Animation / Arrow branches are ignored
        /// here as well - they never leave the AR step, so they need no copy.
        /// </summary>
        static void CollectFolderMaterialObjects(Transform root, List<Transform> into, HashSet<Transform> seen)
        {
            if (root == null) return;
            if (ShouldSkipByName(root.name)) return;

            if (UsesFolderMaterial(root.gameObject) && seen.Add(root))
                into.Add(root);

            for (int i = 0; i < root.childCount; i++)
                CollectFolderMaterialObjects(root.GetChild(i), into, seen);
        }

        static bool UsesFolderMaterial(GameObject go)
        {
            foreach (var renderer in go.GetComponents<Renderer>())
            {
                if (renderer == null) continue;

                var materials = renderer.sharedMaterials;
                if (materials == null) continue;

                foreach (var material in materials)
                {
                    if (IsFolderMaterial(material)) return true;
                }
            }
            return false;
        }

        static bool IsFolderMaterial(Material material)
        {
            if (material == null) return false;

            string path = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(path)) return false;

            path = path.Replace('\\', '/').ToLowerInvariant();
            return path.StartsWith(MaterialFolder, StringComparison.Ordinal);
        }

        /// <summary>
        /// Leaves a copy of <paramref name="original"/> directly under the AR step (world position kept)
        /// and switches the original off, so only the copy stays visible in AR while the original
        /// travels to Extra content with its group.
        /// </summary>
        static void DuplicateIntoStep(Transform original, MoveCloneStepPairCountOnly pair, MoveCloneResultCountOnly result)
        {
            if (original == null) return;

            // A plain copy - an object nested in a prefab instance cannot keep its prefab link here.
            var copy = UnityEngine.Object.Instantiate(original.gameObject, pair.source, true);
            copy.name = original.name;
            Undo.RegisterCreatedObjectUndo(copy, "Copy Material Object");

            if (!copy.activeSelf)
            {
                copy.SetActive(true);
                result.notes.Add("'" + original.name + "' was already switched off - the copy left in '" +
                                 pair.source.name + "' was switched on.");
            }

            Undo.RecordObject(original.gameObject, "Disable Material Object");
            original.gameObject.SetActive(false);

            result.copiedMaterialObjects++;
        }

        /// <summary>
        /// True when Unity allows this GameObject to be re-parented out of where it sits:
        /// a plain scene object, a prefab instance that is not nested inside another instance,
        /// or an object that was added to a prefab instance in the scene (an override).
        /// Anything else belongs to a prefab asset and cannot be moved without unpacking.
        /// </summary>
        static bool CanReparent(GameObject go)
        {
            if (go == null) return false;
            if (!PrefabUtility.IsPartOfPrefabInstance(go)) return true;
            if (PrefabUtility.IsOutermostPrefabInstanceRoot(go)) return true;
            if (PrefabUtility.IsAddedGameObjectOverride(go)) return true;
            return false;
        }

        /// <summary>
        /// Unpacks the prefab instance the sequence lives in, outermost root only
        /// (the regular "Unpack Prefab", not "Unpack Completely"), so its children can be re-parented.
        /// Repeats while the object is still part of an outer prefab instance.
        /// </summary>
        static void UnpackForRestructure(GameObject go, MoveCloneResultCountOnly result)
        {
            int guard = 0;
            while (go != null && PrefabUtility.IsPartOfPrefabInstance(go) && guard++ < 32)
            {
                var outermost = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                if (outermost == null) break;

                PrefabUtility.UnpackPrefabInstance(outermost, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
                result.unpackedPrefabs++;
                result.notes.Add("Unpacked prefab '" + outermost.name + "'.");
            }
        }

        /// <summary>
        /// Last-resort unpack for an object that is still locked inside a nested prefab instance
        /// (for example when a step itself is a nested prefab). Objects that are already movable
        /// are left alone, so prefab instances keep their link.
        /// </summary>
        static void EnsureMovable(GameObject go, MoveCloneResultCountOnly result)
        {
            int guard = 0;
            while (go != null && !CanReparent(go) && guard++ < 32)
            {
                var outermost = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                if (outermost == null) break;

                PrefabUtility.UnpackPrefabInstance(outermost, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
                result.unpackedPrefabs++;
                result.notes.Add("Unpacked prefab '" + outermost.name + "'.");
            }
        }

        // ---------------------------------------------------------------- name matching

        internal static bool ShouldSkipByName(string name)
        {
            foreach (var word in SplitWords(name))
            {
                if (SkipWords.Contains(word)) return true;
            }
            return false;
        }

        internal static bool IsLockStep(string name)
        {
            foreach (var word in SplitWords(name))
            {
                if (LockWords.Contains(word)) return true;
            }
            return false;
        }

        /// <summary>
        /// Splits a GameObject name into words on separators, camel-case boundaries and
        /// letter/digit boundaries: "CableTag_M (3)" -> Cable, Tag, M, 3.
        /// </summary>
        static List<string> SplitWords(string name)
        {
            var words = new List<string>();
            if (string.IsNullOrEmpty(name)) return words;

            var current = new StringBuilder();
            // 0 = none, 1 = upper, 2 = lower, 3 = digit
            int previous = 0;

            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];

                int kind;
                if (char.IsUpper(c)) kind = 1;
                else if (char.IsLower(c)) kind = 2;
                else if (char.IsDigit(c)) kind = 3;
                else kind = 0;

                if (kind == 0)
                {
                    if (current.Length > 0) { words.Add(current.ToString()); current.Length = 0; }
                    previous = 0;
                    continue;
                }

                bool boundary = previous != 0 &&
                                ((kind == 1 && previous != 1) ||          // ...aB
                                 (kind == 3 && previous != 3) ||          // ...a1
                                 (kind != 3 && previous == 3));           // ...1a

                if (boundary && current.Length > 0)
                {
                    words.Add(current.ToString());
                    current.Length = 0;
                }
                else if (kind == 2 && previous == 1 && current.Length > 1)
                {
                    // "ABCTag" -> "ABC" + "Tag": the last upper letter starts a new word.
                    char last = current[current.Length - 1];
                    current.Length = current.Length - 1;
                    words.Add(current.ToString());
                    current.Length = 0;
                    current.Append(last);
                }

                current.Append(c);
                previous = kind;
            }

            if (current.Length > 0) words.Add(current.ToString());
            return words;
        }

        /// <summary>Normalized step name used for the "Extra content" root lookup (case and spacing insensitive).</summary>
        static string NameKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;

            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                if (char.IsWhiteSpace(c) || c == '_' || c == '-') continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- hierarchy helpers

        internal static Dictionary<int, List<Transform>> BuildTargetLookup(Transform extraRoot)
        {
            var lookup = new Dictionary<int, List<Transform>>();

            var properties = extraRoot.GetComponentsInChildren<SequenceProperty>(true);
            foreach (var property in properties)
            {
                if (property == null) continue;

                List<Transform> list;
                if (!lookup.TryGetValue(property.sequenceID, out list))
                {
                    list = new List<Transform>();
                    lookup[property.sequenceID] = list;
                }
                list.Add(property.transform);
            }

            return lookup;
        }

        /// <summary>
        /// Looks for the "Extra content" object closest to the selection: each ancestor's subtree is
        /// searched from the selection upwards, then the whole scene as a fallback.
        /// </summary>
        static Transform FindExtraContentRoot(Transform context)
        {
            for (Transform t = context; t != null; t = t.parent)
            {
                var found = FindDescendantByKey(t, ExtraContentKey);
                if (found != null) return found;
            }

            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                var found = FindDescendantByKey(root.transform, ExtraContentKey);
                if (found != null) return found;
            }

            return null;
        }

        static Transform FindDescendantByKey(Transform root, string key)
        {
            if (root == null) return null;

            var queue = new Queue<Transform>();
            queue.Enqueue(root);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (string.Equals(NameKey(current.name), key, StringComparison.OrdinalIgnoreCase))
                    return current;

                for (int i = 0; i < current.childCount; i++)
                    queue.Enqueue(current.GetChild(i));
            }

            return null;
        }

        static Transform FindDirectChild(Transform parent, string name)
        {
            if (parent == null || string.IsNullOrEmpty(name)) return null;

            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child != null && string.Equals(child.name, name, StringComparison.OrdinalIgnoreCase))
                    return child;
            }
            return null;
        }

        static List<Transform> DirectChildren(Transform parent)
        {
            var children = new List<Transform>();
            if (parent == null) return children;

            for (int i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child != null) children.Add(child);
            }
            return children;
        }

        static bool IsSelfOrDescendantOf(Transform transform, Transform potentialAncestor)
        {
            if (transform == null || potentialAncestor == null) return false;

            for (Transform t = transform; t != null; t = t.parent)
            {
                if (t == potentialAncestor) return true;
            }
            return false;
        }
    }

    internal class MoveCloneStepPairCountOnly
    {
        public string container;
        public Transform source;
        public Transform target;
        public bool isLockStep;
        public readonly List<Transform> toMove = new List<Transform>();

        /// <summary>Objects rendering an Assets/Material material - copied into the AR step before the move.</summary>
        public readonly List<Transform> toDuplicate = new List<Transform>();
    }

    internal class MoveCloneResultCountOnly
    {
        public GameObject source;
        public GameObject target;
        public int sequenceID;

        public readonly List<string> errors = new List<string>();     // sequence was left untouched
        public readonly List<string> failures = new List<string>();   // objects Unity refused to move
        public readonly List<string> warnings = new List<string>();
        public readonly List<string> notes = new List<string>();

        public bool HasProblem { get { return errors.Count > 0 || failures.Count > 0; } }

        public int movedObjects;
        public int copiedMaterialObjects;
        public int skippedByName;
        public int skippedByAnimator;
        public int skippedLockSteps;
        public int stepsProcessed;
        public int unpackedPrefabs;

        public bool processed;
    }

    /// <summary>Popup report shown after every run - lists the sequences that did not match.</summary>
    internal class MoveCloneReportWindowCountOnly : EditorWindow
    {
        List<MoveCloneResultCountOnly> _results;
        int _ignoredSelection;
        Transform _extraRoot;
        string _extraRootName;
        Vector2 _scroll;

        public static void Open(List<MoveCloneResultCountOnly> results, int ignoredSelection, Transform extraRoot)
        {
            var window = GetWindow<MoveCloneReportWindowCountOnly>(true, MoveCloneInAR_ToExtraContent_CountOnly.WindowTitle, true);
            window._results = results ?? new List<MoveCloneResultCountOnly>();
            window._ignoredSelection = ignoredSelection;
            window._extraRoot = extraRoot;
            window._extraRootName = extraRoot != null ? extraRoot.name : "Extra content";
            window.minSize = new Vector2(560, 340);
            window.Repaint();

            LogSummary(window._results);
        }

        static void LogSummary(List<MoveCloneResultCountOnly> results)
        {
            int moved = 0, failed = 0, unpacked = 0, copied = 0;
            foreach (var r in results)
            {
                moved += r.movedObjects;
                unpacked += r.unpackedPrefabs;
                copied += r.copiedMaterialObjects;
                if (r.HasProblem) failed++;
            }

            Debug.Log("[MoveCloneInAR_ToExtraContent_CountOnly] Processed " + results.Count + " sequence(s), " +
                      moved + " object(s) moved, " + copied + " material object(s) copied back into AR, " +
                      unpacked + " prefab(s) unpacked, " + failed + " with problems.");
        }

        void OnGUI()
        {
            if (_results == null) _results = new List<MoveCloneResultCountOnly>();

            int failed = 0, refused = 0, moved = 0, skippedByName = 0, lockSteps = 0, unpacked = 0, copied = 0;
            int skippedByAnimator = 0;
            foreach (var r in _results)
            {
                if (r.errors.Count > 0) failed++;
                refused += r.failures.Count;
                moved += r.movedObjects;
                skippedByName += r.skippedByName;
                skippedByAnimator += r.skippedByAnimator;
                lockSteps += r.skippedLockSteps;
                unpacked += r.unpackedPrefabs;
                copied += r.copiedMaterialObjects;
            }

            string headline;
            MessageType headlineType;

            if (failed > 0)
            {
                headline = failed + " of " + _results.Count + " selected sequence(s) do NOT match the Extra content structure " +
                           "and were left untouched.\nFix the steps listed below and run the tool again.";
                headlineType = MessageType.Error;
            }
            else if (refused > 0)
            {
                headline = moved + " object(s) moved into '" + _extraRootName + "', but Unity refused to move " +
                           refused + " object(s) that still belong to a prefab.\nSee the details below.";
                headlineType = MessageType.Warning;
            }
            else
            {
                headline = "All " + _results.Count + " selected sequence(s) processed.\n" +
                           moved + " object(s) moved into '" + _extraRootName + "'" +
                           (unpacked == 0 ? " - no prefab was unpacked." : ".");
                headlineType = MessageType.Info;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.HelpBox(headline, headlineType);

            EditorGUILayout.LabelField(
                "Moved: " + moved +
                "   |   Material copies kept in AR: " + copied +
                "   |   Skipped (Tag/Flag/Animation/Arrow): " + skippedByName +
                "   |   Kept (Animator): " + skippedByAnimator +
                "   |   Lock steps skipped: " + lockSteps +
                "   |   Prefabs unpacked: " + unpacked,
                EditorStyles.miniLabel);

            if (_ignoredSelection > 0)
            {
                EditorGUILayout.LabelField(
                    _ignoredSelection + " selected object(s) had no Sequence Property script and were ignored.",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(4);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var result in _results)
                DrawResult(result);
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                int problems = 0;
                int retryable = 0;
                foreach (var r in _results)
                {
                    if (r.HasProblem) problems++;
                    if (r.errors.Count > 0 && r.source != null) retryable++;
                }

                using (new EditorGUI.DisabledScope(problems == 0))
                {
                    if (GUILayout.Button("Select Problem Sequences (" + problems + ")", GUILayout.Height(24)))
                        SelectFailed();
                }

                using (new EditorGUI.DisabledScope(retryable == 0 || _extraRoot == null))
                {
                    if (GUILayout.Button("Retry (" + retryable + ")", GUILayout.Height(24), GUILayout.Width(90)))
                        RetryFailed();
                }

                if (GUILayout.Button("Close", GUILayout.Height(24), GUILayout.Width(90)))
                    Close();
            }
        }

        void DrawResult(MoveCloneResultCountOnly result)
        {
            if (result == null) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    string status = result.HasProblem ? "❌" : (result.warnings.Count > 0 ? "⚠" : "✔");
                    string sourceName = result.source != null ? result.source.name : "(missing)";
                    string targetName = result.target != null ? result.target.name : "-";

                    EditorGUILayout.LabelField(
                        status + "  " + sourceName + "   (ID: " + result.sequenceID + ")   ➜   " + targetName,
                        EditorStyles.boldLabel);

                    if (result.source != null && GUILayout.Button("Ping", GUILayout.Width(48)))
                    {
                        Selection.activeGameObject = result.source;
                        EditorGUIUtility.PingObject(result.source);
                    }
                }

                if (result.processed)
                {
                    EditorGUILayout.LabelField(
                        "   Moved " + result.movedObjects + " object(s) from " + result.stepsProcessed +
                        " step(s)  |  material copies kept in AR: " + result.copiedMaterialObjects +
                        "  |  skipped by name: " + result.skippedByName +
                        "  |  kept (Animator): " + result.skippedByAnimator +
                        "  |  Lock steps skipped: " + result.skippedLockSteps,
                        EditorStyles.miniLabel);
                }

                Color previous = GUI.color;

                GUI.color = Color.red;
                foreach (var error in result.errors)
                    EditorGUILayout.LabelField("   • " + error, EditorStyles.wordWrappedLabel);

                foreach (var failure in result.failures)
                    EditorGUILayout.LabelField("   • " + failure, EditorStyles.wordWrappedLabel);

                GUI.color = Color.yellow;
                foreach (var warning in result.warnings)
                    EditorGUILayout.LabelField("   • " + warning, EditorStyles.wordWrappedLabel);

                GUI.color = previous;
                foreach (var note in result.notes)
                    EditorGUILayout.LabelField("   • " + note, EditorStyles.miniLabel);
            }
        }

        void SelectFailed()
        {
            var failed = new List<UnityEngine.Object>();
            foreach (var result in _results)
            {
                if (result.HasProblem && result.source != null)
                    failed.Add(result.source);
            }
            Selection.objects = failed.ToArray();
        }

        /// <summary>
        /// Re-runs only the sequences that were left untouched (structure errors, e.g. mismatched
        /// step counts) after they have been fixed in the hierarchy, without closing the window.
        /// Sequences that already moved something (or produced move failures) are left alone.
        /// </summary>
        void RetryFailed()
        {
            if (_extraRoot == null) return;

            var targetsById = MoveCloneInAR_ToExtraContent_CountOnly.BuildTargetLookup(_extraRoot);

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(MoveCloneInAR_ToExtraContent_CountOnly.WindowTitle);

            bool anyChange = false;

            for (int i = 0; i < _results.Count; i++)
            {
                var previous = _results[i];
                if (previous.errors.Count == 0 || previous.source == null) continue;

                var retried = MoveCloneInAR_ToExtraContent_CountOnly.Process(previous.source, _extraRoot, targetsById);
                _results[i] = retried;

                if (retried.movedObjects > 0 || retried.unpackedPrefabs > 0 || retried.copiedMaterialObjects > 0)
                    anyChange = true;
            }

            Undo.CollapseUndoOperations(undoGroup);

            if (anyChange)
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            LogSummary(_results);
            Repaint();
        }
    }
}
