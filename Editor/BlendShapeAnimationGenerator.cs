using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class BlendShapeAnimationGenerator : EditorWindow
{
    [MenuItem("Automate_/Generate BlendShape Animation", false, 0)]
    private static void GenerateBlendShapeAnimation()
    {
        // Get the selected GameObject
        GameObject selectedObject = Selection.activeGameObject;
        
        if (selectedObject == null)
        {
            EditorUtility.DisplayDialog("Error", "Please select the Animation GameObject first!", "OK");
            return;
        }
        
        // Find the Animator component
        Animator animator = selectedObject.GetComponent<Animator>();
        if (animator == null)
        {
            EditorUtility.DisplayDialog("Error", "No Animator component found on the selected GameObject!", "OK");
            return;
        }
        
        // Get the animation clip from the animator
        AnimationClip animationClip = null;
        if (animator.runtimeAnimatorController != null)
        {
            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            if (clips.Length > 0)
            {
                animationClip = clips[0]; // Use the first animation clip
            }
        }
        
        if (animationClip == null)
        {
            EditorUtility.DisplayDialog("Error", "No animation clip found in the Animator Controller!", "OK");
            return;
        }
        
        // Find the SkinnedMeshRenderer in children
        SkinnedMeshRenderer skinnedMeshRenderer = selectedObject.GetComponentInChildren<SkinnedMeshRenderer>();
        
        if (skinnedMeshRenderer == null)
        {
            EditorUtility.DisplayDialog("Error", "No SkinnedMeshRenderer found in the selected GameObject or its children!", "OK");
            return;
        }
        
        // Get the mesh and blend shape count
        Mesh mesh = skinnedMeshRenderer.sharedMesh;
        int blendShapeCount = mesh.blendShapeCount;
        
        if (blendShapeCount == 0)
        {
            EditorUtility.DisplayDialog("Error", "No blend shapes found in the mesh!", "OK");
            return;
        }
        
        // Get the relative path to the SkinnedMeshRenderer from the selected object
        string relativePath = GetRelativePath(selectedObject.transform, skinnedMeshRenderer.transform);
        
        // Create animation curves for each blend shape
        for (int i = 0; i < blendShapeCount; i++)
        {
            string blendShapeName = mesh.GetBlendShapeName(i);
            string propertyName = "blendShape." + blendShapeName;
            
            AnimationCurve curve = new AnimationCurve();
            
            // Set all frames to 0 first
            for (int frame = 0; frame <= blendShapeCount + 1; frame++)
            {
                float time = frame / animationClip.frameRate;
                curve.AddKey(time, 0f);
            }
            
            // Set the specific frame for this blend shape to 100
            int targetFrame = i + 2; // Frame 2 for first blend shape, frame 3 for second, etc.
            if (targetFrame <= blendShapeCount + 1)
            {
                float targetTime = targetFrame / animationClip.frameRate;
                
                // Remove the existing key at this time and add the new one
                for (int k = curve.length - 1; k >= 0; k--)
                {
                    if (Mathf.Approximately(curve[k].time, targetTime))
                    {
                        curve.RemoveKey(k);
                        break;
                    }
                }
                curve.AddKey(targetTime, 100f);
            }
            
            // Set the curve to the existing animation clip
            animationClip.SetCurve(relativePath, typeof(SkinnedMeshRenderer), propertyName, curve);
        }
        
        // Mark the animation clip as dirty so Unity saves the changes
        EditorUtility.SetDirty(animationClip);
        AssetDatabase.SaveAssets();
        
        EditorUtility.DisplayDialog("Success", 
            $"Keyframes added to existing animation clip successfully!\n" +
            $"Animation: {animationClip.name}\n" +
            $"Blend shapes animated: {blendShapeCount}\n" +
            $"Animation length: {(blendShapeCount + 1) / animationClip.frameRate:F2} seconds", 
            "OK");
    }
    
    private static string GetRelativePath(Transform root, Transform target)
    {
        if (root == target)
            return "";
        
        List<string> path = new List<string>();
        Transform current = target;
        
        while (current != root && current != null)
        {
            path.Insert(0, current.name);
            current = current.parent;
        }
        
        if (current == null)
        {
            // Target is not a child of root
            return target.name;
        }
        
        return string.Join("/", path.ToArray());
    }
    
    [MenuItem("Automate_/Generate BlendShape Animation", true)]
    private static bool ValidateGenerateBlendShapeAnimation()
    {
        // Only enable the menu item if a GameObject is selected
        return Selection.activeGameObject != null;
    }
} 