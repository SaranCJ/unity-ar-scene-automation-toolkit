using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Collections.Generic;
using NPOI.XSSF.UserModel; // For .xlsx files
using NPOI.SS.UserModel;

namespace ExcelObjectGenerator
{
    public class CreateCloneSequenceHolders : EditorWindow
    {
        private const string TARGET_SHEET_NAME = "01_English_Sequences";
        private static Dictionary<int, HashSet<int>> optionHideRelationships = new Dictionary<int, HashSet<int>>();
        
        [MenuItem("Automate_/Create Clone Sequence Holders", false, 0)]
        public static void CreateSequenceHoldersMenu()
        {
            // Open file dialog to select Excel file
            string filePath = EditorUtility.OpenFilePanel("Select Excel File", "", "xlsx");
            
            if (!string.IsNullOrEmpty(filePath))
            {
                ProcessExcelAndCreateHolders(filePath);
            }
        }
        
        private static void ProcessExcelAndCreateHolders(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Debug.LogError("[Clone Sequence Holders] Could not find file: " + filePath);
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
                Debug.LogError("[Clone Sequence Holders] Failed to read Excel file: " + e.Message);
                return;
            }

            // Get the active sheet (first sheet by default, or the one that was active when saved)
            ISheet sheet = null;
            
            // Try to get the sheet by the TARGET_SHEET_NAME first (for Format 1)
            sheet = workbook.GetSheet(TARGET_SHEET_NAME);
            
            // If not found, use the active sheet (usually index 0 or the sheet marked as active)
            if (sheet == null)
            {
                // Get the active sheet index if available
                if (workbook is XSSFWorkbook)
                {
                    XSSFWorkbook xssfWorkbook = (XSSFWorkbook)workbook;
                    int activeSheetIndex = xssfWorkbook.ActiveSheetIndex;
                    sheet = workbook.GetSheetAt(activeSheetIndex);
                    Debug.Log($"[Clone Sequence Holders] Using active sheet at index {activeSheetIndex}: '{sheet.SheetName}'");
                }
                else
                {
                    // Fallback to first sheet
                    sheet = workbook.GetSheetAt(0);
                    Debug.Log($"[Clone Sequence Holders] Using first sheet: '{sheet.SheetName}'");
                }
            }
            else
            {
                Debug.Log($"[Clone Sequence Holders] Using sheet: '{TARGET_SHEET_NAME}'");
            }
            
            if (sheet == null)
            {
                Debug.LogError("[Clone Sequence Holders] No sheet found in the Excel file.");
                return;
            }

            optionHideRelationships.Clear();
            List<SequenceInfo> sequences = ParseSequencesFromSheet(sheet);
            
            if (sequences.Count == 0)
            {
                Debug.LogWarning("[Clone Sequence Holders] No sequences found in Excel file.");
                return;
            }
            
            CreateSequenceHoldersUnderClone(sequences);
        }
        
        private static List<SequenceInfo> ParseSequencesFromSheet(ISheet sheet)
        {
            List<SequenceInfo> sequences = new List<SequenceInfo>();
            
            Debug.Log($"[Clone Sequence Holders] Starting to parse sheet with {sheet.LastRowNum + 1} rows");
            
            // Detect which format the sheet is using
            // Format 1: Has "SequenceName" in column A (original format)
            // Format 2: Direct list with sequence names in column A, IDs in B, hide IDs in C
            bool isFormat1 = false;
            
            // Check first few rows to detect format
            for (int i = 0; i <= Math.Min(20, sheet.LastRowNum); i++)
            {
                IRow row = sheet.GetRow(i);
                if (row == null) continue;
                
                string cellA = GetCellValueAsString(row.GetCell(0));
                if (cellA == "SequenceName")
                {
                    isFormat1 = true;
                    break;
                }
            }
            
            Debug.Log($"[Clone Sequence Holders] Detected format: {(isFormat1 ? "Format 1 (SequenceName rows)" : "Format 2 (Direct list)")}");
            
            if (isFormat1)
            {
                return ParseFormat1(sheet);
            }
            else
            {
                return ParseFormat2(sheet);
            }
        }
        
        private static List<SequenceInfo> ParseFormat1(ISheet sheet)
        {
            List<SequenceInfo> sequences = new List<SequenceInfo>();
            SequenceInfo currentSequence = null;
            
            for (int rowIndex = 0; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow row = sheet.GetRow(rowIndex);
                if (row == null) continue;
                
                string columnA = GetCellValueAsString(row.GetCell(0));
                string columnB = GetCellValueAsString(row.GetCell(1));
                string columnC = GetCellValueAsString(row.GetCell(2));
                string columnH = GetCellValueAsString(row.GetCell(7)); // Column H (index 7)
                
                // Check if column H cell is marked purple
                ICell cellH = row.GetCell(7);
                bool isPurpleCell = IsCellRed(cellH);
                
                if (columnA == "SequenceName" && !string.IsNullOrEmpty(columnB))
                {
                    int sequenceID = 0;
                    if (!string.IsNullOrEmpty(columnC))
                    {
                        string cleanedC = columnC.Replace(",", "").Trim();
                        if (int.TryParse(cleanedC, out int parsedID))
                        {
                            sequenceID = parsedID;
                        }
                        else if (double.TryParse(cleanedC, out double parsedDouble))
                        {
                            sequenceID = (int)parsedDouble;
                        }
                        else
                        {
                            Debug.LogWarning($"[Clone Sequence Holders] Could not parse sequence ID '{columnC}' for '{columnB}', using 0");
                        }
                    }
                    
                    List<int> hideSequenceIDs = ParseHideSequenceIDs(columnH);
                    currentSequence = new SequenceInfo
                    {
                        SequenceName = columnB,
                        SequenceID = sequenceID,
                        HideSequenceIDs = hideSequenceIDs,
                        SkipCreation = isPurpleCell
                    };
                    sequences.Add(currentSequence);
                    
                    string hideIDsStr = hideSequenceIDs.Count > 0 ? string.Join(", ", hideSequenceIDs) : "none";
                    string skipNote = isPurpleCell ? " [SKIP CREATION - Purple cell]" : string.Empty;
                    Debug.Log($"[Clone Sequence Holders] Found sequence: {columnB} (ID: {sequenceID}, Hide IDs: {hideIDsStr}){skipNote}");
                    continue;
                }

                if (IsOptionMarker(columnC))
                {
                    // Check if current sequence is marked with purple cell - if so, skip Option processing
                    bool wasPurpleMarked = (currentSequence != null && currentSequence.SkipCreation);
                    
                    // Mark current sequence to skip creation (due to Option marker)
                    if (currentSequence != null)
                    {
                        currentSequence.SkipCreation = true;
                        Debug.Log($"[Clone Sequence Holders] Marked sequence '{currentSequence.SequenceName}' (ID: {currentSequence.SequenceID}) to skip creation - has Option marker");
                    }
                    
                    // Only process Option hide relationships if the sequence was NOT already marked with purple cell
                    if (!wasPurpleMarked)
                    {
                        List<int> optionSequenceIds = CollectOptionSequenceIds(sheet, rowIndex + 1);
                        if (optionSequenceIds.Count >= 2)
                        {
                            AddOptionHideRelationships(optionSequenceIds);
                            Debug.Log($"[Clone Sequence Holders] Option mapping at row {rowIndex}: {string.Join(" <-> ", optionSequenceIds)}");
                        }
                        else
                        {
                            Debug.LogWarning($"[Clone Sequence Holders] Option marker at row {rowIndex} but found fewer than 2 sequence IDs in column E");
                        }
                    }
                    else
                    {
                        Debug.Log($"[Clone Sequence Holders] SKIPPED Option hide mapping at row {rowIndex} - sequence is marked with purple cell");
                    }
                }
            }
            
            Debug.Log($"[Clone Sequence Holders] Finished parsing. Found {sequences.Count} sequences (Format 1)");
            return sequences;
        }
        
        private static List<SequenceInfo> ParseFormat2(ISheet sheet)
        {
            List<SequenceInfo> sequences = new List<SequenceInfo>();
            
            for (int rowIndex = 0; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow row = sheet.GetRow(rowIndex);
                if (row == null) continue;
                
                string columnA = GetCellValueAsString(row.GetCell(0)); // Sequence Name
                string columnB = GetCellValueAsString(row.GetCell(1)); // Sequence ID (with comma)
                string columnC = GetCellValueAsString(row.GetCell(2)); // Hide IDs
                
                // Check if column C cell is marked purple
                ICell cellC = row.GetCell(2);
                bool isPurpleCell = IsCellRed(cellC);
                
                // Skip empty rows
                if (string.IsNullOrEmpty(columnA))
                {
                    continue;
                }
                
                int sequenceID = 0;
                
                // Parse sequence ID from column B (remove comma)
                if (!string.IsNullOrEmpty(columnB))
                {
                    string cleanedB = columnB.Replace(",", "").Trim();
                    
                    if (int.TryParse(cleanedB, out int parsedID))
                    {
                        sequenceID = parsedID;
                    }
                    else if (double.TryParse(cleanedB, out double parsedDouble))
                    {
                        sequenceID = (int)parsedDouble;
                    }
                    else
                    {
                        Debug.LogWarning($"[Clone Sequence Holders] Could not parse sequence ID '{columnB}' for '{columnA}', using 0");
                    }
                }
                
                // Parse hide sequence IDs from column C
                List<int> hideSequenceIDs = ParseHideSequenceIDs(columnC);
                
                SequenceInfo seqInfo = new SequenceInfo
                {
                    SequenceName = columnA,
                    SequenceID = sequenceID,
                    HideSequenceIDs = hideSequenceIDs,
                    SkipCreation = isPurpleCell  // Mark if this sequence should not create a GameObject
                };
                sequences.Add(seqInfo);
                
                string hideIDsStr = hideSequenceIDs.Count > 0 ? string.Join(", ", hideSequenceIDs) : "none";
                string skipNote = isPurpleCell ? " [SKIP CREATION - Purple cell]" : "";
                Debug.Log($"[Clone Sequence Holders] Row {rowIndex}: '{columnA}' (ID: {sequenceID}, Hide IDs: {hideIDsStr}){skipNote}");
            }
            
            Debug.Log($"[Clone Sequence Holders] Finished parsing Format 2. Found {sequences.Count} sequences");
            return sequences;
        }

        private static bool IsOptionMarker(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string trimmed = value.Trim();
            return string.Equals(trimmed, "Option", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "Option_Text", StringComparison.OrdinalIgnoreCase);
        }

        private static List<int> CollectOptionSequenceIds(ISheet sheet, int startRow)
        {
            List<int> sequenceIds = new List<int>();
            
            for (int rowIndex = startRow; rowIndex <= sheet.LastRowNum; rowIndex++)
            {
                IRow row = sheet.GetRow(rowIndex);
                if (row == null) continue;
                
                string columnA = GetCellValueAsString(row.GetCell(0));
                if (!string.IsNullOrEmpty(columnA) && columnA == "SequenceName")
                {
                    break; // Reached next sequence block
                }
                
                string stepIndicator = columnA;
                if (string.IsNullOrEmpty(stepIndicator))
                {
                    stepIndicator = GetCellValueAsString(row.GetCell(1));
                }
                
                if (string.IsNullOrEmpty(stepIndicator) || !stepIndicator.StartsWith("Step", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                
                string columnE = GetCellValueAsString(row.GetCell(4));
                if (string.IsNullOrEmpty(columnE))
                {
                    continue;
                }
                
                List<int> idsInCell = ParseHideSequenceIDs(columnE);
                foreach (int id in idsInCell)
                {
                    if (!sequenceIds.Contains(id))
                    {
                        sequenceIds.Add(id);
                    }
                }
            }
            
            return sequenceIds;
        }

        private static void AddOptionHideRelationships(List<int> optionSequenceIds)
        {
            if (optionSequenceIds == null || optionSequenceIds.Count < 2)
            {
                return;
            }
            
            for (int i = 0; i < optionSequenceIds.Count; i++)
            {
                int sourceId = optionSequenceIds[i];
                if (!optionHideRelationships.TryGetValue(sourceId, out HashSet<int> relatedIds))
                {
                    relatedIds = new HashSet<int>();
                    optionHideRelationships[sourceId] = relatedIds;
                }
                
                for (int j = 0; j < optionSequenceIds.Count; j++)
                {
                    if (i == j) continue;
                    int targetId = optionSequenceIds[j];
                    relatedIds.Add(targetId);
                }
            }
        }
        
        private static List<int> ParseHideSequenceIDs(string columnHValue)
        {
            List<int> hideIDs = new List<int>();
            
            if (string.IsNullOrEmpty(columnHValue))
            {
                return hideIDs;
            }
            
            columnHValue = columnHValue
                .Replace("\r\n", ",")
                .Replace('\r', ',')
                .Replace('\n', ',')
                .Replace(';', ',');

            // Split by comma and parse each number
            string[] parts = columnHValue.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            
            foreach (string part in parts)
            {
                string trimmedPart = part.Trim();
                if (int.TryParse(trimmedPart, out int hideID))
                {
                    hideIDs.Add(hideID);
                }
                else if (double.TryParse(trimmedPart, out double hideDouble))
                {
                    hideIDs.Add((int)hideDouble);
                }
            }
            
            return hideIDs;
        }
        
        private static bool IsCellRed(ICell cell)
        {
            if (cell == null) return false;
            
            // Check cell style for background color
            ICellStyle style = cell.CellStyle;
            if (style == null) return false;
            
            short colorIndex = style.FillForegroundColor;
            
            // Check if it's a standard purple/magenta color
            // IndexedColors.VIOLET.Index is 20, PLUM is 61
            if (colorIndex == 20 || colorIndex == 61 || colorIndex == 17) // Violet, Plum, or Lavender
            {
                return true;
            }
            
            // Check for custom colors (XSSFColor for .xlsx files)
            if (cell is XSSFCell)
            {
                XSSFCell xssfCell = (XSSFCell)cell;
                XSSFCellStyle xssfStyle = (XSSFCellStyle)xssfCell.CellStyle;
                
                if (xssfStyle != null)
                {
                    XSSFColor fillColor = (XSSFColor)xssfStyle.FillForegroundColorColor;
                    
                    if (fillColor != null && fillColor.RGB != null)
                    {
                        byte[] rgb = fillColor.RGB;
                        
                        // Check if it's a shade of purple/magenta
                        // Purple has high R and B values, lower G value
                        // Typical purple: R > 100, G < 150, B > 150
                        if (rgb.Length >= 3 && rgb[0] > 100 && rgb[1] < 150 && rgb[2] > 150)
                        {
                            return true;
                        }
                    }
                }
            }
            
            return false;
        }
        
        private static void CreateSequenceHoldersUnderClone(List<SequenceInfo> sequences)
        {
            // Find or create the Source GameObject
            GameObject sourceObject = GameObject.Find("Source");
            if (sourceObject == null)
            {
                sourceObject = new GameObject("Source");
                Undo.RegisterCreatedObjectUndo(sourceObject, "Create Source GameObject");
                Debug.Log("[Clone Sequence Holders] Created 'Source' GameObject");
            }
            
            // Find or create the Clone GameObject under Source
            Transform cloneTransform = sourceObject.transform.Find("Clone");
            GameObject cloneObject = null;
            
            if (cloneTransform != null)
            {
                cloneObject = cloneTransform.gameObject;
                Debug.Log("[Clone Sequence Holders] Found existing Clone object under Source");
            }
            else
            {
                cloneObject = new GameObject("Clone");
                cloneObject.transform.SetParent(sourceObject.transform);
                cloneObject.transform.localPosition = Vector3.zero;
                cloneObject.transform.localRotation = Quaternion.identity;
                cloneObject.transform.localScale = Vector3.one;
                Undo.RegisterCreatedObjectUndo(cloneObject, "Create Clone GameObject");
                Debug.Log("[Clone Sequence Holders] Created 'Clone' GameObject under Source");
            }
            
            Debug.Log($"[Clone Sequence Holders] Processing {sequences.Count} sequence holders under '{cloneObject.name}'");
            
            // Build a dictionary to track which sequences need to hide which other sequences
            // Key: Sequence ID that should be added to hideSequenceID list
            // Value: List of sequence IDs whose hideSequenceID list should contain the key
            Dictionary<int, List<int>> hideRelationships = new Dictionary<int, List<int>>();
            
            foreach (var sequence in sequences)
            {
                // If this sequence has hide IDs in column H (e.g., 51 has "50,3")
                // Then 51 should be added to the hideSequenceID lists of 50 and 3
                if (sequence.HideSequenceIDs != null && sequence.HideSequenceIDs.Count > 0)
                {
                    foreach (int targetSequenceID in sequence.HideSequenceIDs)
                    {
                        if (!hideRelationships.ContainsKey(targetSequenceID))
                        {
                            hideRelationships[targetSequenceID] = new List<int>();
                        }
                        
                        if (!hideRelationships[targetSequenceID].Contains(sequence.SequenceID))
                        {
                            hideRelationships[targetSequenceID].Add(sequence.SequenceID);
                        }
                        
                        Debug.Log($"[Clone Sequence Holders] Relationship: Seq {targetSequenceID} should hide Seq {sequence.SequenceID}");
                    }
                }
            }

            // Merge option-based hide relationships (bidirectional)
            if (optionHideRelationships.Count > 0)
            {
                foreach (var kvp in optionHideRelationships)
                {
                    if (!hideRelationships.TryGetValue(kvp.Key, out List<int> relatedList))
                    {
                        relatedList = new List<int>();
                        hideRelationships[kvp.Key] = relatedList;
                    }

                    foreach (int targetId in kvp.Value)
                    {
                        if (!relatedList.Contains(targetId))
                        {
                            relatedList.Add(targetId);
                            Debug.Log($"[Clone Sequence Holders] Option relationship: Seq {kvp.Key} should hide Seq {targetId}");
                        }
                    }
                }
            }
            
            int createdCount = 0;
            int updatedCount = 0;
            int skippedCount = 0;
            
            // Create or update sequence holder GameObjects under Clone
            foreach (var sequence in sequences)
            {
                // Skip creating GameObject if marked with purple cell
                if (sequence.SkipCreation)
                {
                    Debug.Log($"[Clone Sequence Holders] SKIPPED creating GameObject for '{sequence.SequenceName}' (ID: {sequence.SequenceID}) - Purple cell marked");
                    skippedCount++;
                    continue;
                }
                
                // Create unique GameObject name using sequence name and ID
                string gameObjectName = $"{sequence.SequenceName}_{sequence.SequenceID}";
                
                // Check if GameObject already exists
                Transform existingTransform = cloneObject.transform.Find(gameObjectName);
                GameObject sequenceHolder = null;
                CloneHideHolderHandler handler = null;
                bool isNewObject = false;
                
                if (existingTransform != null)
                {
                    // GameObject already exists, update it
                    sequenceHolder = existingTransform.gameObject;
                    handler = sequenceHolder.GetComponent<CloneHideHolderHandler>();
                    
                    if (handler == null)
                    {
                        // Add component if it doesn't exist
                        handler = sequenceHolder.AddComponent<CloneHideHolderHandler>();
                        Undo.AddComponent<CloneHideHolderHandler>(sequenceHolder);
                    }
                    else
                    {
                        // Record object for undo when updating
                        Undo.RecordObject(handler, "Update Clone Sequence Holder");
                    }
                    
                    Debug.Log($"[Clone Sequence Holders] Updating existing '{sequence.SequenceName}'");
                    updatedCount++;
                }
                else
                {
                    // Create a new GameObject with the unique name
                    sequenceHolder = new GameObject(gameObjectName);
                    
                    // Set it as a child of Clone
                    sequenceHolder.transform.SetParent(cloneObject.transform);
                    sequenceHolder.transform.localPosition = Vector3.zero;
                    sequenceHolder.transform.localRotation = Quaternion.identity;
                    sequenceHolder.transform.localScale = Vector3.one;
                    
                    // Add the CloneHideHolderHandler component
                    handler = sequenceHolder.AddComponent<CloneHideHolderHandler>();
                    
                    // Register undo
                    Undo.RegisterCreatedObjectUndo(sequenceHolder, "Create Clone Sequence Holder");
                    
                    Debug.Log($"[Clone Sequence Holders] Created new '{gameObjectName}'");
                    isNewObject = true;
                    createdCount++;
                }
                
                // Set the sequence ID
                handler.sequenceID = sequence.SequenceID;
                
                // Set the hide sequence IDs based on the reversed relationships
                // Check if any other sequences reference this sequence in their column H
                if (hideRelationships.ContainsKey(sequence.SequenceID))
                {
                    handler.hideSequenceID = new List<int>(hideRelationships[sequence.SequenceID]);
                    string hideIDsStr = string.Join(", ", hideRelationships[sequence.SequenceID]);
                    Debug.Log($"[Clone Sequence Holders]   → Set Hide Sequence IDs: [{hideIDsStr}]");
                }
                else
                {
                    handler.hideSequenceID = new List<int>();
                    Debug.Log($"[Clone Sequence Holders]   → Cleared Hide Sequence IDs (no references from other sequences)");
                }
                
                // Mark handler as dirty to ensure changes are saved
                if (!isNewObject)
                {
                    EditorUtility.SetDirty(handler);
                }
            }
            
            Debug.Log($"[Clone Sequence Holders] ✅ Complete! Created: {createdCount}, Updated: {updatedCount}, Skipped: {skippedCount}, Total: {sequences.Count}");
            
            // Mark the scene as dirty to save changes
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
                UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene()
            );
        }
        
        private static string GetCellValueAsString(ICell cell)
        {
            if (cell == null) return string.Empty;
            
            switch (cell.CellType)
            {
                case CellType.String:
                    return cell.StringCellValue.Trim();
                    
                case CellType.Numeric:
                    if (DateUtil.IsCellDateFormatted(cell))
                    {
                        return cell.DateCellValue.ToString();
                    }
                    return cell.NumericCellValue.ToString();
                    
                case CellType.Boolean:
                    return cell.BooleanCellValue.ToString();
                    
                case CellType.Formula:
                    try
                    {
                        return cell.StringCellValue.Trim();
                    }
                    catch
                    {
                        try
                        {
                            return cell.NumericCellValue.ToString();
                        }
                        catch
                        {
                            return string.Empty;
                        }
                    }
                    
                default:
                    return string.Empty;
            }
        }
    }

    // Data class for storing sequence information
    [System.Serializable]
    public class SequenceInfo
    {
        public string SequenceName;
        public int SequenceID;
        public List<int> HideSequenceIDs;
        public bool SkipCreation;  // If true, don't create GameObject but still process hide relationships
    }
}
