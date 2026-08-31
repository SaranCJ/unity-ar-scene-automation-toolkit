#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public class NestedStepsInfoSync : Editor
{
    [MenuItem("Automate_/NestingParent-(Initial)", false, 0)]
    private static void SyncStepsInfoFromNested()
    {
        var objs = Selection.gameObjects;
        if (objs == null || objs.Length == 0)
        {
            Debug.LogWarning("[NestedStepsInfoSync] Select one or more GameObjects that contain SequenceDataSource components.");
            return;
        }

        var changeLog = new List<string>();
        int totalChanged = 0;

        foreach (var go in objs)
        {
            var components = go.GetComponentsInChildren<SequenceDataSource>(true);
            foreach (var comp in components)
                totalChanged += ProcessComponent(comp, changeLog);
        }

        if (totalChanged == 0)
        {
            Debug.Log("[NestedStepsInfoSync] No changes needed — all qualifying Content elements already match their first nested StepsInfo.");
            EditorUtility.DisplayDialog(
                "Sync StepsInfo from Nested Content",
                "No changes needed.\nAll qualifying Content elements already match their first nested StepsInfo.",
                "OK");
        }
        else
        {
            string summary = $"Changed {totalChanged} Content element(s):\n\n" + string.Join("\n", changeLog);
            Debug.Log("[NestedStepsInfoSync] " + summary);
            EditorUtility.DisplayDialog("Sync StepsInfo from Nested Content", summary, "OK");
        }
    }

    [MenuItem("Automate_/Sync StepsInfo from Nested Content", true)]
    private static bool SyncValidate()
    {
        var objs = Selection.gameObjects;
        if (objs == null || objs.Length == 0) return false;
        foreach (var go in objs)
        {
            if (go.GetComponentInChildren<SequenceDataSource>(true) != null)
                return true;
        }
        return false;
    }

    private static int ProcessComponent(SequenceDataSource comp, List<string> log)
    {
        var so = new SerializedObject(comp);
        so.Update();

        var seqListProp = so.FindProperty("sequenceList");
        if (seqListProp == null || !seqListProp.isArray)
        {
            Debug.LogWarning($"[NestedStepsInfoSync] '{comp.name}': could not find sequenceList property.");
            return 0;
        }

        Undo.RecordObject(comp, "Sync StepsInfo from Nested Content");

        int changed = 0;

        for (int s = 0; s < seqListProp.arraySize; s++)
        {
            var seqElem = seqListProp.GetArrayElementAtIndex(s);
            var contentListProp = seqElem.FindPropertyRelative("contentList");
            if (contentListProp == null || !contentListProp.isArray)
                continue;

            // Grab sequence name once for use in log entries
            var seqNameProp = seqElem.FindPropertyRelative("sequenceName");
            string seqLabel = seqNameProp != null ? GetEnumName(seqNameProp) : $"Seq[{s}]";

            for (int c = 0; c < contentListProp.arraySize; c++)
            {
                var contentElem = contentListProp.GetArrayElementAtIndex(c);

                var isNestedProp = contentElem.FindPropertyRelative("isNestedStepsAvailable");
                if (isNestedProp == null || !isNestedProp.boolValue)
                    continue;

                var nestedListProp = contentElem.FindPropertyRelative("nestedContentList");
                if (nestedListProp == null || !nestedListProp.isArray || nestedListProp.arraySize == 0)
                    continue;

                var firstNestedElem = nestedListProp.GetArrayElementAtIndex(0);
                var nestedStepsProp = firstNestedElem.FindPropertyRelative("stepsInfo");
                if (nestedStepsProp == null || nestedStepsProp.propertyType != SerializedPropertyType.Enum)
                    continue;

                var parentStepsProp = contentElem.FindPropertyRelative("stepsInfo");
                if (parentStepsProp == null || parentStepsProp.propertyType != SerializedPropertyType.Enum)
                    continue;

                int nestedVal = nestedStepsProp.enumValueIndex;
                if (parentStepsProp.enumValueIndex == nestedVal)
                    continue;

                string fromName = GetEnumName(parentStepsProp);
                string toName   = GetEnumName(nestedStepsProp);

                parentStepsProp.enumValueIndex = nestedVal;
                changed++;

                log.Add($"  {comp.name} / {seqLabel} / ContentList[{c}]: {fromName} → {toName}");
            }
        }

        if (changed > 0)
        {
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(comp);
        }

        return changed;
    }

    private static string GetEnumName(SerializedProperty enumProp)
    {
        var names = enumProp.enumNames;
        int idx = enumProp.enumValueIndex;
        return (names != null && idx >= 0 && idx < names.Length) ? names[idx] : $"[{idx}]";
    }
}
#endif
