using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class ContentObjValidator : EditorWindow
{
    private Vector2 scrollPosition;
    private List<string> validationResults = new List<string>();
    private int emptyCount = 0;
    private int totalCount = 0;

    [MenuItem("Automate_/Validate Content Objects", false, 0)]
    public static void ShowWindow()
    {
        ContentObjValidator window = GetWindow<ContentObjValidator>("Content Object Validator");
        window.ValidateContentObjects();
    }

    void ValidateContentObjects()
    {
        validationResults.Clear();
        emptyCount = 0;
        totalCount = 0;

        SequenceDataSource sequenceDataSource = FindObjectOfType<SequenceDataSource>();
        
        if (sequenceDataSource == null)
        {
            validationResults.Add("❌ ERROR: No SequenceDataSource found in the scene!");
            return;
        }

        if (sequenceDataSource.sequenceList == null || sequenceDataSource.sequenceList.Count == 0)
        {
            validationResults.Add("❌ ERROR: SequenceDataSource has no sequences!");
            return;
        }

        foreach (var sequence in sequenceDataSource.sequenceList)
        {
            if (sequence.contentList != null)
            {
                for (int i = 0; i < sequence.contentList.Count; i++)
                {
                    CheckContent(sequence.contentList[i], sequence.sequenceNameVal, sequence.sequenceID, i, -1);
                }
            }
        }

        // Add summary at the beginning
        string summary = $"📊 SUMMARY: {totalCount} total, {emptyCount} empty, {totalCount - emptyCount} assigned";
        validationResults.Insert(0, summary);

        Debug.Log($"Content Object Validation: {totalCount} total content objects, {emptyCount} empty Content Obj fields");
    }

    void CheckContent(Content content, string sequenceNameVal, int sequenceID, int contentIndex, int nestedIndex)
    {
        totalCount++;
        
        // Only validate Content Obj if this is NOT a nesting parent element
        // When isNestedStepsAvailable is true, the parent element won't have Content Obj assigned
        // but we still need to validate the nested content items
        if (!content.isNestedStepsAvailable)
        {
            if (content.contentObj == null)
            {
                emptyCount++;
                string stepInfo = !string.IsNullOrEmpty(content.stepTxt) ? content.stepTxt : "No Step Text";
                string location = nestedIndex >= 0 
                    ? $"Sequence ID: {sequenceID} | Name: {sequenceNameVal} | Step[{contentIndex}] -> Nested[{nestedIndex}] | {stepInfo}"
                    : $"Sequence ID: {sequenceID} | Name: {sequenceNameVal} | Step[{contentIndex}] | {stepInfo}";
                
                validationResults.Add($"❌ {location}");
            }
        }

        // Always recurse into nested content if any (even for nesting parent elements)
        if (content.nestedContentList != null)
        {
            for (int j = 0; j < content.nestedContentList.Count; j++)
            {
                CheckContent(content.nestedContentList[j], sequenceNameVal, sequenceID, contentIndex, j);
            }
        }
    }

    void OnGUI()
    {
        GUILayout.Label("Content Object Validator", EditorStyles.boldLabel);
        
        EditorGUILayout.Space();
        
        if (GUILayout.Button("Refresh Validation", GUILayout.Height(30)))
        {
            ValidateContentObjects();
        }

        EditorGUILayout.Space();

        if (validationResults.Count == 0)
        {
            EditorGUILayout.HelpBox("Click 'Refresh Validation' to check Content Obj fields.", MessageType.Info);
            return;
        }

        // Show summary with color
        if (validationResults.Count > 0)
        {
            Color originalColor = GUI.color;
            GUI.color = emptyCount > 0 ? Color.yellow : Color.green;
            EditorGUILayout.LabelField(validationResults[0], EditorStyles.boldLabel);
            GUI.color = originalColor;
            EditorGUILayout.Space();
        }

        if (emptyCount == 0)
        {
            EditorGUILayout.HelpBox("✅ All Content Obj fields are assigned! No missing fields found.", MessageType.Info);
            return;
        }

        EditorGUILayout.LabelField($"Missing Content Objects ({emptyCount} found):", EditorStyles.boldLabel);
        EditorGUILayout.Space();

        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

        Color originalColor2 = GUI.color;
        GUI.color = Color.red;
        
        for (int i = 1; i < validationResults.Count; i++) // Skip summary at index 0
        {
            EditorGUILayout.LabelField(validationResults[i]);
        }
        
        GUI.color = originalColor2;

        EditorGUILayout.EndScrollView();

        EditorGUILayout.Space();
        
        if (GUILayout.Button("Select SequenceDataSource in Scene"))
        {
            SequenceDataSource sequenceDataSource = FindObjectOfType<SequenceDataSource>();
            if (sequenceDataSource != null)
            {
                Selection.activeGameObject = sequenceDataSource.gameObject;
                EditorGUIUtility.PingObject(sequenceDataSource.gameObject);
            }
        }
    }
}
