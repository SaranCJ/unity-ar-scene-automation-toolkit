using UnityEngine;
using UnityEditor;
using UnityEngine.Splines;
using Unity.Mathematics;

/// <summary>
/// Editor menu item to quickly place arrow prefabs along a selected spline
/// </summary>
public static class SplineArrowPlacementMenu
{
    private const string ARROW_PREFAB_PATH = "Assets/models/Arrows/prefab/Routing Arrow_.prefab";
    private const float DEFAULT_SPACING = 0.005f;
    
    [MenuItem("Automate_/Place Arrows Along Spline", false, 10)]
    static void PlaceArrowsAlongSpline()
    {
        // Check if a GameObject is selected
        GameObject selectedObject = Selection.activeGameObject;
        if (selectedObject == null)
        {
            EditorUtility.DisplayDialog("No Selection", "Please select a GameObject with a SplineContainer component.", "OK");
            return;
        }
        
        // Check if the selected object has a SplineContainer
        SplineContainer splineContainer = selectedObject.GetComponent<SplineContainer>();
        if (splineContainer == null)
        {
            EditorUtility.DisplayDialog("No Spline Container", "The selected GameObject must have a SplineContainer component.", "OK");
            return;
        }
        
        // Check if spline has any splines
        if (splineContainer.Splines == null || splineContainer.Splines.Count == 0)
        {
            EditorUtility.DisplayDialog("No Splines", "The SplineContainer has no splines to place arrows on.", "OK");
            return;
        }
        
        // Load the arrow prefab
        GameObject arrowPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ARROW_PREFAB_PATH);
        if (arrowPrefab == null)
        {
            EditorUtility.DisplayDialog("Arrow Prefab Not Found", 
                $"Could not find the arrow prefab at:\n{ARROW_PREFAB_PATH}\n\nPlease make sure the prefab exists at this location.", "OK");
            return;
        }
        
        // Record undo operation
        Undo.SetCurrentGroupName("Place Arrows Along Spline");
        int undoGroup = Undo.GetCurrentGroup();
        
        try
        {
            PlaceArrows(splineContainer, arrowPrefab, selectedObject.transform);
            EditorUtility.DisplayDialog("Success", "Arrows have been placed along the spline!", "OK");
        }
        catch (System.Exception e)
        {
            EditorUtility.DisplayDialog("Error", $"An error occurred while placing arrows:\n{e.Message}", "OK");
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }
    }
    
    // Validate menu item - only show when a GameObject with SplineContainer is selected
    [MenuItem("Automate_/Place Arrows Along Spline", true)]
    static bool ValidatePlaceArrowsAlongSpline()
    {
        GameObject selectedObject = Selection.activeGameObject;
        return selectedObject != null && selectedObject.GetComponent<SplineContainer>() != null;
    }
    
    static void PlaceArrows(SplineContainer splineContainer, GameObject arrowPrefab, Transform parentTransform)
    {
        // Get the first spline
        Spline spline = splineContainer.Splines[0];
        float splineLength = spline.GetLength();
        
        if (splineLength <= 0)
        {
            Debug.LogWarning("Spline length is zero or negative!");
            return;
        }
        
        // Create parent object for arrows
        GameObject arrowParent = new GameObject("Arrow Instances");
        Undo.RegisterCreatedObjectUndo(arrowParent, "Create Arrow Parent");
        arrowParent.transform.SetParent(parentTransform);
        arrowParent.transform.localPosition = Vector3.zero;
        arrowParent.transform.localRotation = Quaternion.identity;
        arrowParent.transform.localScale = Vector3.one;
        
        // Calculate number of arrows to place
        int arrowCount = Mathf.FloorToInt(splineLength / DEFAULT_SPACING) + 1;
        
        for (int i = 0; i < arrowCount; i++)
        {
            // Calculate normalized position along spline (0 to 1)
            float t = arrowCount > 1 ? (float)i / (arrowCount - 1) : 0.5f;
            
            // Get position and rotation at this point on the spline
            splineContainer.Evaluate(0, t, out float3 position, out float3 tangent, out float3 up);
            
            // Create arrow instance using PrefabUtility for proper prefab connection
            GameObject arrowInstance = (GameObject)PrefabUtility.InstantiatePrefab(arrowPrefab, arrowParent.transform);
            Undo.RegisterCreatedObjectUndo(arrowInstance, "Create Arrow Instance");
            
            // Set position
            arrowInstance.transform.position = position;
            
            // Set rotation to align with spline direction
            if (!math.all(tangent == 0))
            {
                Quaternion splineRotation = Quaternion.LookRotation(tangent, up);
                arrowInstance.transform.rotation = splineRotation;
            }
            
            // Name the instance
            arrowInstance.name = $"Arrow_{i}";
        }
        
        Debug.Log($"Placed {arrowCount} arrows along the spline with spacing of {DEFAULT_SPACING} units.");
    }
}
