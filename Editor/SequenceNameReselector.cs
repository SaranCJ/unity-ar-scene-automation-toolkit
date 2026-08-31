#if UNITY_EDITOR
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;

// Utility to sync Sequence IDs from the currently selected Sequence Names.
// Exposes a single menu action under GameObject.
public class SequenceNameReselectorEditor : Editor
{
    // No custom inspector UI – behavior is provided only via GameObject menu.

    private static void ReselectAllSequenceNames(SerializedObject so, bool log)
    {
        if (so == null) return;

        // Locate the array property for "Sequence List" robustly
        var seqList = FindSequenceListProperty(so);
        if (seqList == null || !seqList.isArray)
        {
            if (log)
                Debug.LogWarning($"[{so.targetObject.name}] Could not find an array property displayed as 'Sequence List'.");
            return;
        }

        Undo.RecordObject(so.targetObject, "Reselect Sequence Names");

        int updated = 0;
        for (int i = 0; i < seqList.arraySize; i++)
        {
            var element = seqList.GetArrayElementAtIndex(i);
            var enumProp = FindDescendantByDisplayName(element, "Sequence Name");
            if (enumProp == null)
                continue;

            if (enumProp.propertyType == SerializedPropertyType.Enum)
            {
                var originalIndex = enumProp.enumValueIndex;
                var names = enumProp.enumDisplayNames;
                if (names == null || names.Length == 0)
                    continue;

                // Pick an alternate index to toggle to (if only one, skip)
                int alt = (originalIndex + 1) % names.Length;
                if (alt == originalIndex && names.Length == 1)
                {
                    // Can't toggle; just apply to tick OnValidate if any
                    so.ApplyModifiedProperties();
                    continue;
                }

                enumProp.enumValueIndex = alt;
                so.ApplyModifiedProperties();
                // Set back to original
                enumProp.enumValueIndex = originalIndex;
                so.ApplyModifiedProperties();
                updated++;
            }
            else
            {
                // If not an enum for some reason, attempt to set the same value again
                // to still mark a change (string/int fallback)
                switch (enumProp.propertyType)
                {
                    case SerializedPropertyType.String:
                        string s = enumProp.stringValue;
                        enumProp.stringValue = s + string.Empty; // no-op but marks dirty on apply
                        so.ApplyModifiedProperties();
                        break;
                    case SerializedPropertyType.Integer:
                        int v = enumProp.intValue;
                        enumProp.intValue = v + 1;
                        so.ApplyModifiedProperties();
                        enumProp.intValue = v;
                        so.ApplyModifiedProperties();
                        break;
                }
            }
        }

        if (log)
            Debug.Log($"[{so.targetObject.name}] Reselected 'Sequence Name' on {updated} item(s) to refresh IDs.");

        // Ensure object is marked dirty so scene/save catches changes
        EditorUtility.SetDirty(so.targetObject);
    }

    [MenuItem("Automate_/Reselect Seq ID's", false, 0)]
    private static void GameObjectMenuSetIdsFromNames()
    {
        var objs = Selection.gameObjects;
        if (objs == null || objs.Length == 0)
        {
            Debug.LogWarning("Select one or more GameObjects that contain SequenceDataSource components.");
            return;
        }

        int componentsProcessed = 0;
        foreach (var go in objs)
        {
            var comps = go.GetComponentsInChildren<SequenceDataSource>(true);
            foreach (var c in comps)
            {
                // Force property change notification by directly simulating enum selection
                ForceEnumReselection(c);
                componentsProcessed++;
            }
        }

        if (componentsProcessed == 0)
            Debug.LogWarning("No SequenceDataSource components found in the selection.");
        else
            Debug.Log($"Processed {componentsProcessed} SequenceDataSource component(s).");
    }

    // Validate – enable only if selection contains SequenceDataSource
    [MenuItem("Automate_/Reselect Seq ID's", true)]
    private static bool GameObjectMenuSetIdsFromNamesValidate()
    {
        var objs = Selection.gameObjects;
        if (objs == null || objs.Length == 0) return false;
        foreach (var go in objs)
        {
            if (go.GetComponentInChildren<SequenceDataSource>(true) != null)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Forces enum reselection by using reflection to trigger property change callbacks
    /// that should update the Sequence ID field automatically.
    /// </summary>
    private static void ForceEnumReselection(SequenceDataSource component)
    {
        if (component == null) return;

        var so = new SerializedObject(component);
        var seqList = FindSequenceListProperty(so);
        if (seqList == null || !seqList.isArray) 
        {
            Debug.LogWarning($"[{component.name}] Could not find Sequence List property");
            return;
        }

        Undo.RecordObject(component, "Force Enum Reselection");

        Debug.Log($"[{component.name}] Processing {seqList.arraySize} sequence items...");

        // Create the complete mapping based on ControlFlowManager.GetSequenceEnumType
        var sequenceNameToId = new System.Collections.Generic.Dictionary<string, int>()
        {
            {"InstallBaseCover", 1}, {"RemoveBaseCover", 1},
            {"InstallFrontBezel", 2}, {"RemoveFrontBezel", 2},
            {"InstallHardDrive", 3}, {"RemoveHardDrive", 3},
            {"InstallHeatSink", 4}, {"RemoveHeatSink", 4},
            {"InstallSSD", 5}, {"RemoveSSD", 5},
            {"InstallMemoryModules", 6}, {"RemovememoryModules", 6},
            {"InstallSDCardReader", 7}, {"RemoveSDCardReader", 7},
            {"InstallPSU", 8}, {"RemovePSU", 8},
            {"InstallSpeaker", 9}, {"RemoveSpeaker", 9},
            {"InstallLeftFan", 10}, {"RemoveLeftFan", 10},
            {"InstallExpansionCard", 11}, {"RemoveExpansionCard", 11},
            {"InstallIntrusionSwitch", 12}, {"RemoveIntrusionSwitch", 12},
            {"InstallHardDrive2point5", 13}, {"RemoveHardDrive2point5", 13},
            {"InstallHardDrive3point5", 14}, {"RemoveHardDrive3point5", 14},
            {"InstallProcessor", 15}, {"RemoveProcessor", 15},
            {"InstallPowerSwitch", 16}, {"RemovePowerSwitch", 16},
            {"InstallCoinCellBattery", 17}, {"RemoveCoinCellBattery", 17},
            {"InstallMotherBoard", 18}, {"RemoveMotherboard", 18},
            {"InstallOpticalDrive", 19}, {"RemoveOpticalDrive", 19},
            {"InstallWirelessCard", 21}, {"RemoveWirelessCard", 21},
            {"InstallFrontPanel", 22}, {"RemoveFrontPanel", 22},
            {"InstallDisConnectBattery", 23}, {"RemoveDisConnectBattery", 23},
            {"InstallRightFan", 24}, {"RemoveRightFan", 24},
            {"InstallOfflengthBattery", 26}, {"RemoveOfflengthtBattery", 26},
            {"InstallBattery", 27}, {"RemoveBattery", 27},
            {"InstallOfflengthSSD", 29}, {"RemoveOfflengthSSD", 29},
            {"InstallKeyBoard", 30}, {"RemoveKeyBoard", 30},
            {"InstallDisplay", 31}, {"RemoveDisplay", 31},
            {"InstallPowerAdaptorPort", 32}, {"RemovePowerAdaptorPort", 32},
            {"InstallPowerButton", 33}, {"RemovePowerButton", 33},
            {"InstallAudioDB", 34}, {"RemoveAudioDB", 34},
            {"IntallPBWithFingerPrint", 35}, {"RemovePBWithFingerPrint", 35},
            {"InstallGraphicsCard", 36}, {"RemoveGraphicsCard", 36},
            {"InstallIOExpansionCard", 37}, {"RemoveIOExpansionCard", 37},
            {"InstallPalamRest", 38}, {"RemovePalamRest", 38},
            {"InstallAntenaCover", 39}, {"RemoveAntenaCover", 39},
            {"InstallAntenaModule", 40}, {"RemoveAntentaModule", 40},
            {"InstallHardDriveCage", 41}, {"RemoveHardDriveCage", 41},
            {"InstallCoolingShroud", 42}, {"RemoveCoolingShroud", 42},
            {"InstallRearIOCover", 43}, {"RemoveRearIOCover", 43},
            {"InstallComputerBase", 44}, {"RemoveComputerBase", 44},
            {"InstallIOBoard", 45}, {"RemoveIOBoard", 45},
            {"InstallSubwoofer", 46}, {"RemoveSubwoofer", 46},
            {"InstallTouchpad", 47}, {"RemoveTouchpad", 47},
            {"InstallMacrokey", 48}, {"RemoveMacrokey", 48},
            {"InstallHarddriveAssemply25", 49}, {"RemoveHarddriveAssemply25", 49},
            {"InstallFan", 50}, {"RemoveFan", 50},
            {"InstallFanAssembly", 51}, {"RemoveFanAssemnbly", 51},
            {"InstallNetworkDaughterCard", 52}, {"RemoveNetworkDaughterCard", 52},
            {"InstallRiser01", 53}, {"RemoveRiser01", 53},
            {"InstallID_SD_Module", 54}, {"RemoveID_SD_Module", 54},
            {"InstallID_SDCard", 55}, {"RemoveID_SDCard", 55},
            {"InstallHD_BackPlane", 56}, {"RemoveHD_BackPlane", 56},
            {"InstallPCLECardHolder", 57}, {"RemovePCLECardHolder", 57},
            {"InstallCardRetentionBracket", 58}, {"RemoveCardRetentsionBracket", 58},
            {"InstallControlPanel", 59}, {"RemoveControlPanel", 59},
            {"InstallExpansionCardRiser01", 60}, {"RemoveExpansionCardRiser01", 60},
            {"InstallExpansionCardRiser02", 61}, {"RemoveExpansionCardRiser02", 61},
            {"InstallExpansionCardRiser03", 62}, {"RemoveExpansionCardRiser03", 62},
            {"InstallRiser02", 63}, {"RemoveRiser02", 63},
            {"InstallRiser03", 64}, {"RemoveRiser03", 64},
            {"InstallIOPanel", 65}, {"RemoveIOPanel", 65}, // Also ID 66
            {"InstallWWAN", 67}, {"RemoveWWAN", 67},
            {"InstallSmartCard", 68}, {"RemoveSmartCard", 68},
            {"InstallSimTray", 69}, {"RemoveSimTray", 69},
            {"InstallDisplayHingeCover", 70}, {"RemoveDisplayHingeCover", 70},
            {"InstallDisplyBezel", 71}, {"RemoveDisplayBezel", 71},
            {"InstallDisplayPanel", 72}, {"RemoveDisplayPanel", 72},
            {"InstallCameraMicroPhone", 73}, {"RemoveCameraMicroPhone", 73},
            {"InstallEDPCable", 74}, {"RemoveEDPCable", 74},
            {"InstallHinges", 75}, {"RemoveHinges", 75},
            {"InstallDisplayBackcover", 76}, {"RemoveDisplayBackcover", 76},
            {"InstallOptionBattery", 77}, {"RemoveOptionBattery", 77},
            {"InstallSSDOption", 78}, {"RemoveSSDOption", 78},
            {"InstallOptionHeatSink", 79}, {"RemoveOptionHeatSink", 79},
            {"InstallSSDFrame", 80}, {"RemoveSSDFrame", 80},
            {"InstallLED_DB", 81}, {"RemoveLED_DB", 81},
            {"InstallFrontCamera", 82}, {"RemoveFrontCamera", 82},
            {"InstallBackCamera", 83}, {"RemoveBackCamera", 83},
            {"InstallUSH_Board", 84}, {"RemoveUSH_Board", 84},
            {"InstallDocking_Board", 85}, {"RemoveDocking_Board", 85},
            {"InstallFingerPrint", 86}, {"RemoveFingerPrint", 86},
            {"InstallSystemBoardWithHeatsink", 87}, {"RemoveSystemBoardWithHeatsink", 87},
        };

        // First try calling OnValidate directly - this might trigger your ID population logic
        try
        {
            var onValidateMethod = component.GetType().GetMethod("OnValidate", 
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (onValidateMethod != null)
            {
                onValidateMethod.Invoke(component, null);
                Debug.Log($"[{component.name}] Called OnValidate method");
            }
            else
            {
                Debug.Log($"[{component.name}] No OnValidate method found");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[{component.name}] OnValidate failed: {e.Message}");
        }

        int updated = 0;
        for (int i = 0; i < seqList.arraySize; i++)
        {
            var element = seqList.GetArrayElementAtIndex(i);
            var enumProp = FindDescendantByDisplayName(element, "Sequence Name") ?? FindDescendantByName(element, "sequenceName");
            var idProp = FindDescendantByDisplayName(element, "Sequence ID") ?? FindDescendantByName(element, "sequenceID");
            
            if (enumProp == null || enumProp.propertyType != SerializedPropertyType.Enum)
            {
                Debug.LogWarning($"[{component.name}] Item {i}: Could not find Sequence Name enum property");
                continue;
            }
            
            if (idProp == null || idProp.propertyType != SerializedPropertyType.Integer)
            {
                Debug.LogWarning($"[{component.name}] Item {i}: Could not find Sequence ID integer property");
                continue;
            }

            int currentIndex = enumProp.enumValueIndex;
            var enumDisplay = enumProp.enumDisplayNames; // Pretty names with spaces
            var enumRaw = enumProp.enumNames; // Raw enum identifiers (no spaces)
            string currentName = (enumRaw != null && currentIndex < enumRaw.Length) ? enumRaw[currentIndex] :
                                 (enumDisplay != null && currentIndex < enumDisplay.Length ? enumDisplay[currentIndex] : "Unknown");
            int currentId = idProp.intValue;
            
            Debug.Log($"[{component.name}] Item {i}: '{currentName}' (index {currentIndex}) has ID {currentId}");
            
            // Since toggle isn't working, directly set the ID based on the sequence name
            // Prefer exact raw-name match; then try a normalized fallback (remove spaces/underscores)
            bool found = sequenceNameToId.TryGetValue(currentName, out int expectedId);
            if (!found)
            {
                string normalized = Regex.Replace(currentName, "[\\s_]+", string.Empty);
                found = sequenceNameToId.TryGetValue(normalized, out expectedId);
            }
            if (found)
            {
                if (currentId != expectedId)
                {
                    Debug.Log($"[{component.name}] Item {i}: Setting ID for '{currentName}' from {currentId} to {expectedId}");
                    idProp.intValue = expectedId;
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(component);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                    updated++;
                }
                else
                {
                    Debug.Log($"[{component.name}] Item {i}: '{currentName}' already has correct ID {expectedId}");
                }
            }
            else
            {
                Debug.LogWarning($"[{component.name}] Item {i}: No ID mapping found for '{currentName}' - add it to the dictionary");
            }
            
            // We don't rely on toggle anymore; direct set is authoritative
        }

        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(component);
        
        // Force inspector refresh
        EditorApplication.QueuePlayerLoopUpdate();
        
        Debug.Log($"[{component.name}] Completed processing. {updated} items had ID changes.");
    }

    private static void SetIdsFromSequenceNames(SerializedObject so, bool updateNameVal, bool log)
    {
        if (so == null) return;

        var seqList = FindSequenceListProperty(so);
        if (seqList == null || !seqList.isArray)
        {
            if (log)
                Debug.LogWarning($"[{so.targetObject.name}] Could not find an array property displayed as 'Sequence List'.");
            return;
        }

        Undo.RecordObject(so.targetObject, "Set Sequence IDs From Names");

        int changed = 0;
        for (int i = 0; i < seqList.arraySize; i++)
        {
            var element = seqList.GetArrayElementAtIndex(i);
            var enumProp = FindDescendantByDisplayName(element, "Sequence Name");
            if (enumProp == null)
                continue;

            string label = null;
            if (enumProp.propertyType == SerializedPropertyType.Enum)
            {
                var names = enumProp.enumDisplayNames;
                if (names != null && names.Length > 0)
                {
                    int idx = Mathf.Clamp(enumProp.enumValueIndex, 0, names.Length - 1);
                    label = names[idx];
                }
            }
            else if (enumProp.propertyType == SerializedPropertyType.String)
            {
                label = enumProp.stringValue;
            }

            if (string.IsNullOrEmpty(label))
                continue;

            // Parse number inside parentheses e.g., "InstallAntenaModule(40)" or "Install Antena Module(40)"
            var m = Regex.Match(label, "\\((\\d+)\\)");
            if (!m.Success)
                continue;

            if (int.TryParse(m.Groups[1].Value, out int id))
            {
                var idProp = FindDescendantByDisplayName(element, "Sequence ID");
                if (idProp != null && idProp.propertyType == SerializedPropertyType.Integer)
                {
                    if (idProp.intValue != id)
                    {
                        idProp.intValue = id;
                        changed++;
                    }
                }

                if (updateNameVal)
                {
                    // Optional: also push a pretty name into "Sequence Name Val" if present
                    var nameValProp = FindDescendantByDisplayName(element, "Sequence Name Val");
                    if (nameValProp != null && nameValProp.propertyType == SerializedPropertyType.String)
                    {
                        // Remove the trailing (NN) from label; keep rest as-is
                        string pretty = Regex.Replace(label, "\\(\\d+\\)$", string.Empty).Trim();
                        nameValProp.stringValue = pretty;
                    }
                }
            }
        }

        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(so.targetObject);
        if (log)
            Debug.Log($"[{so.targetObject.name}] Set Sequence ID on {changed} item(s) from selected Sequence Name.");
    }

    private static SerializedProperty FindSequenceListProperty(SerializedObject so)
    {
        // Try common backing-field names first for speed
        var guesses = new[] { "sequenceList", "SequenceList", "Sequence_List", "sequences", "_sequenceList" };
        foreach (var g in guesses)
        {
            var p = so.FindProperty(g);
            if (p != null && p.isArray)
                return p;
        }

        // Fallback: scan by display name
        var it = so.GetIterator();
        bool enterChildren = true;
        while (it.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (it.isArray && it.displayName == "Sequence List")
                return it.Copy();
        }
        return null;
    }

    private static SerializedProperty FindDescendantByDisplayName(SerializedProperty parent, string displayName)
    {
        var copy = parent.Copy();
        var end = copy.GetEndProperty();
        if (!copy.NextVisible(true))
            return null;
        do
        {
            if (SerializedProperty.EqualContents(copy, end))
                break;
            if (copy.displayName == displayName)
                return copy.Copy();
        }
        while (copy.NextVisible(true));
        return null;
    }

    private static SerializedProperty FindDescendantByName(SerializedProperty parent, string propertyName)
    {
        var copy = parent.Copy();
        var end = copy.GetEndProperty();
        if (!copy.NextVisible(true))
            return null;
        do
        {
            if (SerializedProperty.EqualContents(copy, end))
                break;
            if (copy.name == propertyName)
                return copy.Copy();
        }
        while (copy.NextVisible(true));
        return null;
    }
}
#endif
