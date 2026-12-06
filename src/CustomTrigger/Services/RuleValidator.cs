using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Data;
using CustomTrigger.Editing;
using CustomTrigger.Models;

namespace CustomTrigger.Services;

public static class RuleValidator
{
    private static readonly string[] SupportedOperators =
    [
        "equals", "notEquals", "greaterThan", "lessThan", "greaterOrEqual", "lessOrEqual",
        "contains", "startsWith", "endsWith", "regex", "isEmpty"
    ];

    public static ValidationResult Validate(Rule rule, Func<string, bool>? hotkeyAvailability = null,
        bool checkFileSystem = false, IReadOnlyList<Rule>? siblingRules = null,
        bool allowScripts = false)
    {
        ValidationResult result = new();
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            result.AddError("請輸入捷徑名稱。");
        }
        ValidationResult triggerValidation = ValidateTriggerOnly(rule.Trigger, hotkeyAvailability,
            siblingRules, rule);
        result.Issues.AddRange(triggerValidation.Issues);
        foreach (string reference in ValueExpression.FindTriggerReferences(rule.Trigger.Params,
                     "trigger"))
        {
            result.AddError($"觸發器自己的參數不能引用觸發器輸出（{reference}）。", null, "trigger");
        }
        if (rule.Blocks.Count is < 1)
        {
            result.AddError("每條捷徑至少要有一個積木。", null, "blocks");
        }
        if (rule.Blocks.Count > BlockEditorModel.MaximumBlocks)
        {
            result.AddError($"積木總數最多 {BlockEditorModel.MaximumBlocks} 塊。", null, "blocks");
        }

        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        ValidateSequence(rule.Blocks, result, ids, path: "blocks", depth: 0, loopDepth: 0,
            atRoot: true, checkFileSystem, rule.Trigger.Type);
        ValidateTerminalActions(rule, result);
        ValidateVariables(rule, result);
        ValidateScripts(rule, allowScripts, result);
        if (rule.Trigger.Type == RuleTypes.Hotkey && rule.Blocks.Count > 1)
        {
            result.AddWarning("快捷鍵捷徑可包含多塊；請確認每塊都可安全且可預期地執行。");
        }
        return result;
    }

    public static ValidationResult ValidateTriggerOnly(TriggerDefinition trigger,
        Func<string, bool>? hotkeyAvailability = null, IReadOnlyList<Rule>? siblingRules = null,
        Rule? currentRule = null)
    {
        ValidationResult result = new();
        if (!RuleTypes.TriggerTypes.Contains(trigger.Type))
        {
            result.AddError(trigger.Type.Length == 0
                ? "請選擇有效的觸發器。"
                : "含新版觸發器。此捷徑拒絕執行，檔案不會被覆寫。");
            return result;
        }
        ValidateTrigger(trigger, result, hotkeyAvailability);
        if (trigger.Type == RuleTypes.FolderChange && siblingRules is not null)
        {
            int activeFolderRules = siblingRules.Count(other =>
                !ReferenceEquals(other, currentRule) &&
                !other.Id.Equals(currentRule?.Id ?? "", StringComparison.OrdinalIgnoreCase) &&
                other.Enabled && other.Trigger.Type == RuleTypes.FolderChange);
            if (activeFolderRules >= 3)
            {
                result.AddError("全機最多只能啟用 3 條資料夾變動規則。");
            }
        }
        return result;
    }

    public static bool MoveTerminalStepsLast(Rule rule)
    {
        List<StepDefinition> terminalSteps = rule.Blocks
            .Where(block => RuleTypes.TerminalActionTypes.Contains(block.Type))
            .ToList();
        if (terminalSteps.Count == 0)
        {
            return false;
        }
        int firstExpected = rule.Blocks.Count - terminalSteps.Count;
        if (terminalSteps.Select(block => rule.Blocks.IndexOf(block))
            .SequenceEqual(Enumerable.Range(firstExpected, terminalSteps.Count)))
        {
            return false;
        }
        rule.Blocks.RemoveAll(block => terminalSteps.Contains(block));
        rule.Blocks.AddRange(terminalSteps);
        return true;
    }

    public static bool MoveLockStepLast(Rule rule) => MoveTerminalStepsLast(rule);

    public static void Normalize(Rule rule)
    {
        rule.Trigger.Params ??= new JsonObject();
        if (rule.Trigger.Type is RuleTypes.ProcessStart or RuleTypes.ProcessStop)
        {
            string processName = GetString(rule.Trigger.Params, "processName").Trim();
            processName = Path.GetFileName(processName);
            if (processName.Length > 0 && Path.GetExtension(processName).Length == 0)
            {
                processName += ".exe";
            }
            rule.Trigger.Params["processName"] = processName;
        }
        else if (rule.Trigger.Type == RuleTypes.Time)
        {
            string mode = GetString(rule.Trigger.Params, "mode");
            rule.Trigger.Params["mode"] = mode is "weekly" or "once" ? mode : "daily";
            if (rule.Trigger.Params["weekdays"] is not JsonArray)
            {
                rule.Trigger.Params["weekdays"] = new JsonArray(
                    Enumerable.Range(0, 7).Select(day => (JsonNode?)JsonValue.Create(day)).ToArray());
            }
        }
        foreach (StepDefinition block in BlockEditorModel.Flatten(rule.Blocks))
        {
            if (string.IsNullOrWhiteSpace(block.Id))
            {
                block.Id = $"b_{Guid.NewGuid():N}"[..10];
            }
            block.OnError = block.OnError == OnErrorPolicies.Continue
                ? OnErrorPolicies.Continue
                : OnErrorPolicies.Stop;
            block.Params ??= new JsonObject();
            block.Body ??= [];
            block.Then ??= [];
            block.ElseIf ??= [];
            block.Else ??= [];
            block.Branches ??= [];
        }
    }

    private static void ValidateSequence(IReadOnlyList<StepDefinition> blocks, ValidationResult result,
        HashSet<string> ids, string path, int depth, int loopDepth, bool atRoot, bool checkFileSystem,
        string triggerType)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            StepDefinition block = blocks[index];
            string blockPath = $"{path}[{index}]";
            string printableId = string.IsNullOrWhiteSpace(block.Id) ? blockPath : block.Id;
            if (string.IsNullOrWhiteSpace(block.Id))
            {
                result.AddError("積木缺少識別碼。", block.Id, blockPath);
            }
            else if (!ids.Add(block.Id))
            {
                result.AddError("積木識別碼重複，請重新儲存。", block.Id, blockPath);
            }

            if (!RuleTypes.StepTypes.Contains(block.Type))
            {
                result.AddError($"含新版或不支援的積木：{block.Type}。此捷徑拒絕執行，檔案不會被覆寫。",
                    printableId, blockPath);
                continue;
            }
            if (block.OnError is not (OnErrorPolicies.Stop or OnErrorPolicies.Continue))
            {
                result.AddError("積木失敗策略只能是 stop 或 continue。", printableId, blockPath);
            }
            if (depth > BlockEditorModel.MaximumNestedDepth)
            {
                result.AddError($"最多 {BlockEditorModel.MaximumNestedDepth} 層。", printableId, blockPath);
            }

            ValidateBlock(block, result, printableId, blockPath, loopDepth, atRoot, checkFileSystem,
                triggerType);
            ValidateNestedSequences(block, result, ids, blockPath, depth, loopDepth, checkFileSystem,
                triggerType);
        }
    }

    private static void ValidateNestedSequences(StepDefinition block, ValidationResult result,
        HashSet<string> ids, string blockPath, int depth, int loopDepth, bool checkFileSystem,
        string triggerType)
    {
        string id = string.IsNullOrWhiteSpace(block.Id) ? blockPath : block.Id;
        switch (block.Type)
        {
            case RuleTypes.Repeat:
            {
                int count = GetInt(block.Params, "count", 0);
                if (count is < 1 or > 100)
                {
                    result.AddError("重複次數必須是 1–100。", id, blockPath);
                }
                ValidateSequence(block.Body, result, ids, blockPath + ".body", depth + 1,
                    loopDepth + 1, atRoot: false, checkFileSystem, triggerType);
                break;
            }
            case RuleTypes.ForEach:
                if (!ValueExpression.IsExpression(block.Params["items"]))
                {
                    if (!TryReadItems(block.Params, out IReadOnlyList<JsonNode?> items,
                            out string itemError))
                    {
                        result.AddError(itemError, id, blockPath);
                    }
                    else if (items.Count > 1000)
                    {
                        result.AddError("對每個最多 1000 項；請先篩選清單。", id, blockPath);
                    }
                }
                ValidateSequence(block.Body, result, ids, blockPath + ".body", depth + 1,
                    loopDepth + 1, atRoot: false, checkFileSystem, triggerType);
                break;
            case RuleTypes.If:
                ValidateConditionGroup(block.Params, result, id, blockPath, triggerType);
                if (block.ElseIf.Count > 5)
                {
                    result.AddError("否則如果最多 5 段。", id, blockPath);
                }
                ValidateSequence(block.Then, result, ids, blockPath + ".then", depth + 1,
                    loopDepth, atRoot: false, checkFileSystem, triggerType);
                for (int branchIndex = 0; branchIndex < block.ElseIf.Count; branchIndex++)
                {
                    ElseIfBranch branch = block.ElseIf[branchIndex];
                    ValidateConditionGroup(branch.Params, result, id,
                        $"{blockPath}.elseIf[{branchIndex}]", triggerType);
                    ValidateSequence(branch.Body, result, ids, $"{blockPath}.elseIf[{branchIndex}].body",
                        depth + 1, loopDepth, atRoot: false, checkFileSystem, triggerType);
                }
                ValidateSequence(block.Else, result, ids, blockPath + ".else", depth + 1,
                    loopDepth, atRoot: false, checkFileSystem, triggerType);
                break;
            case RuleTypes.Menu:
            {
                string[] options = GetStringArray(block.Params["options"]);
                if (block.Params["options"] is not JsonArray || options.Length is < 2 or > 10)
                {
                    result.AddError("選單必須有 2–10 個選項。", id, blockPath);
                }
                if (block.Branches.Count != options.Length)
                {
                    result.AddError("每個選單選項都必須有且只能有一個子序列。", id, blockPath);
                }
                for (int branchIndex = 0; branchIndex < block.Branches.Count; branchIndex++)
                {
                    ValidateSequence(block.Branches[branchIndex].Body, result, ids,
                        $"{blockPath}.branches[{branchIndex}].body", depth + 1, loopDepth,
                        atRoot: false, checkFileSystem, triggerType);
                }
                break;
            }
            case RuleTypes.Skip:
                if (loopDepth == 0)
                {
                    result.AddError("「跳過本輪」只能放在重複或對每個裡面。", id, blockPath);
                }
                break;
        }
    }

    private static void ValidateBlock(StepDefinition block, ValidationResult result, string id,
        string path, int loopDepth, bool atRoot, bool checkFileSystem, string triggerType)
    {
        JsonObject parameters = block.Params;
        foreach (string expressionError in ValueExpression.ValidateTree(parameters, "params",
                     triggerType))
        {
            result.AddError(expressionError, id, path);
        }
        switch (block.Type)
        {
            case RuleTypes.OpenFolder:
            {
                string folderPath = GetString(parameters, "path");
                if (string.IsNullOrWhiteSpace(folderPath))
                {
                    result.AddError("打開資料夾必須填入路徑。", id, path);
                }
                else if (checkFileSystem && !IsDynamic(parameters, "path") &&
                         !Directory.Exists(folderPath))
                {
                    result.AddError("資料夾不存在或目前無法連線。", id, path);
                }
                break;
            }
            case RuleTypes.OpenFile:
            {
                string filePath = GetString(parameters, "path");
                string extension = Path.GetExtension(filePath);
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    result.AddError("打開檔案必須填入路徑。", id, path);
                }
                else if (new[] { ".exe", ".bat", ".cmd", ".ps1" }
                             .Contains(extension, StringComparer.OrdinalIgnoreCase))
                {
                    result.AddError("打開檔案拒絕 .exe/.bat/.cmd/.ps1；請改用「執行程式」。",
                        id, path);
                }
                else if (checkFileSystem && !IsDynamic(parameters, "path") &&
                         !File.Exists(filePath))
                {
                    result.AddError("檔案不存在或目前無法存取。", id, path);
                }
                break;
            }
            case RuleTypes.RunProgram:
            {
                string executablePath = GetString(parameters, "path");
                string fileName = Path.GetFileName(executablePath);
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    result.AddError("執行程式必須填入完整路徑。", id, path);
                }
                else if (!Path.IsPathFullyQualified(executablePath))
                {
                    result.AddError("執行程式必須使用完整程式路徑。", id, path);
                }
                else if (fileName.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase) ||
                         fileName.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
                         fileName.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
                {
                    result.AddError("禁止透過 cmd 或 PowerShell 執行；請直接指定程式路徑。",
                        id, path);
                }
                else if (new[] { ".bat", ".cmd", ".ps1" }
                             .Contains(Path.GetExtension(executablePath), StringComparer.OrdinalIgnoreCase))
                {
                    result.AddError("不支援 .bat、.cmd 或 .ps1；請指定可執行檔。", id, path);
                }
                else if (checkFileSystem && !IsDynamic(parameters, "path") &&
                         !File.Exists(executablePath))
                {
                    result.AddError("程式不存在或目前無法存取。", id, path);
                }
                string workingDirectory = GetString(parameters, "workingDir");
                if (!string.IsNullOrWhiteSpace(workingDirectory) &&
                    !Path.IsPathFullyQualified(workingDirectory))
                {
                    result.AddError("工作目錄必須是完整路徑。", id, path);
                }
                else if (checkFileSystem && !IsDynamic(parameters, "workingDir") &&
                         !string.IsNullOrWhiteSpace(workingDirectory) &&
                         !Directory.Exists(workingDirectory))
                {
                    result.AddError("工作目錄不存在。", id, path);
                }
                break;
            }
            case RuleTypes.Notify:
                if (string.IsNullOrWhiteSpace(GetString(parameters, "title")))
                {
                    result.AddError("通知必須填入標題。", id, path);
                }
                break;
            case RuleTypes.LockScreen:
            case RuleTypes.Power:
                if (!atRoot)
                {
                    result.AddError("鎖屏／電源不能放在容器內。", id, path);
                }
                if (block.Type == RuleTypes.Power)
                {
                    string mode = GetString(parameters, "mode");
                    int delay = GetInt(parameters, "delaySeconds", 30);
                    if (mode is not ("shutdown" or "restart" or "logoff"))
                    {
                        result.AddError("電源模式必須是 shutdown、restart 或 logoff。", id, path);
                    }
                    if (delay is < 0 or > 300)
                    {
                        result.AddError("電源延遲必須是 0–300 秒。", id, path);
                    }
                    if (block.Confirm == false)
                    {
                        result.AddError("電源動作不能關閉強制確認。", id, path);
                    }
                }
                break;
            case RuleTypes.Mute:
            {
                string mode = GetString(parameters, "mode");
                if (mode is not ("muteFor" or "untilManual" or "unmute"))
                {
                    result.AddError("靜音模式必須是 muteFor、untilManual 或 unmute。", id, path);
                }
                else if (mode == "muteFor" && GetInt(parameters, "muteFor", 0) <= 0)
                {
                    result.AddError("定時靜音的分鐘數必須大於 0。", id, path);
                }
                break;
            }
            case RuleTypes.FileOp:
            {
                string source = GetString(parameters, "source");
                string destination = GetString(parameters, "destination");
                string mode = GetString(parameters, "mode");
                string conflict = GetString(parameters, "conflict");
                if (string.IsNullOrWhiteSpace(source))
                {
                    result.AddError("複製／移動必須填來源路徑。", id, path);
                }
                else if (checkFileSystem && !IsDynamic(parameters, "source") &&
                         !File.Exists(source) && !Directory.Exists(source))
                {
                    result.AddError("來源檔案或資料夾不存在。", id, path);
                }
                if (string.IsNullOrWhiteSpace(destination))
                {
                    result.AddError("複製／移動必須填目的路徑。", id, path);
                }
                if (mode is not ("copy" or "move"))
                {
                    result.AddError("檔案操作模式必須是 copy 或 move。", id, path);
                }
                if (conflict is not ("skip" or "overwrite" or "rename"))
                {
                    result.AddError("同名處理必須是 skip、overwrite 或 rename。", id, path);
                }
                break;
            }
            case RuleTypes.WriteFile:
            {
                string filePath = GetString(parameters, "path");
                string mode = GetString(parameters, "mode");
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    result.AddError("寫入文字檔必須填路徑。", id, path);
                }
                if (mode is not ("append" or "overwrite"))
                {
                    result.AddError("寫入模式必須是 append 或 overwrite。", id, path);
                }
                break;
            }
            case RuleTypes.Clipboard:
            {
                string mode = GetString(parameters, "mode");
                if (mode is not ("read" or "write"))
                {
                    result.AddError("剪貼板模式必須是 read 或 write。", id, path);
                }
                break;
            }
            case RuleTypes.PlaySound:
            {
                string sound = GetString(parameters, "sound");
                string soundPath = GetString(parameters, "path");
                if (sound is not ("default" or "information" or "warning" or "error" or "file"))
                {
                    result.AddError("音效必須是系統提示音、警告、錯誤、預設或 WAV 檔案。", id, path);
                }
                if (sound == "file" && !soundPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                {
                    result.AddError("自訂音效必須是 .wav 路徑。", id, path);
                }
                break;
            }
            case RuleTypes.Dialog:
                if (GetString(parameters, "buttons") is not ("ok" or "okCancel"))
                {
                    result.AddError("對話框按鈕必須是 ok 或 okCancel。", id, path);
                }
                if (GetInt(parameters, "timeoutMinutes", 10) <= 0)
                {
                    result.AddError("對話框逾時分鐘數必須大於 0。", id, path);
                }
                break;
            case RuleTypes.Wait:
                if (GetInt(parameters, "seconds", 0) is < 1 or > 43200)
                {
                    result.AddError("等待秒數必須是 1–43200。", id, path);
                }
                break;
            case RuleTypes.SetVar:
            {
                if (parameters["name"] is null)
                {
                    result.AddError("設定變數必須填變數名稱。", id, path);
                }
                else if (!ValueExpression.IsExpression(parameters["name"]))
                {
                    string name = GetString(parameters, "name");
                    if (!VariableStore.IsValidName(name))
                    {
                        result.AddError(
                            $"變數名稱「{name}」無效：只能用中英數字與底線，1–{VariableStore.MaximumNameLength} 字元。",
                            id, path);
                    }
                }
                if (parameters["value"] is null)
                {
                    result.AddError("設定變數必須有值。", id, path);
                }
                break;
            }
            case RuleTypes.Text:
                if (parameters["parts"] is not JsonArray parts || parts.Count == 0)
                {
                    if (parameters["text"] is null)
                    {
                        result.AddError("文字積木必須有內容。", id, path);
                    }
                }
                break;
            case RuleTypes.Number:
                if (parameters["value"] is null)
                {
                    result.AddError("數字積木必須有值。", id, path);
                }
                else if (!ValueExpression.IsExpression(parameters["value"]) &&
                         parameters["value"] is JsonValue numberValue &&
                         !numberValue.TryGetValue(out double _) &&
                         !double.TryParse(GetString(parameters, "value"),
                             System.Globalization.NumberStyles.Float,
                             System.Globalization.CultureInfo.InvariantCulture, out _))
                {
                    result.AddWarning(
                        "數字積木的值不是數字；執行時這一塊會失敗並記 type_error。");
                }
                break;
            case RuleTypes.List:
                if (parameters["items"] is null)
                {
                    result.AddError("清單積木必須有內容（每行一項或 JSON 陣列）。", id, path);
                }
                else if (!ValueExpression.IsExpression(parameters["items"]) &&
                         parameters["items"] is JsonValue)
                {
                    string listText = GetString(parameters, "items").Trim();
                    if (listText.StartsWith('['))
                    {
                        try
                        {
                            JsonNode.Parse(listText);
                        }
                        catch (JsonException)
                        {
                            result.AddError("清單的 JSON 陣列格式錯誤。", id, path);
                        }
                    }
                }
                break;
            case RuleTypes.Dictionary:
                if (parameters["json"] is null)
                {
                    result.AddError("字典積木必須有 JSON 物件。", id, path);
                }
                else if (!ValueExpression.IsExpression(parameters["json"]) &&
                         parameters["json"] is JsonValue)
                {
                    string dictionaryText = GetString(parameters, "json").Trim();
                    if (!dictionaryText.StartsWith('{'))
                    {
                        result.AddError("字典內容必須是 JSON 物件，例如 { \"key\": \"value\" }。",
                            id, path);
                    }
                    else
                    {
                        try
                        {
                            if (JsonNode.Parse(dictionaryText) is not JsonObject)
                            {
                                result.AddError("字典內容必須是 JSON 物件。", id, path);
                            }
                        }
                        catch (JsonException)
                        {
                            result.AddError("字典的 JSON 物件格式錯誤。", id, path);
                        }
                    }
                }
                break;
            case RuleTypes.GetItem:
                if (parameters["list"] is null)
                {
                    result.AddError("取得清單項目需要清單。", id, path);
                }
                if (parameters["index"] is null)
                {
                    result.AddError("取得清單項目需要索引。", id, path);
                }
                else if (!ValueExpression.IsExpression(parameters["index"]) &&
                         GetInt(parameters, "index", 0) == 0)
                {
                    result.AddError("清單索引從 1 起算，不能是 0。", id, path);
                }
                break;
            case RuleTypes.Count:
                if (parameters["list"] is null)
                {
                    result.AddError("清單項目數需要清單。", id, path);
                }
                break;
            case RuleTypes.GetKey:
                if (parameters["dictionary"] is null)
                {
                    result.AddError("取得字典值需要字典。", id, path);
                }
                if (parameters["key"] is null)
                {
                    result.AddError("取得字典值需要鍵。", id, path);
                }
                break;
            case RuleTypes.ParseJson:
                if (parameters["text"] is null)
                {
                    result.AddError("JSON 解析需要文字。", id, path);
                }
                break;
            case RuleTypes.RegexBlock:
            {
                if (parameters["text"] is null)
                {
                    result.AddError("正規表達式需要文字。", id, path);
                }
                if (parameters["pattern"] is null)
                {
                    result.AddError("正規表達式需要樣式。", id, path);
                }
                string regexMode = GetString(parameters, "mode");
                if (regexMode.Length > 0 && regexMode is not ("first" or "all" or "replace"))
                {
                    result.AddError("正規表達式模式必須是 first、all 或 replace。", id, path);
                }
                if (regexMode == "replace" && parameters["replacement"] is null)
                {
                    result.AddError("取代模式需要取代文字。", id, path);
                }
                if (!ValueExpression.IsExpression(parameters["pattern"]))
                {
                    string pattern = GetString(parameters, "pattern");
                    if (pattern.Length > 0)
                    {
                        try
                        {
                            _ = new System.Text.RegularExpressions.Regex(pattern,
                                System.Text.RegularExpressions.RegexOptions.None,
                                TimeSpan.FromSeconds(1));
                        }
                        catch (ArgumentException)
                        {
                            result.AddError($"正規表達式無效：「{pattern}」。", id, path);
                        }
                    }
                }
                break;
            }
            case RuleTypes.StringOp:
            {
                string stringMode = GetString(parameters, "mode");
                switch (stringMode)
                {
                    case "join":
                        if (parameters["list"] is null)
                        {
                            result.AddError("合併需要清單。", id, path);
                        }
                        break;
                    case "split":
                        if (parameters["text"] is null)
                        {
                            result.AddError("分割需要文字。", id, path);
                        }
                        if (!ValueExpression.IsExpression(parameters["separator"]) &&
                            GetString(parameters, "separator").Length == 0)
                        {
                            result.AddError("分割的分隔字串不能是空的。", id, path);
                        }
                        break;
                    case "replace":
                        if (parameters["text"] is null || parameters["find"] is null)
                        {
                            result.AddError("取代需要文字與尋找字串。", id, path);
                        }
                        break;
                    case "trim":
                    case "length":
                        if (parameters["text"] is null)
                        {
                            result.AddError("這個字串操作需要文字。", id, path);
                        }
                        break;
                    case "case":
                        if (GetString(parameters, "casing") is not ("upper" or "lower"))
                        {
                            result.AddError("大小寫模式必須是 upper 或 lower。", id, path);
                        }
                        break;
                    case "substring":
                        if (parameters["text"] is null || parameters["start"] is null)
                        {
                            result.AddError("子字串需要文字與起點。", id, path);
                        }
                        break;
                    default:
                        result.AddError(
                            "字串操作模式必須是 join、split、replace、trim、case、length 或 substring。",
                            id, path);
                        break;
                }
                break;
            }
            case RuleTypes.Script:
            {
                string language = GetString(parameters, "language");
                if (language is not ("powershell" or "cmd"))
                {
                    result.AddError("腳本類型必須是 powershell 或 cmd。", id, path);
                }
                if (string.IsNullOrWhiteSpace(GetString(parameters, "script")))
                {
                    result.AddError("腳本內容不能是空的。", id, path);
                }
                int timeoutSeconds = GetInt(parameters, "timeoutSeconds", 60);
                if (timeoutSeconds is < 15 or > 600)
                {
                    result.AddError("腳本逾時必須是 15–600 秒。", id, path);
                }
                break;
            }
            case RuleTypes.Stop:
                break;
        }

        if (loopDepth < 0)
        {
            result.AddError("迴圈深度無效。", id, path);
        }
    }

    private static void ValidateConditionGroup(JsonObject parameters, ValidationResult result,
        string blockId, string path, string triggerType)
    {
        if (GetString(parameters, "match") is not ("all" or "any"))
        {
            result.AddError("條件群組必須選擇全部成立或任一成立。", blockId, path);
        }
        if (parameters["conditions"] is not JsonArray conditions || conditions.Count is < 1 or > 5)
        {
            result.AddError("條件群組必須有 1–5 條條件。", blockId, path);
            return;
        }
        foreach (JsonObject condition in conditions.OfType<JsonObject>())
        {
            string kind = GetString(condition, "kind");
            if (kind == "env")
            {
                if (GetString(condition, "env") is not ("folderExists" or "fileExists" or
                    "programRunning" or "wifiConnected" or "ssidConnected"))
                {
                    result.AddError("環境條件類型無效。", blockId, path);
                }
                continue;
            }
            string operation = GetString(condition, "operator");
            if (!SupportedOperators.Contains(operation))
            {
                result.AddError($"不支援的條件運算子：{operation}。", blockId, path);
            }
            foreach (string valueError in ValueExpression.ValidateTree(condition["left"], "left",
                         triggerType)
                         .Concat(ValueExpression.ValidateTree(condition["right"], "right",
                             triggerType)))
            {
                result.AddError(valueError, blockId, path);
            }
        }
    }

    private static void ValidateTerminalActions(Rule rule, ValidationResult result)
    {
        for (int index = 0; index < rule.Blocks.Count; index++)
        {
            StepDefinition block = rule.Blocks[index];
            if (RuleTypes.TerminalActionTypes.Contains(block.Type) && index != rule.Blocks.Count - 1)
            {
                result.AddError("鎖屏／電源只能在外層最後；請按「移到最後」。",
                    block.Id, $"blocks[{index}]");
            }
        }
    }

    private static void ValidateTrigger(TriggerDefinition trigger, ValidationResult result,
        Func<string, bool>? hotkeyAvailability)
    {
        JsonObject parameters = trigger.Params;
        switch (trigger.Type)
        {
            case RuleTypes.Wifi:
            {
                string ssidText = GetString(parameters, "ssids");
                string[] ssids = ssidText.Split(['\r', '\n', ','],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (ssids.Length == 0)
                {
                    result.AddError("Wi-Fi 觸發器必須填入至少一個 SSID。");
                }
                break;
            }
            case RuleTypes.Time:
                if (!TimeOnly.TryParseExact(GetString(parameters, "time"), "HH:mm", out _))
                {
                    result.AddError("時間必須使用 24 小時格式 HH:MM。");
                }
                string mode = GetString(parameters, "mode");
                mode = mode.Length == 0 ? "daily" : mode;
                int[] weekdays = parameters["weekdays"] is JsonArray days
                    ? days.Select(node => ReadDay(node)).Where(day => day is >= 0 and <= 6).ToArray()
                    : [];
                if (mode == "daily" && parameters["weekdays"] is JsonArray && weekdays.Length == 0)
                {
                    result.AddError("指定時間至少要勾選一個星期。");
                }
                if (mode == "weekly" && weekdays.Length != 1)
                {
                    result.AddError("每週時間觸發器必須恰好選一天。");
                }
                if (mode is not ("daily" or "weekly" or "once"))
                {
                    result.AddError("時間模式必須是每天、每週或一次。");
                }
                if (mode == "once")
                {
                    string dateText = GetString(parameters, "date");
                    if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", out DateOnly date))
                    {
                        result.AddError("一次性時間觸發器必須使用 YYYY-MM-DD 日期。");
                    }
                    else if (date < DateOnly.FromDateTime(DateTime.Now))
                    {
                        result.AddError("一次性時間觸發器日期不得早於今天。");
                    }
                }
                break;
            case RuleTypes.App:
                if (string.IsNullOrWhiteSpace(GetString(parameters, "exeName")))
                {
                    result.AddError("請輸入要觀察的程式名稱，例如 notepad.exe。");
                }
                break;
            case RuleTypes.Hotkey:
            {
                string hotkey = GetString(parameters, "combination");
                if (!HotkeyGesture.TryParse(hotkey, out _, out string error))
                {
                    result.AddError(error);
                }
                else if (hotkeyAvailability is not null && !hotkeyAvailability(hotkey))
                {
                    result.AddError($"快捷鍵 {hotkey} 已被其他程式或 Windows 佔用，請換一組。");
                }
                break;
            }
            case RuleTypes.ProcessStart:
            case RuleTypes.ProcessStop:
            {
                string processName = GetString(parameters, "processName").Trim();
                if (processName.Length == 0)
                {
                    result.AddError("請輸入程式名稱，例如 notepad.exe。");
                }
                else if (processName.Length > 260)
                {
                    result.AddError("程式名稱不可超過 260 字元。");
                }
                else if (processName.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0)
                {
                    result.AddError("程式名稱只能填檔名，不可含路徑或保留符號。");
                }
                break;
            }
            case RuleTypes.Boot:
                if (GetInt(parameters, "delaySeconds", 30) is < 0 or > 600)
                {
                    result.AddError("開機延遲必須是 0–600 秒。");
                }
                break;
            case RuleTypes.Idle:
                if (GetString(parameters, "mode") is not ("start" or "end"))
                {
                    result.AddError("閒置模式必須是開始或結束。");
                }
                if (GetInt(parameters, "thresholdMinutes", 10) is < 1 or > 120)
                {
                    result.AddError("閒置門檻必須是 1–120 分鐘。");
                }
                break;
            case RuleTypes.SessionLock:
                if (GetString(parameters, "mode") is not ("lock" or "unlock"))
                {
                    result.AddError("鎖屏模式必須是鎖定或解鎖。");
                }
                break;
            case RuleTypes.AudioDevice:
                if (GetString(parameters, "mode") is not ("connect" or "disconnect"))
                {
                    result.AddError("音訊裝置模式必須是連接或移除。");
                }
                break;
            case RuleTypes.PowerSource:
                if (GetString(parameters, "mode") is not ("ac" or "battery"))
                {
                    result.AddError("電源模式必須是接上 AC 或改用電池。");
                }
                break;
            case RuleTypes.FolderChange:
            {
                string folderPath = GetString(parameters, "path").Trim();
                if (folderPath.Length == 0)
                {
                    result.AddError("資料夾變動觸發器必須選擇資料夾。");
                }
                else if (folderPath.Length > 240)
                {
                    result.AddError("資料夾路徑不可超過 240 字元。");
                }
                else if (!Path.IsPathFullyQualified(folderPath))
                {
                    result.AddError("資料夾必須使用完整路徑。");
                }
                else if (!Directory.Exists(folderPath))
                {
                    result.AddError("資料夾不存在或目前無法連線。");
                }
                string filter = GetString(parameters, "filter");
                if (filter.IndexOfAny(['\\', '/']) >= 0)
                {
                    result.AddError("篩選條件不可含路徑分隔符。");
                }
                if (parameters["events"] is not JsonArray events || events.Count == 0)
                {
                    result.AddError("資料夾變動至少要選一種事件。");
                }
                break;
            }
        }
    }

    private static int ReadDay(JsonNode? node)
    {
        try
        {
            return node?.GetValue<int>() ?? -1;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return int.TryParse(node?.ToString(), out int parsed) ? parsed : -1;
        }
    }

    private static bool TryReadItems(JsonObject parameters, out IReadOnlyList<JsonNode?> items,
        out string error)
    {
        error = "";
        JsonNode? node = parameters["items"];
        if (node is JsonArray array)
        {
            items = array.ToList();
            return true;
        }
        string text = GetString(parameters, "items");
        if (string.IsNullOrWhiteSpace(text))
        {
            items = [];
            return true;
        }
        if (text.TrimStart().StartsWith('['))
        {
            try
            {
                JsonArray parsed = JsonNode.Parse(text)!.AsArray();
                items = parsed.ToList();
                return true;
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                items = [];
                error = "對每個清單必須是 JSON 陣列或每行一項。";
                return false;
            }
        }
        items = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => (JsonNode?)JsonValue.Create(value)).ToList();
        return true;
    }

    private static string[] GetStringArray(JsonNode? node) =>
        node is JsonArray array
            ? array.Select(value => value?.ToString() ?? "").ToArray()
            : [];

    private static string GetString(JsonObject parameters, string key)
    {
        try
        {
            return parameters[key]?.GetValue<string>() ?? "";
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return parameters[key]?.ToString() ?? "";
        }
    }

    private static void ValidateScripts(Rule rule, bool allowScripts, ValidationResult result)
    {
        if (!BlockEditorModel.Flatten(rule.Blocks).Any(block => block.Type == RuleTypes.Script))
        {
            return;
        }
        if (!allowScripts)
        {
            result.AddError(
                "腳本積木未開啟：請到設定開啟「允許腳本積木（風險自負）」，再儲存含腳本的捷徑。");
        }
        if (!rule.ScriptConsent)
        {
            result.AddError("含腳本的捷徑必須勾選「我已了解腳本可用我的權限做任何事」才能儲存。");
        }
    }

    private static bool IsDynamic(JsonObject parameters, string key) =>
        ValueExpression.IsExpression(parameters[key]);

    private static void ValidateVariables(Rule rule, ValidationResult result)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (StepDefinition block in BlockEditorModel.Flatten(rule.Blocks))
        {
            if (block.Type != RuleTypes.SetVar || block.Params["name"] is null ||
                ValueExpression.IsExpression(block.Params["name"]))
            {
                continue;
            }
            names.Add(block.Params["name"]!.ToString());
        }
        if (names.Count > VariableStore.MaximumVariables)
        {
            result.AddError(
                $"一次執行最多 {VariableStore.MaximumVariables} 個變數；目前 {names.Count} 個，請重複使用名稱。");
        }
    }

    private static int GetInt(JsonObject parameters, string key, int fallback)
    {
        try
        {
            return parameters[key]?.GetValue<int>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return int.TryParse(parameters[key]?.ToString(), out int parsed) ? parsed : fallback;
        }
    }
}
