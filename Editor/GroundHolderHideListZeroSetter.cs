using System;
using UnityEditor;
using UnityEngine;

public class GroundHolderHideListZeroSetter : EditorWindow
{
    private int sequenceCount;

    [MenuItem("GameObject/Make Ground Holder List - 0", false, 1)]
    private static void OpenWindow()
    {
        var source = GetSelectedSource();
        if (source == null)
        {
            EditorUtility.DisplayDialog(
                "SequenceDataSource Not Found",
                "Select a GameObject that has a SequenceDataSource component.",
                "OK");
            return;
        }

        var window = GetWindow<GroundHolderHideListZeroSetter>(true, "Ground Holder Hide List", true);
        window.minSize = new Vector2(360f, 110f);
        window.maxSize = new Vector2(360f, 110f);
        window.sequenceCount = Mathf.Clamp(source.sequenceList?.Count ?? 0, 0, int.MaxValue);
        window.ShowUtility();
    }

    [MenuItem("GameObject/Ground Holder Hide List/Set First N Lists To 0", true)]
    private static bool ValidateOpenWindow()
    {
        return GetSelectedSource() != null;
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Selected object must have SequenceDataSource.", EditorStyles.wordWrappedLabel);
        EditorGUILayout.Space();

        sequenceCount = EditorGUILayout.IntField("Sequence elements", sequenceCount);
        sequenceCount = Mathf.Max(0, sequenceCount);

        EditorGUILayout.Space();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Apply"))
            {
                ApplyToSelectedSource(sequenceCount);
            }

            if (GUILayout.Button("Cancel"))
            {
                Close();
            }
        }
    }

    private void ApplyToSelectedSource(int requestedCount)
    {
        var source = GetSelectedSource();
        if (source == null)
        {
            EditorUtility.DisplayDialog(
                "SequenceDataSource Not Found",
                "Select a GameObject that has a SequenceDataSource component.",
                "OK");
            return;
        }

        if (source.sequenceList == null || source.sequenceList.Count == 0)
        {
            EditorUtility.DisplayDialog(
                "No Sequence Data",
                "The selected SequenceDataSource does not contain any sequence list entries.",
                "OK");
            return;
        }

        int countToProcess = Mathf.Min(requestedCount, source.sequenceList.Count);
        int changedCount = 0;

        Undo.RecordObject(source, "Set Ground Holder Hide List To 0");

        for (int index = 0; index < countToProcess; index++)
        {
            var sequenceData = source.sequenceList[index];
            if (sequenceData == null)
            {
                continue;
            }

            if (sequenceData.groundHolderHideList == null || sequenceData.groundHolderHideList.Length != 0)
            {
                sequenceData.groundHolderHideList = Array.Empty<GameObject>();
                changedCount++;
            }
        }

        EditorUtility.SetDirty(source);
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog(
            "Ground Holder Hide List Updated",
            $"Processed {countToProcess} sequence element(s) on '{source.name}'. Cleared {changedCount} Ground Holder Hide List value(s) to 0.",
            "OK");

        Close();
    }

    private static SequenceDataSource GetSelectedSource()
    {
        return Selection.activeGameObject != null
            ? Selection.activeGameObject.GetComponent<SequenceDataSource>()
            : null;
    }
}