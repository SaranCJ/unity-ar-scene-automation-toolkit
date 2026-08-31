// Copyright (c) 2025
// Utility to find Animator Controller usage in the currently open scene

#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace EditorUtilities
{
    public static class AnimatorUsageFinder
    {
        [MenuItem("Automate_/Find Animator Usage", false, 0)]
        private static void FindAnimatorUsage()
        {
            GameObject activeGameObject = Selection.activeGameObject;
            if (activeGameObject == null)
            {
                EditorUtility.DisplayDialog(
                    "Find Animator Usage",
                    "No GameObject is selected. Please select a GameObject with an Animator component.",
                    "OK");
                return;
            }

            Animator selectedAnimator = activeGameObject.GetComponent<Animator>();
            if (selectedAnimator == null)
            {
                EditorUtility.DisplayDialog(
                    "Find Animator Usage",
                    $"The selected GameObject '{activeGameObject.name}' does not have an Animator component.",
                    "OK");
                return;
            }

            RuntimeAnimatorController selectedController = selectedAnimator.runtimeAnimatorController;
            if (selectedController == null)
            {
                EditorUtility.DisplayDialog(
                    "Find Animator Usage",
                    "The Animator on the selected GameObject does not reference a Controller.",
                    "OK");
                return;
            }

            // Find all Animators in loaded scenes (including disabled and inactive objects)
            // Note: Using Resources.FindObjectsOfTypeAll will also return assets/prefabs; we want scene objects only, so use FindObjectsOfType with includeInactive: true.
#if UNITY_2020_1_OR_NEWER
            Animator[] allAnimatorsInScenes = Object.FindObjectsOfType<Animator>(true);
#else
            Animator[] allAnimatorsInScenes = Object.FindObjectsOfType<Animator>();
#endif

            List<GameObject> matchingGameObjects = new List<GameObject>();
            foreach (Animator animator in allAnimatorsInScenes)
            {
                if (animator == null)
                {
                    continue;
                }

                if (animator.runtimeAnimatorController == selectedController)
                {
                    matchingGameObjects.Add(animator.gameObject);
                }
            }

            matchingGameObjects = matchingGameObjects
                .Distinct() // just in case
                .OrderBy(go => GetHierarchyPath(go.transform))
                .ToList();

            string controllerName = AssetDatabase.GetAssetPath(selectedController);
            if (string.IsNullOrEmpty(controllerName))
            {
                controllerName = selectedController.name;
            }

            // Build message: show up to N items in the dialog, copy full list to clipboard
            const int maxItemsInDialog = 20;
            StringBuilder completeListBuilder = new StringBuilder();
            completeListBuilder.AppendLine($"Animator Controller: {controllerName}");
            completeListBuilder.AppendLine($"Matched GameObjects: {matchingGameObjects.Count}");
            completeListBuilder.AppendLine();

            for (int i = 0; i < matchingGameObjects.Count; i++)
            {
                string path = GetHierarchyPath(matchingGameObjects[i].transform);
                completeListBuilder.AppendLine($"{i + 1}. {path}");
            }

            EditorGUIUtility.systemCopyBuffer = completeListBuilder.ToString();

            StringBuilder dialogBuilder = new StringBuilder();
            dialogBuilder.AppendLine($"Animator Controller:\n{controllerName}");
            dialogBuilder.AppendLine($"Total Uses In Scene: {matchingGameObjects.Count}");

            int itemsToShow = Mathf.Min(maxItemsInDialog, matchingGameObjects.Count);
            if (itemsToShow > 0)
            {
                dialogBuilder.AppendLine();
                dialogBuilder.AppendLine("GameObjects (first " + itemsToShow + "):");
                for (int i = 0; i < itemsToShow; i++)
                {
                    dialogBuilder.AppendLine($"{i + 1}. {GetHierarchyPath(matchingGameObjects[i].transform)}");
                }
                if (matchingGameObjects.Count > itemsToShow)
                {
                    dialogBuilder.AppendLine($"... and {matchingGameObjects.Count - itemsToShow} more.\n(Full list copied to clipboard.)");
                }
                else
                {
                    dialogBuilder.AppendLine("\n(Full list copied to clipboard.)");
                }
            }

            bool highlight = EditorUtility.DisplayDialog(
                "Animator Usage",
                dialogBuilder.ToString(),
                "Ping All", "OK");

            if (highlight)
            {
                foreach (GameObject go in matchingGameObjects)
                {
                    EditorGUIUtility.PingObject(go);
                }
            }
        }

        private static string GetHierarchyPath(Transform transform)
        {
            // Build path from root to this object
            List<string> names = new List<string>();
            Transform current = transform;
            while (current != null)
            {
                names.Add(current.name);
                current = current.parent;
            }
            names.Reverse();
            return string.Join("/", names);
        }
    }
}
#endif


