using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ExcelObjectGenerator
{
    // Creates GameObjects from Excel and binds Show Clone Content on SequenceDataSource
    // Mapping matches Merge Data behavior (nested parents don't consume a step; nested items get subsequent steps).
    public static class ExtraContent_DataStitch
    {
        private const string TARGET_SHEET_NAME = "01_English_Sequences";

        [MenuItem("Automate_/Extra Content Data Stitch", false, 49)]
        public static void Run()
        {
            string filePath = EditorUtility.OpenFilePanel("Select Excel File", "", "xlsx");
            if (string.IsNullOrEmpty(filePath)) return;

            try
            {
                IWorkbook workbook;
                using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    workbook = new XSSFWorkbook(stream);
                }

                ISheet sheet = workbook.GetSheet(TARGET_SHEET_NAME);
                if (sheet == null)
                {
                    Debug.LogError($"[Excel Create+Bind] Sheet '{TARGET_SHEET_NAME}' not found.");
                    return;
                }

                var sequences = ParseSheet(sheet);
                if (sequences.Count == 0)
                {
                    Debug.LogWarning("[Excel Create+Bind] No sequences found in Excel.")
;                    return;
                }

                // Create or reuse: Source / Extra content
                var sourceRoot = FindOrCreateSceneRoot("Source");
                var extraRoot = FindOrCreateChild(sourceRoot.transform, "Extra content");

                foreach (var seq in sequences)
                {
                    var sequenceContainer = new GameObject(seq.SequenceName);
                    sequenceContainer.transform.SetParent(extraRoot.transform);
                    Undo.RegisterCreatedObjectUndo(sequenceContainer, "Create Sequence Container");

                    var sequenceProperty = sequenceContainer.AddComponent<SequenceProperty>();
                    TrySetSequenceId(sequenceProperty, seq.SequenceID, seq.SequenceName);

                    // Remove container
                    Transform removeT = null;
                    if (seq.RemoveStepsList.Count > 0)
                    {
                        var removeGo = new GameObject("Remove");
                        removeGo.transform.SetParent(sequenceContainer.transform);
                        Undo.RegisterCreatedObjectUndo(removeGo, "Create Remove Container");
                        removeT = removeGo.transform;

                        for (int i = 0; i < seq.RemoveStepsList.Count; i++)
                        {
                            var step = seq.RemoveStepsList[i];
                            string stepName = $"{(i + 1):D2} {step.StepType}";
                            var stepGo = new GameObject(stepName);
                            stepGo.transform.SetParent(removeGo.transform);
                            stepGo.SetActive(false);
                            Undo.RegisterCreatedObjectUndo(stepGo, "Create Remove Step");
                            CleanStepContents(stepGo);
                        }
                    }

                    // Install container
                    Transform installT = null;
                    if (seq.InstallStepsList.Count > 0)
                    {
                        var installGo = new GameObject("Install");
                        installGo.transform.SetParent(sequenceContainer.transform);
                        Undo.RegisterCreatedObjectUndo(installGo, "Create Install Container");
                        installT = installGo.transform;

                        for (int i = 0; i < seq.InstallStepsList.Count; i++)
                        {
                            var step = seq.InstallStepsList[i];
                            if (step.StepType.ToLower().Contains("lock"))
                            {
                                Debug.Log($"[Excel Create+Bind] Skipping Install Lock step: {(i + 1):D2} {step.StepType}");
                                continue;
                            }
                            string stepName = $"{(i + 1):D2} {step.StepType}";
                            var stepGo = new GameObject(stepName);
                            stepGo.transform.SetParent(installGo.transform);
                            stepGo.SetActive(false);
                            Undo.RegisterCreatedObjectUndo(stepGo, "Create Install Step");
                            CleanStepContents(stepGo);
                        }
                    }

                    // Bind Show Clone Content
                    BindShowCloneContentForSequence(seq, sequenceContainer.transform, removeT, installT);
                }

                Selection.activeGameObject = extraRoot;
                Debug.Log($"[Excel Create+Bind] Completed. Sequences created: {sequences.Count} and Show Clone Content bound where possible.");
            }
            catch (Exception ex)
            {
                Debug.LogError("[Excel Create+Bind] Failed: " + ex);
            }
        }

        private static List<ExcelSequenceData> ParseSheet(ISheet sheet)
        {
            var sequences = new List<ExcelSequenceData>();
            ExcelSequenceData current = null;
            bool inRemove = false, inInstall = false;

            for (int rowIndex = 0; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow row = sheet.GetRow(rowIndex);
                if (row == null) continue;

                string A = GetCellValueAsString(row.GetCell(0));
                string B = GetCellValueAsString(row.GetCell(1));
                string C = GetCellValueAsString(row.GetCell(2));
                string D = GetCellValueAsString(row.GetCell(3));
                string G = GetCellValueAsString(row.GetCell(6));

                if (A == "SequenceName" && !string.IsNullOrEmpty(B))
                {
                    current = new ExcelSequenceData
                    {
                        SequenceName = B,
                        SequenceID = C,
                        RemoveStepsList = new List<ExcelStepData>(),
                        InstallStepsList = new List<ExcelStepData>()
                    };
                    sequences.Add(current);
                    inRemove = inInstall = false;
                    continue;
                }
                if (current == null) continue;

                if (A == "RemoveStepsCount")
                {
                    if (int.TryParse(B, out int rc)) current.RemoveStepsCount = rc;
                    inRemove = true; inInstall = false; continue;
                }
                if (A == "InstallStepCount")
                {
                    if (int.TryParse(B, out int ic)) current.InstallStepsCount = ic;
                    inRemove = false; inInstall = true; continue;
                }

                if (inRemove || inInstall)
                {
                    if (!string.IsNullOrEmpty(B) && B.StartsWith("Step ") && !string.IsNullOrEmpty(C))
                    {
                        var step = new ExcelStepData
                        {
                            StepName = B,
                            StepType = C,
                            StepAction = D,
                            StepDescription = D,
                            ColumnGText = G
                        };
                        if (inRemove) current.RemoveStepsList.Add(step); else current.InstallStepsList.Add(step);
                    }
                }
            }
            return sequences;
        }

        private static void BindShowCloneContentForSequence(ExcelSequenceData seq, Transform sequenceContainer, Transform removeT, Transform installT)
        {
            var dataSource = GameObject.FindObjectOfType<SequenceDataSource>();
            if (dataSource == null)
            {
                Debug.LogWarning("[Excel Create+Bind] SequenceDataSource not found in scene. Skipping binding.");
                return;
            }

            if (!int.TryParse(seq.SequenceID ?? string.Empty, out int seqId))
            {
                Debug.LogWarning($"[Excel Create+Bind] Invalid SequenceID '{seq.SequenceID}' for '{seq.SequenceName}'. Skipping binding.");
                return;
            }

            var allForId = dataSource.sequenceList != null
                ? dataSource.sequenceList.Where(s => s != null && s.sequenceID == seqId).ToList()
                : new List<SequenceData>();
            if (allForId.Count == 0)
            {
                Debug.LogWarning($"[Excel Create+Bind] No SequenceData found for ID {seqId}. Skipping.");
                return;
            }

            SequenceData removeData = allForId.FirstOrDefault(s => s.sequenceName != null && s.sequenceName.ToString().StartsWith("Remove"));
            SequenceData installData = allForId.FirstOrDefault(s => s.sequenceName != null && s.sequenceName.ToString().StartsWith("Install"));

            // Expand component based steps (create multiple physical step GameObjects for a single logical step
            // when isComponetAvailable == true). This must happen BEFORE we collect the step list for binding.
            if (removeData != null && removeT != null)
            {
                ExpandComponentSteps(removeData, removeT);
            }
            if (installData != null && installT != null)
            {
                ExpandComponentSteps(installData, installT);
            }

            var removeSteps = CollectStepGameObjects(removeT);
            var installSteps = CollectStepGameObjects(installT);

            if (removeData?.contentList != null && removeData.contentList.Count > 0 && removeSteps.Count > 0)
            {
                BindSequenceDataBySequentialStructure(removeData, removeSteps);
            }

            if (installData?.contentList != null && installData.contentList.Count > 0)
            {
                var removeLockSteps = removeSteps.Where(go => go != null && go.name.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                // Allow bind even when installSteps is empty: a single-step Install that is entirely a Lock
                // step has no child GameObjects (lock GOs are filtered out during creation), but the lock
                // content entry still needs Show Clone Content assigned from the Remove lock step.
                bool hasLockOnlyContent = installSteps.Count == 0 &&
                                          installData.contentList.Any(c => c != null && IsLockContentEntry(c)) &&
                                          removeLockSteps.Count > 0;
                if (installSteps.Count > 0 || hasLockOnlyContent)
                {
                    BindSequenceDataBySequentialStructure(installData, installSteps, removeLockSteps);
                }
            }

            // Cleanup: remove any Missing (null) entries from Show Clone Content lists in both remove & install data trees.
            if (removeData != null) CleanupShowCloneContentLists(removeData);
            if (installData != null) CleanupShowCloneContentLists(installData);

            EditorUtility.SetDirty(dataSource);
        }

        private static List<GameObject> CollectStepGameObjects(Transform container)
        {
            var list = new List<GameObject>();
            if (container == null) return list;
            for (int i = 0; i < container.childCount; i++)
            {
                var ch = container.GetChild(i);
                if (ch != null) list.Add(ch.gameObject);
            }
            return list;
        }

        private static void TryAssignShowCloneContent(object contentElement, GameObject stepGo)
        {
            if (contentElement == null || stepGo == null) return;
            string[] fieldCandidates = new[]
            {
                "Show Clone Content", "ShowCloneContent", "showCloneContent",
                "Show Clone Content Obj", "ShowCloneContentObj", "showCloneContentObj",
                "Clone Content", "CloneContent", "cloneContent"
            };

            if (!AssignFieldByCandidates(contentElement, stepGo, stepGo.name, fieldCandidates))
            {
                var t = contentElement.GetType();
                foreach (var name in fieldCandidates)
                {
                    var pi = t.GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (pi == null || !pi.CanWrite) continue;
                    try
                    {
                        if (pi.PropertyType == typeof(GameObject))
                        {
                            pi.SetValue(contentElement, stepGo);
                            return;
                        }
                        if (typeof(IList<GameObject>).IsAssignableFrom(pi.PropertyType))
                        {
                            var val = pi.GetValue(contentElement) as IList<GameObject>;
                            if (val == null)
                            {
                                try
                                {
                                    val = Activator.CreateInstance(pi.PropertyType) as IList<GameObject>;
                                    if (val != null) pi.SetValue(contentElement, val);
                                }
                                catch { }
                            }
                            val?.Add(stepGo);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Excel Create+Bind] Failed to set property '{name}': {ex.Message}");
                    }
                }
                Debug.LogWarning($"[Excel Create+Bind] Could not find 'Show Clone Content' field/property on {contentElement.GetType().Name}.");
            }
        }

        private static bool AssignFieldByCandidates(object target, object value, string contextName, string[] candidates)
        {
            var t = target.GetType();
            foreach (var name in candidates)
            {
                var fi = t.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fi == null) continue;
                try
                {
                    if (fi.FieldType == typeof(GameObject) && value is GameObject go)
                    {
                        fi.SetValue(target, go);
                        return true;
                    }
                    if (fi.FieldType.IsArray && fi.FieldType.GetElementType() == typeof(GameObject) && value is GameObject go2)
                    {
                        var arr = fi.GetValue(target) as GameObject[];
                        if (arr == null) arr = new GameObject[] { go2 };
                        else
                        {
                            var newArr = new GameObject[arr.Length + 1];
                            Array.Copy(arr, newArr, arr.Length);
                            newArr[arr.Length] = go2;
                            arr = newArr;
                        }
                        fi.SetValue(target, arr);
                        return true;
                    }
                    if (typeof(IList<GameObject>).IsAssignableFrom(fi.FieldType) && value is GameObject go3)
                    {
                        var list = fi.GetValue(target) as IList<GameObject>;
                        if (list == null)
                        {
                            try
                            {
                                list = Activator.CreateInstance(fi.FieldType) as IList<GameObject>;
                                fi.SetValue(target, list);
                            }
                            catch { }
                        }
                        list?.Add(go3);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Excel Create+Bind] Failed to set field '{name}' on {t.Name} for '{contextName}': {ex.Message}");
                }
            }
            return false;
        }

        private static void AssignBoolByCandidates(object target, bool value, string contextName, string[] candidates)
        {
            var t = target.GetType();
            foreach (var name in candidates)
            {
                var fi = t.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    try { fi.SetValue(target, value); return; } catch { }
                }
            }
        }

        private static void TrySetSequenceId(SequenceProperty sp, string idStr, string seqName)
        {
            if (sp == null || string.IsNullOrEmpty(idStr)) return;
            var candidates = new[] { "Sequence ID", "SequenceID", "sequenceID", "sequenceId" };
            var t = typeof(SequenceProperty);
            var fi = candidates.Select(n => t.GetField(n)).FirstOrDefault(f => f != null);
            if (fi == null)
            {
                Debug.LogWarning($"[Excel Create+Bind] Sequence ID field not found on SequenceProperty for '{seqName}'.");
                return;
            }
            try
            {
                if (fi.FieldType == typeof(int))
                {
                    if (int.TryParse(idStr, out int id)) fi.SetValue(sp, id);
                    else Debug.LogWarning($"[Excel Create+Bind] Could not parse SequenceID '{idStr}' for '{seqName}'.");
                }
                else if (fi.FieldType == typeof(string))
                {
                    fi.SetValue(sp, idStr);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Excel Create+Bind] Failed to set Sequence ID for '{seqName}': {ex.Message}");
            }
        }

        private static string GetCellValueAsString(ICell cell)
        {
            if (cell == null) return string.Empty;
            try
            {
                switch (cell.CellType)
                {
                    case CellType.String:
                        return cell.StringCellValue?.Trim() ?? string.Empty;
                    case CellType.Numeric:
                        double v = cell.NumericCellValue;
                        if (Math.Abs(v - Math.Floor(v)) < 0.0000001) return ((int)v).ToString();
                        return v.ToString();
                    case CellType.Boolean:
                        return cell.BooleanCellValue.ToString();
                    case CellType.Formula:
                        try { return cell.StringCellValue?.Trim() ?? string.Empty; }
                        catch { return cell.NumericCellValue.ToString(); }
                    case CellType.Blank:
                        return string.Empty;
                    default:
                        return string.Empty;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Excel Create+Bind] Error reading cell: {e.Message}");
                return string.Empty;
            }
        }

        // Remove any tag/flag children or related components under a step GameObject
        private static void CleanStepContents(GameObject stepGo)
        {
            if (stepGo == null) return;
            var cf = stepGo.GetComponent<ContentFlag>();
            if (cf != null) UnityEngine.Object.DestroyImmediate(cf, true);
            var ctt = stepGo.GetComponent<ContentTextTag>();
            if (ctt != null) UnityEngine.Object.DestroyImmediate(ctt, true);

            var toDelete = new List<GameObject>();
            foreach (Transform t in stepGo.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == stepGo.transform) continue;
                var n = t.name ?? string.Empty;
                string nl = n.ToLowerInvariant();
                if (nl.Contains("tag") || nl.Contains("flag") || n == "tag(Clone)")
                {
                    toDelete.Add(t.gameObject);
                }
            }
            foreach (var go in toDelete)
            {
                Undo.RegisterFullObjectHierarchyUndo(stepGo, "Clean Step Contents");
                UnityEngine.Object.DestroyImmediate(go, true);
            }
        }

        private static void BindSequenceDataBySequentialStructure(SequenceData data, List<GameObject> steps)
        {
            if (data == null || data.contentList == null || steps == null) return;
            int cursor = 0;
            for (int i = 0; i < data.contentList.Count && cursor < steps.Count; i++)
            {
                var c = data.contentList[i];
                if (c == null) continue;
                bool skipParent = ShouldSkipParentStepMapping(c);
                bool handledComponentChildren = false;
                // Component expansion: if this content specifies component list, map each component child to its own step.
                if (TryGetComponentContentList(c, out var compList) && compList != null && compList.Count > 0)
                {
                    // Parent is skipped; each component entry gets one step GameObject.
                    for (int cc = 0; cc < compList.Count && cursor < steps.Count; cc++)
                    {
                        var compEntry = compList[cc];
                        if (compEntry != null && steps[cursor] != null)
                        {
                            ClearShowCloneContentReferences(compEntry);
                            TryAssignShowCloneContent(compEntry, steps[cursor]);
                        }
                        cursor++;
                    }
                    handledComponentChildren = true;
                }
                if (!skipParent && !handledComponentChildren)
                {
                    if (cursor < steps.Count && steps[cursor] != null)
                    {
                        ClearShowCloneContentReferences(c);
                        TryAssignShowCloneContent(c, steps[cursor]);
                        cursor++;
                    }
                }
                if (c.nestedContentList != null && c.nestedContentList.Count > 0)
                {
                    for (int d = 0; d < c.nestedContentList.Count && cursor < steps.Count; d++)
                    {
                        var nc = c.nestedContentList[d];
                        if (nc == null) { continue; }
                        var stepGo = steps[cursor];
                        if (stepGo != null)
                        {
                            ClearShowCloneContentReferences(nc);
                            TryAssignShowCloneContent(nc, stepGo);
                        }
                        cursor++;
                    }
                }
            }
        }

        private static void BindSequenceDataBySequentialStructure(SequenceData data, List<GameObject> steps, List<GameObject> fallbackLockSteps)
        {
            if (data == null || data.contentList == null || steps == null) return;
            int cursor = 0;
            for (int i = 0; i < data.contentList.Count && cursor <= steps.Count; i++)
            {
                var c = data.contentList[i];
                if (c == null) continue;
                bool skipParent = ShouldSkipParentStepMapping(c);
                bool handledComponentChildren = false;

                // Position-aware lock handling
                bool isLockEntry = IsLockContentEntry(c);
                if (isLockEntry && fallbackLockSteps != null && fallbackLockSteps.Count > 0 && !skipParent)
                {
                    var lockGo = fallbackLockSteps[0];
                    if (lockGo != null)
                    {
                        ClearShowCloneContentReferences(c);
                        TryAssignShowCloneContent(c, lockGo);
                        if (cursor < steps.Count && steps[cursor] != null && steps[cursor].name.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            cursor++; // consume placeholder install lock GO if present
                        }
                        continue;
                    }
                }

                if (TryGetComponentContentList(c, out var compList) && compList != null && compList.Count > 0)
                {
                    for (int cc = 0; cc < compList.Count && cursor < steps.Count; cc++)
                    {
                        var compEntry = compList[cc];
                        if (compEntry != null && steps[cursor] != null)
                        {
                            ClearShowCloneContentReferences(compEntry);
                            TryAssignShowCloneContent(compEntry, steps[cursor]);
                        }
                        cursor++;
                    }
                    handledComponentChildren = true;
                }

                if (!handledComponentChildren && !skipParent)
                {
                    if (cursor < steps.Count && steps[cursor] != null)
                    {
                        ClearShowCloneContentReferences(c);
                        TryAssignShowCloneContent(c, steps[cursor]);
                        cursor++;
                    }
                }

                if (c.nestedContentList != null && c.nestedContentList.Count > 0)
                {
                    for (int d = 0; d < c.nestedContentList.Count && cursor < steps.Count; d++)
                    {
                        var nc = c.nestedContentList[d];
                        if (nc == null) continue;
                        var stepGo = steps[cursor];
                        if (stepGo != null)
                        {
                            ClearShowCloneContentReferences(nc);
                            TryAssignShowCloneContent(nc, stepGo);
                        }
                        cursor++;
                    }
                }
            }
        }

        private static bool ShouldSkipParentStepMapping(object contentElement)
        {
            if (contentElement == null) return false;
            string[] candidates = new[]
            {
                "Is Nested Steps Available", "IsNestedStepsAvailable", "isNestedStepsAvailable",
                "Is Nested Steps", "IsNestedSteps", "isNestedSteps"
            };

            var t = contentElement.GetType();
            foreach (var name in candidates)
            {
                var fi = t.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    try { return (bool)(fi.GetValue(contentElement) ?? false); } catch { }
                }
            }
            foreach (var name in candidates)
            {
                var pi = t.GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (pi != null && pi.PropertyType == typeof(bool) && pi.CanRead)
                {
                    try { return (bool)(pi.GetValue(contentElement, null) ?? false); } catch { }
                }
            }
            try
            {
                var fiNested = t.GetField("nestedContentList", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var val = fiNested?.GetValue(contentElement) as System.Collections.IList;
                if (val != null && val.Count > 0) return true;
            }
            catch { }

            // Also treat component-available parent as a skip (its children will map instead)
            try
            {
                var fiCompFlag = t.GetField("isComponetAvailable", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fiCompFlag != null && fiCompFlag.FieldType == typeof(bool))
                {
                    bool isComp = (bool)(fiCompFlag.GetValue(contentElement) ?? false);
                    if (isComp)
                    {
                        var fiCompList = t.GetField("componetConentList", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var listVal = fiCompList?.GetValue(contentElement) as System.Collections.IList;
                        if (listVal != null && listVal.Count > 0) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        // Recursively remove null GameObjects (Missing) from any field/property named like Show Clone Content.
        private static void CleanupShowCloneContentLists(object root)
        {
            if (root == null) return;
            var visited = new HashSet<object>();
            var stack = new Stack<object>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var obj = stack.Pop();
                if (obj == null || visited.Contains(obj)) continue;
                visited.Add(obj);
                var t = obj.GetType();

                // Process Show Clone Content like fields
                string[] candidates = new[]
                {
                    "Show Clone Content", "ShowCloneContent", "showCloneContent",
                    "Show Clone Content Obj", "ShowCloneContentObj", "showCloneContentObj",
                    "Clone Content", "CloneContent", "cloneContent"
                };
                foreach (var name in candidates)
                {
                    var fi = t.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (fi == null) continue;
                    try
                    {
                        if (fi.FieldType == typeof(GameObject))
                        {
                            var go = fi.GetValue(obj) as GameObject;
                            if (go == null) fi.SetValue(obj, null); // ensure cleared (Unity shows Missing if serialized reference lost)
                        }
                        else if (fi.FieldType.IsArray && fi.FieldType.GetElementType() == typeof(GameObject))
                        {
                            var arr = fi.GetValue(obj) as GameObject[];
                            if (arr != null)
                            {
                                var cleaned = arr.Where(g => g != null).ToArray();
                                if (cleaned.Length != arr.Length) fi.SetValue(obj, cleaned);
                            }
                        }
                        else if (typeof(IList<GameObject>).IsAssignableFrom(fi.FieldType))
                        {
                            var list = fi.GetValue(obj) as IList<GameObject>;
                            if (list != null)
                            {
                                for (int i = list.Count - 1; i >= 0; i--)
                                {
                                    if (list[i] == null) list.RemoveAt(i);
                                }
                            }
                        }
                    }
                    catch { }
                }

                // Traverse lists of Content: include base contentList plus nested/component lists if present
                string[] listFieldNames = new[] { "contentList", "nestedContentList", "componetConentList" };
                foreach (var lname in listFieldNames)
                {
                    var fiList = t.GetField(lname, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (fiList == null) continue;
                    try
                    {
                        var raw = fiList.GetValue(obj) as System.Collections.IEnumerable;
                        if (raw == null) continue;
                        foreach (var entry in raw) stack.Push(entry);
                    }
                    catch { }
                }
            }
        }

        // Try to extract the component content list (componetConentList) via reflection
        private static bool TryGetComponentContentList(object contentElement, out IList<Content> componentList)
        {
            componentList = null;
            if (contentElement == null) return false;
            try
            {
                var t = contentElement.GetType();
                var fiFlag = t.GetField("isComponetAvailable", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fiFlag == null || fiFlag.FieldType != typeof(bool)) return false;
                bool flag = (bool)(fiFlag.GetValue(contentElement) ?? false);
                if (!flag) return false;
                var fiList = t.GetField("componetConentList", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (fiList == null) return false;
                var raw = fiList.GetValue(contentElement) as System.Collections.IList;
                if (raw == null || raw.Count == 0) return false;
                var tmp = new List<Content>();
                foreach (var r in raw) if (r is Content c) tmp.Add(c);
                if (tmp.Count == 0) return false;
                componentList = tmp;
                return true;
            }
            catch { return false; }
        }

        // Expand GameObjects under a step container so that each component content entry gets its own GameObject.
        private static void ExpandComponentSteps(SequenceData data, Transform container)
        {
            if (data == null || container == null || data.contentList == null) return;
            int childIndex = 0;
            
            // Check if this is an Install container (lock steps were filtered out during creation)
            bool isInstallContainer = container.name == "Install";
            
            for (int i = 0; i < data.contentList.Count; i++)
            {
                if (childIndex >= container.childCount) break; // Nothing more to expand
                var content = data.contentList[i];
                if (content == null) continue;

                // For Install containers, skip lock steps (they weren't created as GameObjects)
                if (isInstallContainer && IsLockStep(content))
                {
                    continue; // Don't advance childIndex - no GameObject was created for this step
                }

                bool hasComponents = content.isComponetAvailable && content.componetConentList != null && content.componetConentList.Count > 0;
                if (!hasComponents)
                {
                    // Advance indices normally; if parent is skipped due to nested steps, do not consume a child here.
                    if (!ShouldSkipParentStepMapping(content)) childIndex++;
                    continue;
                }

                // The existing child represents the first component; rename it with (1)
                var baseChild = container.GetChild(childIndex);
                string originalName = baseChild.name;
                if (!originalName.EndsWith("(1)"))
                {
                    baseChild.name = originalName + " (1)";
                }

                // Create additional siblings for remaining components
                for (int c = 2; c <= content.componetConentList.Count; c++)
                {
                    var go = new GameObject(originalName + " (" + c + ")");
                    go.transform.SetParent(container);
                    go.transform.SetSiblingIndex(baseChild.GetSiblingIndex() + (c - 1));
                    go.SetActive(false);
                    CleanStepContents(go);
                    Undo.RegisterCreatedObjectUndo(go, "Create Component Step");
                }

                // Move index past all newly added component steps
                childIndex += content.componetConentList.Count;
            }
        }

        // Check if a content step represents a lock step (matching the filter logic used during Install GameObject creation)
        private static bool IsLockStep(object content)
        {
            if (content == null) return false;
            try
            {
                var t = content.GetType();
                var stepInfoField = t.GetField("stepInfoVal", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (stepInfoField != null)
                {
                    var stepInfoVal = stepInfoField.GetValue(content) as string;
                    if (!string.IsNullOrEmpty(stepInfoVal) && stepInfoVal.ToLower().Contains("lock"))
                    {
                        return true;
                    }
                }
                
                // Also check stepsInfo enum field if it exists
                var stepsInfoField = t.GetField("stepsInfo", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (stepsInfoField != null)
                {
                    var enumVal = stepsInfoField.GetValue(content);
                    if (enumVal != null && enumVal.ToString().ToLower().Contains("lock"))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        // Strict lock content detection (position aware mapping for Install binding phase)
        private static bool IsLockContentEntry(object content)
        {
            if (content == null) return false;
            try
            {
                var t = content.GetType();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                string[] nameCandidates = new[] { "stepInfoVal", "Step Info Val", "Steps Info", "stepsInfo", "StepInfo", "stepInfo" };
                foreach (var name in nameCandidates)
                {
                    var f = t.GetField(name, flags);
                    if (f != null)
                    {
                        if (f.FieldType == typeof(string))
                        {
                            var val = f.GetValue(content) as string;
                            if (!string.IsNullOrEmpty(val) && string.Equals(val.Trim(), "Lock", StringComparison.OrdinalIgnoreCase)) return true;
                        }
                        else
                        {
                            var raw = f.GetValue(content);
                            if (raw != null && string.Equals(raw.ToString().Trim(), "Lock", StringComparison.OrdinalIgnoreCase)) return true;
                        }
                    }
                    var p = t.GetProperty(name, flags);
                    if (p != null && p.CanRead)
                    {
                        var valObj = p.GetValue(content, null);
                        if (valObj is string s)
                        {
                            if (!string.IsNullOrEmpty(s) && string.Equals(s.Trim(), "Lock", StringComparison.OrdinalIgnoreCase)) return true;
                        }
                        else if (valObj != null)
                        {
                            if (string.Equals(valObj.ToString().Trim(), "Lock", StringComparison.OrdinalIgnoreCase)) return true;
                        }
                    }
                }
                var enumField = t.GetField("stepsInfo", flags);
                if (enumField != null)
                {
                    var enumVal = enumField.GetValue(content);
                    if (enumVal != null && string.Equals(enumVal.ToString().Trim(), "Lock", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static void ClearShowCloneContentReferences(object contentElement)
        {
            if (contentElement == null) return;
            string[] fieldCandidates = new[]
            {
                "Show Clone Content", "ShowCloneContent", "showCloneContent",
                "Show Clone Content Obj", "ShowCloneContentObj", "showCloneContentObj",
                "Clone Content", "CloneContent", "cloneContent"
            };
            var t = contentElement.GetType();
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            foreach (var name in fieldCandidates)
            {
                var fi = t.GetField(name, flags);
                if (fi != null)
                {
                    try
                    {
                        if (fi.FieldType == typeof(GameObject)) fi.SetValue(contentElement, null);
                        else if (typeof(System.Collections.IList).IsAssignableFrom(fi.FieldType))
                        {
                            var list = fi.GetValue(contentElement) as System.Collections.IList;
                            list?.Clear();
                        }
                    }
                    catch { }
                }
                var pi = t.GetProperty(name, flags);
                if (pi != null && pi.CanWrite)
                {
                    try
                    {
                        if (pi.PropertyType == typeof(GameObject)) pi.SetValue(contentElement, null, null);
                        else if (typeof(System.Collections.IList).IsAssignableFrom(pi.PropertyType))
                        {
                            var list = pi.GetValue(contentElement, null) as System.Collections.IList;
                            list?.Clear();
                        }
                    }
                    catch { }
                }
            }
        }
        
        private static GameObject FindOrCreateSceneRoot(string name)
        {
            // Search in active scene root objects
            var scene = SceneManager.GetActiveScene();
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go != null && go.name == name) return go;
            }
            var created = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(created, $"Create {name} Root");
            return created;
        }

        private static GameObject FindOrCreateChild(Transform parent, string childName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                var ch = parent.GetChild(i);
                if (ch != null && ch.name == childName) return ch.gameObject;
            }
            var go = new GameObject(childName);
            go.transform.SetParent(parent);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            Undo.RegisterCreatedObjectUndo(go, $"Create {childName} Container");
            return go;
        }
    }
}

