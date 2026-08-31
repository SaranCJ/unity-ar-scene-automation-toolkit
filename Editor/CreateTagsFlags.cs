using UnityEngine;
using UnityEditor;
using System.IO;
using System.Linq;

public class CreateTagsFlags : MonoBehaviour
{
    private const string PREFAB_FOLDER_PATH = "Assets/models/TagsFlags_Prefab";
    
    [MenuItem("Automate_/Create Tags Flags at Center", false, 0)]
    static void ShowPrefabSelectionWindow()
    {
        PrefabSelectionWindow.ShowWindow();
    }
    
    [MenuItem("Automate_/Create Tags Flags at Center", true)]
    static bool ValidateShowPrefabSelectionWindow()
    {
        return Selection.gameObjects != null && Selection.gameObjects.Length > 0;
    }
    
    // Generic method to create GameObjects at center positions
    public static void CreateGameObjectsAtCenter(GameObject prefab)
    {
        // Check if there are selected GameObjects
        GameObject[] selectedObjects = Selection.gameObjects;
        
        if (selectedObjects == null || selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No Selection", "Please select one or more GameObjects first.", "OK");
            return;
        }
        
        // Create a list to store the newly created GameObjects for selection
        GameObject[] newGameObjects = new GameObject[selectedObjects.Length];
        
        // Group undo operations
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        string undoName = prefab != null ? $"Create {prefab.name} at Center" : "Create GameObject at Center";
        Undo.SetCurrentGroupName(undoName);
        
        // Process each selected GameObject
        for (int i = 0; i < selectedObjects.Length; i++)
        {
            GameObject selectedObject = selectedObjects[i];
            
            // Get the center position of the selected GameObject
            Vector3 centerPosition = GetCenterPosition(selectedObject);
            
            GameObject newGameObject;
            string newObjectName;
            
            if (prefab != null)
            {
                // Instantiate the prefab
                newGameObject = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                newObjectName = prefab.name; // Keep original prefab name
                newGameObject.name = newObjectName;
            }
            else
            {
                // Create empty GameObject
                newObjectName = selectedObjects.Length == 1 ? 
                    "GameObject at Center" : 
                    $"GameObject at Center ({selectedObject.name})";
                newGameObject = new GameObject(newObjectName);
            }
            
            // Set the parent to the selected GameObject
            newGameObject.transform.SetParent(selectedObject.transform);
            
            // Set the position to the center position
            newGameObject.transform.position = centerPosition;
            
            // Register the creation for undo
            Undo.RegisterCreatedObjectUndo(newGameObject, undoName);
            
            // Store the new GameObject for selection
            newGameObjects[i] = newGameObject;
            
            Debug.Log($"Created '{newObjectName}' as child of '{selectedObject.name}' at center position: {centerPosition}");
        }
        
        // Collapse the undo group
        Undo.CollapseUndoOperations(undoGroup);
        
        // Set all newly created GameObjects as selected
        Selection.objects = newGameObjects;
        
        // Show summary message
        string objectType = prefab != null ? prefab.name : "GameObject";
        string message = selectedObjects.Length == 1 ? 
            $"Created 1 {objectType} as child of selected GameObject." : 
            $"Created {selectedObjects.Length} {objectType}s as children of selected GameObjects.";
        Debug.Log(message);
    }
    
    /// <summary>
    /// Gets the center position of a GameObject based on its bounds
    /// </summary>
    /// <param name="gameObject">The GameObject to get the center position from</param>
    /// <returns>The center position in world space</returns>
    static Vector3 GetCenterPosition(GameObject gameObject)
    {
        // Try to get bounds from Renderer components
        Renderer[] renderers = gameObject.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds bounds = renderers[0].bounds;
            
            // Encapsulate all renderer bounds
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
            
            return bounds.center;
        }
        
        // Try to get bounds from Collider components
        Collider[] colliders = gameObject.GetComponentsInChildren<Collider>();
        if (colliders.Length > 0)
        {
            Bounds bounds = colliders[0].bounds;
            
            // Encapsulate all collider bounds
            for (int i = 1; i < colliders.Length; i++)
            {
                bounds.Encapsulate(colliders[i].bounds);
            }
            
            return bounds.center;
        }
        
        // If no renderers or colliders found, calculate center based on child transforms
        Transform[] childTransforms = gameObject.GetComponentsInChildren<Transform>();
        if (childTransforms.Length > 1) // More than just the parent transform
        {
            Vector3 center = Vector3.zero;
            int count = 0;
            
            foreach (Transform child in childTransforms)
            {
                if (child != gameObject.transform) // Skip the parent transform
                {
                    center += child.position;
                    count++;
                }
            }
            
            if (count > 0)
            {
                return center / count;
            }
        }
        
        // If all else fails, return the GameObject's transform position
        return gameObject.transform.position;
    }
}

public class PrefabSelectionWindow : EditorWindow
{
    private const string PREFAB_FOLDER_PATH = "Assets/models/TagsFlags_Prefab";
    private GameObject[] prefabs;
    private string[] prefabNames;
    private Vector2 scrollPosition;
    
    public static void ShowWindow()
    {
        PrefabSelectionWindow window = GetWindow<PrefabSelectionWindow>("Select Tags Flags");
        window.minSize = new Vector2(300, 400);
        window.LoadPrefabs();
        window.Show();
    }
    
    void LoadPrefabs()
    {
        // Get all prefab files from the specified folder
        string[] prefabGUIDs = AssetDatabase.FindAssets("t:Prefab", new[] { PREFAB_FOLDER_PATH });
        
        prefabs = new GameObject[prefabGUIDs.Length];
        prefabNames = new string[prefabGUIDs.Length];
        
        for (int i = 0; i < prefabGUIDs.Length; i++)
        {
            string assetPath = AssetDatabase.GUIDToAssetPath(prefabGUIDs[i]);
            prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            prefabNames[i] = Path.GetFileNameWithoutExtension(assetPath);
        }
    }
    
    void OnGUI()
    {
        if (prefabs == null || prefabs.Length == 0)
        {
            EditorGUILayout.HelpBox($"No prefabs found in folder: {PREFAB_FOLDER_PATH}", MessageType.Info);
            
            if (GUILayout.Button("Refresh"))
            {
                LoadPrefabs();
            }
            return;
        }
        
        EditorGUILayout.LabelField("Select a Tags Flags Prefab to Create at Center Positions", EditorStyles.boldLabel);
        EditorGUILayout.Space();
        
        // Check if GameObjects are selected
        bool hasSelection = Selection.gameObjects != null && Selection.gameObjects.Length > 0;
        if (!hasSelection)
        {
            EditorGUILayout.HelpBox("Please select one or more GameObjects in the scene first.", MessageType.Warning);
            EditorGUILayout.Space();
        }
        
        // Show selection info
        if (hasSelection)
        {
            EditorGUILayout.LabelField($"Selected Objects: {Selection.gameObjects.Length}", EditorStyles.miniLabel);
            EditorGUILayout.Space();
        }
        
        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
        
        for (int i = 0; i < prefabs.Length; i++)
        {
            if (prefabs[i] == null) continue;
            
            EditorGUILayout.BeginHorizontal();
            
            // Show prefab icon
            Texture2D icon = AssetPreview.GetAssetPreview(prefabs[i]);
            if (icon != null)
            {
                GUILayout.Label(icon, GUILayout.Width(32), GUILayout.Height(32));
            }
            else
            {
                GUILayout.Label(EditorGUIUtility.IconContent("Prefab Icon"), GUILayout.Width(32), GUILayout.Height(32));
            }
            
            EditorGUILayout.BeginVertical();
            EditorGUILayout.LabelField(prefabNames[i], EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Path: {AssetDatabase.GetAssetPath(prefabs[i])}", EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
            
            GUILayout.FlexibleSpace();
            
            // Create button
            EditorGUI.BeginDisabledGroup(!hasSelection);
            if (GUILayout.Button("Create", GUILayout.Width(60)))
            {
                CreateTagsFlags.CreateGameObjectsAtCenter(prefabs[i]);
                Close();
            }
            EditorGUI.EndDisabledGroup();
            
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space();
        }
        
        EditorGUILayout.EndScrollView();
        
        EditorGUILayout.Space();
        EditorGUILayout.BeginHorizontal();
        
        if (GUILayout.Button("Refresh List"))
        {
            LoadPrefabs();
        }
        
        if (GUILayout.Button("Close"))
        {
            Close();
        }
        
        EditorGUILayout.EndHorizontal();
    }
}
