using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using UnityEditor;
using UnityEngine;

public static class MultipleMTDataStitch
{
    private const bool Verbose = false;

    // Track variants actually modified this run
    private static readonly HashSet<string> _touchedVariants = new HashSet<string>();
    private static string VarKey(int sequenceId, bool isInstall) => sequenceId.ToString() + "|" + (isInstall ? "I" : "R");
    private static readonly HashSet<SequenceData> _touchedSeqDatas  = new HashSet<SequenceData>();
    private static readonly HashSet<SequenceData> _clearedSeqDatas  = new HashSet<SequenceData>();
    private static readonly string SeqSheet = "01_English_Sequences";
    private static readonly string ProSheet = "01_English_Procedures";

    // ── Pending workbook state (kept alive between scan and deferred apply) ───
    private static IWorkbook _pendingWorkbook;
    private static string[]  _pendingModels;
    private static int       _pendingModelCount;
    private static int       _pendingSeqCount;
    private static int       _pendingProCount;

    // ═════════════════════════════════════════════════════════════════════════
    //  Nested data types
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>One step-to-MT assignment captured during the dry-run scan.</summary>
    private class StepMTEntry
    {
        public int    stepIndex;
        public int    nestedIndex; // -1 means top-level (non-nested)
        public string mtName;
    }

    /// <summary>All MT assignments for one sequence variant (Install or Remove).</summary>
    private class SequenceMTPreview
    {
        public int    sequenceId;
        public bool   isInstall;
        public bool   selected = true;
        public List<StepMTEntry> entries = new List<StepMTEntry>();

        public string VarKey  => sequenceId + "|" + (isInstall ? "I" : "R");
        public string Label   => $"SeqID {sequenceId}  [{(isInstall ? "Install" : "Remove")}]";

        /// <summary>
        /// Returns a human-readable string like:
        ///   "Steps 1–3 → MT01  |  Steps 4–8 → MT02"
        /// </summary>
        public string GetRangeSummary()
        {
            if (entries.Count == 0) return "(no steps)";

            // Build flat (displayLabel, mtName) list
            var items = new List<KeyValuePair<string, string>>(entries.Count);
            foreach (var e in entries)
            {
                string lbl = e.nestedIndex >= 0
                    ? $"{e.stepIndex + 1}.{e.nestedIndex + 1}"
                    : $"{e.stepIndex + 1}";
                items.Add(new KeyValuePair<string, string>(lbl, e.mtName));
            }

            // Group consecutive same-MT runs into (mt, firstLabel, lastLabel, count)
            var groups = new List<(string mt, string first, string last, int count)>();
            foreach (var kv in items)
            {
                if (groups.Count == 0 || groups[groups.Count - 1].mt != kv.Value)
                    groups.Add((kv.Value, kv.Key, kv.Key, 1));
                else
                {
                    var g = groups[groups.Count - 1];
                    groups[groups.Count - 1] = (g.mt, g.first, kv.Key, g.count + 1);
                }
            }

            var parts = new List<string>(groups.Count);
            foreach (var g in groups)
                parts.Add(g.count == 1
                    ? $"Step {g.first} \u2192 {g.mt}"
                    : $"Steps {g.first}\u2013{g.last} \u2192 {g.mt}");

            return string.Join("  |  ", parts);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  EditorWindow – sequence selection UI
    // ═════════════════════════════════════════════════════════════════════════

    private class MTStitchSelectionWindow : EditorWindow
    {
        private static List<SequenceMTPreview> s_previews;
        private Vector2 _scroll;

        public static void Show(List<SequenceMTPreview> previews)
        {
            s_previews = previews;
            var win = GetWindow<MTStitchSelectionWindow>(true, "MT Stitch – Select Sequences", true);
            win.minSize = new Vector2(720, 460);
        }

        private void OnGUI()
        {
            if (s_previews == null) { Close(); return; }

            // ── Header ────────────────────────────────────────────────────────
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(
                $"Found  {s_previews.Count}  sequence variant(s) that have MT assignments in the Excel.",
                EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "Tick the sequences you want to apply, then click  \"Apply Selected\".",
                EditorStyles.miniLabel);
            EditorGUILayout.Space(6);

            // ── Select / Deselect all ─────────────────────────────────────────
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Select All",   GUILayout.Width(90)))
                foreach (var p in s_previews) p.selected = true;
            if (GUILayout.Button("Deselect All", GUILayout.Width(90)))
                foreach (var p in s_previews) p.selected = false;
            GUILayout.FlexibleSpace();
            EditorGUILayout.LabelField(
                $"{s_previews.Count(p => p.selected)} / {s_previews.Count} selected",
                GUILayout.Width(120));
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            // ── Column headers ────────────────────────────────────────────────
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Space(24);
            EditorGUILayout.LabelField("Sequence Variant",  EditorStyles.toolbarButton, GUILayout.Width(180));
            EditorGUILayout.LabelField("Step  →  MT Assignment (from Excel)",  EditorStyles.toolbarButton);
            EditorGUILayout.EndHorizontal();

            // ── Scrollable list ───────────────────────────────────────────────
            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));

            var bySeq = s_previews.GroupBy(p => p.sequenceId).OrderBy(g => g.Key);
            foreach (var grp in bySeq)
            {
                // Thin separator between sequence groups
                EditorGUILayout.Space(2);
                foreach (var p in grp.OrderBy(x => x.isInstall ? 1 : 0))
                {
                    var rowStyle = new GUIStyle(EditorStyles.helpBox);
                    EditorGUILayout.BeginHorizontal(rowStyle);

                    p.selected = EditorGUILayout.Toggle(p.selected, GUILayout.Width(20));

                    var labelStyle = new GUIStyle(EditorStyles.boldLabel);
                    labelStyle.normal.textColor = p.isInstall
                        ? new Color(0.3f, 0.8f, 0.4f)
                        : new Color(0.9f, 0.5f, 0.3f);
                    EditorGUILayout.LabelField(p.Label, labelStyle, GUILayout.Width(180));

                    EditorGUILayout.LabelField(p.GetRangeSummary(), EditorStyles.wordWrappedLabel);

                    EditorGUILayout.EndHorizontal();
                }
            }

            EditorGUILayout.EndScrollView();

            // ── Apply button ──────────────────────────────────────────────────
            EditorGUILayout.Space(8);
            int selCount = s_previews.Count(p => p.selected);
            EditorGUI.BeginDisabledGroup(selCount == 0);
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = selCount > 0 ? new Color(0.35f, 0.75f, 0.35f) : prevBg;
            if (GUILayout.Button(
                    $"\u2714  Apply Selected  ({selCount} of {s_previews.Count} variant(s))",
                    GUILayout.Height(34)))
            {
                GUI.backgroundColor = prevBg;
                ApplySelected();
            }
            GUI.backgroundColor = prevBg;
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.Space(4);
        }

        private void ApplySelected()
        {
            var selected     = s_previews.Where(p => p.selected).ToList();
            var approvedKeys = new HashSet<string>(selected.Select(p => p.VarKey));
            try
            {
                RePrimeMLE();
                RunStitch(approvedKeys, selected);
                Close();
                EditorUtility.DisplayDialog(
                    "MT Step Stitch",
                    $"Stitching complete for {selected.Count} sequence variant(s).\n\nSee the Console for the full step \u2192 MT summary.",
                    "OK");
            }
            catch (Exception ex)
            {
                Debug.LogError("[DataStitch] MT Step Stitch failed: " + ex);
            }
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Menu entry point
    // ═════════════════════════════════════════════════════════════════════════

    [MenuItem("Automate_/Multiple MT DataStitch", false, 49)]
    private static void StitchFromExcel()
    {
        try
        {
            string excelPath = EditorUtility.OpenFilePanel(
                "Select Excel (.xlsx)", Application.dataPath, "xlsx");
            if (string.IsNullOrEmpty(excelPath)) return;

            // ── Load workbook ─────────────────────────────────────────────────
            IWorkbook workbook;
            using (var stream = new FileStream(excelPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                workbook = new XSSFWorkbook(stream);

            // ── Prime MultiLanguageEditor ─────────────────────────────────────
            ExcelFileReaderWindow.workbook = workbook;
            ComputeCountsAndModels(workbook, out int seqCount, out int proCount,
                                   out string[] models, out int modelCount);

            const string defaultModelKey = "GP_Lat7340_RuggedPro";
            if (models == null || models.Length == 0)
            {
                models = new[] { defaultModelKey };
                modelCount = 1;
            }
            else if (!models.Contains(defaultModelKey, StringComparer.OrdinalIgnoreCase))
            {
                var lst = new List<string> { defaultModelKey };
                lst.AddRange(models);
                models      = lst.ToArray();
                modelCount  = models.Length;
            }

            MultiLanguageEditor.sequenceCount    = seqCount;
            MultiLanguageEditor.procedureCount   = proCount;
            MultiLanguageEditor.modelList        = models;
            MultiLanguageEditor.modelCount       = modelCount;
            MultiLanguageEditor.containerLoadNum = 0;

            var modelTypeListField = typeof(MultiLanguageEditor).GetField(
                "modelTypeList",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (modelTypeListField != null)
                modelTypeListField.SetValue(null, models);

            var mle = ScriptableObject.CreateInstance<MultiLanguageEditor>();
            try   { mle.LoadData(); }
            finally { UnityEngine.Object.DestroyImmediate(mle); }

            // ── Store pending state for deferred apply ────────────────────────
            _pendingWorkbook   = workbook;
            _pendingModels     = models;
            _pendingModelCount = modelCount;
            _pendingSeqCount   = seqCount;
            _pendingProCount   = proCount;

            // ── Dry-run scan ──────────────────────────────────────────────────
            var mts      = CollectMTs();
            var previews = ScanAllMTAssignments(mts);

            if (previews.Count == 0)
            {
                EditorUtility.DisplayDialog(
                    "MT Step Stitch",
                    "No sequences with MT assignments were found in the loaded Excel.\n\nCheck that column H contains valid MT names.",
                    "OK");
                return;
            }

            // ── Log scan results to console ───────────────────────────────────
            LogScanResults(previews);

            // ── Open selection window ─────────────────────────────────────────
            MTStitchSelectionWindow.Show(previews);
        }
        catch (Exception ex)
        {
            Debug.LogError("[DataStitch] MT Step Stitch failed: " + ex);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Re-prime MLE before deferred apply
    // ═════════════════════════════════════════════════════════════════════════

    private static void RePrimeMLE()
    {
        if (_pendingWorkbook == null) return;

        ExcelFileReaderWindow.workbook        = _pendingWorkbook;
        MultiLanguageEditor.sequenceCount     = _pendingSeqCount;
        MultiLanguageEditor.procedureCount    = _pendingProCount;
        MultiLanguageEditor.modelList         = _pendingModels;
        MultiLanguageEditor.modelCount        = _pendingModelCount;
        MultiLanguageEditor.containerLoadNum  = 0;

        var modelTypeListField = typeof(MultiLanguageEditor).GetField(
            "modelTypeList",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (modelTypeListField != null)
            modelTypeListField.SetValue(null, _pendingModels);

        var mle = ScriptableObject.CreateInstance<MultiLanguageEditor>();
        try   { mle.LoadData(); }
        finally { UnityEngine.Object.DestroyImmediate(mle); }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Dry-run scan  (no scene writes, just reads Excel MT assignments)
    // ═════════════════════════════════════════════════════════════════════════

    private static List<SequenceMTPreview> ScanAllMTAssignments(Dictionary<string, Transform> mts)
    {
        var result = new List<SequenceMTPreview>();

        var staticData = MultiLanguageEditor.staticModuleData;
        if (staticData?.languageList == null || staticData.languageList.Count == 0)
            return result;

        var lang = staticData.languageList[0];
        if (lang?.moduleData?.productList == null) return result;

        foreach (var product in lang.moduleData.productList)
        {
            if (product.sequenceList == null) continue;
            foreach (var seq in product.sequenceList)
            {
                var rp = ScanStepList(seq.sequenceId, seq.removeStepList,  false, mts);
                var ip = ScanStepList(seq.sequenceId, seq.installStepList, true,  mts);
                if (rp.entries.Count > 0) result.Add(rp);
                if (ip.entries.Count > 0) result.Add(ip);
            }
        }
        return result;
    }

    private static SequenceMTPreview ScanStepList(
        int sequenceId,
        List<SequenceModule.SequenceStepsData> steps,
        bool isInstall,
        Dictionary<string, Transform> mts)
    {
        var preview = new SequenceMTPreview { sequenceId = sequenceId, isInstall = isInstall };
        if (steps == null) return preview;

        string lastTopMtName = null;
        for (int k = 0; k < steps.Count; k++)
        {
            var step = steps[k];
            if (!step.isNestedStep)
            {
                var rawName = step.stepURl?.Trim();
                var eff     = string.IsNullOrEmpty(rawName) ? lastTopMtName : rawName;
                if (!string.IsNullOrEmpty(rawName)) lastTopMtName = rawName;
                if (!string.IsNullOrEmpty(eff) && mts.ContainsKey(eff))
                    preview.entries.Add(new StepMTEntry { stepIndex = k, nestedIndex = -1, mtName = eff });
            }
            else
            {
                if (step.nestedStepList == null) continue;

                var parentMt    = step.stepURl?.Trim();
                var firstNested = step.nestedStepList
                    .Select(n => n?.stepURl?.Trim())
                    .FirstOrDefault(n => !string.IsNullOrEmpty(n));
                string lastNestedMt = !string.IsNullOrEmpty(parentMt) ? parentMt
                    : (!string.IsNullOrEmpty(firstNested) ? firstNested : lastTopMtName);

                for (int d = 0; d < step.nestedStepList.Count; d++)
                {
                    var nested  = step.nestedStepList[d];
                    var rawName = nested.stepURl?.Trim();
                    var eff     = string.IsNullOrEmpty(rawName) ? lastNestedMt : rawName;
                    if (!string.IsNullOrEmpty(eff)) lastNestedMt = eff;
                    if (!string.IsNullOrEmpty(eff) && mts.ContainsKey(eff))
                        preview.entries.Add(new StepMTEntry { stepIndex = k, nestedIndex = d, mtName = eff });
                }
                if (!string.IsNullOrEmpty(lastNestedMt)) lastTopMtName = lastNestedMt;
            }
        }
        return preview;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Console log – scan results (before selection)
    // ═════════════════════════════════════════════════════════════════════════

    private static void LogScanResults(List<SequenceMTPreview> previews)
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("╔══════════════════════════════════════════════════════════════════╗");
        sb.AppendLine($"║   MT STITCH – SCAN RESULTS   ({previews.Count} sequence variant(s) found)");
        sb.AppendLine("╠══════════════════════════════════════════════════════════════════╣");

        var bySeq = previews.GroupBy(p => p.sequenceId).OrderBy(g => g.Key);
        foreach (var grp in bySeq)
        {
            sb.AppendLine($"║  SeqID  {grp.Key}");
            foreach (var p in grp.OrderBy(x => x.isInstall ? 1 : 0))
            {
                string variant = p.isInstall ? "[Install]" : "[Remove] ";
                sb.AppendLine($"║    {variant}  {p.GetRangeSummary()}");
            }
            sb.AppendLine("║");
        }
        sb.AppendLine("╠══════════════════════════════════════════════════════════════════╣");
        sb.AppendLine("║  Open the Selection Window (just appeared) to choose which       ║");
        sb.AppendLine("║  sequences to apply, then click  ✔ Apply Selected.               ║");
        sb.AppendLine("╚══════════════════════════════════════════════════════════════════╝");
        Debug.Log(sb.ToString());
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Post-apply console summary
    // ═════════════════════════════════════════════════════════════════════════

    private static void PrintApplySummary(List<SequenceMTPreview> applied)
    {
        if (applied == null || applied.Count == 0) return;

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("╔══════════════════════════════════════════════════════════════════╗");
        sb.AppendLine($"║   MT STITCH – APPLY SUMMARY   ({applied.Count} variant(s) updated)");
        sb.AppendLine("╠══════════════════════════════════════════════════════════════════╣");

        var bySeq = applied.GroupBy(p => p.sequenceId).OrderBy(g => g.Key);
        foreach (var grp in bySeq)
        {
            sb.AppendLine($"║  ✔ SeqID {grp.Key}");
            foreach (var p in grp.OrderBy(x => x.isInstall ? 1 : 0))
            {
                string variant = p.isInstall ? "[Install]" : "[Remove] ";
                sb.AppendLine($"║      {variant}  {p.GetRangeSummary()}");
            }
            sb.AppendLine("║");
        }
        sb.AppendLine("╚══════════════════════════════════════════════════════════════════╝");
        Debug.Log(sb.ToString());
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  ComputeCountsAndModels  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static void ComputeCountsAndModels(
        IWorkbook workBook,
        out int sequenceCount, out int procedureCount,
        out string[] models,   out int modelCount)
    {
        sequenceCount = 0; procedureCount = 0; modelCount = 0;
        models = Array.Empty<string>();

        ISheet seq = workBook.GetSheet(SeqSheet);
        if (seq != null)
        {
            int tagNameCount = 0;
            for (int i = 0; i <= seq.LastRowNum; i++)
            {
                IRow row = seq.GetRow(i);
                if (row == null) continue;
                ICell cell = row.GetCell(0);
                if (cell != null && cell.ToString().Contains("TagName"))
                    tagNameCount++;
            }
            sequenceCount = tagNameCount;

            var modelNames = new List<string>();
            for (int i = 0; i <= seq.LastRowNum; i++)
            {
                IRow row = seq.GetRow(i);
                if (row == null) continue;
                ICell cell = row.GetCell(0);
                if (cell != null && cell.ToString().Equals("Model Numbers"))
                {
                    ICell col = row.GetCell(1);
                    if (col != null && !string.IsNullOrEmpty(col.ToString()))
                    {
                        foreach (var p in col.ToString().Split(','))
                        {
                            var name = (p ?? string.Empty).Trim().Replace(" ", string.Empty);
                            if (!string.IsNullOrEmpty(name)) modelNames.Add(name);
                        }
                    }
                    break;
                }
            }
            modelCount = Math.Max(1, modelNames.Count);
            models = modelNames.Count > 0 ? modelNames.ToArray() : models;
        }

        ISheet pro = workBook.GetSheet(ProSheet);
        if (pro != null)
        {
            for (int i = 0; i < pro.LastRowNum; i += 29)
            {
                IRow  row  = pro.GetRow(i);
                ICell cell = row?.GetCell(1);
                if (cell != null && !string.IsNullOrEmpty(cell.ToString()))
                    procedureCount++;
                else
                    break;
            }
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  RunStitch  (now filtered by approvedKeys + logs apply summary)
    // ═════════════════════════════════════════════════════════════════════════

    private static void RunStitch(HashSet<string> approvedKeys, List<SequenceMTPreview> selectedPreviews)
    {
        _touchedVariants.Clear();
        _touchedSeqDatas.Clear();
        _clearedSeqDatas.Clear();

        var mts = CollectMTs();
        if (mts.Count == 0) { Debug.LogWarning("[DataStitch] No MTs found in scene."); return; }

        var staticData = MultiLanguageEditor.staticModuleData;
        if (staticData?.languageList == null || staticData.languageList.Count == 0)
        { Debug.LogWarning("[DataStitch] No loaded data in MultiLanguageEditor."); return; }

        var lang = staticData.languageList[0];
        if (lang?.moduleData?.productList == null || lang.moduleData.productList.Count == 0)
        { Debug.LogWarning("[DataStitch] No products in loaded data."); return; }

        // Include inactive objects when discovering sequence templates
        var allSeqProps = Resources.FindObjectsOfTypeAll<SequenceProperty>();
        var sceneSeqProps = allSeqProps
            .Where(p => p != null && p.gameObject != null
                     && p.gameObject.scene.IsValid()
                     && !EditorUtility.IsPersistent(p))
            .ToArray();

        var propById = new Dictionary<int, SequenceProperty>();
        foreach (var p in sceneSeqProps)
            if (!propById.ContainsKey(p.sequenceID)) propById[p.sequenceID] = p;

        var dataSource = GameObject.FindObjectOfType<SequenceDataSource>();
        if (dataSource == null)
        { Debug.LogWarning("[DataStitch] SequenceDataSource not found. Use 'Create Sequence' first."); return; }

        int processed = 0;
        foreach (var product in lang.moduleData.productList)
        {
            var seqList = product.sequenceList;
            if (seqList == null) continue;

            foreach (var seq in seqList)
            {
                bool doRemove  = approvedKeys.Contains(seq.sequenceId + "|R");
                bool doInstall = approvedKeys.Contains(seq.sequenceId + "|I");

                int removed   = doRemove  ? ProcessStepList(seq.sequenceId, seq.removeStepList,  false, mts, propById, dataSource) : 0;
                int installed = doInstall ? ProcessStepList(seq.sequenceId, seq.installStepList, true,  mts, propById, dataSource) : 0;

                processed += removed + installed;

                if (removed > 0 || installed > 0)
                    BackfillProcedureObjsForSequence(seq.sequenceId, dataSource, mts);
            }
        }

        // ── Print detailed apply summary to console ───────────────────────────
        PrintApplySummary(selectedPreviews);

        Debug.Log($"[DataStitch] MT Step Stitch complete. Total step matches processed: {processed}");
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  EnsureSequenceBindingsCleared  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static void EnsureSequenceBindingsCleared(SequenceData seqData, SequenceDataSource dataSource)
    {
        if (seqData == null || dataSource == null) return;
        if (!_clearedSeqDatas.Add(seqData)) return;

        if (seqData.contentList != null)
        {
            for (int i = 0; i < seqData.contentList.Count; i++)
            {
                var c = seqData.contentList[i];
                if (c == null) continue;
                c.contentObj   = null;
                c.procedureObj = null;
                if (c.nestedContentList != null)
                {
                    for (int n = 0; n < c.nestedContentList.Count; n++)
                    {
                        var nc = c.nestedContentList[n];
                        if (nc == null) continue;
                        nc.contentObj   = null;
                        nc.procedureObj = null;
                    }
                }
            }
        }
        seqData.procedureObj              = null;
        seqData.outerLineObj              = null;
        seqData.isDifferentDatabaseAvailable = false;
        EditorUtility.SetDirty(dataSource);
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  BackfillProcedureObjsForSequence  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static void BackfillProcedureObjsForSequence(
        int sequenceId,
        SequenceDataSource dataSource,
        Dictionary<string, Transform> mtMap)
    {
        if (dataSource == null || dataSource.sequenceList == null) return;
        var mtSet = new HashSet<Transform>(mtMap.Values);

        Transform GetOwnerMt(Transform t)
        {
            while (t != null) { if (mtSet.Contains(t)) return t; t = t.parent; }
            return null;
        }

        var allForId = dataSource.sequenceList.Where(s => s.sequenceID == sequenceId).ToList();
        foreach (var sd in allForId)
        {
            if (!_touchedSeqDatas.Contains(sd)) continue;
            if (sd?.contentList == null) continue;

            var distinctMts = new HashSet<GameObject>();
            for (int i = 0; i < sd.contentList.Count; i++)
            {
                var c = sd.contentList[i];
                if (c == null) continue;

                if (c.contentObj != null)
                {
                    var mt = GetOwnerMt(c.contentObj.transform);
                    if (mt != null) c.procedureObj = mt.gameObject;
                }
                if (c.procedureObj != null) distinctMts.Add(c.procedureObj);

                if (c.nestedContentList != null)
                {
                    for (int n = 0; n < c.nestedContentList.Count; n++)
                    {
                        var nc = c.nestedContentList[n];
                        if (nc?.contentObj != null)
                        {
                            var mt = GetOwnerMt(nc.contentObj.transform);
                            if (mt != null) nc.procedureObj = mt.gameObject;
                        }
                        if (nc?.procedureObj != null) distinctMts.Add(nc.procedureObj);
                    }

                    if (c.contentObj == null && c.nestedContentList.Count > 0)
                    {
                        var firstNested = c.nestedContentList[0];
                        if (firstNested?.contentObj != null)
                            c.contentObj = firstNested.contentObj;
                    }

                    if (c.procedureObj == null && c.nestedContentList.Count > 0)
                    {
                        var n0 = c.nestedContentList[0];
                        if (n0 != null)
                        {
                            if (n0.procedureObj != null) c.procedureObj = n0.procedureObj;
                            else if (n0.contentObj != null)
                            {
                                var mt = GetOwnerMt(n0.contentObj.transform);
                                if (mt != null) c.procedureObj = mt.gameObject;
                            }
                        }
                    }
                }
            }

            sd.isDifferentDatabaseAvailable = distinctMts.Count > 1;

            if (sd.contentList.Count > 0)
            {
                var first = sd.contentList[0];
                GameObject seqMt = first?.procedureObj;
                if (seqMt == null && first?.nestedContentList != null && first.nestedContentList.Count > 0)
                {
                    var n0 = first.nestedContentList[0];
                    if (n0?.procedureObj != null) seqMt = n0.procedureObj;
                    else if (n0?.contentObj != null)
                    {
                        var mt = GetOwnerMt(n0.contentObj.transform);
                        if (mt != null) seqMt = mt.gameObject;
                    }
                }

                if (seqMt != null)
                {
                    sd.procedureObj = seqMt;
                    var mtTr = sd.procedureObj.transform;
                    GameObject outer = null;
                    if (mtTr != null)
                    {
                        try { if (mtTr.childCount > 1) outer = mtTr.GetChild(1).gameObject; }
                        catch (Exception) { outer = null; }

                        if (outer == null)
                        {
                            foreach (Transform t in mtTr.GetComponentsInChildren<Transform>(true))
                            {
                                var n = t.name.ToLowerInvariant();
                                if (n.Contains("align") || n.Contains("alignment"))
                                { outer = t.gameObject; break; }
                            }
                        }
                    }
                    if (outer != null) sd.outerLineObj = outer;
                }
            }
        }
        EditorUtility.SetDirty(dataSource);
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  DupLog  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static void DupLog(string msg) => Debug.Log(msg);

    // ═════════════════════════════════════════════════════════════════════════
    //  ProcessStepList  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static int ProcessStepList(
        int sequenceId,
        List<SequenceModule.SequenceStepsData> steps,
        bool isInstall,
        Dictionary<string, Transform> mtMap,
        Dictionary<int, SequenceProperty> propById,
        SequenceDataSource dataSource)
    {
        if (steps == null) return 0;
        int cnt = 0;
        string lastTopMtName = null;

        for (int k = 0; k < steps.Count; k++)
        {
            var step = steps[k];
            if (!step.isNestedStep)
            {
                var rawName     = step.stepURl?.Trim();
                var effectiveName = string.IsNullOrEmpty(rawName) ? lastTopMtName : rawName;
                if (!string.IsNullOrEmpty(rawName)) lastTopMtName = rawName;

                if (!string.IsNullOrEmpty(effectiveName) && mtMap.TryGetValue(effectiveName, out var mt))
                {
                    if (StitchSingleStep(sequenceId, isInstall, k, false, 0, mt, propById, dataSource))
                    {
                        _touchedVariants.Add(VarKey(sequenceId, isInstall));
                        cnt++;
                    }
                }
                else if (Verbose)
                {
                    if (string.IsNullOrEmpty(rawName) && string.IsNullOrEmpty(effectiveName))
                        Debug.LogWarning($"[DataStitch] No MT specified for seq {sequenceId} {(isInstall ? "Install" : "Remove")} step {k} and no previous MT to inherit.");
                    else
                        Debug.LogWarning($"[DataStitch] MT not found for seq {sequenceId} {(isInstall ? "Install" : "Remove")} step {k} -> '{effectiveName}'. Known MTs: {string.Join(", ", mtMap.Keys.Take(10))}...");
                }
            }
            else
            {
                if (step.nestedStepList == null) continue;

                var parentMtName  = step.stepURl?.Trim();
                var firstNestedMt = step.nestedStepList
                    .Select(n => n?.stepURl?.Trim())
                    .FirstOrDefault(n => !string.IsNullOrEmpty(n));
                string lastNestedMtName = !string.IsNullOrEmpty(parentMtName)
                    ? parentMtName
                    : (!string.IsNullOrEmpty(firstNestedMt) ? firstNestedMt : lastTopMtName);

                for (int d = 0; d < step.nestedStepList.Count; d++)
                {
                    var nested        = step.nestedStepList[d];
                    var rawName       = nested.stepURl?.Trim();
                    var effectiveName = string.IsNullOrEmpty(rawName) ? lastNestedMtName : rawName;
                    if (!string.IsNullOrEmpty(effectiveName)) lastNestedMtName = effectiveName;

                    if (!string.IsNullOrEmpty(effectiveName) && mtMap.TryGetValue(effectiveName, out var mt))
                    {
                        if (StitchSingleStep(sequenceId, isInstall, k, true, d, mt, propById, dataSource))
                        {
                            _touchedVariants.Add(VarKey(sequenceId, isInstall));
                            cnt++;
                        }
                    }
                    else if (Verbose)
                    {
                        if (string.IsNullOrEmpty(rawName) && string.IsNullOrEmpty(effectiveName))
                            Debug.LogWarning($"[DataStitch] No MT specified for seq {sequenceId} {(isInstall ? "Install" : "Remove")} step {k}:{d} and no previous MT to inherit.");
                        else
                            Debug.LogWarning($"[DataStitch] MT not found for seq {sequenceId} {(isInstall ? "Install" : "Remove")} step {k}:{d} -> '{effectiveName}'. Known MTs: {string.Join(", ", mtMap.Keys.Take(10))}...");
                    }
                }
                if (!string.IsNullOrEmpty(lastNestedMtName))
                    lastTopMtName = lastNestedMtName;
            }
        }
        return cnt;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  CollectMTs  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static Dictionary<string, Transform> CollectMTs()
    {
        var dict = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            foreach (var tr in root.GetComponentsInChildren<Transform>(true))
            {
                var key = (tr.name ?? string.Empty).Trim();
                if (key.IndexOf("MT", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!dict.ContainsKey(key)) dict.Add(key, tr);
            }
        }
        return dict;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  StitchSingleStep  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private static bool StitchSingleStep(
        int sequenceId,
        bool isInstall,
        int stepIndex,
        bool isNested,
        int nestedIndex,
        Transform mt,
        Dictionary<int, SequenceProperty> propById,
        SequenceDataSource dataSource)
    {
        propById.TryGetValue(sequenceId, out var sourceProp);
        if (sourceProp == null)
        {
            var any = Resources.FindObjectsOfTypeAll<SequenceProperty>()
                .FirstOrDefault(sp => sp != null && sp.sequenceID == sequenceId
                                   && sp.gameObject != null
                                   && sp.gameObject.scene.IsValid()
                                   && !EditorUtility.IsPersistent(sp));
            if (any != null) sourceProp = any;
        }

        var allForId = dataSource.sequenceList.Where(s => s.sequenceID == sequenceId).ToList();
        var seqData  = allForId.FirstOrDefault(s =>
            (isInstall  && s.sequenceName.ToString().StartsWith("Install")) ||
            (!isInstall && s.sequenceName.ToString().StartsWith("Remove")));

        if (seqData == null)
        {
            Debug.LogWarning($"[DataStitch] SequenceData not found for ID {sequenceId} (isInstall={isInstall}).");
            return false;
        }

        _touchedSeqDatas.Add(seqData);
        var otherVariant = allForId.FirstOrDefault(s => !ReferenceEquals(s, seqData));

        EnsureSequenceBindingsCleared(seqData, dataSource);

        var snapshot      = SnapshotSequenceBindings(seqData);
        SeqSnapshot otherSnapshot = null;
        if (otherVariant != null) otherSnapshot = SnapshotSequenceBindings(otherVariant);

        // ── Reuse or duplicate SequenceProperty ──────────────────────────────
        SequenceProperty dupProp = null;
        GameObject       dupGO   = null;
        bool canMerge = false;

        var existingUnderMt = mt.GetComponentsInChildren<SequenceProperty>(true)
                                .FirstOrDefault(sp => sp.sequenceID == sequenceId);
        if (existingUnderMt != null)
        {
            dupProp  = existingUnderMt;
            dupGO    = existingUnderMt.gameObject;
            canMerge = true;
            DupLog($"Reusing existing SequenceProperty '{dupGO.name}' under MT '{mt.name}' for SequenceID {sequenceId}.");
        }
        else if (sourceProp != null)
        {
            var prefab = PrefabUtility.GetCorrespondingObjectFromSource(sourceProp.gameObject);
            if (prefab != null)
            {
                dupGO = PrefabUtility.InstantiatePrefab(prefab, mt) as GameObject;
                if (dupGO != null)
                {
                    dupGO.name = sourceProp.name;
                    Undo.RegisterCreatedObjectUndo(dupGO, "Instantiate SequenceProperty prefab for MT Stitch");
                }
            }
            else
            {
                dupGO = GameObject.Instantiate(sourceProp.gameObject);
                if (dupGO != null)
                {
                    dupGO.name = sourceProp.name;
                    Undo.RegisterCreatedObjectUndo(dupGO, "Duplicate SequenceProperty for MT Stitch");
                    dupGO.transform.SetParent(mt, true);
                }
            }

            dupProp = dupGO != null ? dupGO.GetComponent<SequenceProperty>() : null;
            if (dupProp == null && dupGO != null)
            {
                dupProp = dupGO.AddComponent<SequenceProperty>();
                dupProp.sequenceID = sourceProp.sequenceID;
            }
            if (dupProp != null)
            {
                canMerge = true;
                DupLog($"Copied Sequence '{dupGO.name}' (prefab={(prefab != null).ToString().ToLower()}) under MT '{mt.name}' for SequenceID {sequenceId}.");
            }
        }
        else
        {
            var assetCandidates = Resources.FindObjectsOfTypeAll<SequenceProperty>()
                .Where(sp => sp != null && sp.sequenceID == sequenceId
                          && sp.gameObject != null
                          && EditorUtility.IsPersistent(sp))
                .Select(sp => PrefabUtility.GetCorrespondingObjectFromSource(sp.gameObject))
                .Where(go => go != null)
                .Distinct()
                .ToList();

            if (assetCandidates.Count > 0)
            {
                var prefab = assetCandidates[0];
                dupGO = PrefabUtility.InstantiatePrefab(prefab, mt) as GameObject;
                if (dupGO != null)
                {
                    Undo.RegisterCreatedObjectUndo(dupGO, "Instantiate SequenceProperty prefab for MT Stitch");
                    dupProp            = dupGO.GetComponent<SequenceProperty>() ?? dupGO.AddComponent<SequenceProperty>();
                    dupProp.sequenceID = sequenceId;
                    canMerge           = true;
                    DupLog($"Instantiated Sequence prefab '{dupGO.name}' under MT '{mt.name}' for SequenceID {sequenceId}.");
                }
            }
            if (!canMerge)
            {
                Debug.LogWarning($"[DataStitch] No SequenceProperty template found for SequenceID {sequenceId}. Cannot copy sequence GameObject; applying direct field updates only.");
            }
        }

        if (canMerge && dupProp != null)
        {
            try { dupProp.MergeSpecificSequence(); }
            catch (Exception ex)
            {
                Debug.LogWarning($"[DataStitch] MergeSpecificSequence threw for SequenceID {sequenceId} under MT '{mt.name}': {ex.Message}. Proceeding with direct field updates.");
            }
        }

        // ── Restore non-target bindings ───────────────────────────────────────
        if (otherVariant != null && otherSnapshot != null)
            RestoreAllBindingsExceptTarget(otherVariant, otherSnapshot, false, -1, -1, dataSource);
        RestoreAllBindingsExceptTarget(seqData, snapshot, isNested, stepIndex, nestedIndex, dataSource);

        // ── Assign procedureObj ───────────────────────────────────────────────
        try
        {
            if (!isNested)
            {
                if (seqData.contentList != null && stepIndex >= 0 && stepIndex < seqData.contentList.Count)
                {
                    var c = seqData.contentList[stepIndex];
                    if (c != null) c.procedureObj = mt.gameObject;
                }
            }
            else
            {
                if (seqData.contentList != null && stepIndex >= 0 && stepIndex < seqData.contentList.Count)
                {
                    var c = seqData.contentList[stepIndex];
                    if (c?.nestedContentList != null && nestedIndex >= 0 && nestedIndex < c.nestedContentList.Count)
                    {
                        var n = c.nestedContentList[nestedIndex];
                        if (n != null) n.procedureObj = mt.gameObject;
                    }
                }
            }
            EditorUtility.SetDirty(dataSource);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[DataStitch] Failed to set procedureObj for SequenceID {sequenceId} step {stepIndex}:{nestedIndex}: {e.Message}");
        }

        Debug.Log($"[DataStitch] Stitched {(isNested ? $"nested {stepIndex}:{nestedIndex}" : $"step {stepIndex}")} for SequenceID {sequenceId} under MT '{mt.name}'.");
        return true;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Snapshot helpers  (unchanged)
    // ═════════════════════════════════════════════════════════════════════════

    private class SeqSnapshot
    {
        public List<GameObject>        contentObjs;
        public List<List<GameObject>>  nestedObjs;
        public GameObject              seqProcedureObj;
        public GameObject              seqOuterLineObj;
    }

    private static SeqSnapshot SnapshotSequenceBindings(SequenceData seq)
    {
        var snap = new SeqSnapshot
        {
            contentObjs = new List<GameObject>(),
            nestedObjs  = new List<List<GameObject>>()
        };

        if (seq.contentList != null)
        {
            foreach (var c in seq.contentList)
            {
                snap.contentObjs.Add(c?.contentObj);
                if (c?.nestedContentList != null)
                {
                    var lst = new List<GameObject>();
                    foreach (var n in c.nestedContentList) lst.Add(n?.contentObj);
                    snap.nestedObjs.Add(lst);
                }
                else
                {
                    snap.nestedObjs.Add(null);
                }
            }
        }
        snap.seqProcedureObj = seq.procedureObj;
        snap.seqOuterLineObj = seq.outerLineObj;
        return snap;
    }

    private static void RestoreAllBindingsExceptTarget(
        SequenceData seq,
        SeqSnapshot snap,
        bool isNested,
        int stepIndex,
        int nestedIndex,
        UnityEngine.Object owner)
    {
        if (seq.contentList == null) return;
        for (int i = 0; i < seq.contentList.Count; i++)
        {
            var c           = seq.contentList[i];
            bool restoreAll = stepIndex < 0;
            bool isTargetParent = (!isNested && i == stepIndex);
            if (restoreAll || !isTargetParent)
                c.contentObj = (i < snap.contentObjs.Count) ? snap.contentObjs[i] : c.contentObj;

            if (c.nestedContentList == null) continue;
            var prevNested = (i < snap.nestedObjs.Count) ? snap.nestedObjs[i] : null;
            if (prevNested == null) continue;

            for (int d = 0; d < c.nestedContentList.Count; d++)
            {
                bool isTargetNested = (isNested && i == stepIndex && d == nestedIndex);
                if (restoreAll || !isTargetNested)
                    c.nestedContentList[d].contentObj = (d < prevNested.Count) ? prevNested[d] : c.nestedContentList[d].contentObj;
            }
            if (!restoreAll && isNested && i == stepIndex)
                c.contentObj = (i < snap.contentObjs.Count) ? snap.contentObjs[i] : c.contentObj;
        }
        seq.procedureObj = snap.seqProcedureObj;
        seq.outerLineObj = snap.seqOuterLineObj;
        if (owner != null) EditorUtility.SetDirty(owner);
    }
}
