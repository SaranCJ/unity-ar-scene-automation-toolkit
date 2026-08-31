using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class ComponentSelectionDisabler : EditorWindow
{
    [MenuItem("Automate_/Untick Component Selection Options", false, 0)]
    public static void UntickComponentSelectionOptions()
    {
        // Find the SequenceDataSource in the scene
        SequenceDataSource sequenceDataSource = GameObject.FindObjectOfType<SequenceDataSource>();
        
        if (sequenceDataSource == null)
        {
            EditorUtility.DisplayDialog("Error", "No SequenceDataSource found in the scene!", "OK");
            return;
        }
        
        if (sequenceDataSource.sequenceList == null || sequenceDataSource.sequenceList.Count == 0)
        {
            EditorUtility.DisplayDialog("Info", "No sequences found in SequenceDataSource!", "OK");
            return;
        }
        
        // Record undo operation
        Undo.RecordObject(sequenceDataSource, "Untick Component Selection Options");
        
        int totalElementsProcessed = 0;
        int elementsModified = 0;
        
        // Iterate through all sequences
        foreach (SequenceData sequence in sequenceDataSource.sequenceList)
        {
            if (sequence.contentList != null)
            {
                // Process main content list
                foreach (Content content in sequence.contentList)
                {
                    totalElementsProcessed++;
                    
                    bool wasModified = false;
                    
                    // Untick isComponetSelection if it's true
                    if (content.isComponetSelection)
                    {
                        content.isComponetSelection = false;
                        wasModified = true;
                    }
                    
                    // Untick isComponetAvailable if it's true
                    if (content.isComponetAvailable)
                    {
                        content.isComponetAvailable = false;
                        wasModified = true;
                    }
                    
                    if (wasModified)
                    {
                        elementsModified++;
                    }
                    
                    // Process nested content list if it exists
                    if (content.nestedContentList != null)
                    {
                        foreach (Content nestedContent in content.nestedContentList)
                        {
                            totalElementsProcessed++;
                            
                            bool nestedWasModified = false;
                            
                            if (nestedContent.isComponetSelection)
                            {
                                nestedContent.isComponetSelection = false;
                                nestedWasModified = true;
                            }
                            
                            if (nestedContent.isComponetAvailable)
                            {
                                nestedContent.isComponetAvailable = false;
                                nestedWasModified = true;
                            }
                            
                            if (nestedWasModified)
                            {
                                elementsModified++;
                            }
                        }
                    }
                    
                    // Process component content list if it exists
                    if (content.componetConentList != null)
                    {
                        foreach (Content componentContent in content.componetConentList)
                        {
                            totalElementsProcessed++;
                            
                            bool componentWasModified = false;
                            
                            if (componentContent.isComponetSelection)
                            {
                                componentContent.isComponetSelection = false;
                                componentWasModified = true;
                            }
                            
                            if (componentContent.isComponetAvailable)
                            {
                                componentContent.isComponetAvailable = false;
                                componentWasModified = true;
                            }
                            
                            if (componentWasModified)
                            {
                                elementsModified++;
                            }
                        }
                    }
                }
            }
        }
        
        // Mark the scene as dirty so changes are saved
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        
        // Show completion message
        string message = $"Operation completed!\n\n" +
                        $"Total elements processed: {totalElementsProcessed}\n" +
                        $"Elements modified: {elementsModified}\n\n" +
                        $"All 'Is Component Selection' and 'Is Component Available' options have been unticked.";
        
        EditorUtility.DisplayDialog("Success", message, "OK");
        
        Debug.Log($"[ComponentSelectionHelper] Processed {totalElementsProcessed} elements, modified {elementsModified} elements");
    }
    
    // Validate menu item - only show when SequenceDataSource exists in scene
    [MenuItem("Automate_/Untick Component Selection Options", true)]
    public static bool ValidateUntickComponentSelectionOptions()
    {
        return GameObject.FindObjectOfType<SequenceDataSource>() != null;
    }
}