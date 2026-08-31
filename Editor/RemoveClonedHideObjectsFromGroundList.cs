using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RemoveClonedHideObjectsFromGroundList
{
    static bool IsUnderSourceClone(GameObject go)
    {
        for (Transform t = go.transform; t != null; t = t.parent)
        {
            if (t.name == "Clone" && t.parent != null && t.parent.name == "Source")
                return true;
        }

        return false;
    }

    static bool ShouldRemove(GameObject go)
    {
        return go != null &&
            go.GetComponent<CloneHideHolderHandler>() != null &&
            IsUnderSourceClone(go);
    }

    [MenuItem("Automate_/Remove Cloned Objects From Ground Holder Hide List")]
    static void Run()
    {
        SequenceDataSource[] sources = Object.FindObjectsOfType<SequenceDataSource>(true);

        int sourcesChanged = 0;
        int totalRemoved = 0;

        foreach (SequenceDataSource source in sources)
        {
            if (source.sequenceList == null)
                continue;

            bool needsChange = source.sequenceList.Any(data =>
                data != null &&
                data.groundHolderHideList != null &&
                data.groundHolderHideList.Any(ShouldRemove));

            if (!needsChange)
                continue;

            Undo.RecordObject(source, "Remove Cloned Objects From Ground Holder Hide List");

            foreach (SequenceData data in source.sequenceList)
            {
                if (data == null || data.groundHolderHideList == null || data.groundHolderHideList.Length == 0)
                    continue;

                GameObject[] toKeep = data.groundHolderHideList
                    .Where(go => !ShouldRemove(go))
                    .ToArray();

                int removedCount = data.groundHolderHideList.Length - toKeep.Length;

                if (removedCount == 0)
                    continue;

                foreach (GameObject go in data.groundHolderHideList)
                {
                    if (ShouldRemove(go))
                    {
                        Debug.Log(
                            $"Removed '{go.name}' from Ground Holder Hide List of sequence '{data.sequenceName}' (ID {data.sequenceID}) on '{source.name}'.",
                            go);
                    }
                }

                data.groundHolderHideList = toKeep;
                totalRemoved += removedCount;
            }

            EditorUtility.SetDirty(source);
            sourcesChanged++;
        }

        if (sourcesChanged > 0)
        {
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        }

        Debug.Log($"[RemoveClonedHideObjectsFromGroundList] Done. Removed {totalRemoved} object(s) across {sourcesChanged} SequenceDataSource component(s).");
    }
}
