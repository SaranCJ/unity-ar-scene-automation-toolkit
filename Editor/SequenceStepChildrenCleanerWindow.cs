using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SequenceTools
{
    public static class SequenceStepChildrenCleaner
    {
        private const string RemoveContainerName = "Remove";
        private const string InstallContainerName = "Install";

        [MenuItem("Automate_/Delete Step Children (Selection)")]
        private static void DeleteStepChildrenForSelection()
        {
            Run(Selection.gameObjects);
        }

        [MenuItem("Automate_/Delete Step Children (Selection)", true)]
        private static bool ValidateDeleteStepChildrenForSelection()
        {
            return Selection.gameObjects != null && Selection.gameObjects.Length > 0;
        }

        private static void Run(GameObject[] selectedRoots)
        {
            if (selectedRoots == null || selectedRoots.Length == 0)
            {
                EditorUtility.DisplayDialog("Delete Step Children", "No GameObjects selected.", "OK");
                return;
            }

            const bool includeInactive = true;
            const bool onlyRemoveInstallContainers = true;

            var processedSequences = 0;
            var processedSteps = 0;
            var deletedObjects = 0;

            try
            {
                Undo.IncrementCurrentGroup();
                var undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Delete Step Children");

                foreach (var root in selectedRoots)
                {
                    if (root == null)
                    {
                        continue;
                    }

                    processedSequences++;

                    foreach (var container in EnumerateContainers(root.transform, onlyRemoveInstallContainers))
                    {
                        if (container == null)
                        {
                            continue;
                        }

                        foreach (Transform step in container)
                        {
                            if (step == null)
                            {
                                continue;
                            }

                            if (!includeInactive && !step.gameObject.activeInHierarchy)
                            {
                                continue;
                            }

                            processedSteps++;

                            var toDelete = new List<GameObject>(step.childCount);
                            for (var i = 0; i < step.childCount; i++)
                            {
                                var child = step.GetChild(i);
                                if (child == null)
                                {
                                    continue;
                                }

                                if (!includeInactive && !child.gameObject.activeInHierarchy)
                                {
                                    continue;
                                }

                                toDelete.Add(child.gameObject);
                            }

                            foreach (var go in toDelete)
                            {
                                if (go == null)
                                {
                                    continue;
                                }

                                Undo.DestroyObjectImmediate(go);
                                deletedObjects++;
                            }
                        }
                    }
                }

                Undo.CollapseUndoOperations(undoGroup);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("Delete Step Children", "An error occurred. See Console for details.", "OK");
                return;
            }

            Debug.Log($"[SequenceStepChildrenCleaner] Sequences: {processedSequences}, Steps: {processedSteps}, Deleted objects: {deletedObjects}");
            EditorUtility.DisplayDialog(
                "Delete Step Children",
                $"Done.\n\nSequences processed: {processedSequences}\nSteps processed: {processedSteps}\nDeleted objects: {deletedObjects}",
                "OK");
        }

        private static IEnumerable<Transform> EnumerateContainers(Transform root, bool onlyRemoveInstallContainers)
        {
            if (root == null)
            {
                yield break;
            }

            if (onlyRemoveInstallContainers)
            {
                var remove = root.Find(RemoveContainerName);
                if (remove != null)
                {
                    yield return remove;
                }

                var install = root.Find(InstallContainerName);
                if (install != null)
                {
                    yield return install;
                }

                yield break;
            }

            foreach (Transform child in root)
            {
                if (child != null)
                {
                    yield return child;
                }
            }
        }
    }
}
