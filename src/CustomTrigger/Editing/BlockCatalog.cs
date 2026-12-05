using CustomTrigger.Models;

namespace CustomTrigger.Editing;

public sealed record BlockCatalogItem(
    string Type,
    string Category,
    string Name,
    string EnglishName,
    string Description,
    bool IsAvailable = true,
    string? DisabledReason = null);

public static class BlockCatalog
{
    public const string TriggerCategory = "觸發器";
    public const string ActionCategory = "動作";
    public const string ControlCategory = "控制流";
    public const string DataCategory = "資料";
    public const string ScriptCategory = "腳本";

    public static IReadOnlyList<BlockCatalogItem> Items { get; } =
    [
        new("trigger", TriggerCategory, "觸發器", "Trigger", "固定在最上方，不能拖入畫布", false,
            "每條捷徑只有一個固定觸發器；它不是可拖曳的積木。"),
        Item(RuleTypes.OpenFolder, ActionCategory, "打開資料夾", "Open folder", "用檔案總管打開資料夾"),
        Item(RuleTypes.OpenFile, ActionCategory, "打開檔案", "Open file", "用預設程式打開非執行檔"),
        Item(RuleTypes.RunProgram, ActionCategory, "執行程式", "Run program", "不經 shell 執行程式"),
        Item(RuleTypes.Notify, ActionCategory, "通知", "Notification", "顯示標題與內容"),
        Item(RuleTypes.LockScreen, ActionCategory, "鎖屏", "Lock screen", "確認後鎖定工作階段"),
        Item(RuleTypes.Mute, ActionCategory, "靜音／取消靜音", "Mute", "定時或手動取消靜音"),
        Item(RuleTypes.Power, ActionCategory, "電源", "Power", "確認後關機、重啟或登出"),
        Item(RuleTypes.FileOp, ActionCategory, "複製檔案／資料夾", "Copy or move", "複製或移動本機檔案"),
        Item(RuleTypes.WriteFile, ActionCategory, "寫入文字檔", "Write text file", "以 UTF-8 無 BOM 附加或覆寫"),
        Item(RuleTypes.Clipboard, ActionCategory, "剪貼板", "Clipboard", "讀取或寫入剪貼板"),
        Item(RuleTypes.PlaySound, ActionCategory, "播放音效", "Play sound", "播放系統音或 WAV"),
        Item(RuleTypes.Dialog, ActionCategory, "顯示對話框", "Dialog", "顯示本機確認對話框"),
        Item(RuleTypes.Wait, ControlCategory, "等待", "Wait", "等待 1 秒至 12 小時"),
        Item(RuleTypes.Repeat, ControlCategory, "重複", "Repeat", "重複子序列 1–100 次"),
        Item(RuleTypes.ForEach, ControlCategory, "對每個", "For each", "逐項執行子序列"),
        Item(RuleTypes.If, ControlCategory, "若／否則如果／否則", "If", "條件分支"),
        Item(RuleTypes.Menu, ControlCategory, "從選單選擇", "Menu", "選擇一個分支"),
        Item(RuleTypes.Stop, ControlCategory, "停止捷徑", "Stop Shortcut", "立即終止這次整條捷徑執行"),
        Item(RuleTypes.Skip, ControlCategory, "跳過本輪", "Skip Current Iteration", "無條件跳過本輪剩餘積木"),
        new("setVar", DataCategory, "設定變數", "Set variable", "M3 才提供", false,
            "變數與資料型別延後到 M3；M1 不建立或執行此積木。"),
        new("script", ScriptCategory, "執行腳本", "Run script", "M4 才提供", false,
            "腳本積木延後到 M4，且預設關閉；M1 不建立或執行此積木。")
    ];

    public static IReadOnlyList<string> Categories { get; } =
        [TriggerCategory, ActionCategory, ControlCategory, DataCategory, ScriptCategory];

    public static IReadOnlyList<string> PlusPanelCategories { get; } =
        [ControlCategory, ActionCategory];

    public static IReadOnlyList<BlockCatalogItem> Search(string query, string? category = null)
    {
        string normalized = query.Trim();
        return Items.Where(item =>
                (category is null || item.Category == category) &&
                (normalized.Length == 0 ||
                 item.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                 item.EnglishName.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                 item.Description.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                 SearchAliases(item.Type).Contains(normalized, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public static BlockCatalogItem? Find(string type) =>
        Items.FirstOrDefault(item => item.Type == type);

    private static BlockCatalogItem Item(string type, string category, string name, string englishName,
        string description) => new(type, category, name, englishName, description);

    private static string SearchAliases(string type) => type switch
    {
        RuleTypes.OpenFolder => "folder-open folder open",
        RuleTypes.OpenFile => "file-open open file",
        RuleTypes.RunProgram => "run program execute",
        RuleTypes.Notify => "notify notification bell 通知",
        RuleTypes.LockScreen => "lock",
        RuleTypes.Mute => "mute volume",
        RuleTypes.Power => "power shutdown restart logoff",
        RuleTypes.FileOp => "copy move file",
        RuleTypes.WriteFile => "write file",
        RuleTypes.Clipboard => "clipboard",
        RuleTypes.PlaySound => "sound play",
        RuleTypes.Dialog => "dialog prompt",
        RuleTypes.Wait => "wait timer 等待",
        RuleTypes.Repeat => "repeat loop 重複",
        RuleTypes.ForEach => "for-each for each loop",
        RuleTypes.If => "if branch condition",
        RuleTypes.Menu => "menu choose",
        RuleTypes.Stop => "stop",
        RuleTypes.Skip => "skip iteration",
        "setVar" => "data variable 資料",
        "script" => "script powershell cmd 腳本",
        _ => ""
    };
}
