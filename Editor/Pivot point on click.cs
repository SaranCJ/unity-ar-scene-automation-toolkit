using UnityEngine;
using UnityEditor;

[InitializeOnLoad]
public class PivotPointOnClick
{
    static PivotPointOnClick()
    {
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        Event e = Event.current;
        
        // Check for Ctrl + Shift + Left Mouse Click
        if (e.type == EventType.MouseDown && 
            e.button == 0 && // Left mouse button
            e.control && 
            e.shift)
        {
            // Only proceed if we have a selected GameObject
            if (Selection.activeGameObject != null)
            {
                HandlePivotPointAdjustment(e, sceneView);
            }
        }
    }

    private static void HandlePivotPointAdjustment(Event e, SceneView sceneView)
    {
        GameObject selectedObject = Selection.activeGameObject;
        
        Debug.Log($"Selected object: {selectedObject.name}");
        Debug.Log($"Attempting to find object at mouse position: {e.mousePosition}");
        
        Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        Vector3 hitPoint = Vector3.zero;
        bool foundHitPoint = false;
        
        // First try Physics raycast (for objects with colliders)
        RaycastHit hit;
        if (Physics.Raycast(ray, out hit, Mathf.Infinity))
        {
            Debug.Log($"Physics raycast hit object: {hit.collider.name} at position: {hit.point}");
            hitPoint = hit.point;
            foundHitPoint = true;
        }
        else
        {
            Debug.Log("Physics raycast failed, using Unity's object picking system...");
            
            // Use Unity's built-in object picking (same as clicking to select)
            GameObject pickedObject = HandleUtility.PickGameObject(e.mousePosition, false);
            
            if (pickedObject != null)
            {
                Debug.Log($"Unity picked object: {pickedObject.name}");
                Debug.Log($"Picked object full path: {GetGameObjectPath(pickedObject)}");
                
                // Use HandleUtility.ClosestPointToPolyLine for more accurate surface detection
                hitPoint = GetSurfacePoint(ray, pickedObject);
                foundHitPoint = true;
                Debug.Log($"Using surface point: {hitPoint}");
            }
            else
            {
                Debug.Log("No object found at mouse position. Make sure you're clicking on a visible 3D object.");
            }
        }
        
        if (foundHitPoint)
        {
            Debug.Log($"Valid hit point found. Adjusting pivot for: {selectedObject.name}");
            
            // Record undo operation for the selected object
            Undo.RecordObject(selectedObject.transform, "Adjust Pivot Point");
            
            // Also record undo for mesh filter if it exists
            MeshFilter selectedMeshFilter = selectedObject.GetComponent<MeshFilter>();
            if (selectedMeshFilter != null)
            {
                Undo.RecordObject(selectedMeshFilter, "Adjust Pivot Point Mesh");
            }
            
            // Adjust the pivot point by moving the object
            AdjustPivotPoint(selectedObject, hitPoint);
            
            // Mark the scene as dirty to ensure changes are saved
            EditorUtility.SetDirty(selectedObject);
            
            // Consume the event so it doesn't propagate
            e.Use();
            
            Debug.Log($"Pivot point of '{selectedObject.name}' adjusted to world position: {hitPoint}");
            
            // Repaint the scene view to show changes
            sceneView.Repaint();
        }
    }
    
    private static Vector3 GetRayPlaneIntersection(Ray ray, Vector3 planePoint)
    {
        // Create a plane at the object's position facing the camera
        Vector3 cameraForward = SceneView.lastActiveSceneView.camera.transform.forward;
        Plane plane = new Plane(-cameraForward, planePoint);
        
        float distance;
        if (plane.Raycast(ray, out distance))
        {
            return ray.GetPoint(distance);
        }
        
        // Fallback to the plane point if raycast fails
        return planePoint;
    }
    
    private static Vector3 GetSurfacePoint(Ray ray, GameObject pickedObject)
    {
        // Try to get the renderer bounds first
        Renderer renderer = pickedObject.GetComponent<Renderer>();
        if (renderer != null)
        {
            Bounds bounds = renderer.bounds;
            
            // Find intersection with the bounds
            if (bounds.IntersectRay(ray, out float distance))
            {
                Vector3 intersectionPoint = ray.GetPoint(distance);
                Debug.Log($"Bounds intersection at: {intersectionPoint}, distance: {distance}");
                return intersectionPoint;
            }
        }
        
        // Fallback: Use the closest point on the object's bounds to the ray
        if (renderer != null)
        {
            Vector3 closestPoint = renderer.bounds.ClosestPoint(ray.origin + ray.direction * 100f);
            Debug.Log($"Using closest point on bounds: {closestPoint}");
            return closestPoint;
        }
        
        // Final fallback: Use ray-plane intersection with object center
        Debug.Log("Using ray-plane intersection fallback");
        return GetRayPlaneIntersection(ray, pickedObject.transform.position);
    }
    
    private static string GetGameObjectPath(GameObject obj)
    {
        string path = obj.name;
        Transform parent = obj.transform.parent;
        while (parent != null)
        {
            path = parent.name + "/" + path;
            parent = parent.parent;
        }
        return path;
    }

    private static void AdjustPivotPoint(GameObject gameObject, Vector3 newPivotWorldPosition)
    {
        Transform transform = gameObject.transform;
        
        Debug.Log($"Original position: {transform.position}, New pivot position: {newPivotWorldPosition}");
        
        // Calculate the offset from current pivot to new pivot in world space
        Vector3 pivotOffset = newPivotWorldPosition - transform.position;
        
        Debug.Log($"Pivot offset: {pivotOffset}");
        
        // Move the transform to the new pivot position
        transform.position = newPivotWorldPosition;
        
        // Handle mesh adjustment for the main object only
        MeshFilter meshFilter = gameObject.GetComponent<MeshFilter>();
        if (meshFilter != null && meshFilter.sharedMesh != null)
        {
            Debug.Log($"Adjusting mesh for: {gameObject.name}");
            // Convert pivot offset to local space for mesh adjustment
            Vector3 localPivotOffset = transform.InverseTransformVector(pivotOffset);
            AdjustMeshPivot(meshFilter, localPivotOffset);
        }
        else
        {
            Debug.Log($"No mesh filter found on {gameObject.name}. Only position changed.");
        }
        
        Debug.Log($"Pivot adjustment complete. New position: {transform.position}");
    }
    
    private static void AdjustMeshPivot(MeshFilter meshFilter, Vector3 pivotOffset)
    {
        Mesh originalMesh = meshFilter.sharedMesh;
        
        // Create a new mesh instance to avoid modifying the original asset
        Mesh newMesh = Object.Instantiate(originalMesh);
        newMesh.name = originalMesh.name + "_PivotAdjusted";
        
        Vector3[] vertices = newMesh.vertices;
        
        // Offset all vertices by the negative pivot offset to keep visual appearance the same
        // while the transform position represents the new pivot
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] -= pivotOffset;
        }
        
        newMesh.vertices = vertices;
        newMesh.RecalculateBounds();
        newMesh.RecalculateNormals();
        newMesh.RecalculateTangents();
        
        // Assign the new mesh
        meshFilter.mesh = newMesh;
        
        // Register the new mesh for undo
        Undo.RegisterCreatedObjectUndo(newMesh, "Create Adjusted Mesh");
    }
}
