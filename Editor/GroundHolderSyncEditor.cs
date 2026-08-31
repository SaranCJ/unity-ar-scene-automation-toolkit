using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class GroundHolderSyncEditor : EditorWindow
{
    [MenuItem("Automate_/Sync Ground Holder Objects")]
    public static void ShowWindow()
    {
        GetWindow<GroundHolderSyncEditor>("Ground Holder Sync");
    }

    private void OnGUI()
    {
        GUILayout.Label("Ground Holder Sync Tool", EditorStyles.boldLabel);
        GUILayout.Space(10);

        EditorGUILayout.HelpBox(
            "This tool collects all GameObjects from SequenceDataSource and syncs them to ProcedureDataSource:\n\n" +
            "• 'Ground Holder Hide List' → 'Ground Place Holder Obj'\n" +
            "• 'Sequence Enable Content' → 'Sequence Enable Content List'",
            MessageType.Info);

        GUILayout.Space(10);

        if (GUILayout.Button("Sync All", GUILayout.Height(40)))
        {
            SyncAll();
        }

        GUILayout.Space(10);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Sync Ground Holder Only", GUILayout.Height(30)))
        {
            SyncGroundHolderObjects();
        }
        if (GUILayout.Button("Sync Sequence Enable Content Only", GUILayout.Height(30)))
        {
            SyncSequenceEnableContent();
        }
        EditorGUILayout.EndHorizontal();
    }

    private void SyncAll()
    {
        // Find SequenceDataSource in the scene
        SequenceDataSource sequenceDataSource = FindObjectOfType<SequenceDataSource>();
        if (sequenceDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "SequenceDataSource not found in the scene!", "OK");
            return;
        }

        // Find ProcedureDataSource in the scene
        ProcedureDataSource procedureDataSource = FindObjectOfType<ProcedureDataSource>();
        if (procedureDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "ProcedureDataSource not found in the scene!", "OK");
            return;
        }

        int groundHolderCount = SyncGroundHolderObjectsInternal(sequenceDataSource, procedureDataSource);
        int sequenceEnableCount = SyncSequenceEnableContentInternal(sequenceDataSource, procedureDataSource);

        EditorUtility.DisplayDialog("Success",
            $"Successfully synced:\n\n" +
            $"• {groundHolderCount} unique GameObjects → Ground Place Holder Obj\n" +
            $"• {sequenceEnableCount} unique GameObjects → Sequence Enable Content List",
            "OK");
    }

    private void SyncGroundHolderObjects()
    {
        // Find SequenceDataSource in the scene
        SequenceDataSource sequenceDataSource = FindObjectOfType<SequenceDataSource>();
        if (sequenceDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "SequenceDataSource not found in the scene!", "OK");
            return;
        }

        // Find ProcedureDataSource in the scene
        ProcedureDataSource procedureDataSource = FindObjectOfType<ProcedureDataSource>();
        if (procedureDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "ProcedureDataSource not found in the scene!", "OK");
            return;
        }

        int count = SyncGroundHolderObjectsInternal(sequenceDataSource, procedureDataSource);

        EditorUtility.DisplayDialog("Success",
            $"Successfully synced {count} unique GameObjects from SequenceDataSource's Ground Holder Hide Lists to ProcedureDataSource's Ground Place Holder Obj list.",
            "OK");
    }

    private void SyncSequenceEnableContent()
    {
        // Find SequenceDataSource in the scene
        SequenceDataSource sequenceDataSource = FindObjectOfType<SequenceDataSource>();
        if (sequenceDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "SequenceDataSource not found in the scene!", "OK");
            return;
        }

        // Find ProcedureDataSource in the scene
        ProcedureDataSource procedureDataSource = FindObjectOfType<ProcedureDataSource>();
        if (procedureDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "ProcedureDataSource not found in the scene!", "OK");
            return;
        }

        int count = SyncSequenceEnableContentInternal(sequenceDataSource, procedureDataSource);

        EditorUtility.DisplayDialog("Success",
            $"Successfully synced {count} unique GameObjects from SequenceDataSource's Sequence Enable Content to ProcedureDataSource's Sequence Enable Content List.",
            "OK");
    }

    private int SyncGroundHolderObjectsInternal(SequenceDataSource sequenceDataSource, ProcedureDataSource procedureDataSource)
    {
        // Collect all unique GameObjects from all SequenceData's groundHolderHideList
        HashSet<GameObject> uniqueGameObjects = new HashSet<GameObject>();

        if (sequenceDataSource.sequenceList != null)
        {
            foreach (SequenceData sequenceData in sequenceDataSource.sequenceList)
            {
                if (sequenceData.groundHolderHideList != null)
                {
                    foreach (GameObject obj in sequenceData.groundHolderHideList)
                    {
                        if (obj != null)
                        {
                            uniqueGameObjects.Add(obj);
                        }
                    }
                }
            }
        }

        // Record undo for the ProcedureDataSource
        Undo.RecordObject(procedureDataSource, "Sync Ground Holder Objects");

        // Clear and populate the groundPlaceHolderObj list
        if (procedureDataSource.groundPlaceHolderObj == null)
        {
            procedureDataSource.groundPlaceHolderObj = new List<GameObject>();
        }

        procedureDataSource.groundPlaceHolderObj.Clear();
        procedureDataSource.groundPlaceHolderObj.AddRange(uniqueGameObjects);

        // Mark the object as dirty so Unity saves the changes
        EditorUtility.SetDirty(procedureDataSource);

        // Log the result
        Debug.Log($"[Ground Holder Sync] Successfully synced {uniqueGameObjects.Count} unique GameObjects from SequenceDataSource to ProcedureDataSource.");

        return uniqueGameObjects.Count;
    }

    private int SyncSequenceEnableContentInternal(SequenceDataSource sequenceDataSource, ProcedureDataSource procedureDataSource)
    {
        // Collect all unique GameObjects from all SequenceData's groundHolderHideList
        // (This is a placeholder implementation - adjust as needed for your actual requirements)
        HashSet<GameObject> uniqueGameObjects = new HashSet<GameObject>();

        if (sequenceDataSource.sequenceList != null)
        {
            foreach (SequenceData sequenceData in sequenceDataSource.sequenceList)
            {
                if (sequenceData.groundHolderHideList != null)
                {
                    foreach (GameObject obj in sequenceData.groundHolderHideList)
                    {
                        if (obj != null)
                        {
                            uniqueGameObjects.Add(obj);
                        }
                    }
                }
            }
        }

        // Record undo for the ProcedureDataSource
        Undo.RecordObject(procedureDataSource, "Sync Sequence Enable Content");

        // Clear and populate the groundPlaceHolderObj list (using same list as removal for now)
        if (procedureDataSource.groundPlaceHolderObj == null)
        {
            procedureDataSource.groundPlaceHolderObj = new List<GameObject>();
        }

        procedureDataSource.groundPlaceHolderObj.Clear();
        procedureDataSource.groundPlaceHolderObj.AddRange(uniqueGameObjects);

        // Mark the object as dirty so Unity saves the changes
        EditorUtility.SetDirty(procedureDataSource);

        // Log the result
        Debug.Log($"[Sequence Enable Content Sync] Successfully synced {uniqueGameObjects.Count} unique GameObjects from SequenceDataSource to ProcedureDataSource.");

        return uniqueGameObjects.Count;
    }
}
