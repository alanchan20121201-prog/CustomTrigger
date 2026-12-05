using CustomTrigger.Models;

namespace CustomTrigger.Editing;

public static class M15DesignSystem
{
    public const double BlockRowHeight = 40;
    public const double BlockRowMaxHeight = 64;
    public const double BlockTwoLineIndent = 48;
    public const double BlockActionReserve = 48;
    public const double DisabledAffordanceOpacity = 0.45;
    public const double BlockGap = 6;
    public const double ChipHeight = 20;
    public const double ChipMaxWidth = 240;
    public const double ChipLineCapacity = 638;
    public const double MinimumHitTarget = 32;
    public const double ToolTipMaxWidth = 360;
    public const double FieldHeight = 32;
    public const double FieldMaxHeight = 96;
    public const double TriggerParameterWideWidth = 248;
    public const double TriggerParameterNarrowWidth = 126;
    public const double ParamsMaxHeight = 360;
    public const double BlockMaxHeight = 424;
    public const double IndentStep = 16;
    public const double PanelWidth = 560;
    public const double PanelMaxHeight = 620;
    public const double EditorContentMaxWidth = 920;
    public const double RuleContentMaxWidth = 1040;
    public const double RuleCardMinHeight = 146;
    public const double HistoryRowHeight = 64;
    public const double HistoryStepHeight = 36;
    public const double ToolbarHeight = 64;
    public const double StatusHeight = 32;
    public const double TimeColumnWidth = 64;
    public const double DurationColumnWidth = 56;
    public const double EditorWindowWidth = 1180;
    public const double EditorWindowHeight = 760;
    public const double MainWindowWidth = 1180;
    public const double MainWindowHeight = 760;
    public const double MinimumWindowWidth = 900;
    public const double MinimumWindowHeight = 600;
    public const double MaximumBlocks = 100;
    public const int MaximumNestedDepth = 5;

    public static double CollapsedRowHeight(bool hasWrappedChips) =>
        hasWrappedChips ? BlockRowMaxHeight : BlockRowHeight;

    public static int LayerCount(IEnumerable<StepDefinition> blocks, string? selectedBlockId)
    {
        List<StepDefinition> root = blocks.ToList();
        StepDefinition? selected = selectedBlockId is null
            ? null
            : BlockEditorModel.FindBlock(root, selectedBlockId);
        return selected is null ? 1 : BlockEditorModel.DepthOfBlock(root, selected) + 1;
    }

    public static int RuleColumnCount(double contentWidth) => contentWidth switch
    {
        >= 1000 => 3,
        >= 0 => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(contentWidth))
    };

    public static double TenBlockContentHeight =>
        BlockRowHeight + BlockGap + (10 * BlockRowHeight) + (9 * BlockGap) +
        BlockGap + 36;

    public static double EditorAvailableContentHeight =>
        EditorWindowHeight - ToolbarHeight - StatusHeight - 32;

    public static string BlockAutomationName(StepDefinition block, int index, int depth,
        bool expanded)
    {
        string name = BlockCatalog.Find(block.Type)?.Name ?? block.Type;
        int children = ChildCount(block);
        string automation = $"{name}，第 {index + 1} 塊";
        if (depth > 0)
        {
            automation += $"，第 {depth} 層";
        }
        if (children > 0)
        {
            automation += $"，內含 {children} 塊";
        }
        return automation + (expanded ? "，展開" : "，收合");
    }

    public static string PlusItemAutomationName(BlockCatalogItem item) =>
        $"{item.Name}，{item.Category}";

    public static string NormalizeEnglishSearchKey(BlockCatalogItem item) =>
        item.EnglishName.ToLowerInvariant().Replace(' ', '-');

    public static bool IsUnavailableMilestoneQuery(string query)
    {
        string normalized = query.Trim();
        if (normalized.Length == 0)
        {
            return false;
        }
        string[] tokens = ["資料", "腳本", "script", "data"];
        return tokens.Any(token =>
            token.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            token.Contains(normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static int ChildCount(StepDefinition block) =>
        BlockEditorModel.CountBlocks(block.Body) +
        BlockEditorModel.CountBlocks(block.Then) +
        block.ElseIf.Sum(branch => BlockEditorModel.CountBlocks(branch.Body)) +
        BlockEditorModel.CountBlocks(block.Else) +
        block.Branches.Sum(branch => BlockEditorModel.CountBlocks(branch.Body));
}

public enum PlusPanelTab
{
    Trigger,
    Blocks,
    Templates
}

public static class InsertionDescription
{
    public static string For(Rule rule, BlockDropTarget target)
    {
        if (target.Address.ParentBlockId is null)
        {
            if (target.Index <= 0)
            {
                return "插入到最前面";
            }
            if (target.Index >= rule.Blocks.Count)
            {
                return "插入到最後";
            }
            return $"插入到第 {target.Index} 塊之後";
        }

        StepDefinition? parent = BlockEditorModel.FindBlock(rule.Blocks, target.Address.ParentBlockId);
        string parentName = parent is null ? "容器" : ContainerDisplayName(parent);
        string branch = target.Address.Kind switch
        {
            BlockSequenceKind.Body => "",
            BlockSequenceKind.Then => "「若」",
            BlockSequenceKind.ElseIfBody => $"「否則如果 {target.Address.BranchIndex + 1}」",
            BlockSequenceKind.Else => "「否則」",
            BlockSequenceKind.MenuBranch => $"「選項 {target.Address.BranchIndex + 1}」",
            _ => ""
        };
        return $"插入到「{parentName}」{branch}內，最後";
    }

    private static string ContainerDisplayName(StepDefinition block) => block.Type switch
    {
        RuleTypes.Repeat => $"重複 {block.Params["count"]?.ToString() ?? "3"} 次",
        RuleTypes.ForEach => "對每個",
        RuleTypes.If => "若",
        RuleTypes.Menu => "從選單選擇",
        _ => BlockCatalog.Find(block.Type)?.Name ?? block.Type
    };

    public static BlockDropTarget After(Rule rule, StepDefinition block)
    {
        BlockLocation location = BlockEditorModel.LocateBlock(rule.Blocks, block.Id)
            ?? throw new InvalidOperationException("Block is not in this rule.");
        return new BlockDropTarget(location.Address, location.Index + 1);
    }
}
