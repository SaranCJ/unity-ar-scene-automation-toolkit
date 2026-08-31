// AddSequencePropertyToARComponents.cs
// Editor tool that adds SequenceProperty scripts to AR Components sequences
// by matching them with SequenceDataSource content entries
// Place in Assets/Editor/

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;

public class AddSequencePropertyToARComponents : EditorWindow
{
    private Vector2 scrollPos;
    private SequenceDataSource sequenceDataSource;
    private GameObject arComponentsRoot;
    
    // Results tracking
    private List<string> successLogs = new List<string>();
    private List<string> warningLogs = new List<string>();
    private List<string> errorLogs = new List<string>();
    private bool hasProcessed = false;

    [MenuItem("Tools/Add SequenceProperty to AR Components")]
    public static void ShowWindow()
    {
        GetWindow<AddSequencePropertyToARComponents>("Add SequenceProperty to AR Components");
    }

    void OnEnable()
    {
        FindSceneReferences();
    }

    void FindSceneReferences()
    {
        // Find SequenceDataSource in scene
        sequenceDataSource = Object.FindObjectOfType<SequenceDataSource>();

        // Find AR Components root object
        arComponentsRoot = GameObject.Find("AR Components");

        if (sequenceDataSource == null)
            Debug.LogWarning("[AddSequenceProperty] SequenceDataSource not found in scene.");
        if (arComponentsRoot == null)
            Debug.LogWarning("[AddSequenceProperty] 'AR Components' root not found in scene.");
    }

    void OnGUI()
    {
        scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

        EditorGUILayout.LabelField("Add SequenceProperty to AR Components", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        // Show discovered references (read-only)
        EditorGUILayout.LabelField("Auto-Discovered References", EditorStyles.boldLabel);
        EditorGUI.BeginDisabledGroup(true);
        EditorGUILayout.ObjectField("Sequence Data Source", sequenceDataSource, typeof(SequenceDataSource), true);
        EditorGUILayout.ObjectField("AR Components Root", arComponentsRoot, typeof(GameObject), true);
        EditorGUI.EndDisabledGroup();

        if (GUILayout.Button("Refresh References", GUILayout.Height(20)))
        {
            FindSceneReferences();
            hasProcessed = false;
        }

        EditorGUILayout.Space();

        bool refsValid = sequenceDataSource != null && arComponentsRoot != null;
        EditorGUI.BeginDisabledGroup(!refsValid);

        if (GUILayout.Button("Preview Changes (Dry Run)", GUILayout.Height(25)))
        {
            ProcessARComponents(dryRun: true);
        }

        EditorGUILayout.Space();

        if (GUILayout.Button("Add Missing SequenceProperty Scripts", GUILayout.Height(30)))
        {
            ProcessARComponents(dryRun: false);
        }

        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space();

        // Display results
        if (hasProcessed)
        {
            EditorGUILayout.LabelField("Results", EditorStyles.boldLabel);
            
            // Success logs
            if (successLogs.Count > 0)
            {
                GUI.color = Color.green;
                EditorGUILayout.LabelField($"Success: {successLogs.Count} sequences processed");
                GUI.color = Color.white;
                foreach (var log in successLogs)
                {
                    EditorGUILayout.LabelField("  ✅ " + log, EditorStyles.wordWrappedLabel);
                }
            }

            // Warning logs
            if (warningLogs.Count > 0)
            {
                EditorGUILayout.Space();
                GUI.color = Color.yellow;
                EditorGUILayout.LabelField($"Warnings: {warningLogs.Count}");
                GUI.color = Color.white;
                foreach (var log in warningLogs)
                {
                    EditorGUILayout.LabelField("  ⚠️ " + log, EditorStyles.wordWrappedLabel);
                }
            }

            // Error logs
            if (errorLogs.Count > 0)
            {
                EditorGUILayout.Space();
                GUI.color = Color.red;
                EditorGUILayout.LabelField($"Errors: {errorLogs.Count}");
                GUI.color = Color.white;
                foreach (var log in errorLogs)
                {
                    EditorGUILayout.LabelField("  ❌ " + log, EditorStyles.wordWrappedLabel);
                }
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(
            "How it works:\n" +
            "1. Iterates through all first-level children under 'AR Components' (these are sequences)\n" +
            "2. Checks if each sequence already has a SequenceProperty script with a valid Sequence ID\n" +
            "3. If not, searches SequenceDataSource's contentList for matching Content Obj references\n" +
            "4. When a match is found, adds SequenceProperty script with the correct Sequence ID\n" +
            "5. Skips sequences that already have SequenceProperty with a valid ID",
            MessageType.Info);

        EditorGUILayout.EndScrollView();
    }

    void ProcessARComponents(bool dryRun)
    {
        if (sequenceDataSource == null || arComponentsRoot == null)
        {
            EditorUtility.DisplayDialog("Missing References", "Could not find required scene references. Click 'Refresh References'.", "OK");
            return;
        }

        successLogs.Clear();
        warningLogs.Clear();
        errorLogs.Clear();
        hasProcessed = true;

        // Build a lookup dictionary: GameObject instance ID -> SequenceID
        // This maps content objects to their sequence IDs
        Dictionary<int, int> contentObjToSequenceId = new Dictionary<int, int>();
        Dictionary<int, string> sequenceIdToName = new Dictionary<int, string>();

        foreach (var sequenceData in sequenceDataSource.sequenceList)
        {
            if (sequenceData == null) continue;
            
            int seqId = sequenceData.sequenceID;
            string seqName = sequenceData.sequenceNameVal;
            
            if (!sequenceIdToName.ContainsKey(seqId))
                sequenceIdToName[seqId] = seqName;

            if (sequenceData.contentList == null) continue;

            foreach (var content in sequenceData.contentList)
            {
                if (content == null) continue;

                // Map the main content object
                if (content.contentObj != null)
                {
                    int instanceId = content.contentObj.GetInstanceID();
                    if (!contentObjToSequenceId.ContainsKey(instanceId))
                        contentObjToSequenceId[instanceId] = seqId;
                }

                // Map extra content
                if (content.extraContent != null)
                {
                    int instanceId = content.extraContent.GetInstanceID();
                    if (!contentObjToSequenceId.ContainsKey(instanceId))
                        contentObjToSequenceId[instanceId] = seqId;
                }

                // Map nested content objects
                if (content.nestedContentList != null)
                {
                    foreach (var nestedContent in content.nestedContentList)
                    {
                        if (nestedContent != null && nestedContent.contentObj != null)
                        {
                            int instanceId = nestedContent.contentObj.GetInstanceID();
                            if (!contentObjToSequenceId.ContainsKey(instanceId))
                                contentObjToSequenceId[instanceId] = seqId;
                        }
                    }
                }

                // Map component content objects
                if (content.componetConentList != null)
                {
                    foreach (var compContent in content.componetConentList)
                    {
                        if (compContent != null && compContent.contentObj != null)
                        {
                            int instanceId = compContent.contentObj.GetInstanceID();
                            if (!contentObjToSequenceId.ContainsKey(instanceId))
                                contentObjToSequenceId[instanceId] = seqId;
                        }
                    }
                }
            }
        }

        Debug.Log($"[AddSequenceProperty] Built lookup with {contentObjToSequenceId.Count} content objects mapped to sequence IDs");

        // Process each first-level child under AR Components
        int processedCount = 0;
        int skippedCount = 0;
        int addedCount = 0;

        for (int i = 0; i < arComponentsRoot.transform.childCount; i++)
        {
            Transform sequenceTransform = arComponentsRoot.transform.GetChild(i);
            GameObject sequenceObj = sequenceTransform.gameObject;
            string sequenceName = sequenceObj.name;

            processedCount++;

            // Check if sequence already has SequenceProperty component
            SequenceProperty existingProperty = sequenceObj.GetComponent<SequenceProperty>();
            
            if (existingProperty != null && existingProperty.sequenceID > 0)
            {
                // Already has valid SequenceProperty - skip
                skippedCount++;
                // Don't log - only show missing ones
                continue;
            }

            // Need to find the sequence ID by matching children with content objects
            int foundSequenceId = -1;
            string matchedObjectName = null;

            // Search through all descendants of this sequence
            var allDescendants = GetAllDescendants(sequenceTransform);
            
            foreach (var descendant in allDescendants)
            {
                int instanceId = descendant.gameObject.GetInstanceID();
                if (contentObjToSequenceId.TryGetValue(instanceId, out int seqId))
                {
                    foundSequenceId = seqId;
                    matchedObjectName = descendant.name;
                    break;
                }
            }

            if (foundSequenceId > 0)
            {
                string seqDataName = sequenceIdToName.ContainsKey(foundSequenceId) ? sequenceIdToName[foundSequenceId] : "Unknown";
                
                if (dryRun)
                {
                    successLogs.Add($"'{sequenceName}' -> Would add SequenceProperty with ID: {foundSequenceId} (matched via '{matchedObjectName}', SequenceData: '{seqDataName}')");
                }
                else
                {
                    // Add SequenceProperty component
                    if (existingProperty == null)
                    {
                        existingProperty = sequenceObj.AddComponent<SequenceProperty>();
                        Undo.RegisterCreatedObjectUndo(existingProperty, "Add SequenceProperty");
                    }
                    
                    Undo.RecordObject(existingProperty, "Set Sequence ID");
                    existingProperty.sequenceID = foundSequenceId;
                    EditorUtility.SetDirty(sequenceObj);
                    
                    addedCount++;
                    successLogs.Add($"'{sequenceName}' -> Added SequenceProperty with ID: {foundSequenceId} (matched via '{matchedObjectName}', SequenceData: '{seqDataName}')");
                    Debug.Log($"[AddSequenceProperty] Added SequenceProperty to '{sequenceName}' with ID: {foundSequenceId}");
                }
            }
            else
            {
                // Could not find a match
                warningLogs.Add($"'{sequenceName}' -> Could not find matching SequenceID in SequenceDataSource");
            }
        }

        string actionText = dryRun ? "Preview" : "Processed";
        string summary = $"[AddSequenceProperty] {actionText} {processedCount} sequences: {addedCount} added, {skippedCount} skipped (already had ID), {warningLogs.Count} could not be matched";
        Debug.Log(summary);

        if (!dryRun && addedCount > 0)
        {
            EditorUtility.DisplayDialog("Complete", $"Added SequenceProperty to {addedCount} sequences.\n\nSkipped {skippedCount} sequences that already had valid IDs.\n\nCould not match {warningLogs.Count} sequences.", "OK");
        }
        else if (!dryRun && addedCount == 0)
        {
            EditorUtility.DisplayDialog("No Changes", "No sequences needed SequenceProperty added.\n\nAll sequences either already have valid IDs or could not be matched.", "OK");
        }
    }

    List<Transform> GetAllDescendants(Transform parent)
    {
        List<Transform> descendants = new List<Transform>();
        GetDescendantsRecursive(parent, descendants);
        return descendants;
    }

    void GetDescendantsRecursive(Transform parent, List<Transform> list)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            list.Add(child);
            GetDescendantsRecursive(child, list);
        }
    }
}
