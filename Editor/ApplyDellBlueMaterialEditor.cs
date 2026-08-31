using UnityEngine;
using UnityEditor;

public class ApplyDellBlueMaterialEditor : EditorWindow
{
    private static Material dellBlueMaterial;
    private const string ArrowsPrefabFolder = "Assets/models/Arrows/prefab";

    [MenuItem("Automate_/Apply Dell Blue Material", false, 0)]
    static void ApplyDellBlueMaterialToSelected()
    {
        // Load the Dell Blue material from the specified path
        dellBlueMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/Dell_blue.mat");
        
        if (dellBlueMaterial == null)
        {
            EditorUtility.DisplayDialog("Material Not Found", 
                "Could not find Dell_blue.mat at Assets/Material/Dell_blue.mat\n\nPlease make sure the material exists at this location.", 
                "OK");
            return;
        }
        
        // Get all selected GameObjects
        GameObject[] selectedObjects = Selection.gameObjects;
        
        if (selectedObjects == null || selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No GameObject Selected", 
                "Please select one or more GameObjects in the hierarchy before using this tool.", 
                "OK");
            return;
        }
        
        // Apply the material to each selected GameObject
        ApplyMaterialToMultipleGameObjects(selectedObjects);
    }
    
    // Validate menu item (only show when at least one GameObject is selected)
    [MenuItem("Automate_/Apply Dell Blue Material", true)]
    static bool ValidateApplyDellBlueMaterial()
    {
        return Selection.gameObjects != null && Selection.gameObjects.Length > 0;
    }
    
    static void ApplyMaterialToMultipleGameObjects(GameObject[] targetObjects)
    {
        if (dellBlueMaterial == null || targetObjects == null || targetObjects.Length == 0)
            return;
            
        int totalMeshCount = 0;
        int totalMaterialSlotCount = 0;
        
        // Collect all mesh renderers (including skinned) for undo operation
        var allRenderers = new System.Collections.Generic.List<Renderer>();
        foreach (GameObject obj in targetObjects)
        {
            allRenderers.AddRange(obj.GetComponentsInChildren<MeshRenderer>());
            allRenderers.AddRange(obj.GetComponentsInChildren<SkinnedMeshRenderer>());
        }

        // Record undo operation for all renderers
        if (allRenderers.Count > 0)
        {
            Undo.RecordObjects(allRenderers.ToArray(), "Apply Dell Blue Material");
        }
        
        // Process each selected GameObject
        foreach (GameObject targetObject in targetObjects)
        {
            int meshCount = 0;
            int materialSlotCount = 0;
            
            // Get all MeshRenderer components in this GameObject and its children
            MeshRenderer[] meshRenderers = targetObject.GetComponentsInChildren<MeshRenderer>();
            
            foreach (MeshRenderer meshRenderer in meshRenderers)
            {
                // Skip arrow objects (by name or Arrows prefab folder origin)
                if (IsArrowRelated(meshRenderer.transform, targetObject.transform))
                    continue;

                // Create an array of Dell Blue materials for all material slots
                Material[] newMaterials = new Material[meshRenderer.materials.Length];
                
                // Fill all slots with Dell Blue material
                for (int i = 0; i < newMaterials.Length; i++)
                {
                    newMaterials[i] = dellBlueMaterial;
                    materialSlotCount++;
                }
                
                // Apply the materials
                meshRenderer.materials = newMaterials;
                meshCount++;
            }

            // Get all SkinnedMeshRenderer components in this GameObject and its children
            SkinnedMeshRenderer[] skinnedMeshRenderers = targetObject.GetComponentsInChildren<SkinnedMeshRenderer>();

            foreach (SkinnedMeshRenderer skinnedMeshRenderer in skinnedMeshRenderers)
            {
                // Skip arrow objects (by name or Arrows prefab folder origin)
                if (IsArrowRelated(skinnedMeshRenderer.transform, targetObject.transform))
                    continue;

                // Create an array of Dell Blue materials for all material slots
                Material[] newSkinnedMaterials = new Material[skinnedMeshRenderer.materials.Length];

                // Fill all slots with Dell Blue material
                for (int i = 0; i < newSkinnedMaterials.Length; i++)
                {
                    newSkinnedMaterials[i] = dellBlueMaterial;
                    materialSlotCount++;
                }

                // Apply the materials
                skinnedMeshRenderer.materials = newSkinnedMaterials;
                meshCount++;
            }

            // Mark scene as dirty so changes are saved
            EditorUtility.SetDirty(targetObject);
            
            Debug.Log($"Applied Dell Blue material to {meshCount} mesh renderers with {materialSlotCount} material slots in '{targetObject.name}'.");
            
            totalMeshCount += meshCount;
            totalMaterialSlotCount += materialSlotCount;
        }
        
        // Show result dialog with total counts
        string message = targetObjects.Length == 1 
            ? $"Applied Dell Blue material to {totalMeshCount} mesh renderers with a total of {totalMaterialSlotCount} material slots."
            : $"Applied Dell Blue material to {totalMeshCount} mesh renderers with a total of {totalMaterialSlotCount} material slots across {targetObjects.Length} GameObjects.";
            
        EditorUtility.DisplayDialog("Material Applied Successfully", message, "OK");
        
        Debug.Log($"Total: Applied Dell Blue material to {totalMeshCount} mesh renderers with {totalMaterialSlotCount} material slots across {targetObjects.Length} selected GameObjects.");
    }

    // Walks from 'current' up to and including 'stopAt', returning true if any GameObject
    // in that chain is named with "arrow" or originates from the Arrows prefab folder.
    static bool IsArrowRelated(Transform current, Transform stopAt)
    {
        string arrowsFolderLower = ArrowsPrefabFolder.ToLower();

        while (current != null)
        {
            if (current.name.ToLower().Contains("arrow"))
                return true;

            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(current.gameObject);
            if (!string.IsNullOrEmpty(prefabPath) && prefabPath.Replace('\\', '/').ToLower().StartsWith(arrowsFolderLower))
                return true;

            if (current == stopAt)
                break;

            current = current.parent;
        }

        return false;
    }
}