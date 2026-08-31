using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;

public class CreateRoutingAnimations
//AnimatorChildVisibilityController
{
    [MenuItem("Automate_/Create Routing Animations")]
    public static void CreateKeyframes()
    {
        // Get selected GameObject
        GameObject selectedObject = Selection.activeGameObject;
        
        if (selectedObject == null)
        {
            Debug.LogError("No GameObject selected!");
            return;
        }
        
        Animator animator = selectedObject.GetComponent<Animator>();
        if (animator == null)
        {
            Debug.LogError("Selected GameObject doesn't have an Animator component!");
            return;
        }
        
        if (animator.runtimeAnimatorController == null)
        {
            Debug.LogError("Animator doesn't have a Controller assigned!");
            return;
        }
        
        // Get all first-level children
        List<Transform> children = new List<Transform>();
        for (int i = 0; i < animator.transform.childCount; i++)
        {
            children.Add(animator.transform.GetChild(i));
        }
        
        if (children.Count == 0)
        {
            Debug.LogError("No first-level children found!");
            return;
        }
        
        // Get the first animation clip from the Animator Controller
        AnimationClip clip = GetFirstAnimationClipFromController(animator.runtimeAnimatorController);
        if (clip == null)
        {
            Debug.LogError("No animation clip found in the Animator Controller!");
            return;
        }
        
        Debug.Log($"Using animation clip: {clip.name}");
        
        float intervalTime = 0.05f;
        
        // Create keyframes for each child
        for (int childIndex = 0; childIndex < children.Count; childIndex++)
        {
            Transform child = children[childIndex];
            string relativePath = GetRelativePath(animator.transform, child);
            
            // Create animation curve for this child
            AnimationCurve curve = new AnimationCurve();
            
            // Add keyframe at time 0 (OFF)
            curve.AddKey(0f, 0f);
            
            // Add keyframe when this child should turn ON
            float turnOnTime = (childIndex + 1) * intervalTime;
            curve.AddKey(turnOnTime, 1f);
            
            // Add keyframe at the end to keep it ON
            float endTime = children.Count * intervalTime + 0.1f;
            curve.AddKey(endTime, 1f);
            
            // Set all keyframes to constant interpolation (instant on/off)
            for (int keyIndex = 0; keyIndex < curve.keys.Length; keyIndex++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, keyIndex, AnimationUtility.TangentMode.Constant);
                AnimationUtility.SetKeyRightTangentMode(curve, keyIndex, AnimationUtility.TangentMode.Constant);
            }
            
            // Apply the curve to the animation clip
            clip.SetCurve(relativePath, typeof(GameObject), "m_IsActive", curve);
            
            Debug.Log($"Added keyframes for: {child.name} at path: {relativePath}");
        }
        
        // Mark the clip as dirty to save changes
        EditorUtility.SetDirty(clip);
        AssetDatabase.SaveAssets();
        
        Debug.Log($"SUCCESS: Keyframes created for {children.Count} children with {intervalTime}s intervals in clip: {clip.name}");
    }
    
    private static string GetRelativePath(Transform root, Transform target)
    {
        string path = target.name;
        Transform current = target.parent;
        
        while (current != null && current != root)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }
        
        return path;
    }
    
    private static AnimationClip GetFirstAnimationClipFromController(RuntimeAnimatorController controller)
    {
        if (controller is AnimatorController animController)
        {
            // Get clips from all layers and states
            foreach (var layer in animController.layers)
            {
                foreach (var state in layer.stateMachine.states)
                {
                    if (state.state.motion is AnimationClip clip)
                    {
                        return clip;
                    }
                }
            }
        }
        
        // Alternative method: get all clips from the controller
        AnimationClip[] clips = controller.animationClips;
        if (clips.Length > 0)
        {
            return clips[0];
        }
        
        return null;
    }
}