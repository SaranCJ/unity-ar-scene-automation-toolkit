using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tops up an existing SequenceDataSource from an Excel sheet: it creates only the sequences the
/// sheet declares that the data source does not have yet, then stitches the scene objects for
/// them. Entries that already exist are never rebuilt, so the references already merged into the
/// data source survive. Use "Create Sequence" in the MultiLanguage Editor for a full build.
/// </summary>
public class MissingSequenceDataStitch : EditorWindow
{
    private const string SequenceSheetName = "01_English_Sequences";

    // MultiLanguageEditor.LoadData() owns the Excel layout, so the parse is delegated to it
    // instead of being duplicated here. Both helpers are cached and deliberately never destroyed:
    // MultiLanguageEditor.OnDestroy() resets the shared static state and closes the Excel /
    // ApplyChanges helper windows.
    private static MultiLanguageEditor _parser;
    private static ExcelFileReaderWindow _reader;

    // -- Excel selection ------------------------------------------------------
    private string[] _excelPaths = new string[0];
    private string[] _excelNames = new string[0];
    private int _selectedExcelIndex;

    // -- Parsed Excel ---------------------------------------------------------
    private List<SequenceModule.ModelData> _products;
    private string[] _modelNames = new string[0];
    private int _selectedModelIndex;
    private List<SequenceModule.ProcedureSequenceData> _excelSequences;
    private string _loadedExcelPath;

    // -- Scan result ----------------------------------------------------------
    private readonly List<VariantEntry> _missing = new List<VariantEntry>();
    private readonly List<string> _conflicts = new List<string>();
    private readonly List<string> _extras = new List<string>();
    private bool _hasScanned;
    private int _presentCount;

    private bool _stitchAfterCreate = true;
    private Vector2 _scroll;

    // Buttons only queue their action; it runs at the end of OnGUI, outside every layout group,
    // so the control count cannot change halfway through a layout pass.
    private enum PendingAction { None, Refresh, Load, ModelChange, Scan, Create }
    private PendingAction _pending;
    private string _pendingExcelPath;
    private int _pendingModelIndex;

    /// <summary>One Remove or Install variant of one Excel sequence.</summary>
    private class VariantEntry
    {
        public SequenceModule.ProcedureSequenceData excel;
        public SequenceNames enumName;
        public bool isInstall;
        public int stepCount;
        public bool hasHolder;
        public bool selected = true;
    }

    [MenuItem("Automate_/Missing Sequence DataStitch (From Excel)", false, 48)]
    private static void ShowWindow()
    {
        MissingSequenceDataStitch win = GetWindow<MissingSequenceDataStitch>("Missing Seq DataStitch");
        win.minSize = new Vector2(700, 480);
        win.RefreshExcelList();
    }

    private static MultiLanguageEditor Parser
    {
        get
        {
            if (_parser == null)
            {
                _parser = CreateInstance<MultiLanguageEditor>();
                _parser.hideFlags = HideFlags.HideAndDontSave;
            }
            return _parser;
        }
    }

    private static ExcelFileReaderWindow Reader
    {
        get
        {
            if (_reader == null)
            {
                _reader = CreateInstance<ExcelFileReaderWindow>();
                _reader.hideFlags = HideFlags.HideAndDontSave;
            }
            return _reader;
        }
    }

    private void OnEnable()
    {
        RefreshExcelList();
    }

    // =========================================================================
    //  GUI
    // =========================================================================

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "Reads an Excel sheet and adds ONLY the sequence IDs that the scene's SequenceDataSource is " +
            "missing. Existing sequences are left exactly as they are.",
            MessageType.Info);

        DrawExcelSection();

        if (_excelSequences != null)
        {
            EditorGUILayout.Space();
            DrawModelSection();

            EditorGUILayout.Space();
            if (GUILayout.Button("Scan For Missing Sequence IDs", GUILayout.Height(28)))
            {
                _pending = PendingAction.Scan;
            }

            if (_hasScanned)
            {
                EditorGUILayout.Space();
                DrawResults();
            }
        }

        RunPendingAction();
    }

    private void RunPendingAction()
    {
        PendingAction action = _pending;
        _pending = PendingAction.None;

        switch (action)
        {
            case PendingAction.Refresh:
                RefreshExcelList();
                break;
            case PendingAction.Load:
                LoadExcel(_pendingExcelPath);
                break;
            case PendingAction.ModelChange:
                _selectedModelIndex = Mathf.Clamp(_pendingModelIndex, 0, _products.Count - 1);
                _excelSequences = _products[_selectedModelIndex].sequenceList ?? new List<SequenceModule.ProcedureSequenceData>();
                _hasScanned = false;
                break;
            case PendingAction.Scan:
                Scan();
                break;
            case PendingAction.Create:
                CreateSelected();
                break;
            default:
                return;
        }

        Repaint();
    }

    private void DrawExcelSection()
    {
        EditorGUILayout.BeginVertical("box");
        GUILayout.Label("Excel", EditorStyles.boldLabel);

        EditorGUILayout.BeginHorizontal();
        if (_excelNames.Length > 0)
        {
            _selectedExcelIndex = EditorGUILayout.Popup("Excel In Resources", _selectedExcelIndex, _excelNames);
        }
        else
        {
            EditorGUILayout.LabelField("No .xlsx found under Assets/Resources.");
        }

        if (GUILayout.Button("Refresh", GUILayout.Width(70)))
        {
            _pending = PendingAction.Refresh;
        }
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Browse...", GUILayout.Width(90)))
        {
            string picked = EditorUtility.OpenFilePanel("Select Excel File", Application.dataPath, "xlsx");
            if (!string.IsNullOrEmpty(picked))
            {
                _pendingExcelPath = picked;
                _pending = PendingAction.Load;
            }
        }

        EditorGUI.BeginDisabledGroup(_excelPaths.Length == 0);
        if (GUILayout.Button("Read Selected Excel File"))
        {
            _pendingExcelPath = _excelPaths[Mathf.Clamp(_selectedExcelIndex, 0, _excelPaths.Length - 1)];
            _pending = PendingAction.Load;
        }
        EditorGUI.EndDisabledGroup();
        EditorGUILayout.EndHorizontal();

        if (!string.IsNullOrEmpty(_loadedExcelPath))
        {
            EditorGUILayout.LabelField("Loaded", _loadedExcelPath, EditorStyles.miniLabel);
        }

        EditorGUILayout.EndVertical();
    }

    private void DrawModelSection()
    {
        EditorGUILayout.BeginVertical("box");
        GUILayout.Label("Model", EditorStyles.boldLabel);

        int newIndex = EditorGUILayout.Popup("Model", _selectedModelIndex, _modelNames);
        if (newIndex != _selectedModelIndex)
        {
            _pendingModelIndex = newIndex;
            _pending = PendingAction.ModelChange;
        }

        EditorGUILayout.LabelField("Sequences in sheet", _excelSequences.Count.ToString());
        EditorGUILayout.EndVertical();
    }

    private void DrawResults()
    {
        EditorGUILayout.BeginVertical("box");
        GUILayout.Label("Result", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Already in SequenceDataSource : " + _presentCount);
        EditorGUILayout.LabelField("Missing (can be created)      : " + _missing.Count);

        if (_missing.Count == 0)
        {
            EditorGUILayout.HelpBox("The SequenceDataSource already covers every sequence ID in this sheet.", MessageType.Info);
        }
        else
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Select All", GUILayout.Width(90)))
            {
                foreach (VariantEntry e in _missing) e.selected = true;
            }
            if (GUILayout.Button("Deselect All", GUILayout.Width(90)))
            {
                foreach (VariantEntry e in _missing) e.selected = false;
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.LabelField(_missing.Count(e => e.selected) + " / " + _missing.Count + " selected", GUILayout.Width(130));
            EditorGUILayout.EndHorizontal();

            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.MinHeight(150));
            foreach (VariantEntry entry in _missing)
            {
                EditorGUILayout.BeginHorizontal();
                entry.selected = EditorGUILayout.Toggle(entry.selected, GUILayout.Width(18));
                EditorGUILayout.LabelField(
                    "SeqID " + entry.excel.sequenceId + "  [" + (entry.isInstall ? "Install" : "Remove") + "]  " + entry.enumName,
                    GUILayout.Width(300));
                EditorGUILayout.LabelField(entry.stepCount + " step(s)", GUILayout.Width(70));
                EditorGUILayout.LabelField(entry.hasHolder ? "holder found" : "no holder in scene", GUILayout.Width(130));
                EditorGUILayout.LabelField(entry.excel.sequneceName);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();

            _stitchAfterCreate = EditorGUILayout.ToggleLeft(
                "Stitch scene objects after creating (the same merge as \"Merge Data\", limited to the new IDs)",
                _stitchAfterCreate);

            EditorGUI.BeginDisabledGroup(_missing.All(e => !e.selected));
            if (GUILayout.Button("Create Missing Sequences" + (_stitchAfterCreate ? " + DataStitch" : ""), GUILayout.Height(30)))
            {
                _pending = PendingAction.Create;
            }
            EditorGUI.EndDisabledGroup();
        }

        if (_conflicts.Count > 0)
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Skipped - the SequenceNames enum these IDs map to is already used by a different sequence ID:\n\n" +
                string.Join("\n", _conflicts.ToArray()),
                MessageType.Warning);
        }

        if (_extras.Count > 0)
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "In the SequenceDataSource but not in this sheet (nothing was removed):\n\n" +
                string.Join("\n", _extras.ToArray()),
                MessageType.None);
        }

        EditorGUILayout.EndVertical();
    }

    // =========================================================================
    //  Excel loading
    // =========================================================================

    private void RefreshExcelList()
    {
        string resourcesDirectory = Path.Combine(Application.dataPath, "Resources");

        if (!Directory.Exists(resourcesDirectory))
        {
            _excelPaths = new string[0];
            _excelNames = new string[0];
            return;
        }

        _excelPaths = Directory.GetFiles(resourcesDirectory, "*.xlsx", SearchOption.AllDirectories)
            .Where(p => !Path.GetFileName(p).StartsWith("~"))
            .OrderBy(p => p)
            .ToArray();

        _excelNames = _excelPaths.Select(Path.GetFileNameWithoutExtension).ToArray();
        _selectedExcelIndex = Mathf.Clamp(_selectedExcelIndex, 0, Mathf.Max(0, _excelPaths.Length - 1));
    }

    private void LoadExcel(string filePath)
    {
        _hasScanned = false;
        _excelSequences = null;
        _products = null;
        _loadedExcelPath = null;

        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            Debug.LogError("[MissingSeqStitch] Could not find file: " + filePath);
            return;
        }

        IWorkbook workbook;
        try
        {
            using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                workbook = new XSSFWorkbook(stream);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[MissingSeqStitch] Failed to read Excel file: " + e.Message);
            return;
        }

        if (workbook.GetSheet(SequenceSheetName) == null)
        {
            Debug.LogError("[MissingSeqStitch] Sheet '" + SequenceSheetName + "' not found in " + Path.GetFileName(filePath) + ".");
            return;
        }

        // Same hand-off the Excel File Reader window makes before MultiLanguageEditor.LoadData().
        ExcelFileReaderWindow.workbook = workbook;
        MultiLanguageEditor.sequenceCount = 0;
        MultiLanguageEditor.procedureCount = 0;
        MultiLanguageEditor.modelCount = 0;

        try
        {
            Reader.ReadSeqenceCount(workbook);
        }
        catch (Exception e)
        {
            Debug.LogError("[MissingSeqStitch] Failed to read the sequence sheet header: " + e.Message);
            return;
        }

        try
        {
            Reader.ReadProcedureCount(workbook);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MissingSeqStitch] Procedure sheet could not be read (sequences are unaffected): " + e.Message);
        }

        if (ExcelFileReaderWindow.modelName == null || ExcelFileReaderWindow.modelName.Count == 0)
        {
            Debug.LogError("[MissingSeqStitch] No 'Model Numbers' row found in the sequence sheet.");
            return;
        }

        if (MultiLanguageEditor.sequenceCount <= 0)
        {
            Debug.LogError("[MissingSeqStitch] No sequences found in the sheet (no 'TagName' rows).");
            return;
        }

        MultiLanguageEditor.modelList = ExcelFileReaderWindow.modelName.ToArray();

        // LoadData() indexes its own hard-coded model list with containerLoadNum; keep it on the
        // first entry and restore whatever the MultiLanguage Editor window had selected.
        int previousContainer = MultiLanguageEditor.containerLoadNum;
        string previousSelectedModel = SceneDuplicator.selectedModelName;
        MultiLanguageEditor.containerLoadNum = 0;

        try
        {
            Parser.LoadData();
        }
        catch (Exception e)
        {
            Debug.LogError("[MissingSeqStitch] Excel parse failed: " + e);
            return;
        }
        finally
        {
            MultiLanguageEditor.containerLoadNum = previousContainer;
            SceneDuplicator.selectedModelName = previousSelectedModel;
        }

        SequenceModule.LanguageSelectionData language =
            MultiLanguageEditor.staticModuleData != null && MultiLanguageEditor.staticModuleData.languageList != null
                ? MultiLanguageEditor.staticModuleData.languageList.FirstOrDefault()
                : null;

        List<SequenceModule.ModelData> products =
            language != null && language.moduleData != null ? language.moduleData.productList : null;

        if (products == null || products.Count == 0)
        {
            Debug.LogError("[MissingSeqStitch] The sheet parsed but produced no model data.");
            return;
        }

        _products = products;
        _modelNames = products.Select(p => p.modelName).ToArray();
        _selectedModelIndex = 0;
        _excelSequences = products[0].sequenceList ?? new List<SequenceModule.ProcedureSequenceData>();
        _loadedExcelPath = filePath;

        Debug.Log("[MissingSeqStitch] Loaded " + Path.GetFileName(filePath) + " - " + _excelSequences.Count +
                  " sequence(s) for model '" + _modelNames[0] + "'.");
    }

    // =========================================================================
    //  Scan
    // =========================================================================

    private void Scan()
    {
        _missing.Clear();
        _conflicts.Clear();
        _extras.Clear();
        _presentCount = 0;
        _hasScanned = false;

        SequenceDataSource dataSource = FindObjectOfType<SequenceDataSource>();
        if (dataSource == null)
        {
            EditorUtility.DisplayDialog("Missing Sequence DataStitch",
                "No SequenceDataSource in the scene.\n\nThis tool only fills the gaps in an existing one - use " +
                "\"Create Sequence\" in the MultiLanguage Editor to build it first.", "OK");
            return;
        }

        List<SequenceData> sequenceList = dataSource.sequenceList ?? new List<SequenceData>();
        HashSet<int> holderIds = new HashSet<int>(SceneSequenceProperties().Select(p => p.sequenceID));

        foreach (SequenceModule.ProcedureSequenceData excel in _excelSequences)
        {
            CollectVariant(excel, false, sequenceList, holderIds);
            CollectVariant(excel, true, sequenceList, holderIds);
        }

        HashSet<int> excelIds = new HashSet<int>(_excelSequences.Select(s => s.sequenceId));
        foreach (SequenceData existing in sequenceList)
        {
            if (existing != null && !excelIds.Contains(existing.sequenceID))
            {
                _extras.Add("SeqID " + existing.sequenceID + "  " + existing.sequenceName + "  (" + existing.sequenceNameVal + ")");
            }
        }

        _hasScanned = true;

        Debug.Log("[MissingSeqStitch] Scan complete on '" + dataSource.name + "': " + _presentCount + " present, " +
                  _missing.Count + " missing, " + _conflicts.Count + " conflict(s), " + _extras.Count + " not in sheet.");
    }

    private void CollectVariant(SequenceModule.ProcedureSequenceData excel, bool isInstall,
                                List<SequenceData> sequenceList, HashSet<int> holderIds)
    {
        SequenceNames enumName = Parser.GetSequenceEnumType(excel.sequenceId, isInstall);
        List<SequenceData> sameName = sequenceList.Where(s => s != null && s.sequenceName == enumName).ToList();

        if (sameName.Count > 0)
        {
            if (sameName.Any(s => s.sequenceID == excel.sequenceId))
            {
                _presentCount++;
            }
            else
            {
                _conflicts.Add("SeqID " + excel.sequenceId + " [" + (isInstall ? "Install" : "Remove") + "] '" +
                               excel.sequneceName + "' maps to " + enumName + ", already used by SeqID " +
                               string.Join(", ", sameName.Select(s => s.sequenceID.ToString()).ToArray()) + ".");
            }
            return;
        }

        List<SequenceModule.SequenceStepsData> stepList = isInstall ? excel.installStepList : excel.removeStepList;

        _missing.Add(new VariantEntry
        {
            excel = excel,
            enumName = enumName,
            isInstall = isInstall,
            stepCount = excel.isOptional_Sequence
                ? (excel.optionSequenceIDList != null ? excel.optionSequenceIDList.Count : 0)
                : (stepList != null ? stepList.Count : 0),
            hasHolder = holderIds.Contains(excel.sequenceId)
        });
    }

    // =========================================================================
    //  Create + stitch
    // =========================================================================

    private void CreateSelected()
    {
        SequenceDataSource dataSource = FindObjectOfType<SequenceDataSource>();
        if (dataSource == null)
        {
            Debug.LogError("[MissingSeqStitch] SequenceDataSource disappeared from the scene.");
            return;
        }

        List<VariantEntry> selected = _missing.Where(e => e.selected).ToList();
        if (selected.Count == 0) return;

        Undo.RecordObject(dataSource, "Create Missing Sequences");

        if (dataSource.sequenceList == null)
        {
            dataSource.sequenceList = new List<SequenceData>();
        }

        List<int> createdIds = new List<int>();

        foreach (VariantEntry entry in selected)
        {
            dataSource.sequenceList.Add(BuildSequenceData(entry, dataSource));

            if (!createdIds.Contains(entry.excel.sequenceId))
            {
                createdIds.Add(entry.excel.sequenceId);
            }

            Debug.Log("[MissingSeqStitch] Created " + entry.enumName + " (SeqID " + entry.excel.sequenceId + ", " +
                      (entry.isInstall ? "Install" : "Remove") + ") - " + entry.excel.sequneceName);
        }

        EditorUtility.SetDirty(dataSource);

        int stitched = 0;
        if (_stitchAfterCreate)
        {
            stitched = StitchSequenceIds(createdIds);
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

        Debug.Log("[MissingSeqStitch] Added " + selected.Count + " sequence entry(s) covering " + createdIds.Count +
                  " sequence ID(s)" + (_stitchAfterCreate ? ", stitched " + stitched + " holder(s)." : "."));

        EditorUtility.DisplayDialog("Missing Sequence DataStitch",
            "Added " + selected.Count + " sequence entry(s) for " + createdIds.Count + " sequence ID(s)." +
            (_stitchAfterCreate ? "\nStitched " + stitched + " SequenceProperty holder(s)." : ""), "OK");

        Scan();
    }

    /// <summary>
    /// Mirrors the "new sequence" branch of MultiLanguageEditor.CreateSequence() so a topped-up
    /// entry is built exactly the way a full rebuild would have built it.
    /// </summary>
    private SequenceData BuildSequenceData(VariantEntry entry, SequenceDataSource dataSource)
    {
        SequenceModule.ProcedureSequenceData excel = entry.excel;

        SequenceData sequence = new SequenceData();
        sequence.sequenceName = entry.enumName;
        sequence.sequenceID = excel.sequenceId;
        sequence.sequenceNameVal = excel.sequneceName;
        sequence.tagVal = excel.tagName;

        if (excel.isTxtOption)
        {
            sequence.isTxtOption = true;
            sequence.isOptionsSequenceAvailable = true;
        }

        if (!excel.isOptional_Sequence)
        {
            List<SequenceModule.SequenceStepsData> stepList =
                (entry.isInstall ? excel.installStepList : excel.removeStepList) ?? new List<SequenceModule.SequenceStepsData>();

            sequence.contentList = new List<Content>();

            for (int k = 0; k < stepList.Count; k++)
            {
                SequenceModule.SequenceStepsData stepData = stepList[k];

                Content content = new Content();
                sequence.contentList.Add(content);

                content.contentClipURL = stepData.stepURl;
                content.stepTxt = stepData.stepTxt;
                content.flagTxt = stepData.flagTxt;
                content.isNestedStepsAvailable = stepData.isNestedStep;
                content.isCaustionAvailable = !String.IsNullOrEmpty(stepData.caustionTxt);

                if (!String.IsNullOrEmpty(stepData.stepName))
                {
                    content.stepsInfo = GetContentStepInfo(stepData.stepName);

                    if (content.stepsInfo.Equals(SequenceSteps.Lock))
                    {
                        content.isTag = true;

                        // for the first seq in remove, isTag should not be enabled
                        if (!entry.isInstall && IsFirstContentOfDataSource(content, dataSource))
                        {
                            content.isTag = false;
                        }

                        content.isOuterLineAvailable = true;
                    }
                }

                // for nested content
                if (stepData.isNestedStep)
                {
                    content.nestedContentList = new List<Content>();
                    List<SequenceModule.SequenceStepsData> nestedSteps =
                        stepData.nestedStepList ?? new List<SequenceModule.SequenceStepsData>();

                    for (int d = 0; d < nestedSteps.Count; d++)
                    {
                        SequenceModule.SequenceStepsData nestedStepData = nestedSteps[d];

                        Content nestedContent = new Content();
                        content.nestedContentList.Add(nestedContent);

                        nestedContent.contentClipURL = nestedStepData.stepURl;
                        nestedContent.stepTxt = nestedStepData.stepTxt;
                        nestedContent.flagTxt = nestedStepData.flagTxt;
                        nestedContent.isNestedStepsAvailable = nestedStepData.isNestedStep;
                        nestedContent.isCaustionAvailable = !String.IsNullOrEmpty(nestedStepData.caustionTxt);

                        if (!String.IsNullOrEmpty(nestedStepData.stepName))
                        {
                            nestedContent.stepsInfo = GetContentStepInfo(nestedStepData.stepName);

                            if (nestedContent.stepsInfo.Equals(SequenceSteps.Lock))
                            {
                                nestedContent.isOuterLineAvailable = true;
                                nestedContent.isTag = true;
                            }
                        }
                    }
                }
            }
        }
        else
        {
            sequence.optionsequenceList = new List<OptionsSequenceData>();
            sequence.isOptionsSequenceAvailable = true;

            List<int> optionIds = excel.optionSequenceIDList ?? new List<int>();
            List<string> optionNames = excel.optionSequenceList ?? new List<string>();

            for (int k = 0; k < optionIds.Count; k++)
            {
                OptionsSequenceData optionsSequenceData = new OptionsSequenceData();
                sequence.optionsequenceList.Add(optionsSequenceData);
                optionsSequenceData.sequenceName = Parser.GetSequenceEnumType(optionIds[k], entry.isInstall);
                optionsSequenceData.sequenceNameVal = k < optionNames.Count ? optionNames[k] : string.Empty;
            }
        }

        return sequence;
    }

    private static bool IsFirstContentOfDataSource(Content content, SequenceDataSource dataSource)
    {
        if (dataSource.sequenceList == null || dataSource.sequenceList.Count == 0) return false;

        SequenceData first = dataSource.sequenceList[0];
        if (first == null || first.contentList == null || first.contentList.Count == 0) return false;

        return ReferenceEquals(content, first.contentList[0]);
    }

    /// <summary>Copy of MultiLanguageEditor.GetContentStepInfo (private there).</summary>
    private static SequenceSteps GetContentStepInfo(string stepName)
    {
        if (stepName.Equals("Part", StringComparison.OrdinalIgnoreCase))
        {
            return SequenceSteps.Pull;
        }

        try
        {
            return (SequenceSteps)Enum.Parse(typeof(SequenceSteps), stepName);
        }
        catch
        {
            Debug.LogError("[MissingSeqStitch] inValid Step Name :" + stepName);
        }

        return 0;
    }

    private int StitchSequenceIds(List<int> sequenceIds)
    {
        int stitched = 0;
        List<SequenceProperty> holders = SceneSequenceProperties().Where(p => sequenceIds.Contains(p.sequenceID)).ToList();

        foreach (SequenceProperty holder in holders)
        {
            if (holder.transform.childCount < 2)
            {
                Debug.LogWarning("[MissingSeqStitch] '" + holder.name + "' (SeqID " + holder.sequenceID + ") needs a Remove " +
                                 "and an Install child to be stitched. Skipped.", holder);
                continue;
            }

            // MergeSpecificSequence() reads the procedure object off the parent and the outer line
            // off the parent's second child, so both have to be there.
            if (holder.transform.parent == null || holder.transform.parent.childCount < 2)
            {
                Debug.LogWarning("[MissingSeqStitch] '" + holder.name + "' (SeqID " + holder.sequenceID + ") needs a parent " +
                                 "with at least two children (procedure object + outer line) to be stitched. Skipped.", holder);
                continue;
            }

            holder.MergeSpecificSequence();
            EditorUtility.SetDirty(holder);
            stitched++;
        }

        foreach (int id in sequenceIds)
        {
            if (!holders.Any(h => h.sequenceID == id))
            {
                Debug.LogWarning("[MissingSeqStitch] No SequenceProperty holder in the scene for SeqID " + id +
                                 ". Its data was created but nothing was stitched to it.");
            }
        }

        return stitched;
    }

    private static IEnumerable<SequenceProperty> SceneSequenceProperties()
    {
        return Resources.FindObjectsOfTypeAll<SequenceProperty>()
            .Where(p => p != null && p.gameObject != null && p.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(p));
    }
}
