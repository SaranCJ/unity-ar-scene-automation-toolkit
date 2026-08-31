using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;

// Validates the "Show Clone Content" list under each Content element in SequenceDataSource
public class ValidateExtraContent : EditorWindow
{
    private Vector2 _scroll;
    private readonly List<string> _results = new List<string>();

    private int _totalContentsChecked = 0;
    private int _invalidEntries = 0;

    [MenuItem("Automate_/Validate Extra Content", false, 1)]
    public static void OpenWindow()
    {
        var w = GetWindow<ValidateExtraContent>("Validate Extra Content");
        w.Validate();
    }

    private void Validate()
    {
        _results.Clear();
        _totalContentsChecked = 0;
        _invalidEntries = 0;

        SequenceDataSource sds = FindObjectOfType<SequenceDataSource>();
        if (sds == null)
        {
            _results.Add("❌ ERROR: No SequenceDataSource found in the scene!");
            return;
        }

        if (sds.sequenceList == null || sds.sequenceList.Count == 0)
        {
            _results.Add("❌ ERROR: SequenceDataSource has no sequences!");
            return;
        }

        foreach (var seq in sds.sequenceList)
        {
            if (seq.contentList == null) continue;
            for (int i = 0; i < seq.contentList.Count; i++)
            {
                CheckContent(seq.contentList[i], seq.sequenceNameVal, seq.sequenceID, i, -1);
            }
        }

        string summary = $"📊 SUMMARY: Checked {_totalContentsChecked} content entries, {_invalidEntries} with missing Show Clone Content";
        _results.Insert(0, summary);
        Debug.Log($"Show Clone Content Validation: {_totalContentsChecked} checked, {_invalidEntries} invalid.");
    }

    private static IList<GameObject> GetShowCloneList(object content)
    {
        if (content == null) return null;
        var t = content.GetType();
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // Try common names as field or property
        foreach (var name in new[] { "ShowCloneContent", "showCloneContent" })
        {
            var f = t.GetField(name, flags);
            if (f != null) return CoerceToList(f.GetValue(content));

            var p = t.GetProperty(name, flags);
            if (p != null) return CoerceToList(p.GetValue(content, null));
        }

        // Auto-property backing field pattern
        var backing = t.GetField("<ShowCloneContent>k__BackingField", flags);
        if (backing != null) return CoerceToList(backing.GetValue(content));

        return null;

        IList<GameObject> CoerceToList(object raw)
        {
            if (raw == null) return null;
            if (raw is IList<GameObject> typed) return typed;
            if (raw is GameObject[] arr) return new List<GameObject>(arr);
            if (raw is IEnumerable<GameObject> enumerable) return new List<GameObject>(enumerable);
            if (raw is IEnumerable nongeneric)
            {
                var list = new List<GameObject>();
                foreach (var item in nongeneric)
                {
                    if (item is GameObject go) list.Add(go);
                }
                return list;
            }
            return null;
        }
    }

    private void CheckContent(Content content, string sequenceNameVal, int sequenceID, int contentIndex, int nestedIndex)
    {
        _totalContentsChecked++;

        // Only validate Show Clone Content if this is NOT a nesting parent element
        // When isNestedStepsAvailable is true, the parent element won't have game objects in Show Clone Content
        // but we still need to validate the nested content items
        if (!content.isNestedStepsAvailable)
        {
            // Read Show Clone Content using robust reflection (field or property, any accessibility)
            IList<GameObject> list = GetShowCloneList(content);

            bool invalid = false;
            int nullCount = 0;
            int count = list != null ? list.Count : 0;

            if (list == null || count == 0)
            {
                invalid = true; // must have at least one element
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    if (list[i] == null) nullCount++;
                }
                if (nullCount > 0) invalid = true; // every element should be assigned to a GameObject
            }

            if (invalid)
            {
                _invalidEntries++;
                string stepInfo = !string.IsNullOrEmpty(content.stepTxt) ? content.stepTxt : "No Step Text";
                string location = nestedIndex >= 0
                    ? $"Sequence ID: {sequenceID} | Name: {sequenceNameVal} | Step[{contentIndex}] -> Nested[{nestedIndex}] | {stepInfo}"
                    : $"Sequence ID: {sequenceID} | Name: {sequenceNameVal} | Step[{contentIndex}] | {stepInfo}";

                if (list == null)
                {
                    _results.Add($"❌ {location} | Show Clone Content: field/property missing or null");
                }
                else if (count == 0)
                {
                    _results.Add($"❌ {location} | Show Clone Content: list/array is empty (needs ≥ 1 GameObject)");
                }
                else if (nullCount > 0)
                {
                    _results.Add($"❌ {location} | Show Clone Content: {nullCount} null element(s) out of {count}");
                }
            }
        }

        // Always recurse into nested content if any (even for nesting parent elements)
        if (content.nestedContentList != null)
        {
            for (int j = 0; j < content.nestedContentList.Count; j++)
            {
                CheckContent(content.nestedContentList[j], sequenceNameVal, sequenceID, contentIndex, j);
            }
        }
    }

    private void OnGUI()
    {
        GUILayout.Label("Show Clone Content Validator", EditorStyles.boldLabel);

        EditorGUILayout.Space();
        if (GUILayout.Button("Refresh Validation", GUILayout.Height(28)))
        {
            Validate();
        }

        EditorGUILayout.Space();

        if (_results.Count == 0)
        {
            EditorGUILayout.HelpBox("Click 'Refresh Validation' to validate the Show Clone Content lists.", MessageType.Info);
            return;
        }

        // Summary first line with color cue
        Color old = GUI.color;
        GUI.color = _invalidEntries > 0 ? Color.yellow : Color.green;
        EditorGUILayout.LabelField(_results[0], EditorStyles.boldLabel);
        GUI.color = old;
        EditorGUILayout.Space();

        if (_invalidEntries == 0)
        {
            EditorGUILayout.HelpBox("✅ All Show Clone Content lists are valid!", MessageType.Info);
        }
        else
        {
            EditorGUILayout.LabelField($"Issues found ({_invalidEntries}):", EditorStyles.boldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            GUI.color = Color.red;
            for (int i = 1; i < _results.Count; i++) // skip summary
            {
                EditorGUILayout.LabelField(_results[i]);
            }
            GUI.color = old;
            EditorGUILayout.EndScrollView();
        }

        EditorGUILayout.Space();
        if (GUILayout.Button("Select SequenceDataSource in Scene"))
        {
            var sds = FindObjectOfType<SequenceDataSource>();
            if (sds != null)
            {
                Selection.activeGameObject = sds.gameObject;
                EditorGUIUtility.PingObject(sds.gameObject);
            }
        }
    }
}
