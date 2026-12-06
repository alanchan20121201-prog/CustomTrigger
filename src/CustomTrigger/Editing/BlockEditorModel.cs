using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Models;

namespace CustomTrigger.Editing;

public enum BlockSequenceKind
{
    Root,
    Body,
    Then,
    ElseIfBody,
    Else,
    MenuBranch
}

public sealed record BlockSequenceAddress(
    string? ParentBlockId,
    BlockSequenceKind Kind,
    int BranchIndex = -1);

public sealed record BlockDropTarget(
    BlockSequenceAddress Address,
    int Index,
    double InsertionLineThickness = 3)
{
    public static BlockDropTarget EndOfRoot(int count) =>
        new(new BlockSequenceAddress(null, BlockSequenceKind.Root), count);
}

public sealed record BlockDropDecision(
    bool IsAllowed,
    string? Reason = null,
    string? ContainerId = null,
    double InsertionLineThickness = 3);

public sealed record BlockLocation(BlockSequenceAddress Address, int Index);

public enum KeyboardMoveDirection
{
    SiblingUp,
    SiblingDown,
    IntoFollowingContainer,
    OutOfContainer
}

public sealed record KeyboardMoveResult(
    bool Changed,
    bool IsRejection,
    string Message,
    string? BlockId = null);

public sealed class BlockEditorModel
{
    public const int MaximumBlocks = 100;
    public const int MaximumNestedDepth = 5;
    public const int MaximumUndoSteps = 50;

    private readonly Stack<EditorSnapshot> _undo = new();
    private readonly Stack<EditorSnapshot> _redo = new();
    private StepDefinition? _clipboard;
    private bool _restoring;

    public BlockEditorModel(Rule rule)
    {
        Rule = rule;
        SelectedBlockId = rule.Blocks.FirstOrDefault()?.Id;
    }

    public Rule Rule { get; }
    public string? SelectedBlockId { get; private set; }
    public BlockDropTarget? InsertionTarget { get; private set; }
    public string? DragMessage { get; private set; }
    public string? LastError { get; private set; }
    public bool IsDragging { get; private set; }
    public bool DeleteOnDrop { get; private set; }
    public double DragDistanceFromCanvas { get; private set; }
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public IReadOnlySet<string> ExpandedBlockIds => _expanded;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? Changed;
    public event EventHandler? SelectionChanged;
    public event Action<string>? ExpansionChanged;

    public int BlockCount => CountBlocks(Rule.Blocks);

    public bool IsExpanded(string blockId) =>
        _expanded.Contains(blockId);

    public void SetExpanded(string blockId, bool expanded)
    {
        bool changed = expanded
            ? !_expanded.Contains(blockId)
            : _expanded.Contains(blockId);
        if (!changed)
        {
            return;
        }
        if (expanded)
        {
            _expanded.Add(blockId);
        }
        else
        {
            _expanded.Remove(blockId);
        }
        ExpansionChanged?.Invoke(blockId);
    }

    public void ToggleExpanded(string blockId)
    {
        SetExpanded(blockId, !_expanded.Contains(blockId));
    }

    public void ExpandAndSelect(string blockId)
    {
        bool selectionChanged = SelectedBlockId != blockId;
        bool expansionChanged = _expanded.Add(blockId);
        if (!selectionChanged && !expansionChanged)
        {
            return;
        }
        SelectedBlockId = blockId;
        if (selectionChanged)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        ExpansionChanged?.Invoke(blockId);
    }

    public void ToggleAndSelect(string blockId)
    {
        bool selectionChanged = SelectedBlockId != blockId;
        bool expanded = !_expanded.Contains(blockId);
        if (expanded)
        {
            _expanded.Add(blockId);
        }
        else
        {
            _expanded.Remove(blockId);
        }
        SelectedBlockId = blockId;
        if (selectionChanged)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        ExpansionChanged?.Invoke(blockId);
    }

    public void CollapseAll()
    {
        if (_expanded.Count == 0)
        {
            return;
        }
        _expanded.Clear();
        NotifyChanged();
    }

    public void Select(string? blockId)
    {
        if (SelectedBlockId == blockId)
        {
            return;
        }
        SelectedBlockId = blockId;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public StepDefinition? SelectedBlock =>
        SelectedBlockId is null ? null : FindBlock(Rule.Blocks, SelectedBlockId);

    public void SetInsertionTarget(BlockDropTarget? target)
    {
        if (InsertionTarget == target)
        {
            return;
        }
        InsertionTarget = target;
    }

    public void BeginDrag(string blockId, bool copy = false)
    {
        if (FindBlock(Rule.Blocks, blockId) is null)
        {
            return;
        }
        IsDragging = true;
        DeleteOnDrop = false;
        DragDistanceFromCanvas = 0;
        DragMessage = copy ? "放開以複製積木" : null;
        Select(blockId);
    }

    public BlockDropDecision EvaluateDrop(string sourceBlockId, BlockDropTarget target, bool copy = false)
    {
        StepDefinition? source = FindBlock(Rule.Blocks, sourceBlockId);
        if (source is null)
        {
            return new(false, "找不到來源積木。");
        }
        if (!TryResolveSequence(target.Address, out List<StepDefinition>? destination, out string error))
        {
            return new(false, error);
        }

        if (RuleTypes.TerminalActionTypes.Contains(source.Type))
        {
            bool isContainer = target.Address.Kind != BlockSequenceKind.Root ||
                               target.Address.ParentBlockId is not null;
            if (isContainer)
            {
                return new(false, "鎖屏／電源只能放在最外層序列，不能拖進容器。");
            }
        }
        if (source.Type == RuleTypes.Skip &&
            !IsInsideLoop(target.Address, Rule.Blocks))
        {
            return new(false, "「跳過本輪」只能放在重複或對每個裡面。");
        }

        List<StepDefinition> candidate = destination ?? [];
        if (!ContainsReference(Rule.Blocks, candidate))
        {
            return new(false, "插入位置無效。");
        }
        if (SequenceBelongsTo(source, candidate))
        {
            return new(false, "不能把容器拖進它自己。");
        }

        int destinationDepth = DepthOfSequence(target.Address, Rule.Blocks);
        int subtreeDepth = SubtreeDepth(source);
        if (destinationDepth + subtreeDepth - 1 > MaximumNestedDepth)
        {
            return new(false, $"最多 {MaximumNestedDepth} 層。");
        }
        if (copy && BlockCount + SubtreeBlockCount(source) > MaximumBlocks)
        {
            return new(false, $"最多 {MaximumBlocks} 塊。");
        }

        return new(true, null, target.Address.ParentBlockId, 3);
    }

    public bool Drop(string sourceBlockId, BlockDropTarget target, bool copy = false)
    {
        StepDefinition? source = FindBlock(Rule.Blocks, sourceBlockId);
        if (source is null)
        {
            return false;
        }
        BlockDropDecision decision = EvaluateDrop(sourceBlockId, target, copy);
        if (!decision.IsAllowed)
        {
            LastError = decision.Reason;
            DragMessage = decision.Reason;
            NotifyChanged();
            return false;
        }
        if (!TryResolveSequence(target.Address, out List<StepDefinition>? destination, out string error))
        {
            LastError = error;
            return false;
        }

        Snapshot();
        StepDefinition moving = copy ? CloneWithNewIds(source) : source;
        int adjustedIndex = target.Index;
        if (!copy && ReferenceEquals(FindSequence(Rule.Blocks, source), destination))
        {
            int sourceIndex = destination!.IndexOf(source);
            if (sourceIndex >= 0 && sourceIndex < target.Index)
            {
                adjustedIndex--;
            }
        }
        if (!copy)
        {
            FindSequence(Rule.Blocks, source)?.Remove(source);
        }
        destination!.Insert(Math.Clamp(adjustedIndex, 0, destination.Count), moving);
        SelectedBlockId = moving.Id;
        IsDragging = false;
        DeleteOnDrop = false;
        LastError = null;
        DragMessage = copy ? "已複製積木" : null;
        Commit();
        return true;
    }

    public bool MoveBlock(string sourceBlockId, BlockDropTarget target) =>
        Drop(sourceBlockId, target, copy: false);

    public void UpdateDragDistance(double distance)
    {
        DragDistanceFromCanvas = Math.Max(0, distance);
        DeleteOnDrop = DragDistanceFromCanvas >= 80;
        DragMessage = DeleteOnDrop ? "放開以刪除" : null;
        NotifyChanged();
    }

    public bool ApplyDragOutDelete(string blockId)
    {
        if (!DeleteOnDrop)
        {
            return false;
        }
        Select(blockId);
        return DeleteSelected();
    }

    public void CancelDrag()
    {
        IsDragging = false;
        DeleteOnDrop = false;
        DragDistanceFromCanvas = 0;
        DragMessage = null;
        NotifyChanged();
    }

    public bool InsertFromPalette(string type, BlockDropTarget? target = null)
    {
        BlockCatalogItem? item = BlockCatalog.Find(type);
        if (item is null || !item.IsAvailable)
        {
            LastError = item?.DisabledReason ?? "此積木無法新增。";
            NotifyChanged();
            return false;
        }

        BlockDropTarget destination = target ?? InsertionTarget ??
            BlockDropTarget.EndOfRoot(Rule.Blocks.Count);
        if (!TryResolveSequence(destination.Address, out List<StepDefinition>? sequence, out string error))
        {
            LastError = error;
            return false;
        }
        if (BlockCount >= MaximumBlocks)
        {
            LastError = $"最多 {MaximumBlocks} 塊；「加入積木」已停用。";
            NotifyChanged();
            return false;
        }
        int depth = DepthOfSequence(destination.Address, Rule.Blocks);
        if (depth > MaximumNestedDepth)
        {
            LastError = $"最多 {MaximumNestedDepth} 層。";
            NotifyChanged();
            return false;
        }
        if (type == RuleTypes.Skip && !IsInsideLoop(destination.Address, Rule.Blocks))
        {
            LastError = "「跳過本輪」只能放在重複或對每個裡面。";
            NotifyChanged();
            return false;
        }

        Snapshot();
        StepDefinition block = NewBlock(type);
        sequence!.Insert(Math.Clamp(destination.Index, 0, sequence.Count), block);
        SelectedBlockId = block.Id;
        _expanded.Add(block.Id);
        LastError = null;
        Commit();
        return true;
    }

    public void ReplaceContent(TriggerDefinition trigger, IReadOnlyList<StepDefinition> blocks)
    {
        Rule.Trigger = trigger.Clone();
        Rule.Blocks = blocks.Select(block => block.Clone()).ToList();
        _expanded.Clear();
        _undo.Clear();
        _redo.Clear();
        SelectedBlockId = null;
        InsertionTarget = BlockDropTarget.EndOfRoot(Rule.Blocks.Count);
        LastError = null;
        NotifyChanged();
    }

    public bool MoveSelection(int delta)
    {
        StepDefinition? selected = SelectedBlock;
        List<StepDefinition>? sequence = selected is null ? null : FindSequence(Rule.Blocks, selected);
        if (selected is null || sequence is null)
        {
            return false;
        }
        int index = sequence.IndexOf(selected);
        int destination = index + delta;
        if (destination < 0 || destination >= sequence.Count)
        {
            return false;
        }
        Snapshot();
        sequence.RemoveAt(index);
        sequence.Insert(destination, selected);
        Commit();
        return true;
    }

    public KeyboardMoveResult MoveSelectedByKeyboard(KeyboardMoveDirection direction)
    {
        StepDefinition? selected = SelectedBlock;
        if (selected is null)
        {
            return new(false, true, "請先選取要移動的積木。");
        }
        SequenceLocation? location = FindLocation(Rule.Blocks, selected,
            new BlockSequenceAddress(null, BlockSequenceKind.Root));
        if (location is null)
        {
            return new(false, true, "找不到積木目前的位置。", selected.Id);
        }

        return direction switch
        {
            KeyboardMoveDirection.SiblingUp =>
                MoveSiblingByKeyboard(selected, location, -1),
            KeyboardMoveDirection.SiblingDown =>
                MoveSiblingByKeyboard(selected, location, 1),
            KeyboardMoveDirection.IntoFollowingContainer =>
                MoveIntoFollowingContainerByKeyboard(selected, location),
            KeyboardMoveDirection.OutOfContainer =>
                MoveOutOfContainerByKeyboard(selected, location),
            _ => new(false, true, "不支援這個移動方向。", selected.Id)
        };
    }

    private KeyboardMoveResult MoveSiblingByKeyboard(StepDefinition selected,
        SequenceLocation location, int delta)
    {
        int sourceIndex = location.Sequence.IndexOf(selected);
        int destinationIndex = sourceIndex + delta;
        if (destinationIndex < 0)
        {
            return new(false, false, "已到最上面。", selected.Id);
        }
        if (destinationIndex >= location.Sequence.Count)
        {
            return new(false, false, "已到最下面。", selected.Id);
        }

        Snapshot();
        location.Sequence.RemoveAt(sourceIndex);
        location.Sequence.Insert(destinationIndex, selected);
        SelectedBlockId = selected.Id;
        LastError = null;
        Commit();
        string depth = DepthOfSequence(location.Address, Rule.Blocks) is int level && level > 0
            ? $"，第 {level} 層"
            : "";
        return new(true, false,
            $"已移到第 {destinationIndex + 1} 塊{depth}", selected.Id);
    }

    private KeyboardMoveResult MoveIntoFollowingContainerByKeyboard(StepDefinition selected,
        SequenceLocation location)
    {
        int sourceIndex = location.Sequence.IndexOf(selected);
        StepDefinition? preceding = sourceIndex > 0
            ? location.Sequence[sourceIndex - 1]
            : null;
        StepDefinition? container = preceding is not null &&
                                   RuleTypes.ContainerTypes.Contains(preceding.Type)
            ? preceding
            : null;
        if (container is null)
        {
            return new(false, false, "上方沒有可放入的容器。", selected.Id);
        }
        if (RuleTypes.TerminalActionTypes.Contains(selected.Type))
        {
            return new(false, true,
                "鎖屏／電源只能放在最外層序列，不能放進容器。", selected.Id);
        }
        if (!CanContain(container.Type, selected.Type))
        {
            return new(false, true, "這個容器不能放入此積木。", selected.Id);
        }
        if (selected.Type == RuleTypes.Skip &&
            container.Type is not RuleTypes.Repeat and not RuleTypes.ForEach)
        {
            return new(false, true,
                "「跳過本輪」只能放在重複或對每個裡面。", selected.Id);
        }

        int containerDepth = DepthOfBlock(Rule.Blocks, container);
        int resultingDepth = containerDepth + SubtreeDepth(selected);
        if (resultingDepth > MaximumNestedDepth)
        {
            return new(false, true, $"最多 {MaximumNestedDepth} 層。", selected.Id);
        }

        Snapshot();
        location.Sequence.RemoveAt(sourceIndex);
        GetPrimaryBody(container).Add(selected);
        SelectedBlockId = selected.Id;
        LastError = null;
        Commit();
        return new(true, false,
            $"已放入「{BlockCatalog.Find(container.Type)?.Name ?? container.Type}」，最後一塊，第 {containerDepth + 1} 層",
            selected.Id);
    }

    private KeyboardMoveResult MoveOutOfContainerByKeyboard(StepDefinition selected,
        SequenceLocation location)
    {
        if (location.Address.Kind == BlockSequenceKind.Root ||
            location.Address.ParentBlockId is not string parentId)
        {
            return new(false, false, "已是最外層。", selected.Id);
        }
        StepDefinition? parent = FindBlock(Rule.Blocks, parentId);
        List<StepDefinition>? parentSequence = parent is null
            ? null
            : FindSequence(Rule.Blocks, parent);
        if (parent is null || parentSequence is null)
        {
            return new(false, true, "找不到上層容器。", selected.Id);
        }

        Snapshot();
        location.Sequence.Remove(selected);
        int parentIndex = parentSequence.IndexOf(parent);
        parentSequence.Insert(parentIndex + 1, selected);
        SelectedBlockId = selected.Id;
        LastError = null;
        Commit();
        int newPosition = parentSequence.IndexOf(selected) + 1;
        return new(true, false, $"已移出容器，第 {newPosition} 塊", selected.Id);
    }

    public bool SelectSibling(int delta)
    {
        StepDefinition? selected = SelectedBlock;
        List<StepDefinition>? sequence = selected is null ? null : FindSequence(Rule.Blocks, selected);
        if (selected is null || sequence is null)
        {
            return false;
        }
        int index = Math.Clamp(sequence.IndexOf(selected) + delta, 0, sequence.Count - 1);
        SelectedBlockId = sequence[index].Id;
        NotifyChanged();
        return true;
    }

    public bool IndentSelection()
    {
        StepDefinition? selected = SelectedBlock;
        List<StepDefinition>? sequence = selected is null ? null : FindSequence(Rule.Blocks, selected);
        if (selected is null || sequence is null)
        {
            return false;
        }
        int index = sequence.IndexOf(selected);
        StepDefinition? priorContainer = sequence.Take(index).LastOrDefault(block =>
            RuleTypes.ContainerTypes.Contains(block.Type));
        if (priorContainer is null)
        {
            LastError = "這個位置前面沒有可放入的容器。";
            NotifyChanged();
            return false;
        }
        int currentDepth = DepthOfBlock(Rule.Blocks, selected);
        if (currentDepth + 1 > MaximumNestedDepth)
        {
            LastError = $"最多 {MaximumNestedDepth} 層。";
            NotifyChanged();
            return false;
        }
        Snapshot();
        sequence.RemoveAt(index);
        GetPrimaryBody(priorContainer).Add(selected);
        SelectedBlockId = selected.Id;
        LastError = null;
        Commit();
        return true;
    }

    public bool OutdentSelection()
    {
        StepDefinition? selected = SelectedBlock;
        if (selected is null)
        {
            return false;
        }
        SequenceLocation? location = FindLocation(Rule.Blocks, selected,
            new BlockSequenceAddress(null, BlockSequenceKind.Root));
        StepDefinition? parent = location?.Address.ParentBlockId is null
            ? null
            : FindBlock(Rule.Blocks, location.Address.ParentBlockId);
        if (location is null || location.Address.Kind == BlockSequenceKind.Root || parent is null)
        {
            return false;
        }
        List<StepDefinition>? parentSequence = FindSequence(Rule.Blocks, parent);
        if (parentSequence is null)
        {
            return false;
        }
        Snapshot();
        location.Sequence.Remove(selected);
        parentSequence.Insert(parentSequence.IndexOf(parent) + 1, selected);
        SelectedBlockId = selected.Id;
        Commit();
        return true;
    }

    public bool DeleteSelected()
    {
        StepDefinition? selected = SelectedBlock;
        if (selected is null)
        {
            return false;
        }
        List<StepDefinition>? sequence = FindSequence(Rule.Blocks, selected);
        if (sequence is null)
        {
            return false;
        }
        Snapshot();
        int index = sequence.IndexOf(selected);
        sequence.RemoveAt(index);
        SelectedBlockId = sequence.Count == 0
            ? FindFirstBlock(Rule.Blocks)?.Id
            : sequence[Math.Clamp(index, 0, sequence.Count - 1)].Id;
        Commit();
        return true;
    }

    public bool CopySelected()
    {
        if (SelectedBlock is null)
        {
            return false;
        }
        _clipboard = SelectedBlock.Clone();
        return true;
    }

    public bool CutSelected()
    {
        if (!CopySelected())
        {
            return false;
        }
        return DeleteSelected();
    }

    public bool DuplicateSelected()
    {
        StepDefinition? selected = SelectedBlock;
        if (selected is null || BlockCount >= MaximumBlocks)
        {
            return false;
        }
        List<StepDefinition>? sequence = FindSequence(Rule.Blocks, selected);
        if (sequence is null)
        {
            return false;
        }
        Snapshot();
        StepDefinition duplicate = CloneWithNewIds(selected);
        sequence.Insert(sequence.IndexOf(selected) + 1, duplicate);
        SelectedBlockId = duplicate.Id;
        Commit();
        return true;
    }

    public bool Paste()
    {
        if (_clipboard is null)
        {
            return false;
        }
        StepDefinition pasted = CloneWithNewIds(_clipboard);
        if (SelectedBlock is not null &&
            RuleTypes.ContainerTypes.Contains(SelectedBlock.Type) &&
            CanContain(SelectedBlock.Type, pasted.Type))
        {
            int depth = DepthOfBlock(Rule.Blocks, SelectedBlock) + 1 + SubtreeDepth(pasted) - 1;
            if (depth <= MaximumNestedDepth)
            {
                Snapshot();
                GetPrimaryBody(SelectedBlock).Add(pasted);
                SelectedBlockId = pasted.Id;
                Commit();
                return true;
            }
        }
        BlockDropTarget target = new(new BlockSequenceAddress(null, BlockSequenceKind.Root), Rule.Blocks.Count);
        if (SelectedBlock is not null)
        {
            List<StepDefinition>? selectedSequence = FindSequence(Rule.Blocks, SelectedBlock);
            if (selectedSequence is not null)
            {
                target = new(new BlockSequenceAddress(null, BlockSequenceKind.Root),
                    selectedSequence.IndexOf(SelectedBlock) + 1);
            }
        }
        _clipboard = pasted;
        return PasteAt(target);
    }

    private bool PasteAt(BlockDropTarget target)
    {
        if (_clipboard is null)
        {
            return false;
        }
        StepDefinition pasted = CloneWithNewIds(_clipboard);
        if (!TryResolveSequence(target.Address, out List<StepDefinition>? sequence, out string error))
        {
            LastError = error;
            return false;
        }
        if (DepthOfSequence(target.Address, Rule.Blocks) + SubtreeDepth(pasted) - 1 >
            MaximumNestedDepth ||
            BlockCount + CountBlocks(pasted.Body) + CountBlocks(pasted.Then) + CountBlocks(pasted.Else) +
            pasted.ElseIf.Sum(branch => CountBlocks(branch.Body)) +
            pasted.Branches.Sum(branch => CountBlocks(branch.Body)) > MaximumBlocks)
        {
            LastError = $"超過 {MaximumBlocks} 塊或 {MaximumNestedDepth} 層上限。";
            NotifyChanged();
            return false;
        }
        Snapshot();
        sequence!.Insert(Math.Clamp(target.Index, 0, sequence.Count), pasted);
        SelectedBlockId = pasted.Id;
        Commit();
        return true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }
        _redo.Push(Capture());
        Restore(_undo.Pop());
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }
        _undo.Push(Capture());
        Restore(_redo.Pop());
        return true;
    }

    public static StepDefinition NewBlock(string type)
    {
        StepDefinition block = new()
        {
            Id = $"b_{Guid.NewGuid():N}"[..10],
            Type = type,
            OnError = OnErrorPolicies.Stop,
            Params = DefaultParams(type)
        };
        if (type == RuleTypes.Repeat)
        {
            block.Params["count"] = 3;
        }
        else if (type == RuleTypes.ForEach)
        {
            block.Params["items"] = "[\"項目 1\", \"項目 2\", \"項目 3\"]";
        }
        else if (type == RuleTypes.If)
        {
            block.Params = new JsonObject
            {
                ["match"] = "all",
                ["conditions"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["left"] = "true",
                        ["operator"] = "equals",
                        ["right"] = "true"
                    }
                }
            };
            block.ElseIf.Add(new ElseIfBranch
            {
                Params = new JsonObject
                {
                    ["match"] = "all",
                    ["conditions"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["left"] = "false",
                            ["operator"] = "equals",
                            ["right"] = "true"
                        }
                    }
                }
            });
        }
        else if (type == RuleTypes.Menu)
        {
            block.Params["options"] = new JsonArray("選項 1", "選項 2");
            block.Branches.Add(new MenuBranch { Text = "選項 1" });
            block.Branches.Add(new MenuBranch { Text = "選項 2" });
        }
        return block;
    }

    public static int DepthOfBlock(IEnumerable<StepDefinition> blocks, StepDefinition target)
    {
        SequenceLocation? location = FindLocation(blocks, target,
            new BlockSequenceAddress(null, BlockSequenceKind.Root));
        if (location is null)
        {
            return 0;
        }
        return DepthOfSequence(location.Address, blocks);
    }

    public static int CountBlocks(IEnumerable<StepDefinition> blocks)
    {
        int count = 0;
        foreach (StepDefinition block in blocks)
        {
            count++;
            count += CountBlocks(block.Body);
            count += CountBlocks(block.Then);
            count += block.ElseIf.Sum(branch => CountBlocks(branch.Body));
            count += CountBlocks(block.Else);
            count += block.Branches.Sum(branch => CountBlocks(branch.Body));
        }
        return count;
    }

    public static StepDefinition? FindBlock(IEnumerable<StepDefinition> blocks, string id)
    {
        foreach (StepDefinition block in blocks)
        {
            if (block.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                return block;
            }
            StepDefinition? nested = FindBlock(block.Body, id) ?? FindBlock(block.Then, id) ??
                                     block.ElseIf.Select(branch => FindBlock(branch.Body, id))
                                         .FirstOrDefault(found => found is not null) ??
                                     FindBlock(block.Else, id) ??
                                     block.Branches.Select(branch => FindBlock(branch.Body, id))
                                         .FirstOrDefault(found => found is not null);
            if (nested is not null)
            {
                return nested;
            }
        }
        return null;
    }

    public static BlockLocation? LocateBlock(IEnumerable<StepDefinition> blocks, string blockId)
    {
        List<StepDefinition> root = blocks as List<StepDefinition> ?? blocks.ToList();
        StepDefinition? block = FindBlock(root, blockId);
        if (block is null)
        {
            return null;
        }
        SequenceLocation? location = FindLocation(root, block,
            new BlockSequenceAddress(null, BlockSequenceKind.Root));
        return location is null
            ? null
            : new BlockLocation(location.Address, location.Sequence.IndexOf(block));
    }

    public static int DepthOfSequence(BlockSequenceAddress address, IEnumerable<StepDefinition>? root = null)
    {
        if (address.ParentBlockId is null)
        {
            return 0;
        }
        if (root is null)
        {
            return 1;
        }
        StepDefinition? parent = FindBlock(root, address.ParentBlockId);
        return parent is null ? 1 : DepthOfBlock(root, parent) + 1;
    }

    public static IReadOnlyList<StepDefinition> Flatten(IEnumerable<StepDefinition> blocks)
    {
        List<StepDefinition> result = [];
        void Visit(IEnumerable<StepDefinition> sequence)
        {
            foreach (StepDefinition block in sequence)
            {
                result.Add(block);
                Visit(block.Body);
                Visit(block.Then);
                foreach (ElseIfBranch branch in block.ElseIf)
                {
                    Visit(branch.Body);
                }
                Visit(block.Else);
                foreach (MenuBranch branch in block.Branches)
                {
                    Visit(branch.Body);
                }
            }
        }
        Visit(blocks);
        return result;
    }

    public static List<StepDefinition> GetPrimaryBody(StepDefinition container) => container.Type switch
    {
        RuleTypes.Repeat or RuleTypes.ForEach => container.Body,
        RuleTypes.If => container.Then,
        RuleTypes.Menu when container.Branches.Count > 0 => container.Branches[0].Body,
        _ => []
    };

    public static bool CanContain(string containerType, string childType) =>
        RuleTypes.StepTypes.Contains(childType) &&
        !RuleTypes.TriggerTypes.Contains(childType) &&
        containerType switch
        {
            RuleTypes.Repeat or RuleTypes.ForEach =>
                childType is not RuleTypes.Stop and not RuleTypes.Menu,
            RuleTypes.If =>
                childType is not RuleTypes.Stop and not RuleTypes.Menu,
            RuleTypes.Menu =>
                childType is not RuleTypes.Stop and not RuleTypes.Menu,
            _ => false
        };

    private bool TryResolveSequence(BlockSequenceAddress address, out List<StepDefinition>? blocks,
        out string error)
    {
        error = "";
        if (address.ParentBlockId is null)
        {
            if (address.Kind != BlockSequenceKind.Root)
            {
                error = "根積木序列位置無效。";
                blocks = null;
                return false;
            }
            blocks = Rule.Blocks;
            return true;
        }
        StepDefinition? parent = FindBlock(Rule.Blocks, address.ParentBlockId);
        if (parent is null)
        {
            error = "容器不存在。";
            blocks = null;
            return false;
        }
        blocks = address.Kind switch
        {
            BlockSequenceKind.Body => parent.Body,
            BlockSequenceKind.Then => parent.Then,
            BlockSequenceKind.Else => parent.Else,
            BlockSequenceKind.ElseIfBody when address.BranchIndex >= 0 &&
                                             address.BranchIndex < parent.ElseIf.Count =>
                parent.ElseIf[address.BranchIndex].Body,
            BlockSequenceKind.MenuBranch when address.BranchIndex >= 0 &&
                                             address.BranchIndex < parent.Branches.Count =>
                parent.Branches[address.BranchIndex].Body,
            _ => null
        };
        if (blocks is null)
        {
            error = "容器分支位置無效。";
            return false;
        }
        return true;
    }

    private bool IsInsideLoop(BlockSequenceAddress address, IEnumerable<StepDefinition> root)
    {
        string? parentId = address.ParentBlockId;
        while (parentId is not null)
        {
            StepDefinition? parent = FindBlock(root, parentId);
            if (parent is null)
            {
                return false;
            }
            if (parent.Type is RuleTypes.Repeat or RuleTypes.ForEach)
            {
                return true;
            }
            SequenceLocation? parentLocation = FindLocation(root, parent,
                new BlockSequenceAddress(null, BlockSequenceKind.Root));
            parentId = parentLocation?.Address.ParentBlockId;
        }
        return false;
    }

    private int SubtreeDepth(StepDefinition block)
    {
        int childDepth = 1;
        childDepth = Math.Max(childDepth, block.Body.Count == 0 ? 1 : 1 + block.Body.Max(SubtreeDepth));
        childDepth = Math.Max(childDepth, block.Then.Count == 0 ? 1 : 1 + block.Then.Max(SubtreeDepth));
        childDepth = Math.Max(childDepth, block.Else.Count == 0 ? 1 : 1 + block.Else.Max(SubtreeDepth));
        foreach (ElseIfBranch branch in block.ElseIf)
        {
            childDepth = Math.Max(childDepth,
                branch.Body.Count == 0 ? 1 : 1 + branch.Body.Max(SubtreeDepth));
        }
        foreach (MenuBranch branch in block.Branches)
        {
            childDepth = Math.Max(childDepth,
                branch.Body.Count == 0 ? 1 : 1 + branch.Body.Max(SubtreeDepth));
        }
        return childDepth;
    }

    private static int SubtreeBlockCount(StepDefinition block) =>
        1 + CountBlocks(block.Body) + CountBlocks(block.Then) + CountBlocks(block.Else) +
        block.ElseIf.Sum(branch => CountBlocks(branch.Body)) +
        block.Branches.Sum(branch => CountBlocks(branch.Body));

    private static bool ContainsReference(IEnumerable<StepDefinition> root, List<StepDefinition> sequence) =>
        FindSequence(root, sequence) is not null;

    private static List<StepDefinition>? FindSequence(IEnumerable<StepDefinition> blocks,
        StepDefinition target)
    {
        List<StepDefinition> root = blocks as List<StepDefinition> ?? blocks.ToList();
        return FindSequence(root, sequence => sequence.Contains(target));
    }

    private static List<StepDefinition>? FindSequence(IEnumerable<StepDefinition> blocks,
        List<StepDefinition> target)
    {
        List<StepDefinition> root = blocks as List<StepDefinition> ?? blocks.ToList();
        List<StepDefinition>? found = FindSequence(root, sequence => ReferenceEquals(sequence, target));
        return found;
    }

    private static List<StepDefinition>? FindSequence(IReadOnlyList<StepDefinition> sequence,
        Func<List<StepDefinition>, bool> predicate)
    {
        if (sequence is List<StepDefinition> list && predicate(list))
        {
            return list;
        }
        foreach (StepDefinition block in sequence)
        {
            List<StepDefinition>? found =
                FindSequence(block.Body, predicate) ??
                FindSequence(block.Then, predicate) ??
                block.ElseIf.Select(branch => FindSequence(branch.Body, predicate))
                    .FirstOrDefault(item => item is not null) ??
                FindSequence(block.Else, predicate) ??
                block.Branches.Select(branch => FindSequence(branch.Body, predicate))
                    .FirstOrDefault(item => item is not null);
            if (found is not null)
            {
                return found;
            }
        }
        return null;
    }

    private static SequenceLocation? FindLocation(IEnumerable<StepDefinition> blocks, StepDefinition target,
        BlockSequenceAddress address)
    {
        List<StepDefinition> sequence = blocks as List<StepDefinition> ?? blocks.ToList();
        if (sequence.Contains(target))
        {
            return new SequenceLocation(sequence, address, address.ParentBlockId is null
                ? null
                : FindBlock(blocks, address.ParentBlockId));
        }
        foreach (StepDefinition block in sequence)
        {
            SequenceLocation? found =
                FindLocation(block.Body, target, new BlockSequenceAddress(block.Id, BlockSequenceKind.Body)) ??
                FindLocation(block.Then, target, new BlockSequenceAddress(block.Id, BlockSequenceKind.Then)) ??
                FindLocation(block.Else, target, new BlockSequenceAddress(block.Id, BlockSequenceKind.Else));
            if (found is not null)
            {
                return found;
            }
            for (int index = 0; index < block.ElseIf.Count; index++)
            {
                found = FindLocation(block.ElseIf[index].Body, target,
                    new BlockSequenceAddress(block.Id, BlockSequenceKind.ElseIfBody, index));
                if (found is not null)
                {
                    return found;
                }
            }
            for (int index = 0; index < block.Branches.Count; index++)
            {
                found = FindLocation(block.Branches[index].Body, target,
                    new BlockSequenceAddress(block.Id, BlockSequenceKind.MenuBranch, index));
                if (found is not null)
                {
                    return found;
                }
            }
        }
        return null;
    }

    private static bool StartsWith(List<StepDefinition> sequence, StepDefinition candidate) =>
        FindSequence(sequence, candidate) is not null;

    private static bool SequenceBelongsTo(StepDefinition source, List<StepDefinition> candidate)
    {
        if (ReferenceEquals(source.Body, candidate) || ReferenceEquals(source.Then, candidate) ||
            ReferenceEquals(source.Else, candidate))
        {
            return true;
        }
        if (source.ElseIf.Any(branch => ReferenceEquals(branch.Body, candidate)) ||
            source.Branches.Any(branch => ReferenceEquals(branch.Body, candidate)))
        {
            return true;
        }
        return source.Body.Any(child => SequenceBelongsTo(child, candidate)) ||
               source.Then.Any(child => SequenceBelongsTo(child, candidate)) ||
               source.Else.Any(child => SequenceBelongsTo(child, candidate)) ||
               source.ElseIf.Any(branch => branch.Body.Any(child =>
                   SequenceBelongsTo(child, candidate))) ||
               source.Branches.Any(branch => branch.Body.Any(child =>
                   SequenceBelongsTo(child, candidate)));
    }

    private static StepDefinition? FindFirstBlock(IReadOnlyList<StepDefinition> blocks) =>
        blocks.Count == 0 ? null : blocks[0];

    private static StepDefinition CloneWithNewIds(StepDefinition source)
    {
        StepDefinition clone = source.Clone();
        ResetIds(clone);
        return clone;
    }

    private static void ResetIds(StepDefinition block)
    {
        block.Id = $"b_{Guid.NewGuid():N}"[..10];
        foreach (StepDefinition child in block.Body)
        {
            ResetIds(child);
        }
        foreach (StepDefinition child in block.Then)
        {
            ResetIds(child);
        }
        foreach (StepDefinition child in block.Else)
        {
            ResetIds(child);
        }
        foreach (ElseIfBranch branch in block.ElseIf)
        {
            foreach (StepDefinition child in branch.Body)
            {
                ResetIds(child);
            }
        }
        foreach (MenuBranch branch in block.Branches)
        {
            foreach (StepDefinition child in branch.Body)
            {
                ResetIds(child);
            }
        }
    }

    private static JsonObject DefaultParams(string type) => type switch
    {
        RuleTypes.OpenFolder => new JsonObject { ["path"] = "" },
        RuleTypes.OpenFile => new JsonObject { ["path"] = "" },
        RuleTypes.RunProgram => new JsonObject { ["path"] = "", ["args"] = "", ["workingDir"] = "" },
        RuleTypes.Notify => new JsonObject
        {
            ["title"] = "CustomTrigger",
            ["body"] = "捷徑已執行",
            ["sound"] = "default"
        },
        RuleTypes.Mute => new JsonObject { ["mode"] = "muteFor", ["muteFor"] = 30 },
        RuleTypes.Power => new JsonObject { ["mode"] = "shutdown", ["delaySeconds"] = 30 },
        RuleTypes.FileOp => new JsonObject
        {
            ["source"] = "",
            ["destination"] = "",
            ["mode"] = "copy",
            ["conflict"] = "skip"
        },
        RuleTypes.WriteFile => new JsonObject
        {
            ["path"] = "",
            ["content"] = "",
            ["mode"] = "append",
            ["createDirectory"] = true
        },
        RuleTypes.Clipboard => new JsonObject { ["mode"] = "write", ["content"] = "" },
        RuleTypes.PlaySound => new JsonObject { ["sound"] = "default", ["path"] = "" },
        RuleTypes.Dialog => new JsonObject
        {
            ["title"] = "CustomTrigger",
            ["body"] = "",
            ["buttons"] = "okCancel",
            ["timeoutMinutes"] = 10
        },
        RuleTypes.Wait => new JsonObject { ["seconds"] = 5 },
        RuleTypes.Repeat => new JsonObject { ["count"] = 3 },
        RuleTypes.ForEach => new JsonObject { ["items"] = "[\"項目 1\", \"項目 2\", \"項目 3\"]" },
        RuleTypes.If => new JsonObject(),
        RuleTypes.Menu => new JsonObject(),
        RuleTypes.SetVar => new JsonObject
        {
            ["name"] = "變數1",
            ["value"] = new JsonObject { ["literal"] = "" }
        },
        RuleTypes.Text => new JsonObject
        {
            ["parts"] = new JsonArray(new JsonObject { ["literal"] = "" })
        },
        RuleTypes.Number => new JsonObject { ["value"] = 0 },
        RuleTypes.List => new JsonObject { ["items"] = "項目 1\n項目 2\n項目 3" },
        RuleTypes.Dictionary => new JsonObject { ["json"] = "{\"key\": \"value\"}" },
        RuleTypes.GetItem => new JsonObject
        {
            ["list"] = new JsonObject { ["magic"] = "previousOutput" },
            ["index"] = 1
        },
        RuleTypes.Count => new JsonObject
        {
            ["list"] = new JsonObject { ["magic"] = "previousOutput" }
        },
        RuleTypes.GetKey => new JsonObject
        {
            ["dictionary"] = new JsonObject { ["magic"] = "previousOutput" },
            ["key"] = "key"
        },
        RuleTypes.ParseJson => new JsonObject
        {
            ["text"] = new JsonObject { ["magic"] = "previousOutput" }
        },
        RuleTypes.RegexBlock => new JsonObject
        {
            ["text"] = new JsonObject { ["magic"] = "previousOutput" },
            ["pattern"] = "\\d+",
            ["mode"] = "all"
        },
        RuleTypes.StringOp => new JsonObject
        {
            ["mode"] = "trim",
            ["text"] = new JsonObject { ["magic"] = "previousOutput" }
        },
        _ => new JsonObject()
    };

    private void Snapshot()
    {
        if (_restoring)
        {
            return;
        }
        _undo.Push(Capture());
        while (_undo.Count > MaximumUndoSteps)
        {
            EditorSnapshot[] snapshots = _undo.ToArray();
            _undo.Clear();
            foreach (EditorSnapshot snapshot in snapshots.Take(MaximumUndoSteps).Reverse())
            {
                _undo.Push(snapshot);
            }
        }
        _redo.Clear();
    }

    private EditorSnapshot Capture() => new(
        JsonSerializer.Serialize(Rule.Blocks, Infrastructure.JsonDefaults.Options),
        SelectedBlockId);

    private void Restore(EditorSnapshot snapshot)
    {
        _restoring = true;
        try
        {
            Rule.Blocks = JsonSerializer.Deserialize<List<StepDefinition>>(
                snapshot.BlocksJson, Infrastructure.JsonDefaults.Options) ?? [];
            SelectedBlockId = snapshot.SelectedBlockId;
        }
        finally
        {
            _restoring = false;
        }
        NotifyChanged();
    }

    private void Commit()
    {
        NotifyChanged();
    }

    private void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private sealed record EditorSnapshot(string BlocksJson, string? SelectedBlockId);
    private sealed record SequenceLocation(
        List<StepDefinition> Sequence,
        BlockSequenceAddress Address,
        StepDefinition? Parent);
}
