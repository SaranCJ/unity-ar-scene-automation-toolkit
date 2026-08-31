using UnityEngine;
using UnityEditor;

public class PrefabUnpackShortcut
{
    [MenuItem("Automate_/Unpack Prefab _d")] // Just D key (_ = no modifier)
    private static void UnpackPrefab()
    {
        // Get all currently selected GameObjects
        GameObject[] selectedObjects = Selection.gameObjects;
        
        if (selectedObjects == null || selectedObjects.Length == 0)
        {
            Debug.LogWarning("No GameObjects selected!");
            return;
        }
        
        int unpackedCount = 0;
        int skippedCount = 0;
        
        foreach (GameObject selectedObject in selectedObjects)
        {
            // Check if the selected object is a prefab instance
            if (PrefabUtility.IsPartOfPrefabInstance(selectedObject))
            {
                // Get the root of the prefab instance
                GameObject prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(selectedObject);
                
                if (prefabRoot != null)
                {
                    // Unpack the prefab (regular unpack, not completely)
                    PrefabUtility.UnpackPrefabInstance(prefabRoot, PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
                    Debug.Log($"Unpacked prefab: {prefabRoot.name}");
                    unpackedCount++;
                }
            }
            else
            {
                Debug.LogWarning($"Selected object '{selectedObject.name}' is not a prefab instance!");
                skippedCount++;
            }
        }
        
        Debug.Log($"Unpacking complete: {unpackedCount} prefabs unpacked, {skippedCount} objects skipped");
    }
    
    // Validate the menu item (grays out if not applicable)
    [MenuItem("Automate_/Unpack Prefab _d", true)]
    private static bool ValidateUnpackPrefab()
    {
        GameObject[] selectedObjects = Selection.gameObjects;
        
        if (selectedObjects == null || selectedObjects.Length == 0)
            return false;
        
        // Return true if at least one selected object is a prefab instance
        foreach (GameObject selectedObject in selectedObjects)
        {
            if (PrefabUtility.IsPartOfPrefabInstance(selectedObject))
                return true;
        }
        
        return false;
    }
}