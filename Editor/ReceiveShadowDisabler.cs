using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using UnityEngine.Rendering; // For ShadowCastingMode

public class ReceiveShadowDisabler : EditorWindow
{
    // Disable receive & cast shadows for ALL MeshRenderers (no material filtering)
    [MenuItem("Automate_/ReceiveShadow - Disabler (All Meshes)", false, 0)]
    static void DisableReceiveShadowsAllMeshes()
    {
        GameObject[] selectedObjects = Selection.gameObjects;

        if (selectedObjects.Length == 0)
        {
            EditorUtility.DisplayDialog("No Selection", "Please select one or more parent GameObjects.", "OK");
            return;
        }

        int processedCount = 0;
        List<string> processedObjects = new List<string>();

        foreach (GameObject selectedObj in selectedObjects)
        {
            MeshRenderer[] meshRenderers = selectedObj.GetComponentsInChildren<MeshRenderer>(true);
            foreach (MeshRenderer mr in meshRenderers)
            {
                if (mr != null && (mr.receiveShadows || mr.shadowCastingMode != ShadowCastingMode.Off))
                {
                    Undo.RecordObject(mr, "Disable Receive Shadows (All Meshes)");
                    mr.receiveShadows = false;
                    if (mr.shadowCastingMode != ShadowCastingMode.Off)
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                    EditorUtility.SetDirty(mr);
                    processedCount++;
                    processedObjects.Add("• " + GetGameObjectPath(mr.gameObject));
                }
            }
        }

        if (processedCount > 0)
        {
            string message = $"Disabled 'Receive Shadows' and set 'Cast Shadows' Off on {processedCount} mesh(es):\n\n" + string.Join("\n", processedObjects);
            EditorUtility.DisplayDialog("Success", message, "OK");
        }
        else
        {
            EditorUtility.DisplayDialog("No Changes", "No MeshRenderers with Receive or Cast Shadows enabled were found in the selected objects.", "OK");
        }
    }

    static string GetGameObjectPath(GameObject obj)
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

    // Validation for the menu item
    [MenuItem("Automate_/ReceiveShadow - Disabler (All Meshes)", true)]
    static bool ValidateDisableReceiveShadowsAllMeshes()
    {
        return Selection.activeGameObject != null;
    }
}