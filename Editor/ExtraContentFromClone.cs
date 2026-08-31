// ExtraContentFromClone.cs
// Editor tool that copies non-colliding meshes from Clone to Extra Content steps
// Place in Assets/Editor/

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;

public class ExtraContentFromClone : EditorWindow
{
    [Header("Settings")]
    [Range(0f, 1f)]
    public float minOverlapThreshold = 0.5f;
    public bool verbose = true;

    private Vector2 scrollPos;

    // Collected warnings during a run
    private readonly List<string> runWarnings = new List<string>();

    // Auto-discovered references
    private SequenceDataSource sequenceDataSource;
    private GameObject cloneRoot;
    private GameObject extraContentRoot;

    [MenuItem("Automate_/Extra Content From Clone")]
    public static void ShowWindow()
    {
        GetWindow<ExtraContentFromClone>("Extra Content From Clone");
    }

    void OnEnable()
    {
        FindSceneReferences();
    }

    void FindSceneReferences()
    {
        // Find SequenceDataSource in scene
        sequenceDataSource = Object.FindObjectOfType<SequenceDataSource>();

        // Find Source object and its children (Clone, Extra content)
        var sourceObj = GameObject.Find("Source");
        if (sourceObj != null)
        {
            cloneRoot = sourceObj.transform.Find("Clone")?.gameObject;
            extraContentRoot = sourceObj.transform.Find("Extra content")?.gameObject;
        }

        if (sequenceDataSource == null)
            Debug.LogWarning("[ExtraContentFromClone] SequenceDataSource not found in scene.");
        if (cloneRoot == null)
            Debug.LogWarning("[ExtraContentFromClone] Clone root not found under 'Source'.");
        if (extraContentRoot == null)
            Debug.LogWarning("[ExtraContentFromClone] Extra content root not found under 'Source'.");
    }

    void OnGUI()
    {
        scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

        EditorGUILayout.LabelField("Extra Content From Clone", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        // Show discovered references (read-only)
        EditorGUILayout.LabelField("Auto-Discovered References", EditorStyles.boldLabel);
        EditorGUI.BeginDisabledGroup(true);
        EditorGUILayout.ObjectField("Sequence Data Source", sequenceDataSource, typeof(SequenceDataSource), true);
        EditorGUILayout.ObjectField("Clone Root", cloneRoot, typeof(GameObject), true);
        EditorGUILayout.ObjectField("Extra Content Root", extraContentRoot, typeof(GameObject), true);
        EditorGUI.EndDisabledGroup();

        if (GUILayout.Button("Refresh References", GUILayout.Height(20)))
        {
            FindSceneReferences();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Settings", EditorStyles.boldLabel);
        minOverlapThreshold = EditorGUILayout.Slider("Min Overlap Threshold", minOverlapThreshold, 0f, 1f);
        verbose = EditorGUILayout.Toggle("Verbose Logging", verbose);

        EditorGUILayout.Space();

        bool refsValid = sequenceDataSource != null && cloneRoot != null && extraContentRoot != null;
        EditorGUI.BeginDisabledGroup(!refsValid);
        
        if (GUILayout.Button("Process All Sequences", GUILayout.Height(30)))
        {
            ProcessAllSequences();
        }

        EditorGUILayout.Space();

        // Show selected object info (support multiple selections)
        string selectedInfo = "None";
        int validSelectionCount = 0;
        List<GameObject> validSelectedObjects = new List<GameObject>();
        
        if (Selection.gameObjects != null && Selection.gameObjects.Length > 0)
        {
            foreach (var go in Selection.gameObjects)
            {
                var seqProp = go.GetComponent<SequenceProperty>();
                if (seqProp != null)
                {
                    validSelectedObjects.Add(go);
                }
            }
            validSelectionCount = validSelectedObjects.Count;
            
            if (validSelectionCount > 0)
            {
                if (validSelectionCount == 1)
                {
                    var seqProp = validSelectedObjects[0].GetComponent<SequenceProperty>();
                    selectedInfo = $"{validSelectedObjects[0].name} (Sequence ID: {seqProp.sequenceID})";
                }
                else
                {
                    selectedInfo = $"{validSelectionCount} AR Components selected";
                }
            }
            else
            {
                selectedInfo = $"{Selection.gameObjects.Length} object(s) selected (No SequenceProperty)";
            }
        }
        EditorGUILayout.LabelField("Selected:", selectedInfo);

        EditorGUI.BeginDisabledGroup(validSelectionCount == 0);
        string buttonText = validSelectionCount > 1 
            ? $"Process {validSelectionCount} Selected AR Components" 
            : "Process Selected AR Component";
        if (GUILayout.Button(buttonText, GUILayout.Height(25)))
        {
            ProcessSelectedARComponents(validSelectedObjects);
        }
        EditorGUI.EndDisabledGroup();

        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "How it works:\n" +
            "1. Select one or more AR Components (with SequenceProperty) to process\n" +
            "2. Or click 'Process All Sequences' to process everything\n" +
            "3. For each step, non-colliding Clone meshes are copied to Extra Content\n" +
            "4. If Clone is a prefab, copies full prefab and disables only colliding meshes\n" +
            "Note: Sequence ID has priority over Hide Sequence ID when matching clones.",
            MessageType.Info);

        EditorGUILayout.EndScrollView();
    }

    void ProcessAllSequences()
    {
        if (sequenceDataSource == null || cloneRoot == null || extraContentRoot == null)
        {
            EditorUtility.DisplayDialog("Missing References", "Could not find required scene references. Click 'Refresh References'.", "OK");
            return;
        }

        runWarnings.Clear();

        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Extra Content From Clone (All Sequences)");

        int processedSequences = 0;
        int totalCopied = 0;

        // Get all CloneHideHolderHandler components under Clone root
        var cloneHandlers = cloneRoot.GetComponentsInChildren<CloneHideHolderHandler>(true);
        var handlerBySequenceId = new Dictionary<int, CloneHideHolderHandler>();
        
        // FIRST PASS: Add all handlers by their PRIMARY sequenceID (highest priority)
        foreach (var handler in cloneHandlers)
        {
            if (!handlerBySequenceId.ContainsKey(handler.sequenceID))
                handlerBySequenceId[handler.sequenceID] = handler;
        }
        
        // SECOND PASS: Add by hideSequenceID entries ONLY if not already registered
        // (hideSequenceID has lower priority than primary sequenceID)
        foreach (var handler in cloneHandlers)
        {
            if (handler.hideSequenceID != null)
            {
                foreach (var hideId in handler.hideSequenceID)
                {
                    // Only add if this ID is not already claimed by a primary sequenceID
                    if (!handlerBySequenceId.ContainsKey(hideId))
                        handlerBySequenceId[hideId] = handler;
                }
            }
        }

        // Get all SequenceProperty components under Extra Content root
        var extraContentProps = extraContentRoot.GetComponentsInChildren<SequenceProperty>(true);
        var extraContentBySequenceId = new Dictionary<int, Transform>();
        foreach (var prop in extraContentProps)
        {
            if (!extraContentBySequenceId.ContainsKey(prop.sequenceID))
                extraContentBySequenceId[prop.sequenceID] = prop.transform;
        }

        foreach (var sequenceData in sequenceDataSource.sequenceList)
        {
            if (sequenceData == null) continue;

            int seqId = sequenceData.sequenceID;

            // Find matching Clone handler
            if (!handlerBySequenceId.TryGetValue(seqId, out var cloneHandler))
            {
                if (verbose) Debug.LogWarning($"[ExtraContentFromClone] No Clone found for Sequence ID {seqId} ({sequenceData.sequenceNameVal})");
                continue;
            }

            // Find matching Extra Content folder
            if (!extraContentBySequenceId.TryGetValue(seqId, out var extraContentFolder))
            {
                if (verbose) Debug.LogWarning($"[ExtraContentFromClone] No Extra Content folder found for Sequence ID {seqId} ({sequenceData.sequenceNameVal})");
                continue;
            }

            int copied = ProcessSequence(sequenceData, cloneHandler, extraContentFolder);
            totalCopied += copied;
            processedSequences++;
        }

        Undo.CollapseUndoOperations(undoGroup);

        Debug.Log($"[ExtraContentFromClone] Processed {processedSequences} sequences, copied {totalCopied} objects.");

        ShowWarningsPopup(processedSequences, totalCopied, "Process All Sequences", ProcessAllSequences);
    }

    static bool NameContains(string value, string needle)
    {
        if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(needle)) return false;
        return value.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool IsVideoStepInfo(SequenceSteps stepsInfo)
    {
        // Avoid hard-referencing a specific enum member (e.g. SequenceSteps.Video)
        // since some projects ship this enum via precompiled assemblies.
        return NameContains(stepsInfo.ToString(), "video");
    }

    static bool FolderHasChildMatching(Transform folder, string nameNeedle)
    {
        if (folder == null) return false;
        for (int i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            if (child == null) continue;
            if (NameContains(child.name, nameNeedle))
                return true;
        }
        return false;
    }

    static bool ShouldSkipStep(Content content, GameObject stepGO, bool isInstall)
    {
        if (content == null) return false;

        bool isLockStep = content.stepsInfo.Equals(SequenceSteps.Lock) ||
                          (isInstall && stepGO != null && NameContains(stepGO.name, "lock"));

        bool isVideoStep = IsVideoStepInfo(content.stepsInfo) ||
                           (stepGO != null && NameContains(stepGO.name, "video"));

        return isLockStep || isVideoStep;
    }

    void ProcessSelectedARComponents(List<GameObject> selectedObjects)
    {
        if (selectedObjects == null || selectedObjects.Count == 0)
        {
            EditorUtility.DisplayDialog("No Selection", "Please select one or more AR Components (with SequenceProperty) in the Hierarchy.", "OK");
            return;
        }

        runWarnings.Clear();

        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Extra Content From Clone (Selected)");

        // Get all CloneHideHolderHandler components and build priority-based lookup
        var cloneHandlers = cloneRoot.GetComponentsInChildren<CloneHideHolderHandler>(true);
        var handlerBySequenceId = new Dictionary<int, CloneHideHolderHandler>();
        
        // FIRST PASS: Add all handlers by their PRIMARY sequenceID (highest priority)
        foreach (var handler in cloneHandlers)
        {
            if (!handlerBySequenceId.ContainsKey(handler.sequenceID))
                handlerBySequenceId[handler.sequenceID] = handler;
        }
        
        // SECOND PASS: Add by hideSequenceID entries ONLY if not already registered
        foreach (var handler in cloneHandlers)
        {
            if (handler.hideSequenceID != null)
            {
                foreach (var hideId in handler.hideSequenceID)
                {
                    if (!handlerBySequenceId.ContainsKey(hideId))
                        handlerBySequenceId[hideId] = handler;
                }
            }
        }

        // Get Extra Content properties lookup
        var extraContentProps = extraContentRoot.GetComponentsInChildren<SequenceProperty>(true);
        var extraContentBySequenceId = new Dictionary<int, Transform>();
        foreach (var prop in extraContentProps)
        {
            if (!extraContentBySequenceId.ContainsKey(prop.sequenceID))
                extraContentBySequenceId[prop.sequenceID] = prop.transform;
        }

        int totalCopied = 0;
        int totalSequences = 0;
        List<string> processedNames = new List<string>();

        foreach (var selectedObj in selectedObjects)
        {
            var seqProp = selectedObj.GetComponent<SequenceProperty>();
            if (seqProp == null) continue;

            int seqId = seqProp.sequenceID;
            processedNames.Add(selectedObj.name);

            // Find ALL matching SequenceData entries (both Remove and Install)
            List<SequenceData> matchingSequenceDataList = new List<SequenceData>();
            foreach (var sd in sequenceDataSource.sequenceList)
            {
                if (sd != null && sd.sequenceID == seqId)
                {
                    matchingSequenceDataList.Add(sd);
                }
            }

            if (matchingSequenceDataList.Count == 0)
            {
                Debug.LogWarning($"[ExtraContentFromClone] No SequenceData found for Sequence ID {seqId} ({selectedObj.name})");
                runWarnings.Add($"- {selectedObj.name} (ID:{seqId}) - No SequenceData found");
                continue;
            }

            // Find Clone handler using the priority-based lookup
            if (!handlerBySequenceId.TryGetValue(seqId, out var cloneHandler))
            {
                Debug.LogWarning($"[ExtraContentFromClone] No Clone found for Sequence ID {seqId} ({selectedObj.name})");
                runWarnings.Add($"- {selectedObj.name} (ID:{seqId}) - No Clone handler found");
                continue;
            }

            // Find Extra Content folder
            if (!extraContentBySequenceId.TryGetValue(seqId, out var extraContentFolder))
            {
                Debug.LogWarning($"[ExtraContentFromClone] No Extra Content folder found for Sequence ID {seqId} ({selectedObj.name})");
                runWarnings.Add($"- {selectedObj.name} (ID:{seqId}) - No Extra Content folder found");
                continue;
            }

            // Process ALL matching SequenceData entries (Remove and Install)
            int componentCopied = 0;
            foreach (var matchingSequenceData in matchingSequenceDataList)
            {
                int copied = ProcessSequence(matchingSequenceData, cloneHandler, extraContentFolder);
                componentCopied += copied;
            }
            totalCopied += componentCopied;
            totalSequences += matchingSequenceDataList.Count;
            
            Debug.Log($"[ExtraContentFromClone] Processed '{selectedObj.name}' (ID: {seqId}), copied {componentCopied} objects from {matchingSequenceDataList.Count} sequences.");
        }

        string contextName = selectedObjects.Count == 1 
            ? $"AR Component: {selectedObjects[0].name}" 
            : $"{selectedObjects.Count} AR Components";
        Debug.Log($"[ExtraContentFromClone] Completed processing {selectedObjects.Count} AR Component(s), total {totalCopied} objects copied from {totalSequences} sequences.");

        Undo.CollapseUndoOperations(undoGroup);

        ShowWarningsPopup(totalSequences, totalCopied, contextName, () => ProcessSelectedARComponents(selectedObjects));
    }

    int ProcessSequence(SequenceData sequenceData, CloneHideHolderHandler cloneHandler, Transform extraContentFolder)
    {
        if (sequenceData.contentList == null) return 0;

        int totalCopied = 0;

        // Determine Remove or Install based on sequence name
        string sequenceName = sequenceData.sequenceName.ToString();
        bool isRemove = sequenceName.StartsWith("Remove");
        bool isInstall = sequenceName.StartsWith("Install");
        string folderName = isRemove ? "Remove" : (isInstall ? "Install" : "Steps");

        Transform targetFolder = extraContentFolder.Find(folderName);
        if (targetFolder == null)
        {
            string msg = FormatFolderWarning(sequenceData.sequenceNameVal, sequenceData.sequenceID, folderName);
            Debug.LogWarning($"[ExtraContentFromClone] {msg} Skipping this sequence.");
            runWarnings.Add(msg);
            return 0;
        }

        // Collect all step GameObjects under target folder (Remove or Install)
        var stepGameObjects = new List<GameObject>();
        for (int i = 0; i < targetFolder.childCount; i++)
        {
            var child = targetFolder.GetChild(i);
            if (child != null) stepGameObjects.Add(child.gameObject);
        }

        // Fast lookup from step GameObject to sibling index for cursor alignment when using contentObj mapping.
        var stepIndexByInstanceId = new Dictionary<int, int>();
        for (int i = 0; i < stepGameObjects.Count; i++)
        {
            var go = stepGameObjects[i];
            if (go == null) continue;
            stepIndexByInstanceId[go.GetInstanceID()] = i;
        }

        if (stepGameObjects.Count == 0)
        {
            if (verbose)
                Debug.LogWarning($"[ExtraContentFromClone] No step GameObjects found under '{targetFolder.name}' for sequence '{sequenceData.sequenceNameVal}' (ID:{sequenceData.sequenceID}).");
            return 0;
        }

        // PHASE 1: Collect all step mappings (content -> stepGameObject) and identify steps to skip
        var stepMappings = new List<(Content content, GameObject stepGO, bool shouldSkip)>();
        int cursor = 0;
        
        for (int i = 0; i < sequenceData.contentList.Count; i++)
        {
            var content = sequenceData.contentList[i];
            if (content == null) continue;

            bool skipParent = ShouldSkipParentMapping(content);
            bool handledComponentChildren = false;

            // Handle component content list
            if (content.isComponetAvailable && content.componetConentList != null && content.componetConentList.Count > 0)
            {
                for (int cc = 0; cc < content.componetConentList.Count; cc++)
                {
                    var compContent = content.componetConentList[cc];
                    if (compContent != null)
                    {
                        // Important: Some data sets include a Lock step in the Install sequence,
                        // but the hierarchy has no corresponding Lock GameObject under Install.
                        // If we consume a step GameObject for that Lock content, it shifts all
                        // mappings by one and leaves the first Install step empty.
                        if (isInstall && compContent.stepsInfo.Equals(SequenceSteps.Lock))
                            continue;

                        // Same issue can happen for Video steps in some datasets (data contains Video
                        // but Install hierarchy doesn't). Only skip consuming a step slot if there is
                        // no corresponding Video step GameObject under Install.
                        if (isInstall && IsVideoStepInfo(compContent.stepsInfo) && !FolderHasChildMatching(targetFolder, "video"))
                            continue;

                        GameObject fallbackStep = cursor < stepGameObjects.Count ? stepGameObjects[cursor] : null;
                        GameObject mappedStep = ResolveStepGameObject(compContent, targetFolder, fallbackStep);
                        if (mappedStep != null)
                        {
                            bool shouldSkip = ShouldSkipStep(compContent, mappedStep, isInstall);
                            stepMappings.Add((compContent, mappedStep, shouldSkip));

                            if (mappedStep == fallbackStep)
                            {
                                cursor++;
                            }
                            else if (stepIndexByInstanceId.TryGetValue(mappedStep.GetInstanceID(), out var mappedIdx))
                            {
                                cursor = Mathf.Max(cursor, mappedIdx + 1);
                            }
                        }
                    }
                }
                handledComponentChildren = true;
            }

            // Process parent if not skipped
            if (!skipParent && !handledComponentChildren)
            {
                // If Install contains a Lock entry in data but no Lock GameObject in hierarchy,
                // don't consume an Install step.
                if (isInstall && content.stepsInfo.Equals(SequenceSteps.Lock))
                    continue;

                // Same handling for Video entries: only avoid consuming a step slot if Install has
                // no Video GameObject under the Install folder.
                if (isInstall && IsVideoStepInfo(content.stepsInfo) && !FolderHasChildMatching(targetFolder, "video"))
                    continue;

                GameObject fallbackStep = cursor < stepGameObjects.Count ? stepGameObjects[cursor] : null;
                GameObject mappedStep = ResolveStepGameObject(content, targetFolder, fallbackStep);
                if (mappedStep != null)
                {
                    bool shouldSkip = ShouldSkipStep(content, mappedStep, isInstall);
                    stepMappings.Add((content, mappedStep, shouldSkip));

                    if (mappedStep == fallbackStep)
                    {
                        cursor++;
                    }
                    else if (stepIndexByInstanceId.TryGetValue(mappedStep.GetInstanceID(), out var mappedIdx))
                    {
                        cursor = Mathf.Max(cursor, mappedIdx + 1);
                    }
                }
            }

            // Handle nested content
            if (content.isNestedStepsAvailable && content.nestedContentList != null && content.nestedContentList.Count > 0)
            {
                for (int nc = 0; nc < content.nestedContentList.Count; nc++)
                {
                    var nestedContent = content.nestedContentList[nc];
                    if (nestedContent == null) continue;

                    // Same Install Lock handling for nested content.
                    if (isInstall && nestedContent.stepsInfo.Equals(SequenceSteps.Lock))
                        continue;

                    // Same conditional Install Video handling for nested content.
                    if (isInstall && IsVideoStepInfo(nestedContent.stepsInfo) && !FolderHasChildMatching(targetFolder, "video"))
                        continue;

                    GameObject fallbackStep = cursor < stepGameObjects.Count ? stepGameObjects[cursor] : null;
                    GameObject mappedStep = ResolveStepGameObject(nestedContent, targetFolder, fallbackStep);
                    if (mappedStep != null)
                    {
                        bool shouldSkip = ShouldSkipStep(nestedContent, mappedStep, isInstall);
                        stepMappings.Add((nestedContent, mappedStep, shouldSkip));

                        if (mappedStep == fallbackStep)
                        {
                            cursor++;
                        }
                        else if (stepIndexByInstanceId.TryGetValue(mappedStep.GetInstanceID(), out var mappedIdx))
                        {
                            cursor = Mathf.Max(cursor, mappedIdx + 1);
                        }
                    }
                }
            }
        }

        // PHASE 2: Process steps with cumulative disabled mesh tracking
        // For Remove: process forward (step 1, 2, 3, 4, 5) - accumulate forward
        // For Install: process backward (step 5, 4, 3, 2, 1) - so step 2 gets disabled meshes from 3, 4, 5
        var cumulativeDisabledMeshNames = new HashSet<string>();
        
        if (isInstall)
        {
            // Install: Process in REVERSE order
            for (int idx = stepMappings.Count - 1; idx >= 0; idx--)
            {
                var (content, stepGO, shouldSkip) = stepMappings[idx];
                
                if (shouldSkip)
                {
                    if (verbose)
                        Debug.Log($"[ExtraContentFromClone] Skipping step: {stepGO.name}");
                    continue;
                }
                
                int copied = ProcessContentStep(content, cloneHandler.gameObject, stepGO, isInstall, sequenceData, cumulativeDisabledMeshNames);
                totalCopied += copied;
            }
        }
        else
        {
            // Remove (or other): Process in FORWARD order
            for (int idx = 0; idx < stepMappings.Count; idx++)
            {
                var (content, stepGO, shouldSkip) = stepMappings[idx];
                
                if (shouldSkip)
                {
                    if (verbose)
                        Debug.Log($"[ExtraContentFromClone] Skipping step: {stepGO.name}");
                    continue;
                }
                
                int copied = ProcessContentStep(content, cloneHandler.gameObject, stepGO, isInstall, sequenceData, cumulativeDisabledMeshNames);
                totalCopied += copied;
            }
        }

        if (verbose && totalCopied > 0)
            Debug.Log($"[ExtraContentFromClone] Sequence '{sequenceData.sequenceNameVal}' (ID:{sequenceData.sequenceID}): copied {totalCopied} non-colliding meshes.");

        return totalCopied;
    }

    int ProcessContentStep(Content content, GameObject cloneObject, GameObject stepGameObject, bool isInstall, SequenceData currentSequenceData, HashSet<string> cumulativeDisabledMeshNames)
    {
        if (content == null || stepGameObject == null) return 0;

        GameObject stepGO = stepGameObject;
        string stepName = stepGO.name;

        // Use content.contentObj (authoritative step object) for bounds if available; fall back to the mapped step GO
        GameObject boundsSource = content.contentObj != null ? content.contentObj : stepGO;

        // Temporarily activate bounds source to get its renderers/bounds
        bool wasActive = boundsSource.activeSelf;
        boundsSource.SetActive(true);

        // Get all renderers in the step
        var stepRenderers = boundsSource.GetComponentsInChildren<Renderer>(true);
        var stepBounds = new List<Bounds>();
        foreach (var r in stepRenderers)
        {
            if (r == null) continue;
            if (!HasMesh(r)) continue;
            stepBounds.Add(r.bounds);
        }

        // Get renderers specifically in this clone object (for non-colliding copy)
        var cloneRenderers = cloneObject.GetComponentsInChildren<Renderer>(true);

        int copiedCount = 0;
        var processedPrefabInstances = new HashSet<int>();

        // First, handle non-colliding meshes from this clone object (copy to Extra Content step)
        foreach (var cloneRenderer in cloneRenderers)
        {
            if (cloneRenderer == null) continue;
            if (!HasMesh(cloneRenderer)) continue;

            Bounds cloneBounds = cloneRenderer.bounds;
            bool isColliding = IsCollidingWithAny(cloneBounds, stepBounds);

            if (!isColliding)
            {
                // This mesh doesn't collide with the step - copy it as a child of the step GameObject
                // Always try to copy as prefab first
                var prefabRoot = PrefabUtility.GetNearestPrefabInstanceRoot(cloneRenderer.gameObject);
                if (prefabRoot != null)
                {
                    // Track by prefab INSTANCE ID so we copy each Clone prefab instance once,
                    // but still copy all instances if Clone has multiple instances of the same prefab asset
                    int prefabInstanceId = prefabRoot.GetInstanceID();
                    
                    if (!processedPrefabInstances.Contains(prefabInstanceId))
                    {
                        processedPrefabInstances.Add(prefabInstanceId);
                        // Check if this exact prefab instance was already copied (e.g., tool re-run)
                        // by matching name + approximate position
                        if (!ContainsPrefabCopy(stepGO.transform, prefabRoot))
                        {
                            CopyPrefabWithDisabledColliding(prefabRoot, stepBounds, stepGO.transform, cumulativeDisabledMeshNames);
                            copiedCount++;
                        }
                    }
                    continue;
                }

                // Copy as regular mesh if not a prefab
                if (!ContainsChildNamed(stepGO.transform, cloneRenderer.gameObject.name))
                {
                    CopyRendererToFolder(cloneRenderer, stepGO.transform, stepBounds, cumulativeDisabledMeshNames);
                    copiedCount++;
                }
            }
        }

        // Restore bounds source active state
        boundsSource.SetActive(wasActive);

        return copiedCount;
    }

    bool ShouldSkipParentMapping(Content content)
    {
        if (content == null) return false;
        
        // Skip parent if has component content list
        if (content.isComponetAvailable && content.componetConentList != null && content.componetConentList.Count > 0)
            return true;

        // Don't skip if only has nested (nested steps consume subsequent steps, parent still maps)
        return false;
    }

    GameObject ResolveStepGameObject(Content content, Transform targetFolder, GameObject fallback)
    {
        if (content == null || targetFolder == null) return fallback;
        if (content.contentObj == null) return fallback;

        var t = content.contentObj.transform;
        if (t == null) return fallback;

        // Ignore references that don't belong to this Remove/Install folder (e.g., Install Lock referencing Remove[0]).
        if (!t.IsChildOf(targetFolder)) return fallback;

        // If the contentObj points to a descendant, lift to the direct step child under targetFolder.
        while (t.parent != null && t.parent != targetFolder)
            t = t.parent;

        return t != null ? t.gameObject : fallback;
    }

    string FormatStepWarning(string seqName, int seqId, string folderName, string stepName)
    {
        string stepNum = stepName;
        string stepLabel = stepName;
        int spaceIdx = stepName.IndexOf(' ');
        if (spaceIdx > 0 && spaceIdx < stepName.Length - 1)
        {
            stepNum = stepName.Substring(0, spaceIdx).Trim();
            stepLabel = stepName.Substring(spaceIdx + 1).Trim();
        }
        return $"- {seqName} (ID:{seqId}) - {stepNum} - {stepLabel} ({stepName}) [{folderName}]";
    }

    string FormatFolderWarning(string seqName, int seqId, string folderName)
    {
        return $"- {seqName} (ID:{seqId}) - missing folder '{folderName}'";
    }

    void ShowWarningsPopup(int processedCount, int copiedCount, string context, System.Action refreshAction)
    {
        // ValidationReportWindow.ShowReport(context, processedCount, copiedCount, runWarnings, refreshAction);
    }

    bool IsCollidingWithAny(Bounds testBounds, List<Bounds> targetBounds)
    {
        float testVol = Volume(testBounds);
        if (testVol <= 0f) return false;

        foreach (var target in targetBounds)
        {
            if (!testBounds.Intersects(target)) continue;

            var intersection = Intersection(testBounds, target);
            float interVol = Volume(intersection);
            if (interVol <= 0f) continue;

            float overlapRatio = interVol / testVol;
            if (overlapRatio >= minOverlapThreshold)
                return true;
        }

        return false;
    }

    void CopyPrefabWithDisabledColliding(GameObject prefabRoot, List<Bounds> stepBounds, Transform targetFolder, HashSet<string> cumulativeDisabledMeshNames)
    {
        // Get the prefab asset
        var prefabAsset = PrefabUtility.GetCorrespondingObjectFromSource(prefabRoot);
        if (prefabAsset == null)
        {
            // Fallback: just copy the object
            var copy = Object.Instantiate(prefabRoot, targetFolder, true);
            copy.name = prefabRoot.name;
            DisableCollidingRenderers(copy, stepBounds, cumulativeDisabledMeshNames);
            Undo.RegisterCreatedObjectUndo(copy, "Copy Prefab to Extra Content");
            return;
        }

        // Instantiate as prefab
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefabAsset);
        Undo.RegisterCreatedObjectUndo(instance, "Copy Prefab to Extra Content");
        Undo.SetTransformParent(instance.transform, targetFolder, "Copy Prefab to Extra Content");
        instance.name = prefabRoot.name;
        instance.transform.position = prefabRoot.transform.position;
        instance.transform.rotation = prefabRoot.transform.rotation;
        instance.transform.localScale = prefabRoot.transform.lossyScale;

        // Disable colliding meshes (and track them for subsequent steps)
        DisableCollidingRenderers(instance, stepBounds, cumulativeDisabledMeshNames);

        if (verbose)
            Debug.Log($"[ExtraContentFromClone] Copied prefab '{prefabRoot.name}' with colliding meshes disabled.");
    }

    bool ContainsChildNamed(Transform parent, string childName)
    {
        if (parent == null || string.IsNullOrEmpty(childName)) return false;
        for (int i = 0; i < parent.childCount; i++)
        {
            var c = parent.GetChild(i);
            if (c != null && c.name == childName)
                return true;
        }
        return false;
    }

    bool ContainsPrefabCopy(Transform targetFolder, GameObject sourcePrefabInstance)
    {
        if (targetFolder == null || sourcePrefabInstance == null) return false;
        
        string sourceName = sourcePrefabInstance.name;
        Vector3 sourcePos = sourcePrefabInstance.transform.position;
        
        for (int i = 0; i < targetFolder.childCount; i++)
        {
            var child = targetFolder.GetChild(i);
            if (child == null) continue;
            
            // Match by name AND approximate position (to distinguish multiple instances of same prefab)
            if (child.name == sourceName)
            {
                float posDist = Vector3.Distance(child.position, sourcePos);
                if (posDist < 0.01f)
                    return true;
            }
        }

        return false;
    }

    void DisableCollidingRenderers(GameObject root, List<Bounds> stepBounds, HashSet<string> cumulativeDisabledMeshNames)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (!HasMesh(r)) continue;

            string meshName = r.gameObject.name;
            
            // Check if this mesh was disabled in a previous step (cumulative tracking)
            if (cumulativeDisabledMeshNames != null && cumulativeDisabledMeshNames.Contains(meshName))
            {
                r.gameObject.SetActive(false);
                if (verbose)
                    Debug.Log($"[ExtraContentFromClone] Disabled previously-disabled GameObject: {meshName}");
                continue;
            }

            // Check if this mesh collides with current step bounds
            if (IsCollidingWithAny(r.bounds, stepBounds))
            {
                // Turn off the GameObject itself, not just the renderer
                r.gameObject.SetActive(false);
                
                // Add to cumulative list so subsequent steps also disable this mesh
                if (cumulativeDisabledMeshNames != null)
                {
                    cumulativeDisabledMeshNames.Add(meshName);
                }
                
                if (verbose)
                    Debug.Log($"[ExtraContentFromClone] Disabled colliding GameObject: {meshName} (tracking for subsequent steps)");
            }
        }
    }

    void CopyRendererToFolder(Renderer sourceRenderer, Transform targetFolder, List<Bounds> stepBounds, HashSet<string> cumulativeDisabledMeshNames)
    {
        var sourceGO = sourceRenderer.gameObject;
        var copy = Object.Instantiate(sourceGO, targetFolder, true);
        copy.name = sourceGO.name;
        copy.transform.position = sourceGO.transform.position;
        copy.transform.rotation = sourceGO.transform.rotation;

        // Disable any colliding renderers in the copied object to avoid double-visibility
        if (stepBounds != null && stepBounds.Count > 0)
            DisableCollidingRenderers(copy, stepBounds, cumulativeDisabledMeshNames);

        Undo.RegisterCreatedObjectUndo(copy, "Copy Mesh to Extra Content");
    }

    bool HasMesh(Renderer r)
    {
        var mf = r.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null) return true;

        var smr = r as SkinnedMeshRenderer;
        if (smr != null && smr.sharedMesh != null) return true;

        return false;
    }

    static float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;

    static Bounds Intersection(Bounds a, Bounds b)
    {
        Vector3 min = Vector3.Max(a.min, b.min);
        Vector3 max = Vector3.Min(a.max, b.max);
        if (min.x > max.x || min.y > max.y || min.z > max.z) return new Bounds();
        Bounds result = new Bounds();
        result.SetMinMax(min, max);
        return result;
    }
}

public class ValidationReportWindow : EditorWindow
{
    private string context;
    private int processed;
    private int copied;
    private List<string> warnings;
    private System.Action refreshAction;
    private Vector2 scroll;

    public static void ShowReport(string context, int processed, int copied, List<string> warnings, System.Action refreshAction)
    {
        var window = GetWindow<ValidationReportWindow>("Content Object Validator");
        window.context = context;
        window.processed = processed;
        window.copied = copied;
        window.warnings = warnings != null ? new List<string>(warnings) : new List<string>();
        window.refreshAction = refreshAction;
        window.minSize = new Vector2(420, 240);
        window.Show();
        window.Repaint();
    }

    void OnGUI()
    {
        EditorGUILayout.Space();

        if (GUILayout.Button("Refresh Validation", GUILayout.Height(24)))
        {
            refreshAction?.Invoke();
            return;
        }

        EditorGUILayout.Space(6);

        if (warnings == null) warnings = new List<string>();
        bool hasIssues = warnings.Count > 0;

        // Summary line
        var summaryColor = hasIssues ? Color.yellow : Color.green;
        string summaryText = hasIssues
            ? $"SUMMARY: {processed} sequences, {copied} copied, {warnings.Count} issues"
            : $"SUMMARY: {processed} sequences, {copied} copied, no missing entries";
        var prevColor = GUI.color;
        GUI.color = summaryColor;
        EditorGUILayout.LabelField(summaryText, EditorStyles.boldLabel);
        GUI.color = prevColor;

        EditorGUILayout.Space(4);

        // Issues list
        if (!hasIssues)
        {
            EditorGUILayout.HelpBox("All Content Obj fields are assigned! No missing folders/steps found.", MessageType.Info);
        }
        else
        {
            EditorGUILayout.HelpBox("Issues detected:", MessageType.Warning);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            for (int i = 0; i < warnings.Count; i++)
            {
                EditorGUILayout.LabelField($"{i + 1}. {warnings[i]}", EditorStyles.wordWrappedLabel);
                EditorGUILayout.Space(2);
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
