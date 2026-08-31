using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class AlignmentBoxDataStitch : EditorWindow
{
    [MenuItem("Automate_/AlignmentBox DataStitch", false, 0)]
    static void StitchAlignmentBoxData()
    {
        // Find all SequenceDataSource components in the scene
        SequenceDataSource[] sequenceDataSources = FindObjectsOfType<SequenceDataSource>();
        
        int totalProcessed = 0;
        int totalUpdated = 0;
        
        foreach (SequenceDataSource dataSource in sequenceDataSources)
        {
            if (dataSource.sequenceList != null)
            {
                foreach (SequenceData sequenceData in dataSource.sequenceList)
                {
                    totalProcessed++;
                    
                    // Check if procedureObj exists and has at least 2 children
                    if (sequenceData.procedureObj != null && 
                        sequenceData.procedureObj.transform.childCount >= 2)
                    {
                        // Get the second child (index 1)
                        Transform secondChild = sequenceData.procedureObj.transform.GetChild(1);
                        
                        // Set the outerLineObj to the second child
                        sequenceData.outerLineObj = secondChild.gameObject;
                        totalUpdated++;
                        
                        // Mark the object as dirty so Unity knows it needs to be saved
                        EditorUtility.SetDirty(dataSource);
                        
                        Debug.Log($"Updated '{sequenceData.sequenceNameVal}': Set outerLineObj to '{secondChild.name}' (2nd child of '{sequenceData.procedureObj.name}')");
                    }
                }
            }
        }
        
        // Show summary
        if (totalUpdated > 0)
        {
            EditorUtility.DisplayDialog("AlignmentBox DataStitch Complete", 
                $"Successfully processed {totalProcessed} sequence entries.\n" +
                $"Updated {totalUpdated} outerLineObj references.", "OK");
        }
        else
        {
            EditorUtility.DisplayDialog("AlignmentBox DataStitch Complete", 
                $"Processed {totalProcessed} sequence entries.\n" +
                $"No updates were needed (no procedureObj with 2+ children found).", "OK");
        }
        
        Debug.Log($"AlignmentBox DataStitch complete: {totalUpdated}/{totalProcessed} entries updated.");
    }
    
    [MenuItem("Automate_/AlignmentBox DataStitch", true)]
    static bool ValidateStitchAlignmentBoxData()
    {
        // Only enable the menu item if we're not in play mode
        return !Application.isPlaying;
    }
}
