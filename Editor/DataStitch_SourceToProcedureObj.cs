using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Linq;

public static class DataStitch_SourceToProcedureObj
{
    static SequenceDataSource sequenceDataSource;
  
    [MenuItem("Automate_/DataStitch - Source To ProcedureObj")]
    private static void AssignSourceToProcedures()
    {
        sequenceDataSource = Object.FindObjectOfType<SequenceDataSource>();
        if(sequenceDataSource == null)
        {
            Debug.LogError("No Sequence data source found in the scene");
            return;
        }
        // 1) Find the Scene-root GameObject named "Source"
        var sourceGO = GameObject.Find("Source");
        if (sourceGO == null)
        {
            Debug.LogError("No GameObject named \"Source\" found in the Scene.");
            return;
        }

        // Register the change with Unity's Undo system
        Undo.RecordObject(sequenceDataSource, "Assign Source to Procedure Objects");
        
        int assignedCount = 0;
        int clearedOuterLineCount = 0;
        foreach(var item in sequenceDataSource.sequenceList)
        {
            if (item != null)
            {
                item.procedureObj = sourceGO;
                assignedCount++;

                if (item.outerLineObj != null)
                {
                    item.outerLineObj = null;
                    clearedOuterLineCount++;
                }
            }
        }
        
        // Mark the sequence data source as dirty so Unity knows it needs to be saved
        EditorUtility.SetDirty(sequenceDataSource);
        
        // Mark the scene as dirty so Unity asks to save when switching scenes
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        
        Debug.Log($"Successfully assigned Source GameObject to {assignedCount} procedure objects and cleared {clearedOuterLineCount} Outer Line Obj references in sequence data source.");
    }
}
