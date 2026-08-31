using System.Linq;
using UnityEngine;
using UnityEditor;

public class GroundHolderListClear : MonoBehaviour
{
    [MenuItem("Automate_/Clean Ground Holder List", false, 0)]
    public static void CleanAllSequenceDataSourcesInScene()
    {
        var sequenceDataSources = FindObjectsOfType<SequenceDataSource>();
        
        if (sequenceDataSources.Length == 0)
        {
            EditorUtility.DisplayDialog("No Components Found", "No SequenceDataSource components found in the scene.", "OK");
            return;
        }

        // Record all objects for undo functionality
        foreach (var source in sequenceDataSources)
        {
            Undo.RecordObject(source, "Clean All Ground Holder Hide Lists");
        }

        int totalRemovedCount = GroundHolderListCleaner.CleanAllGroundHolderHideListsInScene();
        
        // Mark all objects as dirty
        foreach (var source in sequenceDataSources)
        {
            EditorUtility.SetDirty(source);
        }

        if (totalRemovedCount > 0)
        {
            EditorUtility.DisplayDialog("Cleanup Complete", 
                $"Successfully removed {totalRemovedCount} missing elements from Ground Holder Hide Lists across {sequenceDataSources.Length} component(s)!", 
                "OK");
        }
        else
        {
            EditorUtility.DisplayDialog("Cleanup Complete", 
                "No missing elements were found in any Ground Holder Hide Lists.", 
                "OK");
        }
    }

    // Validation function to enable/disable menu item based on context
    [MenuItem("Automate_/Clean Ground Holder Hide Lists/Clean All in Scene", true)]
    public static bool ValidateCleanAllSequenceDataSourcesInScene()
    {
        return FindObjectsOfType<SequenceDataSource>().Length > 0;
    }
}

public static class GroundHolderListCleaner
{
    public static int CleanAllGroundHolderHideListsInScene()
    {
        var sequenceDataSources = Object.FindObjectsOfType<SequenceDataSource>();
        int totalRemoved = 0;

        foreach (var source in sequenceDataSources)
        {
            totalRemoved += CleanGroundHolderHideLists(source);
        }

        return totalRemoved;
    }

    public static int CleanGroundHolderHideLists(SequenceDataSource sequenceDataSource)
    {
        if (sequenceDataSource == null || sequenceDataSource.sequenceList == null)
        {
            return 0;
        }

        int removedCount = 0;

        foreach (var sequence in sequenceDataSource.sequenceList)
        {
            if (sequence == null || sequence.groundHolderHideList == null || sequence.groundHolderHideList.Length == 0)
            {
                continue;
            }

            var cleanedList = sequence.groundHolderHideList.Where(item => item != null).ToArray();
            removedCount += sequence.groundHolderHideList.Length - cleanedList.Length;

            if (cleanedList.Length != sequence.groundHolderHideList.Length)
            {
                sequence.groundHolderHideList = cleanedList;
            }
        }

        return removedCount;
    }
}