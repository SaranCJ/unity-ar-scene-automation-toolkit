using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public static class CreatePivotAndCamerasWithSelectedNames
{
    [MenuItem("GameObject/01 Create Pivot Points From Selected", false, 10)]
    private static void CreatePivotPoints()
    {
        GameObject[] selectedObjects = Selection.gameObjects;

        if (!ValidateSelection(selectedObjects)) return;

        GameObject pivotParent = GetOrCreateParent("Pivot points");

        foreach (GameObject go in selectedObjects)
        {
            SequenceProperty seqProp = go.GetComponent<SequenceProperty>();
            if (seqProp == null)
            {
                Debug.LogWarning($"GameObject '{go.name}' is missing 'SequenceProperty'. Skipping.");
                continue;
            }

            int seqNum = seqProp.sequenceID;
            string gameObjectName = $"{go.name}_Piv_{seqNum}";

            if (GameObject.Find(gameObjectName) != null)
            {
                Debug.LogError($"GameObject already exists for selected pivot point: {gameObjectName}");
                continue;
            }

            GameObject newPivot = new GameObject(gameObjectName);
            newPivot.transform.parent = pivotParent.transform;

            SequenceDataSource sequenceDataSource = GameObject.FindObjectOfType<SequenceDataSource>();
            if (sequenceDataSource != null)
            {
                SequenceData[] sequenceDatas = sequenceDataSource.sequenceList.FindAll(x => x.sequenceID == seqNum).ToArray();
                foreach (var item in sequenceDatas)
                {
                    item.procedureObj = newPivot;
                }
            }
            else
            {
                Debug.LogWarning("No 'SequenceDataSource' found in scene.");
            }

            Undo.RegisterCreatedObjectUndo(newPivot, $"Create {newPivot.name}");
        }
    }

    [MenuItem("GameObject/02 Create Camera Point From Selected", false, 10)]
    private static void CreateCameraPoints()
    {
        GameObject[] selectedObjects = Selection.gameObjects;

        if (!ValidateSelection(selectedObjects)) return;

        GameObject cameraParent = GetOrCreateParent("Camera View");

        foreach (GameObject go in selectedObjects)
        {
            SequenceProperty seqProp = go.GetComponent<SequenceProperty>();
            if (seqProp == null)
            {
                Debug.LogWarning($"GameObject '{go.name}' is missing 'SequenceProperty'. Skipping.");
                continue;
            }

            int seqNum = seqProp.sequenceID;
            string gameObjectName = $"{go.name}_Cam_{seqNum}";

            if (GameObject.Find(gameObjectName) != null)
            {
                Debug.LogError($"GameObject already exists for selected camera point: {gameObjectName}");
                continue;
            }

            GameObject newCameraGO = new GameObject(gameObjectName);
            newCameraGO.transform.parent = cameraParent.transform;

            Camera cam = newCameraGO.AddComponent<Camera>();
            cam.fieldOfView = 35;
            cam.nearClipPlane = 0.1f;

            CustomViewRef customViewRef = go.GetComponent<CustomViewRef>();
            if (customViewRef != null)
            {
                customViewRef.viewRef = newCameraGO.transform;
            }
            else
            {
                Debug.LogWarning($"GameObject '{go.name}' does not have 'CustomViewRef'. Skipping viewRef assignment.");
            }

            Undo.RegisterCreatedObjectUndo(newCameraGO, $"Create {newCameraGO.name}");
        }
    }

    // Helper method to validate selection
    private static bool ValidateSelection(GameObject[] selectedObjects)
    {
        if (selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No GameObjects Selected", "Please select at least one GameObject.", "OK");
            return false;
        }
        return true;
    }

    // Helper method to get or create a parent object
    private static GameObject GetOrCreateParent(string parentName)
    {
        GameObject parent = GameObject.Find(parentName);
        if (parent == null)
        {
            parent = new GameObject(parentName);
        }
        return parent;
    }
}
