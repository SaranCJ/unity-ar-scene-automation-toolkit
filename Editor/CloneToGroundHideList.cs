using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using System.Linq;

public class CloneToGroundHideList : EditorWindow
{
    [MenuItem("Automate_/CloneToGroundHideList")]
    public static void ShowWindow()
    {
        GetWindow<CloneToGroundHideList>("Populate Hide List");
    }

    private void OnGUI()
    {
        if (GUILayout.Button("Run Population Script"))
        {
            Populate();
        }
    }

    private void Populate()
    {
        // 1. Find SequenceDataSource
        SequenceDataSource dataSource = FindObjectOfType<SequenceDataSource>();
        if (dataSource == null)
        {
            Debug.LogError("SequenceDataSource not found in scene.");
            return;
        }

        // 2. Map Sequence IDs to GameObjects under "Clone" (supporting multiple objects per ID)
        Dictionary<int, List<GameObject>> idToCloneObj = new Dictionary<int, List<GameObject>>();
        GameObject cloneParent = GameObject.Find("Clone");
        if (cloneParent == null)
        {
            Debug.LogError("Clone object not found in scene.");
            return;
        }

        CollectCloneHandlers(cloneParent.transform, idToCloneObj);

        Debug.Log($"=== Found {idToCloneObj.Count} unique sequence IDs under Clone ===");
        
        // Check for duplicate IDs and prepare alert message
        List<string> duplicateWarnings = new List<string>();
        foreach (var kvp in idToCloneObj.OrderBy(x => x.Key))
        {
            Debug.Log($"  Sequence ID {kvp.Key}: {kvp.Value.Count} GameObject(s) - {string.Join(", ", kvp.Value.Select(go => go.name))}");
            
            if (kvp.Value.Count > 1)
            {
                string objNames = string.Join("\n    - ", kvp.Value.Select(go => go.name));
                duplicateWarnings.Add($"{kvp.Value.Count} GameObjects have Sequence ID {kvp.Key}:\n    - {objNames}");
            }
        }
        
        // Show alert if duplicates found
        if (duplicateWarnings.Count > 0)
        {
            string alertMsg = "WARNING: Found duplicate Sequence IDs:\n\n" + 
                              string.Join("\n\n", duplicateWarnings) +
                              "\n\nClick OK to continue or Cancel to stop.";
            
            if (!EditorUtility.DisplayDialog("Duplicate Sequence IDs Found", alertMsg, "OK", "Cancel"))
            {
                Debug.Log("User cancelled due to duplicate IDs.");
                return;
            }
        }

        // 3. Logic 1: Add Clone objects to their own SequenceData's hide list (both Remove and Install)
        // This is now done in the Excel processing loop
        Debug.Log("=== Logic 1: Skipped (will be done in Excel processing) ===");

        // 4. Logic 2: Excel Parsing (let user pick file, fallback to Resources folder)
        List<string> excelFiles = new List<string>();
        string selectedFile = EditorUtility.OpenFilePanel("Select Procedure Excel (cancel to use Resources/)", Application.dataPath, "xlsx");
        if (!string.IsNullOrEmpty(selectedFile))
        {
            excelFiles.Add(selectedFile);
        }
        else
        {
            string resourcesPath = Path.Combine(Application.dataPath, "Resources");
            if (Directory.Exists(resourcesPath))
            {
                excelFiles.AddRange(Directory.GetFiles(resourcesPath, "*.xlsx", SearchOption.TopDirectoryOnly));
            }
        }

        if (excelFiles.Count == 0)
        {
            Debug.LogError("No Excel files selected or found (Resources/*.xlsx).");
            return;
        }

        foreach (string file in excelFiles)
        {
            if (string.IsNullOrEmpty(file) || file.Contains("~$")) continue; // Skip invalid/temp files

            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    IWorkbook workbook = new XSSFWorkbook(stream);
                    ISheet sheet = workbook.GetSheet("01_English_Procedures");
                    if (sheet != null)
                    {
                        ProcessExcelSheet(sheet, dataSource, idToCloneObj);
                    }
                    else
                    {
                        Debug.LogWarning($"Sheet '01_English_Procedures' not found in {file}.");
                    }
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"Error reading file {file}: {ex.Message}");
            }
        }
        
        // Mark scene dirty to save changes
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(dataSource.gameObject.scene);
        
        // Clean up any missing (null) references
        Debug.Log("\n=== Cleaning up missing references ===");
        int removedCount = CleanGroundHolderHideLists(dataSource);
        if (removedCount > 0)
        {
            Debug.Log($"Removed {removedCount} missing GameObject references from Ground Holder Hide Lists");
        }
        
        // Final verification - show what's in each Ground Holder Hide List
        Debug.Log("\n=== FINAL VERIFICATION: Ground Holder Hide List Contents ===");
        foreach (var seqData in dataSource.sequenceList.Where(s => s.groundHolderHideList != null && s.groundHolderHideList.Length > 0))
        {
            Debug.Log($"{seqData.sequenceName} (ID {seqData.sequenceID}): {seqData.groundHolderHideList.Length} objects - [{string.Join(", ", seqData.groundHolderHideList.Select(o => o != null ? o.name : "NULL"))}]");
        }
        
        Debug.Log("\n=== Population Complete! ===");
    }

    private void ProcessExcelSheet(ISheet sheet, SequenceDataSource dataSource, Dictionary<int, List<GameObject>> idToCloneObj)
    {
        Debug.Log($"\n=== Processing Excel Sheet: {sheet.SheetName} - Scanning Column D for continuous sequence IDs ===");
        
        List<List<int>> procedureGroups = new List<List<int>>();
        List<int> currentGroup = new List<int>();
        
        // Scan all rows and collect continuous sequence ID groups from column D
        for (int i = 0; i <= sheet.LastRowNum; i++)
        {
            IRow row = sheet.GetRow(i);
            if (row == null) continue;
            
            ICell cellC = row.GetCell(2); // Column C - sequence name
            ICell cellD = row.GetCell(3); // Column D - sequence ID
            
            string seqName = cellC?.ToString();
            
            // Check if this row has a valid sequence ID in column D
            if (!string.IsNullOrEmpty(seqName) && TryParseSequenceId(cellD, out int seqId) && seqId > 0)
            {
                currentGroup.Add(seqId);
                Debug.Log($"Row {i}: Found Sequence '{seqName}' with ID {seqId}");
            }
            else
            {
                // Empty or invalid row - if we have a group, save it
                if (currentGroup.Count > 0)
                {
                    procedureGroups.Add(new List<int>(currentGroup));
                    Debug.Log($"  -> Saved group of {currentGroup.Count} sequences: [{string.Join(", ", currentGroup)}]");
                    currentGroup.Clear();
                }
            }
        }
        
        // Don't forget the last group if it exists
        if (currentGroup.Count > 0)
        {
            procedureGroups.Add(new List<int>(currentGroup));
            Debug.Log($"  -> Saved final group of {currentGroup.Count} sequences: [{string.Join(", ", currentGroup)}]");
        }
        
        Debug.Log($"\n=== Found {procedureGroups.Count} procedure groups ===\n");
        
        // Now process each group
        int groupIndex = 0;
        foreach (var sequenceIds in procedureGroups)
        {
            groupIndex++;
            Debug.Log($"\n=== Processing Group {groupIndex} with {sequenceIds.Count} sequences: [{string.Join(", ", sequenceIds)}] ===");
            
            // For each sequence in the group, add ALL sequences up to and including itself
            for (int targetIdx = 0; targetIdx < sequenceIds.Count; targetIdx++)
            {
                int targetId = sequenceIds[targetIdx];
                
                // Collect all sequence IDs from start up to and INCLUDING current
                List<int> idsToAdd = sequenceIds.Take(targetIdx + 1).ToList();
                
                // Find ALL SequenceData entries with this target ID (both Remove and Install)
                List<SequenceData> allTargetData = dataSource.sequenceList.Where(s => s.sequenceID == targetId).ToList();

                if (allTargetData.Count > 0)
                {
                    Debug.Log($"\n  Sequence ID {targetId}: Adding hide objects from IDs [{string.Join(", ", idsToAdd)}]");
                    Debug.Log($"  Found {allTargetData.Count} SequenceData entries for ID {targetId}");
                }
                else
                {
                    Debug.LogWarning($"  No SequenceData found for ID {targetId}!");
                    continue;
                }

                foreach (SequenceData targetData in allTargetData)
                {
                    int addedCount = 0;
                    // Add ALL sequences from start to current (including itself)
                    for (int sourceIdx = 0; sourceIdx <= targetIdx; sourceIdx++)
                    {
                        int sourceId = sequenceIds[sourceIdx];
                        if (idToCloneObj.ContainsKey(sourceId))
                        {
                            foreach (GameObject obj in idToCloneObj[sourceId])
                            {
                                AddToHideList(targetData, obj);
                                addedCount++;
                                Debug.Log($"    [{addedCount}] Added {obj.name} (from Seq {sourceId}) to {targetData.sequenceName}");
                            }
                        }
                        else
                        {
                            Debug.LogWarning($"    Sequence ID {sourceId} not found in Clone objects!");
                        }
                    }
                    Debug.Log($"    Total: {addedCount} GameObjects added to {targetData.sequenceName} Ground Holder Hide List");
                }
            }
        }
    }

    private bool TryParseSequenceId(ICell cell, out int id)
    {
        id = 0;
        if (cell == null) return false;

        if (cell.CellType == CellType.Numeric)
        {
            id = (int)cell.NumericCellValue;
            return true;
        }

        string raw = cell.ToString();
        if (string.IsNullOrWhiteSpace(raw)) return false;

        raw = raw.Replace(",", string.Empty).Trim();
        if (raw.EndsWith("."))
        {
            raw = raw.TrimEnd('.');
        }

        if (int.TryParse(raw, out id))
        {
            return true;
        }

        // Fallback: keep digits only
        string digitsOnly = new string(raw.Where(char.IsDigit).ToArray());
        if (string.IsNullOrEmpty(digitsOnly)) return false;

        return int.TryParse(digitsOnly, out id);
    }

    private void CollectCloneHandlers(Transform parent, Dictionary<int, List<GameObject>> map)
    {
        if (parent == null) return;

        foreach (Transform child in parent)
        {
            CloneHideHolderHandler handler = child.GetComponent<CloneHideHolderHandler>();
            if (handler != null)
            {
                if (!map.TryGetValue(handler.sequenceID, out List<GameObject> list))
                {
                    list = new List<GameObject>();
                    map[handler.sequenceID] = list;
                }

                if (!list.Contains(child.gameObject))
                {
                    list.Add(child.gameObject);
                }
            }

            if (child.childCount > 0)
            {
                CollectCloneHandlers(child, map);
            }
        }
    }

    private void AddToHideList(SequenceData data, GameObject obj)
    {
        List<GameObject> list = data.groundHolderHideList != null ? data.groundHolderHideList.ToList() : new List<GameObject>();
        if (!list.Contains(obj))
        {
            list.Add(obj);
            data.groundHolderHideList = list.ToArray();
            // Since SequenceData is a plain class inside SequenceDataSource, we mark the SequenceDataSource component as dirty
            // This is handled by the caller marking the scene dirty, but we can also mark the object if needed.
        }
    }

    private int CleanGroundHolderHideLists(SequenceDataSource sequenceDataSource)
    {
        if (sequenceDataSource == null || sequenceDataSource.sequenceList == null)
        {
            return 0;
        }

        int removedCount = 0;

        foreach (var sequence in sequenceDataSource.sequenceList)
        {
            if (sequence == null || sequence.groundHolderHideList == null || sequence.groundHolderHideList.Length == 0)
            {
                continue;
            }

            var cleanedList = sequence.groundHolderHideList.Where(item => item != null).ToArray();
            int removed = sequence.groundHolderHideList.Length - cleanedList.Length;
            
            if (removed > 0)
            {
                Debug.Log($"  Cleaned {removed} missing reference(s) from {sequence.sequenceName} (ID {sequence.sequenceID})");
                removedCount += removed;
                sequence.groundHolderHideList = cleanedList;
            }
        }

        return removedCount;
    }
}
