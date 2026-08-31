using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class SelectAllMeshObjects : MonoBehaviour
{
    [MenuItem("Automate_/Select all Mesh objects", false, 0)]
    static void SelectAllMeshRenderers()
    {
        // Get currently selected GameObjects
        GameObject[] selectedObjects = Selection.gameObjects;
        
        if (selectedObjects.Length == 0)
        {
            Debug.LogWarning("No GameObjects selected. Please select one or more parent GameObjects first.");
            return;
        }
        
        List<GameObject> meshObjects = new List<GameObject>();
        
        // Process each selected parent object
        foreach (GameObject parent in selectedObjects)
        {
            // Find all MeshRenderer components in children (including the parent itself)
            MeshRenderer[] meshRenderers = parent.GetComponentsInChildren<MeshRenderer>();
            
            foreach (MeshRenderer meshRenderer in meshRenderers)
            {
                if (!meshObjects.Contains(meshRenderer.gameObject))
                {
                    meshObjects.Add(meshRenderer.gameObject);
                }
            }
        }
        
        if (meshObjects.Count > 0)
        {
            // Select all found GameObjects with MeshRenderer
            Selection.objects = meshObjects.ToArray();
            Debug.Log($"Selected {meshObjects.Count} GameObjects with MeshRenderer components.");
        }
        else
        {
            Debug.LogWarning("No GameObjects with MeshRenderer components found in the selected parent(s) or their children.");
        }
    }
    
    // Validate the menu item (only show when GameObjects are selected)
    [MenuItem("Automate_/Select all Mesh objects", true)]
    static bool ValidateSelectAllMeshRenderers()
    {
        return Selection.gameObjects.Length > 0;
    }
}