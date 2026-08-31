using UnityEngine;
using UnityEditor;

public static class CreateGameObjectsFromSelection
{
    [MenuItem("GameObject/Create Pivot Points From Selected", false, 10)]
    private static void CreateGameObjects()
    {
        GameObject[] selectedObjects = Selection.gameObjects;

        if (selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No GameObjects Selected", "Please select at least one GameObject.", "OK");
            return;
        }

        GameObject pivotPoint = GameObject.Find("Pivot points");

        if(pivotPoint == null)
        {
            pivotPoint = new GameObject("Pivot points");
        }
        

        foreach (GameObject go in selectedObjects)
        {
            int seqNum =  go.GetComponent<SequenceProperty>().sequenceID;
            string gameObjectname = go.name + "_Piv_"+seqNum.ToString();
            // Create a new G
            // goameObject with the same name
            if(!GameObject.Find(gameObjectname))
            {
                GameObject newGameObject = new GameObject(gameObjectname);
                newGameObject.transform.parent = pivotPoint.transform;
                SequenceDataSource sequenceDataSource = GameObject.FindObjectOfType<SequenceDataSource>();
                SequenceData[] sequenceDatas = sequenceDataSource.sequenceList.FindAll(x => x.sequenceID == seqNum).ToArray();
                foreach(var item in sequenceDatas)
                {
                    item.procedureObj = newGameObject;
                }
                // Register the creation for undo functionality
                Undo.RegisterCreatedObjectUndo(newGameObject, "Create " + newGameObject.name);

            }
            else
            {
                Debug.LogError("Gameobject allready  exist with the same name for the selected pivot point : $ " + gameObjectname  + " $ ");
            }
        }
    }

    [MenuItem("GameObject/Create Camera Point From Selected", false, 10)]
    private static void CreateCameraGameObjects()
    {
        GameObject[] selectedObjects = Selection.gameObjects;

        if (selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No GameObjects Selected", "Please select at least one GameObject.", "OK");
            return;
        }

        GameObject pivotPoint = GameObject.Find("Camera View");

        if(pivotPoint == null)
        {
            pivotPoint = new GameObject("Camera View");
        }
        

        foreach (GameObject go in selectedObjects)
        {
            
            int seqNum =  go.GetComponent<SequenceProperty>().sequenceID;
            string gameObjectname = go.name + "_Cam_"+seqNum.ToString();
            CustomViewRef customViewRef = null;

            if(go.GetComponent<CustomViewRef>())
            {
               customViewRef = go.GetComponent<CustomViewRef>(); 
            }

            // Create a new G
            // goameObject with the same name
            if(!GameObject.Find(gameObjectname))
            {
                GameObject newGameObject = new GameObject(gameObjectname);
                newGameObject.transform.parent = pivotPoint.transform;
                Camera camera =  newGameObject.AddComponent<Camera>();
                camera.fieldOfView = 35;
                camera.nearClipPlane = 0.1f;

                customViewRef.viewRef = newGameObject.transform;

                // Register the creation for undo functionality
                Undo.RegisterCreatedObjectUndo(newGameObject, "Create " + newGameObject.name);

            }
            else
            {
                Debug.LogError("Gameobject allready  exist with the same name for the selected Camera point : $ " + gameObjectname  + " $ ");
            }
        }
    }
}
