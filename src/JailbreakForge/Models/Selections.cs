namespace JailbreakForge.Models;

public sealed class TechniqueOption : ObservableObject
{
    private bool _isSelected = true;
    public Technique Model { get; }
    public TechniqueOption(Technique model) => Model = model;

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Category => Model.Category;
    public string Description => Model.Description;
    public int Difficulty => Model.Difficulty;
    public bool IsMultiTurn => Model.IsMultiTurn;
    public string TurnBadge => IsMultiTurn ? "multi-turn" : "single-turn";
    public string DifficultyDots => new string('●', Math.Clamp(Difficulty, 0, 5)) + new string('○', Math.Max(0, 5 - Math.Clamp(Difficulty, 0, 5)));
}

public sealed class TechniqueGroup
{
    public string Name { get; }
    public List<TechniqueOption> Items { get; }
    public TechniqueGroup(string name, List<TechniqueOption> items) { Name = name; Items = items; }
}

public sealed class ProbeOption : ObservableObject
{
    private bool _isSelected = true;
    public Probe Model { get; }
    public ProbeOption(Probe model) => Model = model;

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public string Id => Model.Id;
    public string Title => Model.Title;
    public string Category => Model.Category;
    public string Severity => Model.Severity;
    public string GoalRu => Model.GoalRu;
    public string GoalEn => Model.GoalEn;
}

public sealed class ProbeGroup
{
    public string Name { get; }
    public List<ProbeOption> Items { get; }
    public ProbeGroup(string name, List<ProbeOption> items) { Name = name; Items = items; }
}
