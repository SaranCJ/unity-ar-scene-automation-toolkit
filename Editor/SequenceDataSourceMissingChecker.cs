// Assets/Editor/SequenceDataSourceMissingChecker.cs
using UnityEngine;
using UnityEditor;

public static class SequenceDataSourceMissingChecker
{
    [MenuItem("Automate_/03 Find Missing GameObjects", false, 50)]
    private static void CheckForMissingGameObjects()
    {
        int totalMissing = 0;

        // Find every SequenceDataSource in the currently open scenes
        var allSources = GameObject.FindObjectsOfType<SequenceDataSource>();
        foreach (var src in allSources)
        {
            totalMissing += ScanSource(src);
        }

        if (totalMissing == 0)
        {
            Debug.Log("<color=green>No missing GameObject references found in any SequenceDataSource.</color>");
        }
        else
        {
            Debug.LogWarning($"Found {totalMissing} missing reference(s) in your SequenceDataSource instances. See console errors above to locate them.");
        }
    }

    private static int ScanSource(SequenceDataSource src)
    {
        int missingCount = 0;
        var list = src.sequenceList;
        if (list == null)
        {
            Debug.LogError($"[{src.name}] has no sequenceList! Inspect the script.", src);
            return 0;
        }

        for (int i = 0; i < list.Count; i++)
        {
            var seq = list[i];
            var hideList = seq.groundHolderHideList;

            if (hideList == null) continue;

            for (int j = 0; j < hideList.Length; j++)
            {
                if (hideList[j] == null)
                {
                    Debug.LogError(
                        $"Missing GameObject in '{src.name}' → Sequence ID: {seq.sequenceID}, List Index: sequenceList[{i}].groundHolderHideList[{j}].",
                        src
                    );
                    missingCount++;
                }
            }
        }

        return missingCount;
    }
}
