using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

public class TaskAutomator : EditorWindow
{
    class Step
    {
        public string label;
        public System.Action action;
        public bool completed;
        public bool requiresUserInput;
    }

    List<Step> steps;
    int currentStep = 0;
    bool isRunning = false;

    [MenuItem("Automate_/WebGL/Scene Setup")]
    public static void ShowWindow()
    {
        GetWindow<TaskAutomator>("Scene Setup");
    }

    void OnEnable()
    {
        steps = new List<Step>
        {
            new Step { label = "Create Source Structure", action = CreateHierarchy },
            new Step { label = "Move MT Children", action = MoveMTChildrenToARComponents },
            new Step { label = "Reselect Sequence IDs", action = ReselectSequenceIDs },
            new Step { label = "DataStitch - Source To ProcedureObj", action = DataStitchSourceToProcedureObj },

            new Step { label = "Create Clone Sequence Holders", action = () =>
                ExecuteMenu("Automate_/Create Clone Sequence Holders") },

            new Step { label = "Assign Clone to ProcedureDataSource", action = AssignCloneToProcedureDataSource },

            new Step {
                label = "Validate Content Objects",
                action = () => ExecuteMenu("Automate_/Validate Content Objects"),
                requiresUserInput = true
            },

            new Step {
                label = "Extra Content Data Stitch",
                action = () => ExecuteMenu("Automate_/Extra Content Data Stitch"),
                requiresUserInput = true
            },

            new Step {
                label = "Validate Extra Content",
                action = () => ExecuteMenu("Automate_/Validate Extra Content"),
                requiresUserInput = true
            }
        };
    }

    void OnGUI()
    {
        GUILayout.Label("Automation Progress", EditorStyles.boldLabel);
        GUILayout.Space(5);

        foreach (var step in steps)
        {
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.Toggle(step.completed, GUILayout.Width(20));

            GUILayout.Label(step.label);

            GUI.enabled = !isRunning;
            if (GUILayout.Button("Run This Step", GUILayout.Width(120)))
            {
                try
                {
                    Debug.Log($"▶ Running Single Step: {step.label}");

                    step.action.Invoke();
                    step.completed = true;

                    Repaint();
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"⛔ Failed: {step.label}\n{ex}");
                }
            }

            GUI.enabled = true;

            EditorGUILayout.EndHorizontal();
        }

        GUILayout.Space(15);

        GUI.enabled = !isRunning;
        if (GUILayout.Button("RUN ALL", GUILayout.Height(40)))
        {
            ResetSteps();
            currentStep = 0;
            isRunning = true;
            RunNextStep();
        }

        GUI.enabled = isRunning;
        if (GUILayout.Button("✅ Proceed to Next Step", GUILayout.Height(30)))
        {
            RunNextStep();
        }

        GUI.enabled = true;

        if (isRunning && currentStep < steps.Count && steps[currentStep - 1].requiresUserInput)
        {
            EditorGUILayout.HelpBox("⏸ Waiting: Review the validation window, then close it and click 'Proceed to Next Step' to continue.", MessageType.Info);
        }
    }

    void ResetSteps()
    {
        foreach (var s in steps)
            s.completed = false;
    }

    void RunNextStep()
    {
        if (currentStep >= steps.Count)
        {
            Debug.Log("✅ All steps completed successfully.");
            isRunning = false;
            return;
        }

        Step step = steps[currentStep];
        Debug.Log($"▶ Running: {step.label}");

        try
        {
            step.action.Invoke();
            step.completed = true;
            currentStep++;

            if (step.requiresUserInput)
            {
                Debug.Log($"⏸ Waiting for user input at: {step.label}");
                return;
            }

            EditorApplication.delayCall += RunNextStep;
        }
        catch
        {
            Debug.LogError($"⛔ Stopped at step: {step.label}");
            isRunning = false;
        }
    }

    // ----------------------------------------------------
    // STEP IMPLEMENTATIONS
    // ----------------------------------------------------

    void CreateHierarchy()
    {
        if (GameObject.Find("Source")) return;

        GameObject source = new GameObject("Source");
        GameObject clone = new GameObject("Clone");
        GameObject ar = new GameObject("AR Components");

        clone.transform.SetParent(source.transform);
        ar.transform.SetParent(source.transform);

        ResetTransform(source.transform);
        ResetTransform(clone.transform);
        ResetTransform(ar.transform);
    }

    void ResetTransform(Transform t)
    {
        t.localPosition = Vector3.zero;
        t.localRotation = Quaternion.identity;
        t.localScale = Vector3.one;
    }

    void MoveMTChildrenToARComponents()
    {
        GameObject ar = GameObject.Find("Source/AR Components");
        if (!ar) throw new System.Exception();

        foreach (Component c in Resources.FindObjectsOfTypeAll<Component>())
        {
            if (c == null) continue;
            GameObject go;
            try { go = c.gameObject; } catch { continue; }
            if (!go.scene.IsValid()) continue;

            string name = c.GetType().Name;
            if (name == "ModelTargetBehaviour" || name == "ModelTargetBehavior")
            {
                // If the MT object's parent has the same name, the parent is the
                // real MT container and its children (sibling content) should be moved.
                Transform mtParent = go.transform;
                if (mtParent.parent != null && mtParent.parent.name == mtParent.name)
                    mtParent = mtParent.parent;

                while (mtParent.childCount > 2)
                    mtParent.GetChild(2).SetParent(ar.transform);
            }
        }
    }

    void ReselectSequenceIDs()
    {
        SelectSequenceDataSource();
        EditorApplication.ExecuteMenuItem("Automate_/Reselect Seq ID's");
    }

    void DataStitchSourceToProcedureObj()
    {
        SelectSequenceDataSource();
        EditorApplication.ExecuteMenuItem("Automate_/DataStitch - Source To ProcedureObj");
    }

    void AssignCloneToProcedureDataSource()
    {
        GameObject clone = GameObject.Find("Source/Clone");
        if (!clone)
            throw new System.Exception("Clone object not found under Source");

        ProcedureDataSource procedureDataSource = Object.FindObjectOfType<ProcedureDataSource>();
        if (!procedureDataSource)
            throw new System.Exception("ProcedureDataSource not found in scene");

        procedureDataSource.CloneObj = clone;
        EditorUtility.SetDirty(procedureDataSource);
        Debug.Log("✅ Assigned Clone object to ProcedureDataSource.CloneObj");
    }

    void ExecuteMenu(string path)
    {
        if (!EditorApplication.ExecuteMenuItem(path))
            throw new System.Exception($"Menu failed: {path}");
    }

    void SelectSequenceDataSource()
    {
        foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (!go.scene.IsValid()) continue;
            if (go.name.Replace(" ", "").Contains("SequenceDataSource"))
            {
                Selection.activeGameObject = go;
                return;
            }
        }
        throw new System.Exception("SequenceDataSource not found");
    }
}
