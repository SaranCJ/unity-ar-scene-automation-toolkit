using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public class DeleteOutlineMaterialGameObjects : EditorWindow
{
    // Matches any material under the outline-material naming convention, regardless of
    // color, folder location, or copy/variant suffix: names starting with "OutlineMtl"
    // (e.g. "OutlineMtl_ Blue", "OutlineMtl_Green - Copy") or containing "Outline_"
    // anywhere (e.g. "Outline_ Blue_ 1"). Deliberately excludes unrelated packages like
    // QuickOutline's "OutlineFill"/"OutlineMask" and TextMeshPro's "SDF - Outline".

    private string _statusMessage = string.Empty;
    private MessageType _statusType = MessageType.None;

    [MenuItem("Automate_/Delete Outline Material GameObjects")]
    private static void ShowWindow()
    {
        GetWindow<DeleteOutlineMaterialGameObjects>("Delete Outline Mtl Objects");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Select object(s) in the Hierarchy (scene or Prefab Mode), or a prefab asset in", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("the Project window, then click below. Any GameObject under the selection whose", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("Renderer (MeshRenderer or SkinnedMeshRenderer) uses an outline material", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("(\"OutlineMtl...\" or containing \"Outline_\", any color/copy/variant) is deleted.", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("Scene/Prefab-Mode selections are deleted live (Save with Ctrl+S afterward).", EditorStyles.wordWrappedLabel);
        EditorGUILayout.LabelField("Project-only prefab assets are saved to disk immediately.", EditorStyles.wordWrappedLabel);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField($"Selected objects: {Selection.gameObjects.Length}");

        EditorGUILayout.Space();
        if (GUILayout.Button("Delete GameObjects With Outline Materials", GUILayout.Height(32)))
        {
            RunDeletion();
        }

        if (!string.IsNullOrEmpty(_statusMessage))
        {
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(_statusMessage, _statusType);
        }
    }

    private void RunDeletion()
    {
        var selected = Selection.gameObjects;
        if (selected.Length == 0)
        {
            _statusMessage = "Nothing selected. Select object(s) in the Hierarchy (or a prefab asset in the Project window) first.";
            _statusType = MessageType.Warning;
            return;
        }

        // Anything already loaded (a normal open scene, or a prefab open in Prefab Mode) has go.scene.IsValid() == true.
        // We operate on that live object graph directly, so scene-only additions/overrides (not yet part of the saved
        // prefab asset) are caught too. Only objects selected purely as an asset in the Project window (not open
        // anywhere) fall back to loading the prefab asset from disk.
        var liveRoots = new List<GameObject>();
        var assetPaths = new HashSet<string>();
        var unresolved = new List<string>();

        foreach (var go in selected)
        {
            if (go.scene.IsValid())
            {
                liveRoots.Add(go);
                continue;
            }

            string path = AssetDatabase.GetAssetPath(go);
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab"))
            {
                assetPaths.Add(path);
            }
            else
            {
                unresolved.Add(go.name);
            }
        }

        if (liveRoots.Count == 0 && assetPaths.Count == 0)
        {
            _statusMessage = "None of the selected objects resolved to a scene object or a prefab asset.";
            _statusType = MessageType.Warning;
            return;
        }

        // Renderer is the common base of MeshRenderer and SkinnedMeshRenderer, so this
        // catches skinned meshes (e.g. armor/rig parts) too, not just static meshes.
        bool Matches(Renderer r) => r.sharedMaterials.Any(IsTargetMaterial);

        // Preview scan first, so nothing is touched until the user confirms.
        var previewLines = new List<string>();
        var liveHits = new Dictionary<GameObject, List<GameObject>>();

        foreach (var root in liveRoots)
        {
            var hits = root.GetComponentsInChildren<Renderer>(true).Where(Matches)
                .Select(r => r.gameObject).Distinct().ToList();
            if (hits.Count > 0)
            {
                liveHits[root] = hits;
                previewLines.Add($"[Live: {root.scene.name}] {GetHierarchyPath(root)} ({hits.Count}):\n  " +
                    string.Join("\n  ", hits.Select(GetHierarchyPath)));
            }
        }

        var perPrefabTargets = new Dictionary<string, List<string>>();
        foreach (var path in assetPaths)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var hits = root.GetComponentsInChildren<Renderer>(true).Where(Matches)
                    .Select(r => GetHierarchyPath(r.gameObject)).ToList();

                if (hits.Count > 0)
                {
                    perPrefabTargets[path] = hits;
                    previewLines.Add($"[Asset] {path} ({hits.Count}):\n  " + string.Join("\n  ", hits));
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        int totalCount = liveHits.Sum(kv => kv.Value.Count) + perPrefabTargets.Sum(kv => kv.Value.Count);

        if (totalCount == 0)
        {
            _statusMessage = "No GameObjects using an outline material were found in the selection.";
            _statusType = MessageType.Info;
            return;
        }

        Debug.Log($"Delete Outline Material GameObjects: about to delete {totalCount} GameObject(s):\n" +
            string.Join("\n\n", previewLines));

        int deletedCount = 0;
        var resultLog = new List<string>();
        var dirtyScenes = new HashSet<Scene>();

        foreach (var hits in liveHits.Values)
        {
            foreach (var go in hits)
            {
                // Already destroyed as a child of an earlier entry in this same batch.
                if (go == null) continue;

                resultLog.Add($"[Live: {go.scene.name}] {GetHierarchyPath(go)}");
                dirtyScenes.Add(go.scene);
                Undo.DestroyObjectImmediate(go);
                deletedCount++;
            }
        }

        foreach (var scene in dirtyScenes)
        {
            if (scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(scene);
            }
        }

        foreach (var path in perPrefabTargets.Keys)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            var toDelete = root.GetComponentsInChildren<Renderer>(true).Where(Matches)
                .Select(r => r.gameObject).ToList();

            foreach (var go in toDelete)
            {
                // Already destroyed as a child of an earlier entry in this same batch.
                if (go == null) continue;

                resultLog.Add($"[Asset] {path}  ::  {GetHierarchyPath(go)}");
                Object.DestroyImmediate(go);
                deletedCount++;
            }

            PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"Deleted {deletedCount} GameObject(s):\n" + string.Join("\n", resultLog));

        if (unresolved.Count > 0)
        {
            Debug.LogWarning("Could not resolve a scene object or prefab asset for: " + string.Join(", ", unresolved));
        }

        if (dirtyScenes.Count > 0)
        {
            Debug.LogWarning("Modified live scene(s)/Prefab Mode content — remember to Save (Ctrl+S): " +
                string.Join(", ", dirtyScenes.Select(s => string.IsNullOrEmpty(s.name) ? "(unsaved scene)" : s.name)));
        }

        _statusMessage = $"Deleted {deletedCount} GameObject(s). See Console for details.";
        _statusType = MessageType.Info;
    }

    private static bool IsTargetMaterial(Material m)
    {
        if (m == null) return false;
        string n = m.name.ToLowerInvariant().Replace(" ", "");
        return n.StartsWith("outlinemtl") || n.Contains("outline_");
    }

    private static string GetHierarchyPath(GameObject go)
    {
        string path = go.name;
        var t = go.transform.parent;
        while (t != null)
        {
            path = t.name + "/" + path;
            t = t.parent;
        }
        return path;
    }
}
