using UnityEngine;
using UnityEditor;

[CustomEditor(typeof(MultiSplineImporter))]
public class MultiSplineImporterEditor : Editor
{
    public override void OnInspectorGUI()
    {
        // Draw the default fields
        DrawDefaultInspector();

        // Add a button
        MultiSplineImporter importer = (MultiSplineImporter)target;
        if (GUILayout.Button("Generate Splines"))
        {
            importer.GenerateSplines();
        }
    }
}
