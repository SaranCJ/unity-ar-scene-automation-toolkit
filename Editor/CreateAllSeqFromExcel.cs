using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Collections.Generic;
using NPOI.XSSF.UserModel; // For .xlsx files
using NPOI.SS.UserModel;

namespace ExcelObjectGenerator
{
    public class CreateAllSeqFromExcel : EditorWindow
    {
        private const string TARGET_SHEET_NAME = "01_English_Sequences";
        
        [MenuItem("Automate_/Excel GameObject Generator/Create GameObjects from Excel", false, 0)]
        public static void ShowWindow()
        {
            // Open file dialog to select Excel file
            string filePath = EditorUtility.OpenFilePanel("Select Excel File", "", "xlsx");
            
            if (!string.IsNullOrEmpty(filePath))
            {
                ProcessExcelFile(filePath);
            }
        }
        
        private static void ProcessExcelFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Debug.LogError("[Excel Generator] Could not find file: " + filePath);
                return;
            }

            IWorkbook workbook;
            
            try
            {
                using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    workbook = new XSSFWorkbook(stream);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Excel Generator] Failed to read Excel file: " + e.Message);
                return;
            }

            ISheet sheet = workbook.GetSheet(TARGET_SHEET_NAME);
            if (sheet == null)
            {
                Debug.LogError($"[Excel Generator] Sheet '{TARGET_SHEET_NAME}' not found in the Excel file.");
                return;
            }

            ParseSheetAndCreateObjects(sheet);
        }
        
        private static void ParseSheetAndCreateObjects(ISheet sheet)
        {
            List<ExcelSequenceData> sequences = new List<ExcelSequenceData>();
            ExcelSequenceData currentSequence = null;
            bool isInRemovePhase = false;
            bool isInInstallPhase = false;
            
            Debug.Log($"[Excel Generator] Starting to parse sheet with {sheet.LastRowNum + 1} rows");
            
            for (int rowIndex = 0; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow row = sheet.GetRow(rowIndex);
                if (row == null) continue;
                
                string columnA = GetCellValueAsString(row.GetCell(0));
                string columnB = GetCellValueAsString(row.GetCell(1));
                string columnC = GetCellValueAsString(row.GetCell(2));
                string columnD = GetCellValueAsString(row.GetCell(3));
                string columnG = GetCellValueAsString(row.GetCell(6)); // Column G
                
                // Debug log for important rows
                if (!string.IsNullOrEmpty(columnA))
                {
                    Debug.Log($"[Excel Generator] Row {rowIndex}: A='{columnA}' B='{columnB}' C='{columnC}'");
                }
                
                // Detect new sequence
                if (columnA == "SequenceName" && !string.IsNullOrEmpty(columnB))
                {
                    Debug.Log($"[Excel Generator] Found new sequence: {columnB} (ID: {columnC})");
                    currentSequence = new ExcelSequenceData
                    {
                        SequenceName = columnB,
                        SequenceID = columnC,  // Capture sequence ID from column C
                        RemoveStepsList = new List<ExcelStepData>(),
                        InstallStepsList = new List<ExcelStepData>()
                    };
                    sequences.Add(currentSequence);
                    isInRemovePhase = false;
                    isInInstallPhase = false;
                    continue;
                }
                
                if (currentSequence == null) continue;
                
                // Detect remove steps section
                if (columnA == "RemoveStepsCount")
                {
                    if (int.TryParse(columnB, out int removeCount))
                    {
                        currentSequence.RemoveStepsCount = removeCount;
                        Debug.Log($"[Excel Generator] Remove steps count: {removeCount}");
                    }
                    isInRemovePhase = true;
                    isInInstallPhase = false;
                    continue;
                }
                
                // Detect install steps section
                if (columnA == "InstallStepCount")
                {
                    if (int.TryParse(columnB, out int installCount))
                    {
                        currentSequence.InstallStepsCount = installCount;
                        Debug.Log($"[Excel Generator] Install steps count: {installCount}");
                    }
                    isInRemovePhase = false;
                    isInInstallPhase = true;
                    continue;
                }
                
                // Parse step data - Check only Column B for steps and Column C for step types
                if (isInRemovePhase || isInInstallPhase)
                {
                    // Log every row during step phases for debugging
                    Debug.Log($"[Excel Generator] Row {rowIndex} in {(isInRemovePhase ? "REMOVE" : "INSTALL")} phase: A='{columnA}' B='{columnB}' C='{columnC}' D='{columnD}'");
                    
                    // Check only Column B for step identification (Step 1, Step 2, etc.) and Column C for step types
                    if (!string.IsNullOrEmpty(columnB) && columnB.StartsWith("Step ") && !string.IsNullOrEmpty(columnC))
                    {
                        ExcelStepData stepData = new ExcelStepData
                        {
                            StepName = columnB,        // "Step 1", "Step 2", etc. from Column B
                            StepType = columnC,        // Lock, Cable, Screw, etc. from Column C
                            StepAction = columnD,      // Action description from Column D
                            StepDescription = columnD, // Additional description
                            ColumnGText = columnG      // Text from Column G
                        };
                        
                        if (isInRemovePhase)
                        {
                            currentSequence.RemoveStepsList.Add(stepData);
                            Debug.Log($"[Excel Generator] ✅ Added REMOVE step #{currentSequence.RemoveStepsList.Count}: B='{columnB}' C='{columnC}' D='{columnD}'");
                        }
                        else if (isInInstallPhase)
                        {
                            currentSequence.InstallStepsList.Add(stepData);
                            Debug.Log($"[Excel Generator] ✅ Added INSTALL step #{currentSequence.InstallStepsList.Count}: B='{columnB}' C='{columnC}' D='{columnD}'");
                        }
                    }
                    else
                    {
                        Debug.Log($"[Excel Generator] ❌ Skipped row {rowIndex}: B='{columnB}' (should start with 'Step '), C='{columnC}' (should not be empty)");
                    }
                }
            }
            
            Debug.Log($"[Excel Generator] Finished parsing. Found {sequences.Count} sequences");
            foreach (var seq in sequences)
            {
                Debug.Log($"[Excel Generator] Sequence '{seq.SequenceName}' (ID: {seq.SequenceID}):");
                Debug.Log($"  - Expected Remove Steps: {seq.RemoveStepsCount}");
                Debug.Log($"  - Actual Remove Steps: {seq.RemoveStepsList.Count}");
                Debug.Log($"  - Expected Install Steps: {seq.InstallStepsCount}");
                Debug.Log($"  - Actual Install Steps: {seq.InstallStepsList.Count}");
                
                // List all remove steps for debugging
                for (int i = 0; i < seq.RemoveStepsList.Count; i++)
                {
                    var step = seq.RemoveStepsList[i];
                    Debug.Log($"    Remove Step {i + 1}: '{step.StepName}' | Type: '{step.StepType}' | Action: '{step.StepAction}'");
                }
            }
            
            GenerateGameObjectHierarchy(sequences);
        }
        
        private static void GenerateGameObjectHierarchy(List<ExcelSequenceData> sequences)
        {
            if (sequences.Count == 0)
            {
                Debug.LogWarning("[Excel Generator] No sequences found in Excel file.");
                return;
            }
            
            // Create root container
            GameObject rootContainer = new GameObject("ExcelGeneratedSequences");
            Undo.RegisterCreatedObjectUndo(rootContainer, "Create Excel Sequences Root");
            
            foreach (var sequence in sequences)
            {
                // Create sequence container
                GameObject sequenceContainer = new GameObject(sequence.SequenceName);
                sequenceContainer.transform.SetParent(rootContainer.transform);
                Undo.RegisterCreatedObjectUndo(sequenceContainer, "Create Sequence Container");
                
                // Add SequenceProperty component to sequence container
                SequenceProperty sequenceProperty = sequenceContainer.AddComponent<SequenceProperty>();
                Debug.Log($"[Excel Generator] Added SequenceProperty component to: {sequence.SequenceName}");
                
                // Assign the sequence ID to the SequenceProperty component
                if (!string.IsNullOrEmpty(sequence.SequenceID))
                {
                    System.Reflection.FieldInfo sequenceIdField = typeof(SequenceProperty).GetField("Sequence ID") ?? 
                                                                 typeof(SequenceProperty).GetField("SequenceID") ?? 
                                                                 typeof(SequenceProperty).GetField("sequenceID") ??
                                                                 typeof(SequenceProperty).GetField("sequenceId");
                    if (sequenceIdField != null)
                    {
                        // Check if the field expects an int and convert the string value
                        if (sequenceIdField.FieldType == typeof(int))
                        {
                            if (int.TryParse(sequence.SequenceID, out int sequenceIdInt))
                            {
                                sequenceIdField.SetValue(sequenceProperty, sequenceIdInt);
                                Debug.Log($"[Excel Generator] Set Sequence ID {sequenceIdInt} for: {sequence.SequenceName}");
                            }
                            else
                            {
                                Debug.LogWarning($"[Excel Generator] Could not parse Sequence ID '{sequence.SequenceID}' as integer for: {sequence.SequenceName}");
                            }
                        }
                        else if (sequenceIdField.FieldType == typeof(string))
                        {
                            sequenceIdField.SetValue(sequenceProperty, sequence.SequenceID);
                            Debug.Log($"[Excel Generator] Set Sequence ID '{sequence.SequenceID}' (string) for: {sequence.SequenceName}");
                        }
                        else
                        {
                            Debug.LogWarning($"[Excel Generator] Sequence ID field type '{sequenceIdField.FieldType}' not supported for: {sequence.SequenceName}");
                        }
                    }
                    else
                    {
                        Debug.LogWarning($"[Excel Generator] Could not find 'Sequence ID' field in SequenceProperty component for: {sequence.SequenceName}");
                    }
                }
                
                // Create Remove section if needed
                if (sequence.RemoveStepsList.Count > 0)
                {
                    GameObject removeContainer = new GameObject("Remove");
                    removeContainer.transform.SetParent(sequenceContainer.transform);
                    Undo.RegisterCreatedObjectUndo(removeContainer, "Create Remove Container");
                    
                    for (int i = 0; i < sequence.RemoveStepsList.Count; i++)
                    {
                        var stepData = sequence.RemoveStepsList[i];
                        string stepObjectName = $"{(i + 1):D2} {stepData.StepType}";
                        GameObject stepObject = new GameObject(stepObjectName);
                        stepObject.transform.SetParent(removeContainer.transform);
                        stepObject.SetActive(false); // Turn off the step GameObject
                        Undo.RegisterCreatedObjectUndo(stepObject, "Create Remove Step");
                        
                        // Add ContentTextTag component if step type contains "Lock"
                        if (stepData.StepType.ToLower().Contains("lock"))
                        {
                            ContentTextTag contentTextTag = stepObject.AddComponent<ContentTextTag>();
                            Debug.Log($"[Excel Generator] Added ContentTextTag to: {stepObjectName}");
                            
                            // Load and instantiate the tag prefab
                            GameObject tagPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/models/TagsFlags_Prefab/tag(Clone).prefab");
                            if (tagPrefab != null)
                            {
                                GameObject tagInstance = PrefabUtility.InstantiatePrefab(tagPrefab) as GameObject;
                                if (tagInstance != null)
                                {
                                    tagInstance.transform.SetParent(stepObject.transform);
                                    tagInstance.transform.localPosition = Vector3.zero;
                                    tagInstance.transform.localRotation = Quaternion.identity;
                                    tagInstance.transform.localScale = Vector3.one;
                                    
                                    // Assign the tag instance to ContentTextTag's Content Obj variable
                                    System.Reflection.FieldInfo contentObjField = typeof(ContentTextTag).GetField("Content Obj") ?? 
                                                                                  typeof(ContentTextTag).GetField("ContentObj") ?? 
                                                                                  typeof(ContentTextTag).GetField("contentObj");
                                    if (contentObjField != null)
                                    {
                                        contentObjField.SetValue(contentTextTag, tagInstance);
                                        Debug.Log($"[Excel Generator] Assigned tag prefab to ContentTextTag.Content Obj for: {stepObjectName}");
                                    }
                                    else
                                    {
                                        Debug.LogWarning($"[Excel Generator] Could not find 'Content Obj' field in ContentTextTag component for: {stepObjectName}");
                                    }
                                    
                                    Undo.RegisterCreatedObjectUndo(tagInstance, "Create Tag Prefab Instance");
                                }
                                else
                                {
                                    Debug.LogError($"[Excel Generator] Failed to instantiate tag prefab for: {stepObjectName}");
                                }
                            }
                            else
                            {
                                Debug.LogError("[Excel Generator] Could not load tag prefab at: Assets/models/TagsFlags_Prefab/tag(Clone).prefab");
                            }
                        }
                        
                        // Add specific tag prefabs based on step type
                        AddSpecificTagPrefab(stepObject, stepData.StepType, stepObjectName);
                        
                        // Add ContentFlag component if there's text in Column G
                        if (!string.IsNullOrEmpty(stepData.ColumnGText))
                        {
                            ContentFlag contentFlag = stepObject.AddComponent<ContentFlag>();
                            Debug.Log($"[Excel Generator] Added ContentFlag to: {stepObjectName} (G='{stepData.ColumnGText}')");
                            
                            // Load and instantiate the ScrewFlag_S prefab
                            GameObject flagPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/models/TagsFlags_Prefab/ScrewFlag_S.prefab");
                            if (flagPrefab != null)
                            {
                                GameObject flagInstance = PrefabUtility.InstantiatePrefab(flagPrefab) as GameObject;
                                if (flagInstance != null)
                                {
                                    flagInstance.transform.SetParent(stepObject.transform);
                                    flagInstance.transform.localPosition = Vector3.zero;
                                    flagInstance.transform.localRotation = Quaternion.identity;
                                    flagInstance.transform.localScale = Vector3.one;
                                    
                                    // Assign the flag instance to ContentFlag's Flag Content Obj List
                                    AssignToContentFlagList(contentFlag, flagInstance, stepObjectName);
                                    
                                    // Set Is Manual Generate to true
                                    System.Reflection.FieldInfo isManualGenerateField = typeof(ContentFlag).GetField("Is Manual Generate") ?? 
                                                                                       typeof(ContentFlag).GetField("IsManualGenerate") ?? 
                                                                                       typeof(ContentFlag).GetField("isManualGenerate");
                                    if (isManualGenerateField != null)
                                    {
                                        isManualGenerateField.SetValue(contentFlag, true);
                                        Debug.Log($"[Excel Generator] Set Is Manual Generate to true for: {stepObjectName}");
                                    }
                                    else
                                    {
                                        Debug.LogWarning($"[Excel Generator] Could not find 'Is Manual Generate' field in ContentFlag component for: {stepObjectName}");
                                    }
                                    
                                    Debug.Log($"[Excel Generator] Added ScrewFlag_S prefab to: {stepObjectName}");
                                    Undo.RegisterCreatedObjectUndo(flagInstance, "Create Flag Prefab Instance");
                                }
                                else
                                {
                                    Debug.LogError($"[Excel Generator] Failed to instantiate ScrewFlag_S prefab for: {stepObjectName}");
                                }
                            }
                            else
                            {
                                Debug.LogError("[Excel Generator] Could not load ScrewFlag_S prefab at: Assets/models/TagsFlags_Prefab/ScrewFlag_S.prefab");
                            }
                        }
                    }
                }
                
                // Create Install section if needed
                if (sequence.InstallStepsList.Count > 0)
                {
                    GameObject installContainer = new GameObject("Install");
                    installContainer.transform.SetParent(sequenceContainer.transform);
                    Undo.RegisterCreatedObjectUndo(installContainer, "Create Install Container");
                    
                    for (int i = 0; i < sequence.InstallStepsList.Count; i++)
                    {
                        var stepData = sequence.InstallStepsList[i];
                        
                        // Skip/delete install steps that contain "Lock"
                        if (stepData.StepType.ToLower().Contains("lock"))
                        {
                            Debug.Log($"[Excel Generator] Skipping Install Lock step: {(i + 1):D2} {stepData.StepType}");
                            continue; // Skip this step, don't create GameObject
                        }
                        
                        string stepObjectName = $"{(i + 1):D2} {stepData.StepType}";
                        GameObject stepObject = new GameObject(stepObjectName);
                        stepObject.transform.SetParent(installContainer.transform);
                        stepObject.SetActive(false); // Turn off the step GameObject
                        Undo.RegisterCreatedObjectUndo(stepObject, "Create Install Step");
                        
                        // Add specific tag prefabs based on step type
                        AddSpecificTagPrefab(stepObject, stepData.StepType, stepObjectName);
                        
                        // Add ContentFlag component if there's text in Column G
                        if (!string.IsNullOrEmpty(stepData.ColumnGText))
                        {
                            ContentFlag contentFlag = stepObject.AddComponent<ContentFlag>();
                            Debug.Log($"[Excel Generator] Added ContentFlag to: {stepObjectName} (G='{stepData.ColumnGText}')");
                            
                            // Load and instantiate the ScrewFlag_S prefab
                            GameObject flagPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/models/TagsFlags_Prefab/ScrewFlag_S.prefab");
                            if (flagPrefab != null)
                            {
                                GameObject flagInstance = PrefabUtility.InstantiatePrefab(flagPrefab) as GameObject;
                                if (flagInstance != null)
                                {
                                    flagInstance.transform.SetParent(stepObject.transform);
                                    flagInstance.transform.localPosition = Vector3.zero;
                                    flagInstance.transform.localRotation = Quaternion.identity;
                                    flagInstance.transform.localScale = Vector3.one;
                                    
                                    // Assign the flag instance to ContentFlag's Flag Content Obj List
                                    AssignToContentFlagList(contentFlag, flagInstance, stepObjectName);
                                    
                                    // Set Is Manual Generate to true
                                    System.Reflection.FieldInfo isManualGenerateField = typeof(ContentFlag).GetField("Is Manual Generate") ?? 
                                                                                       typeof(ContentFlag).GetField("IsManualGenerate") ?? 
                                                                                       typeof(ContentFlag).GetField("isManualGenerate");
                                    if (isManualGenerateField != null)
                                    {
                                        isManualGenerateField.SetValue(contentFlag, true);
                                        Debug.Log($"[Excel Generator] Set Is Manual Generate to true for: {stepObjectName}");
                                    }
                                    else
                                    {
                                        Debug.LogWarning($"[Excel Generator] Could not find 'Is Manual Generate' field in ContentFlag component for: {stepObjectName}");
                                    }
                                    
                                    Debug.Log($"[Excel Generator] Added ScrewFlag_S prefab to: {stepObjectName}");
                                    Undo.RegisterCreatedObjectUndo(flagInstance, "Create Flag Prefab Instance");
                                }
                                else
                                {
                                    Debug.LogError($"[Excel Generator] Failed to instantiate ScrewFlag_S prefab for: {stepObjectName}");
                                }
                            }
                            else
                            {
                                Debug.LogError("[Excel Generator] Could not load ScrewFlag_S prefab at: Assets/models/TagsFlags_Prefab/ScrewFlag_S.prefab");
                            }
                        }
                    }
                }
            }
            
            // Select the root object in hierarchy
            Selection.activeGameObject = rootContainer;
            
            Debug.Log($"[Excel Generator] Successfully created {sequences.Count} sequences with GameObjects!");
        }
        
        private static void AssignToContentFlagList(ContentFlag contentFlag, GameObject flagInstance, string stepObjectName)
        {
            System.Reflection.FieldInfo flagContentObjListField = typeof(ContentFlag).GetField("Flag Content Obj List") ?? 
                                                                 typeof(ContentFlag).GetField("FlagContentObjList") ?? 
                                                                 typeof(ContentFlag).GetField("flagContentObjList");
            if (flagContentObjListField != null)
            {
                System.Type fieldType = flagContentObjListField.FieldType;
                
                if (fieldType.IsArray && fieldType.GetElementType() == typeof(GameObject))
                {
                    // Field expects GameObject[]
                    GameObject[] currentArray = flagContentObjListField.GetValue(contentFlag) as GameObject[];
                    if (currentArray == null)
                    {
                        // Create new array with the flag instance
                        currentArray = new GameObject[] { flagInstance };
                    }
                    else
                    {
                        // Expand existing array
                        GameObject[] newArray = new GameObject[currentArray.Length + 1];
                        currentArray.CopyTo(newArray, 0);
                        newArray[currentArray.Length] = flagInstance;
                        currentArray = newArray;
                    }
                    flagContentObjListField.SetValue(contentFlag, currentArray);
                    Debug.Log($"[Excel Generator] Assigned ScrewFlag_S prefab to ContentFlag.Flag Content Obj List (Array) for: {stepObjectName}");
                }
                else if (fieldType == typeof(List<GameObject>))
                {
                    // Field expects List<GameObject>
                    List<GameObject> currentList = flagContentObjListField.GetValue(contentFlag) as List<GameObject>;
                    if (currentList == null)
                    {
                        currentList = new List<GameObject>();
                        flagContentObjListField.SetValue(contentFlag, currentList);
                    }
                    currentList.Add(flagInstance);
                    Debug.Log($"[Excel Generator] Assigned ScrewFlag_S prefab to ContentFlag.Flag Content Obj List (List) for: {stepObjectName}");
                }
                else
                {
                    // Try generic approach
                    try
                    {
                        var currentValue = flagContentObjListField.GetValue(contentFlag);
                        if (currentValue == null)
                        {
                            currentValue = System.Activator.CreateInstance(fieldType);
                            flagContentObjListField.SetValue(contentFlag, currentValue);
                        }
                        
                        var addMethod = fieldType.GetMethod("Add");
                        if (addMethod != null)
                        {
                            addMethod.Invoke(currentValue, new object[] { flagInstance });
                            Debug.Log($"[Excel Generator] Assigned ScrewFlag_S prefab to ContentFlag.Flag Content Obj List (Generic) for: {stepObjectName}");
                        }
                    }
                    catch (System.Exception ex)
                    {
                        Debug.LogError($"[Excel Generator] Failed to assign to Flag Content Obj List: {ex.Message}");
                    }
                }
            }
            else
            {
                Debug.LogWarning($"[Excel Generator] Could not find 'Flag Content Obj List' field in ContentFlag component for: {stepObjectName}");
            }
        }
        
        private static string GetCellValueAsString(ICell cell)
        {
            if (cell == null) return string.Empty;
            
            try
            {
                switch (cell.CellType)
                {
                    case CellType.String:
                        return cell.StringCellValue?.Trim() ?? string.Empty;
                    case CellType.Numeric:
                        // Check if it's a whole number
                        double numValue = cell.NumericCellValue;
                        if (numValue == Math.Floor(numValue))
                        {
                            return ((int)numValue).ToString();
                        }
                        return numValue.ToString();
                    case CellType.Boolean:
                        return cell.BooleanCellValue.ToString();
                    case CellType.Formula:
                        try
                        {
                            return cell.StringCellValue?.Trim() ?? string.Empty;
                        }
                        catch
                        {
                            return cell.NumericCellValue.ToString();
                        }
                    case CellType.Blank:
                        return string.Empty;
                    default:
                        return string.Empty;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Excel Generator] Error reading cell: {e.Message}");
                return string.Empty;
            }
        }
        
        private static void AddSpecificTagPrefab(GameObject stepObject, string stepType, string stepObjectName)
        {
            string prefabPath = null;
            string stepTypeLower = stepType.ToLower();
            
            Debug.Log($"[Excel Generator] Checking step type '{stepType}' (lower: '{stepTypeLower}') for specific tag prefab");
            
            // Determine which prefab to use based on step type
            if (stepTypeLower.Contains("cable"))
            {
                prefabPath = "Assets/models/TagsFlags_Prefab/CableTag_M .prefab";
                Debug.Log($"[Excel Generator] Matched 'cable' - using CableTag_M prefab");
            }
            else if (stepTypeLower.Contains("tape"))
            {
                prefabPath = "Assets/models/TagsFlags_Prefab/TapeTag_M .prefab";
                Debug.Log($"[Excel Generator] Matched 'tape' - using TapeTag_M prefab");
            }
            else if (stepTypeLower.Contains("latch"))
            {
                prefabPath = "Assets/models/TagsFlags_Prefab/LatchTag_M .prefab";
                Debug.Log($"[Excel Generator] Matched 'latch' - using LatchTag_M prefab");
            }
            else if (stepTypeLower.Contains("screw"))
            {
                prefabPath = "Assets/models/TagsFlags_Prefab/ScrewTag_M.prefab";
                Debug.Log($"[Excel Generator] Matched 'screw' - using ScrewTag_M prefab");
            }
            else
            {
                Debug.Log($"[Excel Generator] No match found for step type '{stepType}' - skipping specific tag prefab");
            }
            
            // If we found a matching prefab, instantiate it
            if (!string.IsNullOrEmpty(prefabPath))
            {
                GameObject tagPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (tagPrefab != null)
                {
                    GameObject tagInstance = PrefabUtility.InstantiatePrefab(tagPrefab) as GameObject;
                    if (tagInstance != null)
                    {
                        tagInstance.transform.SetParent(stepObject.transform);
                        tagInstance.transform.localPosition = Vector3.zero;
                        tagInstance.transform.localRotation = Quaternion.identity;
                        tagInstance.transform.localScale = Vector3.one;
                        
                        Debug.Log($"[Excel Generator] Added {System.IO.Path.GetFileNameWithoutExtension(prefabPath)} prefab to: {stepObjectName}");
                        Undo.RegisterCreatedObjectUndo(tagInstance, "Create Specific Tag Prefab Instance");
                    }
                    else
                    {
                        Debug.LogError($"[Excel Generator] Failed to instantiate {prefabPath} prefab for: {stepObjectName}");
                    }
                }
                else
                {
                    Debug.LogError($"[Excel Generator] Could not load prefab at: {prefabPath}");
                }
            }
        }
    }

    // Data classes for parsing Excel content
    [System.Serializable]
    public class ExcelSequenceData
    {
        public string SequenceName;
        public string SequenceID;  // Added to store sequence ID from column C
        public int RemoveStepsCount;
        public int InstallStepsCount;
        public List<ExcelStepData> RemoveStepsList;
        public List<ExcelStepData> InstallStepsList;
    }

    [System.Serializable]
    public class ExcelStepData
    {
        public string StepName;
        public string StepType;
        public string StepAction;
        public string StepDescription;
        public string ColumnGText;  // Text from Column G
    }
}
