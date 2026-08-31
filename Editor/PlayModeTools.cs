using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Persist Play Mode Changes (Editor only) - single ON/OFF switch.
///
/// Menu: Automate_ > Play Mode > Persist Play Mode Changes
///
/// While the switch is ON, everything YOU do to the scene during Play Mode is recorded and
/// re-applied to the edit-time scene as soon as Play Mode stops:
///
///   - Transform edits (move / rotate / scale, in the Scene view or the Inspector)
///   - Enable/disable, rename, layer and tag changes
///   - Inspector field edits on any component (including object references)
///   - Objects you create (duplicate, GameObject menu, prefab dragged into the scene)
///   - Objects you delete
///   - Objects you re-parent in the Hierarchy
///   - Components you add during Play Mode
///
/// What it deliberately does NOT persist: anything your runtime scripts do on their own
/// (spawned clones, destroyed objects, animated transforms, runtime field mutations).
/// Only edits that go through the Editor - i.e. actions performed by you - are recorded.
///
/// After applying, the scene is marked dirty; save it (Ctrl+S) to keep the result.
/// The whole apply step is a single Undo operation, so Ctrl+Z reverts all of it.
///
/// No runtime scripts are modified.
/// </summary>
[InitializeOnLoad]
public static class PlayModePersistChanges
{
    private const string MenuPath = "Automate_/Play Mode/Persist Play Mode Changes";
    private const string EnabledKey = "PlayModePersistChanges.Enabled";

    // SessionState survives domain reloads (script recompiles, exiting Play Mode) but not an Editor restart.
    private const string StateFileKey = "PlayModePersistChanges.StateFile";
    private const string PayloadFileKey = "PlayModePersistChanges.PayloadFile";

    private const string UndoName = "Persist Play Mode Changes";
    private const string LogPrefix = "[Persist Play Mode]";

    /// <summary>
    /// Structural changes (create / delete / re-parent / add component) are only persisted for objects
    /// the user actually selected during Play Mode. Without this gate, objects that runtime scripts spawn
    /// or destroy would be written into the scene as well, which would wreck it on the first Play.
    /// Property edits do not need this gate: they can only originate from the Editor in the first place.
    /// </summary>
    private const bool RequireSelectionForStructuralChanges = true;

    // ---------------------------------------------------------------------------------------------
    // Recording state (rebuilt from disk when a domain reload happens in the middle of Play Mode)
    // ---------------------------------------------------------------------------------------------

    private static readonly HashSet<int> BaselineIds = new HashSet<int>();
    private static readonly Dictionary<int, ObjectEntry> Edits = new Dictionary<int, ObjectEntry>();
    private static readonly Dictionary<string, PropertyEdit> Properties = new Dictionary<string, PropertyEdit>(StringComparer.Ordinal);
    private static readonly HashSet<int> CreatedRootIds = new HashSet<int>();
    private static readonly HashSet<int> HierarchyChangedIds = new HashSet<int>();
    private static readonly HashSet<int> StructureChangedIds = new HashSet<int>();
    private static readonly HashSet<int> EverSelectedIds = new HashSet<int>();

    /// <summary>Identity of objects the user selected, captured while they are still alive so a deletion can be replayed.</summary>
    private static readonly Dictionary<int, ObjectRef> SelectedRefs = new Dictionary<int, ObjectRef>();
    private static readonly List<ObjectRef> DeletedRefs = new List<ObjectRef>();

    private static readonly Dictionary<int, string> GlobalIdCache = new Dictionary<int, string>();
    private static readonly Dictionary<string, bool> IsObjectReferenceCache = new Dictionary<string, bool>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Type> TypeCache = new Dictionary<string, Type>(StringComparer.Ordinal);

    private static bool _recording;

    static PlayModePersistChanges()
    {
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
        AssemblyReloadEvents.afterAssemblyReload += OnAfterAssemblyReload;
        Undo.postprocessModifications += OnPostprocessModifications;
        ObjectChangeEvents.changesPublished += OnChangesPublished;
        Selection.selectionChanged += OnSelectionChanged;
    }

    private static bool IsEnabled => EditorPrefs.GetBool(EnabledKey, false);

    // ---------------------------------------------------------------------------------------------
    // Menu (one switch, nothing else)
    // ---------------------------------------------------------------------------------------------

    [MenuItem(MenuPath)]
    private static void ToggleEnabled()
    {
        bool enabled = !IsEnabled;
        EditorPrefs.SetBool(EnabledKey, enabled);

        if (!enabled)
        {
            StopRecording();
            ClearPayload();
            Debug.Log($"{LogPrefix} OFF - Play Mode changes are discarded again.");
            return;
        }

        if (EditorApplication.isPlaying && !_recording)
        {
            // Turned on mid-play: everything that exists right now becomes the baseline, so only
            // what you do from here on is recorded.
            StartRecording();
            Debug.Log($"{LogPrefix} ON - recording started from this moment (objects already in the scene are treated as unchanged).");
            return;
        }

        Debug.Log($"{LogPrefix} ON - your Play Mode edits will be applied back to the scene when you stop.");
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleEnabledValidate()
    {
        Menu.SetChecked(MenuPath, IsEnabled);
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Play Mode / domain reload lifecycle
    // ---------------------------------------------------------------------------------------------

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        switch (state)
        {
            case PlayModeStateChange.EnteredPlayMode:
                ClearPayload();
                if (IsEnabled)
                    SafeRun(StartRecording);
                break;

            case PlayModeStateChange.ExitingPlayMode:
                if (_recording && IsEnabled)
                    SafeRun(BuildPayloadFromRecording);
                StopRecording();
                break;

            case PlayModeStateChange.EnteredEditMode:
                EditorApplication.delayCall += () => SafeRun(ApplyPendingPayload);
                break;
        }
    }

    private static void OnBeforeAssemblyReload()
    {
        if (_recording && EditorApplication.isPlaying)
            SafeRun(SaveRecordingState);
    }

    private static void OnAfterAssemblyReload()
    {
        if (EditorApplication.isPlaying && IsEnabled)
            SafeRun(LoadRecordingState);
    }

    private static void StartRecording()
    {
        ResetRecording();

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.IsValid() || !scene.isLoaded) continue;

            foreach (var root in scene.GetRootGameObjects())
                CollectInstanceIds(root != null ? root.transform : null, BaselineIds);
        }

        _recording = true;
        CaptureCurrentSelection();
    }

    private static void StopRecording()
    {
        _recording = false;
        ResetRecording();
        DeleteWorkingFile(SessionState.GetString(StateFileKey, string.Empty));
        SessionState.EraseString(StateFileKey);
    }

    private static void ResetRecording()
    {
        BaselineIds.Clear();
        Edits.Clear();
        Properties.Clear();
        CreatedRootIds.Clear();
        HierarchyChangedIds.Clear();
        StructureChangedIds.Clear();
        EverSelectedIds.Clear();
        SelectedRefs.Clear();
        DeletedRefs.Clear();
        GlobalIdCache.Clear();
        IsObjectReferenceCache.Clear();
    }

    private static void CollectInstanceIds(Transform t, HashSet<int> into)
    {
        if (t == null) return;

        into.Add(t.gameObject.GetInstanceID());
        for (int i = 0; i < t.childCount; i++)
            CollectInstanceIds(t.GetChild(i), into);
    }

    // ---------------------------------------------------------------------------------------------
    // Recording - selection (used as the "the user did this" signal for structural changes)
    // ---------------------------------------------------------------------------------------------

    private static void OnSelectionChanged()
    {
        if (!_recording || !EditorApplication.isPlaying)
            return;

        SafeRun(CaptureCurrentSelection);
    }

    private static void CaptureCurrentSelection()
    {
        var selected = Selection.gameObjects;
        if (selected == null) return;

        foreach (var go in selected)
        {
            if (go == null || !IsInLoadedScene(go)) continue;

            int id = go.GetInstanceID();
            EverSelectedIds.Add(id);

            // Only objects that existed before Play Mode can be deleted from the edit-time scene,
            // and their identity has to be captured now, while the object is still alive.
            if (BaselineIds.Contains(id) && !SelectedRefs.ContainsKey(id))
                SelectedRefs[id] = BuildObjectRef(go);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Recording - property modifications (Inspector edits, Scene view handles, ...)
    // ---------------------------------------------------------------------------------------------

    private static UndoPropertyModification[] OnPostprocessModifications(UndoPropertyModification[] modifications)
    {
        if (!_recording || !EditorApplication.isPlaying || modifications == null)
            return modifications;

        foreach (var modification in modifications)
        {
            try { RecordModification(modification); }
            catch (Exception ex) { Debug.LogException(ex); }
        }

        return modifications;
    }

    private static void RecordModification(UndoPropertyModification modification)
    {
        var target = modification.currentValue?.target;
        if (target == null) return;

        string propertyPath = modification.currentValue.propertyPath;
        string value = modification.currentValue.value;

        if (target is Transform transform)
        {
            if (!IsInLoadedScene(transform.gameObject)) return;
            RecordTransformChange(transform, propertyPath, value);
            return;
        }

        if (target is GameObject gameObject)
        {
            if (!IsInLoadedScene(gameObject)) return;
            RecordGameObjectChange(gameObject, propertyPath, value);
            return;
        }

        if (target is Component component)
        {
            if (component.gameObject == null || !IsInLoadedScene(component.gameObject)) return;
            RecordComponentChange(component, modification, propertyPath, value);
        }
    }

    private static void RecordTransformChange(Transform t, string propertyPath, string value)
    {
        var entry = GetOrCreateEntry(t.gameObject);
        if (entry == null || string.IsNullOrEmpty(propertyPath)) return;

        if (propertyPath.StartsWith("m_LocalPosition", StringComparison.Ordinal))
        {
            entry.hasPosition = true;
            entry.localPosition = WithChannel(t.localPosition, propertyPath, value);
        }
        else if (propertyPath.StartsWith("m_LocalScale", StringComparison.Ordinal))
        {
            entry.hasScale = true;
            entry.localScale = WithChannel(t.localScale, propertyPath, value);
        }
        else if (propertyPath.StartsWith("m_LocalRotation", StringComparison.Ordinal))
        {
            var q = t.localRotation;
            if (TryParseFloat(value, out float f))
            {
                if (propertyPath.EndsWith(".x", StringComparison.Ordinal)) q.x = f;
                else if (propertyPath.EndsWith(".y", StringComparison.Ordinal)) q.y = f;
                else if (propertyPath.EndsWith(".z", StringComparison.Ordinal)) q.z = f;
                else if (propertyPath.EndsWith(".w", StringComparison.Ordinal)) q.w = f;
            }

            entry.hasRotation = true;
            entry.hasEuler = false;
            entry.localRotation = q;
        }
        else if (propertyPath.StartsWith("m_LocalEulerAnglesHint", StringComparison.Ordinal))
        {
            // Typing angles in the Inspector edits the euler hint; keep the exact numbers the user typed
            // so the Inspector shows the same values after Play Mode (e.g. 370 does not become 10).
            var euler = WithChannel(t.localEulerAngles, propertyPath, value);
            entry.hasRotation = true;
            entry.hasEuler = true;
            entry.localEuler = euler;
            entry.localRotation = Quaternion.Euler(euler);
        }
    }

    private static void RecordGameObjectChange(GameObject go, string propertyPath, string value)
    {
        var entry = GetOrCreateEntry(go);
        if (entry == null || string.IsNullOrEmpty(propertyPath)) return;

        switch (propertyPath)
        {
            case "m_IsActive":
                entry.hasActive = true;
                entry.activeSelf = TryParseBool(value, out bool active) ? active : go.activeSelf;
                break;

            case "m_Name":
                entry.hasName = true;
                entry.newName = !string.IsNullOrEmpty(value) ? value : go.name;
                break;

            case "m_Layer":
                entry.hasLayer = true;
                entry.layer = int.TryParse(value, out int layer) ? layer : go.layer;
                break;

            case "m_TagString":
                entry.hasTag = true;
                entry.tag = !string.IsNullOrEmpty(value) ? value : go.tag;
                break;
        }
    }

    private static void RecordComponentChange(Component component, UndoPropertyModification modification, string propertyPath, string value)
    {
        if (string.IsNullOrWhiteSpace(propertyPath)) return;

        var type = component.GetType();
        int componentIndex = GetComponentIndex(component);
        if (componentIndex < 0) return;

        var owner = BuildObjectRef(component.gameObject);
        var edit = new PropertyEdit
        {
            owner = owner,
            componentGid = GetGlobalId(component),
            componentType = type.AssemblyQualifiedName,
            componentIndex = componentIndex,
            propertyPath = propertyPath,
            value = value ?? string.Empty
        };

        var objectReference = modification.currentValue.objectReference;
        if (objectReference != null)
        {
            edit.isObjectReference = true;
            edit.reference = CaptureRef(objectReference);
        }
        else if (IsObjectReferenceProperty(component, propertyPath))
        {
            // The user cleared a reference field - that is a real edit and has to be replayed as "set to None".
            edit.isObjectReference = true;
            edit.reference = new RefValue { isNull = true };
        }

        Properties[edit.Key] = edit;
    }

    private static bool IsObjectReferenceProperty(Component component, string propertyPath)
    {
        string key = component.GetType().FullName + "|" + propertyPath;
        if (IsObjectReferenceCache.TryGetValue(key, out bool cached))
            return cached;

        bool result = false;
        try
        {
            using var so = new SerializedObject(component);
            var prop = so.FindProperty(propertyPath);
            result = prop != null && prop.propertyType == SerializedPropertyType.ObjectReference;
        }
        catch { result = false; }

        IsObjectReferenceCache[key] = result;
        return result;
    }

    // ---------------------------------------------------------------------------------------------
    // Recording - structural changes (create / delete / re-parent / add component)
    // ---------------------------------------------------------------------------------------------

    private static void OnChangesPublished(ref ObjectChangeEventStream stream)
    {
        if (!_recording || !EditorApplication.isPlaying)
            return;

        try
        {
            for (int i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        stream.GetCreateGameObjectHierarchyEvent(i, out var created);
                        if (!BaselineIds.Contains(created.instanceId))
                            CreatedRootIds.Add(created.instanceId);
                        break;

                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                        stream.GetDestroyGameObjectHierarchyEvent(i, out var destroyed);
                        RecordDestroy(destroyed.instanceId);
                        break;

                    case ObjectChangeKind.ChangeGameObjectParent:
                        stream.GetChangeGameObjectParentEvent(i, out var reparented);
                        HierarchyChangedIds.Add(reparented.instanceId);
                        break;

                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(i, out var structure);
                        StructureChangedIds.Add(structure.instanceId);
                        break;

                    // ChangeGameObjectStructureHierarchy is deliberately ignored: it fires on the PARENT
                    // of every object that appears or disappears, so acting on it would re-write the
                    // transform of every parent a runtime spawner touches.
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
    }

    private static void RecordDestroy(int instanceId)
    {
        // The object is already gone here, so its identity can only come from the selection cache -
        // which is exactly the gate we want: the user can only delete what they selected first.
        if (!SelectedRefs.TryGetValue(instanceId, out var reference) || reference == null)
            return;

        CreatedRootIds.Remove(instanceId);
        Edits.Remove(instanceId);

        foreach (var deleted in DeletedRefs)
        {
            if (deleted != null && deleted.instanceId == instanceId)
                return;
        }

        DeletedRefs.Add(reference);
    }

    // ---------------------------------------------------------------------------------------------
    // Building the payload when Play Mode stops
    // ---------------------------------------------------------------------------------------------

    private static void BuildPayloadFromRecording()
    {
        var payload = new PersistPayload { capturedAtUtc = DateTime.UtcNow.ToString("o") };

        CaptureCreatedObjects(payload);
        CaptureExistingObjectEdits(payload);
        CapturePropertyEdits(payload);
        payload.deleted.AddRange(DeletedRefs);

        if (payload.IsEmpty)
        {
            ClearPayload();
            return;
        }

        string path = GetWorkingFilePath("pending.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, EditorJsonUtility.ToJson(payload));
        SessionState.SetString(PayloadFileKey, path);
    }

    private static void CaptureCreatedObjects(PersistPayload payload)
    {
        int nextTempId = 1;

        foreach (int rootId in CreatedRootIds)
        {
            if (RequireSelectionForStructuralChanges && !EverSelectedIds.Contains(rootId))
                continue;

            var go = EditorUtility.InstanceIDToObject(rootId) as GameObject;
            if (go == null) continue;                       // created and deleted again during Play Mode
            if (!IsInLoadedScene(go)) continue;
            if (HasCreatedAncestor(go)) continue;           // captured as part of its parent's hierarchy

            var parent = go.transform.parent;
            var entry = CaptureCreatedHierarchy(go, ref nextTempId, 0, payload.created);
            if (entry == null) continue;

            entry.hasParent = true;
            entry.parent = parent != null ? BuildObjectRef(parent.gameObject) : null;
        }
    }

    private static ObjectEntry CaptureCreatedHierarchy(GameObject go, ref int nextTempId, int parentTempId, List<ObjectEntry> into)
    {
        if (go == null) return null;

        var t = go.transform;
        var entry = new ObjectEntry
        {
            target = BuildObjectRef(go),
            isNew = true,
            tempId = nextTempId++,
            parentTempId = parentTempId,
            siblingIndex = t.GetSiblingIndex(),

            hasPosition = true,
            localPosition = t.localPosition,
            hasRotation = true,
            localRotation = t.localRotation,
            hasEuler = true,
            localEuler = t.localEulerAngles,
            hasScale = true,
            localScale = t.localScale,

            hasActive = true,
            activeSelf = go.activeSelf,
            hasName = true,
            newName = go.name,
            hasLayer = true,
            layer = go.layer,
            hasTag = true,
            tag = SafeGetTag(go),

            prefabAssetGuid = GetPrefabAssetGuid(go)
        };

        into.Add(entry);

        // A prefab instance is re-created from the prefab asset itself - no need to rebuild its
        // component stack by hand, and re-creating children would duplicate the prefab contents.
        if (!string.IsNullOrEmpty(entry.prefabAssetGuid))
            return entry;

        entry.components = CaptureComponents(go);

        for (int i = 0; i < t.childCount; i++)
        {
            var child = t.GetChild(i);
            if (child == null) continue;

            if (BaselineIds.Contains(child.gameObject.GetInstanceID()))
            {
                // An existing object was dragged under the new object: move it instead of cloning it.
                HierarchyChangedIds.Add(child.gameObject.GetInstanceID());
                EverSelectedIds.Add(child.gameObject.GetInstanceID());
                continue;
            }

            CaptureCreatedHierarchy(child.gameObject, ref nextTempId, entry.tempId, into);
        }

        return entry;
    }

    private static bool HasCreatedAncestor(GameObject go)
    {
        var parent = go.transform.parent;
        while (parent != null)
        {
            if (CreatedRootIds.Contains(parent.gameObject.GetInstanceID()))
                return true;

            if (!BaselineIds.Contains(parent.gameObject.GetInstanceID()))
                return true;    // parent is new as well, so this object comes with it

            parent = parent.parent;
        }

        return false;
    }

    private static void CaptureExistingObjectEdits(PersistPayload payload)
    {
        var byInstanceId = new Dictionary<int, ObjectEntry>();

        foreach (var kvp in Edits)
        {
            if (!BaselineIds.Contains(kvp.Key)) continue;   // new objects are captured whole, above

            var go = EditorUtility.InstanceIDToObject(kvp.Key) as GameObject;
            if (go == null) continue;                       // deleted during Play Mode
            if (!IsInLoadedScene(go)) continue;

            var entry = kvp.Value;
            entry.target = BuildObjectRef(go);               // refresh identity while the object is alive
            byInstanceId[kvp.Key] = entry;
        }

        if (RequireSelectionForStructuralChanges)
        {
            HierarchyChangedIds.IntersectWith(EverSelectedIds);
            StructureChangedIds.IntersectWith(EverSelectedIds);
        }

        foreach (int id in HierarchyChangedIds)
        {
            if (!BaselineIds.Contains(id)) continue;

            var go = EditorUtility.InstanceIDToObject(id) as GameObject;
            if (go == null || !IsInLoadedScene(go)) continue;

            var entry = GetOrCreatePayloadEntry(byInstanceId, go);
            var t = go.transform;

            entry.hasParent = true;
            entry.parent = t.parent != null ? BuildObjectRef(t.parent.gameObject) : null;
            entry.siblingIndex = t.GetSiblingIndex();

            // Re-parenting always changes the local transform, so take the values as they are now.
            entry.hasPosition = true;
            entry.localPosition = t.localPosition;
            entry.hasRotation = true;
            entry.hasEuler = false;
            entry.localRotation = t.localRotation;
            entry.hasScale = true;
            entry.localScale = t.localScale;
        }

        foreach (int id in StructureChangedIds)
        {
            if (!BaselineIds.Contains(id)) continue;

            var go = EditorUtility.InstanceIDToObject(id) as GameObject;
            if (go == null || !IsInLoadedScene(go)) continue;

            var entry = GetOrCreatePayloadEntry(byInstanceId, go);
            entry.components = CaptureComponents(go);   // only the missing ones are added on apply
        }

        payload.edits.AddRange(byInstanceId.Values);
    }

    private static ObjectEntry GetOrCreatePayloadEntry(Dictionary<int, ObjectEntry> map, GameObject go)
    {
        int id = go.GetInstanceID();
        if (map.TryGetValue(id, out var entry) && entry != null)
            return entry;

        entry = new ObjectEntry { target = BuildObjectRef(go) };
        map[id] = entry;
        return entry;
    }

    private static void CapturePropertyEdits(PersistPayload payload)
    {
        foreach (var edit in Properties.Values)
        {
            if (edit?.owner == null) continue;

            var go = EditorUtility.InstanceIDToObject(edit.owner.instanceId) as GameObject;
            if (go == null) continue;                                 // owner was deleted
            if (!BaselineIds.Contains(edit.owner.instanceId)) continue; // new object: captured whole
            if (!IsInLoadedScene(go)) continue;

            edit.owner = BuildObjectRef(go);
            payload.properties.Add(edit);
        }

        ExpandArraySizeEdits(payload.properties);
    }

    /// <summary>
    /// Resizing a list in the Inspector only reports "Array.size". Expand it into per-element
    /// overrides while the objects are still alive, otherwise the list comes back empty.
    /// </summary>
    private static void ExpandArraySizeEdits(List<PropertyEdit> edits)
    {
        if (edits == null || edits.Count == 0) return;

        var sizeEdits = new List<PropertyEdit>();
        var keys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var edit in edits)
        {
            if (edit == null || string.IsNullOrEmpty(edit.propertyPath)) continue;
            keys.Add(edit.Key);

            if (edit.propertyPath.EndsWith(".Array.size", StringComparison.Ordinal))
                sizeEdits.Add(edit);
        }

        foreach (var sizeEdit in sizeEdits)
        {
            var component = ResolveComponentInPlayMode(sizeEdit);
            if (component == null) continue;

            try
            {
                using var so = new SerializedObject(component);

                string listPath = sizeEdit.propertyPath.Substring(0, sizeEdit.propertyPath.Length - ".Array.size".Length);
                var listProp = so.FindProperty(listPath);
                if (listProp == null || !listProp.isArray) continue;

                for (int i = 0; i < listProp.arraySize; i++)
                {
                    var element = listProp.GetArrayElementAtIndex(i);
                    if (element == null || element.propertyType != SerializedPropertyType.ObjectReference) continue;

                    var elementEdit = new PropertyEdit
                    {
                        owner = sizeEdit.owner,
                        componentGid = sizeEdit.componentGid,
                        componentType = sizeEdit.componentType,
                        componentIndex = sizeEdit.componentIndex,
                        propertyPath = element.propertyPath,
                        value = string.Empty,
                        isObjectReference = true,
                        reference = CaptureRef(element.objectReferenceValue)
                    };

                    if (keys.Add(elementEdit.Key))
                        edits.Add(elementEdit);
                }
            }
            catch { /* a list we cannot read is simply not expanded */ }
        }
    }

    private static Component ResolveComponentInPlayMode(PropertyEdit edit)
    {
        if (edit == null) return null;

        var component = ResolveObjectByGlobalId(edit.componentGid) as Component;
        if (component != null) return component;

        var go = edit.owner != null ? EditorUtility.InstanceIDToObject(edit.owner.instanceId) as GameObject : null;
        if (go == null) return null;

        return FindComponentByTypeAndIndex(go, edit.componentType, edit.componentIndex);
    }

    // ---------------------------------------------------------------------------------------------
    // Applying the payload back to the edit-time scene
    // ---------------------------------------------------------------------------------------------

    private static void ApplyPendingPayload()
    {
        string path = SessionState.GetString(PayloadFileKey, string.Empty);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var payload = new PersistPayload();
        try
        {
            EditorJsonUtility.FromJsonOverwrite(File.ReadAllText(path), payload);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            ClearPayload();
            return;
        }

        ClearPayload();

        if (!IsEnabled || payload.IsEmpty)
            return;

        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(UndoName);

        var touchedScenes = new List<Scene>();
        var result = new ApplyResult();

        try
        {
            ApplyCreatedObjects(payload, result, touchedScenes);
            ApplyObjectEdits(payload, result, touchedScenes);
            ApplyPropertyEdits(payload, result, touchedScenes);
            ApplyDeletions(payload, result, touchedScenes);
        }
        finally
        {
            Undo.CollapseUndoOperations(undoGroup);
        }

        foreach (var scene in touchedScenes)
        {
            if (scene.IsValid() && scene.isLoaded)
                EditorSceneManager.MarkSceneDirty(scene);
        }

        LogSummary(result);
    }

    private static void ApplyCreatedObjects(PersistPayload payload, ApplyResult result, List<Scene> touchedScenes)
    {
        if (payload.created == null || payload.created.Count == 0) return;

        var byTempId = new Dictionary<int, GameObject>();

        foreach (var entry in payload.created)
        {
            if (entry?.target == null) continue;

            GameObject parent = null;
            if (entry.parentTempId != 0)
                byTempId.TryGetValue(entry.parentTempId, out parent);
            else if (entry.hasParent && IsValidRef(entry.parent))
                parent = ResolveGameObject(entry.parent);

            var scene = parent != null ? parent.scene : FindLoadedScene(entry.target.scenePath, entry.target.sceneName);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                result.failedCreates++;
                continue;
            }

            var go = InstantiateCreatedObject(entry, scene);
            if (go == null)
            {
                result.failedCreates++;
                continue;
            }

            Undo.RegisterCreatedObjectUndo(go, UndoName);

            if (parent != null)
                go.transform.SetParent(parent.transform, false);

            ApplyEntryValues(go, entry);

            if (entry.components != null && entry.components.Count > 0)
                ApplyComponents(go, entry.components);

            byTempId[entry.tempId] = go;
            result.created++;
            AddScene(touchedScenes, go.scene);
        }
    }

    private static GameObject InstantiateCreatedObject(ObjectEntry entry, Scene scene)
    {
        if (!string.IsNullOrEmpty(entry.prefabAssetGuid))
        {
            try
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(entry.prefabAssetGuid);
                if (!string.IsNullOrEmpty(assetPath))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    if (prefab != null)
                    {
                        var instance = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject;
                        if (instance != null)
                            return instance;
                    }
                }
            }
            catch { /* fall through to a plain GameObject */ }
        }

        var go = new GameObject(string.IsNullOrEmpty(entry.newName) ? "GameObject" : entry.newName);
        if (go.scene != scene)
            SceneManager.MoveGameObjectToScene(go, scene);

        return go;
    }

    private static void ApplyObjectEdits(PersistPayload payload, ApplyResult result, List<Scene> touchedScenes)
    {
        if (payload.edits == null || payload.edits.Count == 0) return;

        // Re-parent first: the recorded local transform belongs to the new parent.
        foreach (var entry in payload.edits)
        {
            if (entry == null || !entry.hasParent) continue;

            var go = ResolveGameObject(entry.target);
            if (go == null) continue;

            // An empty ref means "moved to the scene root" - Unity's JSON serializer cannot store a
            // null nested object, so a missing parent comes back as an empty ObjectRef, not as null.
            bool hadParent = IsValidRef(entry.parent);
            var newParent = hadParent ? ResolveGameObject(entry.parent) : null;
            if (hadParent && newParent == null)
            {
                result.failedReparents++;
                continue;
            }

            var newParentTransform = newParent != null ? newParent.transform : null;
            if (go.transform.parent != newParentTransform)
            {
                Undo.SetTransformParent(go.transform, newParentTransform, UndoName);
                result.reparented++;
            }

            if (entry.siblingIndex >= 0)
                go.transform.SetSiblingIndex(entry.siblingIndex);

            AddScene(touchedScenes, go.scene);
        }

        foreach (var entry in payload.edits)
        {
            if (entry == null) continue;

            var go = ResolveGameObject(entry.target);
            if (go == null)
            {
                result.missing++;
                continue;
            }

            Undo.RecordObject(go, UndoName);
            Undo.RecordObject(go.transform, UndoName);

            ApplyEntryValues(go, entry);

            if (entry.components != null && entry.components.Count > 0)
                result.addedComponents += ApplyComponents(go, entry.components);

            EditorUtility.SetDirty(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);

            result.edited++;
            AddScene(touchedScenes, go.scene);
        }
    }

    private static void ApplyEntryValues(GameObject go, ObjectEntry entry)
    {
        var t = go.transform;

        if (entry.hasName && !string.IsNullOrEmpty(entry.newName))
            go.name = entry.newName;

        if (entry.hasLayer)
            go.layer = entry.layer;

        if (entry.hasTag && !string.IsNullOrEmpty(entry.tag))
        {
            try { go.tag = entry.tag; }
            catch { /* tag no longer exists in the project */ }
        }

        if (entry.hasPosition)
            t.localPosition = entry.localPosition;

        if (entry.hasRotation)
        {
            if (entry.hasEuler)
                t.localEulerAngles = entry.localEuler;
            else
                t.localRotation = entry.localRotation;
        }

        if (entry.hasScale)
            t.localScale = entry.localScale;

        if (entry.isNew && entry.siblingIndex >= 0 && t.parent != null)
            t.SetSiblingIndex(entry.siblingIndex);

        if (entry.hasActive)
            go.SetActive(entry.activeSelf);
    }

    private static void ApplyPropertyEdits(PersistPayload payload, ApplyResult result, List<Scene> touchedScenes)
    {
        if (payload.properties == null || payload.properties.Count == 0) return;

        foreach (var edit in payload.properties)
        {
            if (edit == null) continue;

            if (TryApplyPropertyEdit(edit, out var scene))
            {
                result.fields++;
                AddScene(touchedScenes, scene);
            }
            else
            {
                result.failedFields++;
            }
        }
    }

    private static bool TryApplyPropertyEdit(PropertyEdit edit, out Scene scene)
    {
        scene = default;

        var component = ResolveObjectByGlobalId(edit.componentGid) as Component;
        if (component == null)
        {
            var go = ResolveGameObject(edit.owner);
            if (go == null) return false;

            component = FindComponentByTypeAndIndex(go, edit.componentType, edit.componentIndex);
            if (component == null)
            {
                // The component was added during Play Mode and does not exist in the edit scene yet.
                var type = ResolveType(edit.componentType);
                if (type == null || !typeof(Component).IsAssignableFrom(type) || type == typeof(Transform))
                    return false;

                try { component = Undo.AddComponent(go, type); }
                catch { component = null; }

                if (component == null) return false;
            }
        }

        if (component.gameObject != null)
            scene = component.gameObject.scene;

        try
        {
            Undo.RecordObject(component, UndoName);

            using var so = new SerializedObject(component);
            var prop = so.FindProperty(edit.propertyPath);
            if (prop == null)
                return false;

            if (prop.propertyType == SerializedPropertyType.ObjectReference)
            {
                if (edit.reference == null)
                    return false;

                if (edit.reference.isNull)
                {
                    prop.objectReferenceValue = null;
                }
                else
                {
                    var resolved = ResolveRef(edit.reference);
                    if (resolved == null)
                        return false;   // never replace a reference with null just because it cannot be remapped

                    prop.objectReferenceValue = resolved;
                }
            }
            else if (!TryWriteValue(prop, edit.value))
            {
                return false;
            }

            bool changed = so.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);

            if (changed)
                EditorUtility.SetDirty(component);

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryWriteValue(SerializedProperty prop, string value)
    {
        switch (prop.propertyType)
        {
            case SerializedPropertyType.ArraySize:
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.LayerMask:
            case SerializedPropertyType.Character:
                if (int.TryParse(value, out int i)) { prop.intValue = i; return true; }
                if (long.TryParse(value, out long l)) { prop.longValue = l; return true; }
                return false;

            case SerializedPropertyType.Enum:
                // The recorded string is the serialized (underlying) enum value, not the popup index.
                if (int.TryParse(value, out int enumValue)) { prop.intValue = enumValue; return true; }
                return false;

            case SerializedPropertyType.Boolean:
                if (TryParseBool(value, out bool b)) { prop.boolValue = b; return true; }
                return false;

            case SerializedPropertyType.Float:
                if (TryParseFloat(value, out float f)) { prop.floatValue = f; return true; }
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) { prop.doubleValue = d; return true; }
                return false;

            case SerializedPropertyType.String:
                prop.stringValue = value ?? string.Empty;
                return true;

            default:
                // Composite types (Vector3, Color, ...) arrive as their individual float channels,
                // so anything left here is genuinely not serializable as a single string.
                return false;
        }
    }

    private static void ApplyDeletions(PersistPayload payload, ApplyResult result, List<Scene> touchedScenes)
    {
        if (payload.deleted == null || payload.deleted.Count == 0) return;

        foreach (var reference in payload.deleted)
        {
            var go = ResolveGameObject(reference);
            if (go == null)
            {
                result.failedDeletes++;
                continue;
            }

            AddScene(touchedScenes, go.scene);
            Undo.DestroyObjectImmediate(go);
            result.deleted++;
        }
    }

    private static void LogSummary(ApplyResult r)
    {
        if (r.IsEmpty) return;

        var parts = new List<string>();
        if (r.created > 0) parts.Add($"created {r.created}");
        if (r.edited > 0) parts.Add($"updated {r.edited}");
        if (r.reparented > 0) parts.Add($"re-parented {r.reparented}");
        if (r.addedComponents > 0) parts.Add($"added {r.addedComponents} component(s)");
        if (r.fields > 0) parts.Add($"{r.fields} field(s)");
        if (r.deleted > 0) parts.Add($"deleted {r.deleted}");

        var failures = new List<string>();
        if (r.missing > 0) failures.Add($"{r.missing} object(s) not found");
        if (r.failedCreates > 0) failures.Add($"{r.failedCreates} create(s) failed");
        if (r.failedReparents > 0) failures.Add($"{r.failedReparents} re-parent(s) failed");
        if (r.failedFields > 0) failures.Add($"{r.failedFields} field(s) could not be remapped");
        if (r.failedDeletes > 0) failures.Add($"{r.failedDeletes} delete(s) failed");

        string summary = parts.Count > 0 ? string.Join(", ", parts) : "nothing";
        string message = $"{LogPrefix} Applied: {summary}. Save the scene to keep it (Ctrl+Z undoes everything).";
        if (failures.Count > 0)
            Debug.LogWarning($"{message}\nSkipped: {string.Join(", ", failures)}.");
        else
            Debug.Log(message);

        string dialogBody = $"Applied: {summary}.\n\nSave the scene to keep it (Ctrl+Z undoes everything).";
        if (failures.Count > 0)
            dialogBody += $"\n\nSkipped: {string.Join(", ", failures)}.";

        EditorUtility.DisplayDialog("Persist Play Mode Changes", dialogBody, "OK");
    }

    // ---------------------------------------------------------------------------------------------
    // Components
    // ---------------------------------------------------------------------------------------------

    private static List<ComponentData> CaptureComponents(GameObject go)
    {
        var result = new List<ComponentData>();
        if (go == null) return result;

        var components = go.GetComponents<Component>();
        if (components == null) return result;

        foreach (var component in components)
        {
            if (component == null) continue;

            var type = component.GetType();
            if (type == typeof(Transform)) continue;    // RectTransform is kept on purpose (UI layout)

            var data = new ComponentData { type = type.AssemblyQualifiedName };

            try { data.json = EditorJsonUtility.ToJson(component); }
            catch { data.json = string.Empty; }

            // Object references are serialized as instance IDs, which are meaningless once Play Mode
            // ends - capture them separately so they can be remapped.
            data.references = CaptureReferenceFields(component);

            result.Add(data);
        }

        return result;
    }

    private static List<ReferenceField> CaptureReferenceFields(Component component)
    {
        var fields = new List<ReferenceField>();

        try
        {
            using var so = new SerializedObject(component);
            var iterator = so.GetIterator();

            int guard = 0;
            bool enterChildren = true;
            while (iterator.Next(enterChildren) && guard++ < 5000)
            {
                enterChildren = true;

                if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (iterator.propertyPath == "m_Script") continue;
                if (iterator.objectReferenceValue == null) continue;

                fields.Add(new ReferenceField
                {
                    propertyPath = iterator.propertyPath,
                    value = CaptureRef(iterator.objectReferenceValue)
                });
            }
        }
        catch { /* a component we cannot read keeps whatever the JSON restored */ }

        return fields;
    }

    /// <summary>
    /// Adds the components that are missing on <paramref name="target"/> and restores their values.
    /// Components that already exist are left untouched, so nothing gets overwritten by runtime state.
    /// </summary>
    private static int ApplyComponents(GameObject target, List<ComponentData> components)
    {
        if (target == null || components == null) return 0;

        int added = 0;
        var seenPerType = new Dictionary<Type, int>();

        foreach (var data in components)
        {
            if (data == null) continue;

            var type = ResolveType(data.type);
            if (type == null || !typeof(Component).IsAssignableFrom(type) || type == typeof(Transform))
                continue;

            seenPerType.TryGetValue(type, out int seen);
            seenPerType[type] = seen + 1;

            if (seen < CountExactComponents(target, type))
                continue;   // already present in the edit scene

            Component component = null;
            try { component = Undo.AddComponent(target, type); }
            catch
            {
                try { component = target.AddComponent(type); }
                catch { component = null; }
            }

            if (component == null)
            {
                // RectTransform replaces the existing Transform instead of being added.
                component = target.GetComponent(type);
                if (component == null) continue;
            }

            added++;

            if (!string.IsNullOrWhiteSpace(data.json))
            {
                try
                {
                    Undo.RecordObject(component, UndoName);
                    EditorJsonUtility.FromJsonOverwrite(data.json, component);
                }
                catch { /* keep the default values */ }
            }

            RestoreReferenceFields(component, data.references);

            EditorUtility.SetDirty(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
        }

        return added;
    }

    private static void RestoreReferenceFields(Component component, List<ReferenceField> references)
    {
        if (component == null || references == null || references.Count == 0) return;

        try
        {
            using var so = new SerializedObject(component);
            bool changed = false;

            foreach (var field in references)
            {
                if (field == null || string.IsNullOrEmpty(field.propertyPath)) continue;

                var resolved = ResolveRef(field.value);
                if (resolved == null) continue;

                var prop = so.FindProperty(field.propertyPath);
                if (prop == null || prop.propertyType != SerializedPropertyType.ObjectReference) continue;

                prop.objectReferenceValue = resolved;
                changed = true;
            }

            if (changed)
                so.ApplyModifiedPropertiesWithoutUndo();
        }
        catch { /* leave whatever the JSON restored */ }
    }

    private static int CountExactComponents(GameObject go, Type type)
    {
        var all = go.GetComponents(type);
        if (all == null) return 0;

        int count = 0;
        foreach (var c in all)
        {
            if (c != null && c.GetType() == type)
                count++;
        }

        return count;
    }

    private static int GetComponentIndex(Component component)
    {
        if (component == null) return -1;

        var all = component.GetComponents(component.GetType());
        for (int i = 0; i < all.Length; i++)
        {
            if (ReferenceEquals(all[i], component))
                return i;
        }

        return -1;
    }

    private static Component FindComponentByTypeAndIndex(GameObject go, string assemblyQualifiedType, int index)
    {
        if (go == null) return null;

        var type = ResolveType(assemblyQualifiedType);
        if (type == null) return null;

        var all = go.GetComponents(type);
        if (all == null || all.Length == 0) return null;
        if (index < 0 || index >= all.Length) return all[0];

        return all[index];
    }

    // ---------------------------------------------------------------------------------------------
    // Identity: object references and scene paths
    // ---------------------------------------------------------------------------------------------

    private static ObjectRef BuildObjectRef(GameObject go)
    {
        var reference = new ObjectRef();
        if (go == null) return reference;

        reference.instanceId = go.GetInstanceID();
        reference.name = go.name;
        reference.gid = GetGlobalId(go);
        reference.path = GetStablePath(go.transform);

        var scene = go.scene;
        if (scene.IsValid())
        {
            reference.scenePath = scene.path;
            reference.sceneName = scene.name;
        }

        return reference;
    }

    private static RefValue CaptureRef(UnityEngine.Object obj)
    {
        var value = new RefValue { componentIndex = -1 };
        if (obj == null)
        {
            value.isNull = true;
            return value;
        }

        value.gid = GetGlobalId(obj);
        value.objectName = obj.name;
        value.typeName = obj.GetType().AssemblyQualifiedName;

        string assetPath = SafeGetAssetPath(obj);
        if (!string.IsNullOrEmpty(assetPath))
        {
            value.assetPath = assetPath;
            value.assetGuid = SafeGetAssetGuid(assetPath);
            return value;
        }

        GameObject go = obj as GameObject;
        if (go == null && obj is Component component)
        {
            go = component.gameObject;
            value.componentType = component.GetType().AssemblyQualifiedName;
            value.componentIndex = GetComponentIndex(component);
        }

        if (go != null && go.scene.IsValid())
        {
            value.objectPath = GetStablePath(go.transform);
            value.scenePath = go.scene.path;
            value.sceneName = go.scene.name;
            return value;
        }

        // Not an asset and not in a scene: typically a runtime instance such as a material created by
        // Renderer.material. Try to find the asset it was cloned from.
        TryResolveRuntimeInstanceAsset(obj, value);
        return value;
    }

    private static void TryResolveRuntimeInstanceAsset(UnityEngine.Object obj, RefValue value)
    {
        try
        {
            string name = obj.name;
            if (string.IsNullOrEmpty(name)) return;

            int suffix = name.IndexOf(" (Instance)", StringComparison.Ordinal);
            if (suffix > 0)
                name = name.Substring(0, suffix);

            var guids = AssetDatabase.FindAssets($"\"{name}\" t:{obj.GetType().Name}");
            if (guids == null || guids.Length != 1) return;   // ambiguous matches are not worth the risk

            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            if (string.IsNullOrEmpty(path)) return;

            value.assetGuid = guids[0];
            value.assetPath = path;
            value.objectName = name;
        }
        catch { /* leave unresolved */ }
    }

    private static UnityEngine.Object ResolveRef(RefValue value)
    {
        if (value == null || value.isNull) return null;

        var resolved = ResolveObjectByGlobalId(value.gid);
        if (resolved != null) return resolved;

        if (!string.IsNullOrEmpty(value.assetGuid) || !string.IsNullOrEmpty(value.assetPath))
        {
            string path = !string.IsNullOrEmpty(value.assetGuid) ? AssetDatabase.GUIDToAssetPath(value.assetGuid) : string.Empty;
            if (string.IsNullOrEmpty(path)) path = value.assetPath;

            if (!string.IsNullOrEmpty(path))
            {
                var type = ResolveType(value.typeName);
                var assets = AssetDatabase.LoadAllAssetsAtPath(path);

                if (assets != null)
                {
                    foreach (var asset in assets)
                    {
                        if (asset == null || type == null || asset.GetType() != type) continue;
                        if (!string.IsNullOrEmpty(value.objectName) && asset.name != value.objectName) continue;
                        return asset;
                    }

                    foreach (var asset in assets)
                    {
                        if (asset != null && type != null && type.IsInstanceOfType(asset))
                            return asset;
                    }
                }

                var main = AssetDatabase.LoadMainAssetAtPath(path);
                if (main != null && (type == null || type.IsInstanceOfType(main)))
                    return main;
            }
        }

        if (!string.IsNullOrEmpty(value.objectPath))
        {
            var scene = FindLoadedScene(value.scenePath, value.sceneName);
            var go = scene.IsValid() ? FindByStablePath(scene, value.objectPath) : null;
            if (go != null)
            {
                if (string.IsNullOrEmpty(value.componentType))
                    return go;

                var component = FindComponentByTypeAndIndex(go, value.componentType, value.componentIndex);
                if (component != null)
                    return component;
            }
        }

        return null;
    }

    /// <summary>Unity's JSON serializer turns a null nested object into an empty one, so "no reference" has to be detected by content.</summary>
    private static bool IsValidRef(ObjectRef reference)
    {
        return reference != null && (!string.IsNullOrEmpty(reference.gid) || !string.IsNullOrEmpty(reference.path));
    }

    private static GameObject ResolveGameObject(ObjectRef reference)
    {
        if (!IsValidRef(reference)) return null;

        var resolved = ResolveObjectByGlobalId(reference.gid);
        if (resolved is GameObject go) return go;
        if (resolved is Component component) return component.gameObject;

        var scene = FindLoadedScene(reference.scenePath, reference.sceneName);
        return scene.IsValid() ? FindByStablePath(scene, reference.path) : null;
    }

    private static UnityEngine.Object ResolveObjectByGlobalId(string globalId)
    {
        if (string.IsNullOrWhiteSpace(globalId)) return null;
        if (!GlobalObjectId.TryParse(globalId, out var gid)) return null;

        try { return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid); }
        catch { return null; }
    }

    private static string GetGlobalId(UnityEngine.Object obj)
    {
        if (obj == null) return string.Empty;

        int id = obj.GetInstanceID();
        if (GlobalIdCache.TryGetValue(id, out string cached))
            return cached;

        string result;
        try { result = GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString(); }
        catch { result = string.Empty; }

        GlobalIdCache[id] = result;
        return result;
    }

    private static Scene FindLoadedScene(string scenePath, string sceneName)
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.IsValid() || !scene.isLoaded) continue;

            if (!string.IsNullOrEmpty(scenePath) && string.Equals(scene.path, scenePath, StringComparison.Ordinal))
                return scene;
        }

        if (!string.IsNullOrEmpty(sceneName))
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isLoaded && string.Equals(scene.name, sceneName, StringComparison.Ordinal))
                    return scene;
            }
        }

        return default;
    }

    private static bool IsInLoadedScene(GameObject go)
    {
        if (go == null) return false;

        var scene = go.scene;
        if (!scene.IsValid() || !scene.isLoaded) return false;

        // DontDestroyOnLoad and preview scenes have no path/name pair we can map back to edit mode.
        return !string.IsNullOrEmpty(scene.path) || !string.IsNullOrEmpty(scene.name);
    }

    /// <summary>Hierarchy path that also carries the sibling index, so same-named siblings stay distinguishable.</summary>
    private static string GetStablePath(Transform t)
    {
        if (t == null) return string.Empty;

        var parts = new Stack<string>();
        while (t != null)
        {
            parts.Push($"{t.name}[{t.GetSiblingIndex()}]");
            t = t.parent;
        }

        return string.Join("/", parts.ToArray());
    }

    private static GameObject FindByStablePath(Scene scene, string stablePath)
    {
        if (!scene.IsValid() || string.IsNullOrWhiteSpace(stablePath)) return null;

        var parts = stablePath.Split('/');
        if (parts.Length == 0) return null;

        var roots = scene.GetRootGameObjects();
        Transform current = null;

        for (int i = 0; i < parts.Length; i++)
        {
            var (name, index) = ParsePart(parts[i]);

            if (i == 0)
            {
                current = null;

                if (index >= 0 && index < roots.Length && roots[index] != null &&
                    string.Equals(roots[index].name, name, StringComparison.Ordinal))
                {
                    current = roots[index].transform;
                }
                else
                {
                    foreach (var root in roots)
                    {
                        if (root != null && string.Equals(root.name, name, StringComparison.Ordinal))
                        {
                            current = root.transform;
                            break;
                        }
                    }
                }
            }
            else
            {
                if (current == null) return null;

                Transform next = null;
                if (index >= 0 && index < current.childCount)
                {
                    var child = current.GetChild(index);
                    if (child != null && string.Equals(child.name, name, StringComparison.Ordinal))
                        next = child;
                }

                if (next == null)
                {
                    for (int c = 0; c < current.childCount; c++)
                    {
                        var candidate = current.GetChild(c);
                        if (candidate != null && string.Equals(candidate.name, name, StringComparison.Ordinal))
                        {
                            next = candidate;
                            break;
                        }
                    }
                }

                current = next;
            }

            if (current == null) return null;
        }

        return current != null ? current.gameObject : null;
    }

    private static (string name, int index) ParsePart(string part)
    {
        int open = part.LastIndexOf('[');
        int close = part.LastIndexOf(']');
        if (open <= 0 || close <= open) return (part, -1);

        string name = part.Substring(0, open);
        return (name, int.TryParse(part.Substring(open + 1, close - open - 1), out int index) ? index : -1);
    }

    private static string GetPrefabAssetGuid(GameObject go)
    {
        try
        {
            var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            if (source == null) return string.Empty;

            string path = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(path)) return string.Empty;

            return AssetDatabase.AssetPathToGUID(path);
        }
        catch
        {
            return string.Empty;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Small helpers
    // ---------------------------------------------------------------------------------------------

    private static ObjectEntry GetOrCreateEntry(GameObject go)
    {
        if (go == null) return null;

        int id = go.GetInstanceID();
        if (Edits.TryGetValue(id, out var entry) && entry != null)
            return entry;

        entry = new ObjectEntry { target = new ObjectRef { instanceId = id, name = go.name } };
        Edits[id] = entry;
        return entry;
    }

    private static Vector3 WithChannel(Vector3 v, string propertyPath, string value)
    {
        if (!TryParseFloat(value, out float f)) return v;

        if (propertyPath.EndsWith(".x", StringComparison.Ordinal)) v.x = f;
        else if (propertyPath.EndsWith(".y", StringComparison.Ordinal)) v.y = f;
        else if (propertyPath.EndsWith(".z", StringComparison.Ordinal)) v.z = f;

        return v;
    }

    private static bool TryParseFloat(string value, out float result)
    {
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryParseBool(string value, out bool result)
    {
        if (bool.TryParse(value, out result)) return true;

        if (value == "1") { result = true; return true; }
        if (value == "0") { result = false; return true; }

        result = false;
        return false;
    }

    private static string SafeGetTag(GameObject go)
    {
        try { return go.tag; }
        catch { return string.Empty; }
    }

    private static string SafeGetAssetPath(UnityEngine.Object obj)
    {
        try { return AssetDatabase.GetAssetPath(obj); }
        catch { return string.Empty; }
    }

    private static string SafeGetAssetGuid(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;

        try { return AssetDatabase.AssetPathToGUID(path); }
        catch { return string.Empty; }
    }

    private static Type ResolveType(string assemblyQualifiedName)
    {
        if (string.IsNullOrWhiteSpace(assemblyQualifiedName)) return null;

        if (TypeCache.TryGetValue(assemblyQualifiedName, out var cached))
            return cached;

        Type type = null;
        try { type = Type.GetType(assemblyQualifiedName, false); }
        catch { type = null; }

        if (type == null)
        {
            // The assembly version may have changed since the payload was written; match on the full name.
            string fullName = assemblyQualifiedName.Split(',')[0].Trim();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    type = assembly.GetType(fullName, false);
                    if (type != null) break;
                }
                catch (ReflectionTypeLoadException) { }
                catch { }
            }
        }

        TypeCache[assemblyQualifiedName] = type;
        return type;
    }

    private static void AddScene(List<Scene> scenes, Scene scene)
    {
        if (!scene.IsValid()) return;

        foreach (var existing in scenes)
        {
            if (existing.handle == scene.handle)
                return;
        }

        scenes.Add(scene);
    }

    private static void SafeRun(Action action)
    {
        try { action?.Invoke(); }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    private static string GetWorkingFilePath(string fileName)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        return Path.Combine(projectRoot, "Library", "PlayModePersistChanges", fileName);
    }

    private static void DeleteWorkingFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    private static void ClearPayload()
    {
        DeleteWorkingFile(SessionState.GetString(PayloadFileKey, string.Empty));
        SessionState.EraseString(PayloadFileKey);
    }

    // ---------------------------------------------------------------------------------------------
    // Surviving a domain reload in the middle of Play Mode (script recompile while playing)
    // ---------------------------------------------------------------------------------------------

    private static void SaveRecordingState()
    {
        var state = new RecordingState
        {
            baselineIds = new List<int>(BaselineIds),
            createdRootIds = new List<int>(CreatedRootIds),
            hierarchyChangedIds = new List<int>(HierarchyChangedIds),
            structureChangedIds = new List<int>(StructureChangedIds),
            everSelectedIds = new List<int>(EverSelectedIds),
            deleted = new List<ObjectRef>(DeletedRefs),
            edits = new List<ObjectEntry>(Edits.Values),
            properties = new List<PropertyEdit>(Properties.Values),
            selectedRefs = new List<ObjectRef>(SelectedRefs.Values)
        };

        string path = GetWorkingFilePath("recording.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, EditorJsonUtility.ToJson(state));
        SessionState.SetString(StateFileKey, path);
    }

    private static void LoadRecordingState()
    {
        string path = SessionState.GetString(StateFileKey, string.Empty);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var state = new RecordingState();
        try
        {
            EditorJsonUtility.FromJsonOverwrite(File.ReadAllText(path), state);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            return;
        }

        ResetRecording();

        if (state.baselineIds != null) BaselineIds.UnionWith(state.baselineIds);
        if (state.createdRootIds != null) CreatedRootIds.UnionWith(state.createdRootIds);
        if (state.hierarchyChangedIds != null) HierarchyChangedIds.UnionWith(state.hierarchyChangedIds);
        if (state.structureChangedIds != null) StructureChangedIds.UnionWith(state.structureChangedIds);
        if (state.everSelectedIds != null) EverSelectedIds.UnionWith(state.everSelectedIds);
        if (state.deleted != null) DeletedRefs.AddRange(state.deleted);

        if (state.edits != null)
        {
            foreach (var entry in state.edits)
            {
                if (entry?.target != null)
                    Edits[entry.target.instanceId] = entry;
            }
        }

        if (state.properties != null)
        {
            foreach (var edit in state.properties)
            {
                if (edit != null)
                    Properties[edit.Key] = edit;
            }
        }

        if (state.selectedRefs != null)
        {
            foreach (var reference in state.selectedRefs)
            {
                if (reference != null)
                    SelectedRefs[reference.instanceId] = reference;
            }
        }

        _recording = true;
    }

    // ---------------------------------------------------------------------------------------------
    // Serialized data
    // ---------------------------------------------------------------------------------------------

    private class ApplyResult
    {
        public int created;
        public int edited;
        public int reparented;
        public int addedComponents;
        public int fields;
        public int deleted;

        public int missing;
        public int failedCreates;
        public int failedReparents;
        public int failedFields;
        public int failedDeletes;

        public bool IsEmpty =>
            created == 0 && edited == 0 && reparented == 0 && addedComponents == 0 && fields == 0 && deleted == 0 &&
            missing == 0 && failedCreates == 0 && failedReparents == 0 && failedFields == 0 && failedDeletes == 0;
    }

    [Serializable]
    private class RecordingState
    {
        public List<int> baselineIds;
        public List<int> createdRootIds;
        public List<int> hierarchyChangedIds;
        public List<int> structureChangedIds;
        public List<int> everSelectedIds;
        public List<ObjectRef> deleted;
        public List<ObjectRef> selectedRefs;
        public List<ObjectEntry> edits;
        public List<PropertyEdit> properties;
    }

    [Serializable]
    private class PersistPayload
    {
        public string capturedAtUtc;
        public List<ObjectEntry> created = new List<ObjectEntry>();
        public List<ObjectEntry> edits = new List<ObjectEntry>();
        public List<PropertyEdit> properties = new List<PropertyEdit>();
        public List<ObjectRef> deleted = new List<ObjectRef>();

        public bool IsEmpty =>
            (created == null || created.Count == 0) &&
            (edits == null || edits.Count == 0) &&
            (properties == null || properties.Count == 0) &&
            (deleted == null || deleted.Count == 0);
    }

    [Serializable]
    private class ObjectRef
    {
        public int instanceId;
        public string gid;
        public string scenePath;
        public string sceneName;
        public string path;
        public string name;
    }

    /// <summary>
    /// One object with the parts of it the user actually touched. Every value has its own flag because
    /// Unity's JSON serializer has no nullables, and a default Vector3 would zero a transform.
    /// </summary>
    [Serializable]
    private class ObjectEntry
    {
        public ObjectRef target;

        public bool hasPosition;
        public Vector3 localPosition;

        public bool hasRotation;
        public bool hasEuler;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localEuler;

        public bool hasScale;
        public Vector3 localScale = Vector3.one;

        public bool hasActive;
        public bool activeSelf = true;

        public bool hasName;
        public string newName;

        public bool hasLayer;
        public int layer;

        public bool hasTag;
        public string tag;

        public bool hasParent;
        public ObjectRef parent;
        public int siblingIndex = -1;

        // Created objects only.
        public bool isNew;
        public int tempId;
        public int parentTempId;
        public string prefabAssetGuid;

        public List<ComponentData> components;
    }

    [Serializable]
    private class ComponentData
    {
        public string type;
        public string json;
        public List<ReferenceField> references;
    }

    [Serializable]
    private class ReferenceField
    {
        public string propertyPath;
        public RefValue value;
    }

    /// <summary>An object reference captured so it can be found again after Play Mode ends.</summary>
    [Serializable]
    private class RefValue
    {
        public bool isNull;
        public string gid;
        public string typeName;
        public string objectName;

        // Assets.
        public string assetGuid;
        public string assetPath;

        // Scene objects.
        public string scenePath;
        public string sceneName;
        public string objectPath;
        public string componentType;
        public int componentIndex = -1;
    }

    [Serializable]
    private class PropertyEdit
    {
        public ObjectRef owner;
        public string componentGid;
        public string componentType;
        public int componentIndex;
        public string propertyPath;
        public string value;

        public bool isObjectReference;
        public RefValue reference;

        public string Key => $"{(owner != null ? owner.instanceId : 0)}|{componentType}|{componentIndex}|{propertyPath}";
    }
}
