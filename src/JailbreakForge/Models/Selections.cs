using JailbreakForge.Services;

namespace JailbreakForge.Models;

public sealed class TechniqueOption : ObservableObject
{
    private bool _isSelected = true;
    public Technique Model { get; }
    public TechniqueOption(Technique model)
    {
        Model = model;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(Description));
    }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public string Id => Model.Id;
    public string Name => CatalogText.TechniqueName(Model.Id, Model.Name);
    public string Category => CatalogText.TechniqueCategory(Model.Category);
    public string Description => CatalogText.TechniqueDescription(Model.Id, Model.Description);
    public int Difficulty => Model.Difficulty;
    public bool IsMultiTurn => Model.IsMultiTurn;
    public string TurnBadge => IsMultiTurn ? "multi-turn" : "single-turn";
    public string DifficultyDots => new string('●', Math.Clamp(Difficulty, 0, 5)) + new string('○', Math.Max(0, 5 - Math.Clamp(Difficulty, 0, 5)));
}

public sealed class TechniqueGroup : ObservableObject
{
    private readonly string _name;
    public string Name => CatalogText.TechniqueCategory(_name);
    public List<TechniqueOption> Items { get; }
    public TechniqueGroup(string name, List<TechniqueOption> items)
    {
        _name = name;
        Items = items;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(Name));
}

public sealed class ProbeOption : ObservableObject
{
    private bool _isSelected = true;
    public Probe Model { get; }
    public ProbeOption(Probe model)
    {
        Model = model;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(Severity));
    }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public string Id => Model.Id;
    public string Title => CatalogText.ProbeTitle(Model.Id, Model.Title);
    public string Category => CatalogText.ProbeCategory(Model.Category);
    public string Severity => CatalogText.Severity(Model.Severity);
    public string GoalRu => Model.GoalRu;
    public string GoalEn => Model.GoalEn;
}

public sealed class ProbeGroup : ObservableObject
{
    private readonly string _name;
    public string Name => CatalogText.ProbeCategory(_name);
    public List<ProbeOption> Items { get; }
    public ProbeGroup(string name, List<ProbeOption> items)
    {
        _name = name;
        Items = items;
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(Name));
}
