using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.EdgeAgent.Desktop.Services;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 配方参数规格限的可编辑行模型，对应界面上参数限表格中的一行。
/// 每行包含参数名、单位以及LSL/标称值/USL三个可编辑数值。
/// 使用 [ObservableProperty] 特性自动生成属性变更通知，编辑时界面实时响应。
/// </summary>
public partial class ParameterLimitRow : ObservableObject
{
    /// <summary>参数名称（中文），例如"注射压力"，只读显示，不可编辑。</summary>
    [ObservableProperty] private string _name = string.Empty;

    /// <summary>参数单位，例如"Bar"、"mm"，只读显示，不可编辑。</summary>
    [ObservableProperty] private string _unit = string.Empty;

    /// <summary>下规格限（Lower Specification Limit）。操作员可直接在表格中输入修改。</summary>
    [ObservableProperty] private double _lsl;

    /// <summary>标称值（目标值）。操作员可直接在表格中输入修改。</summary>
    [ObservableProperty] private double _nominal;

    /// <summary>上规格限（Upper Specification Limit）。操作员可直接在表格中输入修改。</summary>
    [ObservableProperty] private double _usl;
}

/// <summary>
/// 配方管理标签页的视图模型，提供配方的完整CRUD操作：
///   新建（New）→ 编辑参数 → 保存（Save）→ 激活（Activate）→ 删除（Delete）
/// 配方列表从 RecipeService 加载，所有增删改操作后立即持久化到磁盘。
/// 选中配方后，其详细信息会被复制到编辑区域（EditXxx字段），
/// 用户修改编辑区域后需点击"保存"才会写回配方对象和磁盘。
/// </summary>
public partial class RecipeViewModel : ViewModelBase
{
    /// <summary>配方文件读写服务，负责 JSON 序列化和反序列化到磁盘。</summary>
    private readonly RecipeService _service;

    /// <summary>所有配方的完整列表（内部使用，包含所有机台的配方）。</summary>
    private List<MoldRecipe> _allRecipes = new();

    /// <summary>当前机台过滤后的配方列表，绑定到界面左侧的配方列表控件。</summary>
    [ObservableProperty] private ObservableCollection<MoldRecipe> _recipes = new();

    /// <summary>当前在列表中选中的配方，切换时自动将详情填充到编辑区域。</summary>
    [ObservableProperty] private MoldRecipe? _selectedRecipe;

    /// <summary>
    /// 当前选中的机台编号，由 MainWindowViewModel 全局机台切换时推送进来。
    /// 切换时重新过滤配方列表，只显示该机台的配方。
    /// </summary>
    [ObservableProperty] private string _selectedMachine = "IMM-001";

    /// <summary>机台切换时重新过滤并刷新配方列表。</summary>
    partial void OnSelectedMachineChanged(string value) => RefreshRecipeList();

    /// <summary>编辑区域：配方名称输入框的绑定值。</summary>
    [ObservableProperty] private string _editName = string.Empty;

    /// <summary>编辑区域：模具编号输入框的绑定值。</summary>
    [ObservableProperty] private string _editMoldId = string.Empty;

    /// <summary>编辑区域：原材料牌号输入框的绑定值。</summary>
    [ObservableProperty] private string _editMaterial = string.Empty;

    /// <summary>编辑区域：模腔数量数字输入框的绑定值（默认1腔）。</summary>
    [ObservableProperty] private int _editCavityCount = 1;

    /// <summary>编辑区域：参数规格限表格的数据集合，每行对应一个工艺参数。</summary>
    [ObservableProperty] private ObservableCollection<ParameterLimitRow> _editLimits = new();

    /// <summary>操作状态提示文字，显示在界面底部，告知用户最近一次操作的结果（如"配方已保存"）。</summary>
    [ObservableProperty] private string _statusMessage = string.Empty;

    /// <summary>
    /// 构造配方管理视图模型：从磁盘加载配方列表，并默认选中第一个配方。
    /// </summary>
    /// <param name="service">配方文件读写服务，由 MainWindowViewModel 创建并注入。</param>
    public RecipeViewModel(RecipeService service)
    {
        _service = service;
        _allRecipes = service.Load();
        RefreshRecipeList();
    }

    /// <summary>
    /// 根据当前选中机台刷新 Recipes 列表（只显示该机台的配方）。
    /// 没有该机台配方时自动创建一个默认配方并保存。
    /// </summary>
    private void RefreshRecipeList()
    {
        var filtered = _allRecipes
            .Where(r => r.MachineId == SelectedMachine)
            .ToList();

        // 首次使用此机台，自动创建默认配方
        if (filtered.Count == 0)
        {
            var def = MoldRecipe.CreateDefault($"{SelectedMachine} 默认配方", SelectedMachine);
            _allRecipes.Add(def);
            _service.Save(_allRecipes);
            filtered.Add(def);
        }

        Recipes = new ObservableCollection<MoldRecipe>(filtered);
        SelectedRecipe = Recipes.FirstOrDefault();
    }

    /// <summary>
    /// 当选中配方变化时，将配方详情同步到编辑区域的各个字段。
    /// 由 CommunityToolkit.Mvvm 自动调用（partial方法约定：On{属性名}Changed）。
    /// </summary>
    /// <param name="value">新选中的配方对象，null时不做任何操作。</param>
    partial void OnSelectedRecipeChanged(MoldRecipe? value)
    {
        if (value == null) return;
        // 将配方各字段复制到编辑区域的绑定属性
        EditName = value.Name;
        EditMoldId = value.MoldId;
        EditMaterial = value.Material;
        EditCavityCount = value.CavityCount;
        // 将 ParameterLimit 列表转换为 ParameterLimitRow 可观察集合供表格编辑
        EditLimits = new ObservableCollection<ParameterLimitRow>(
            value.ParameterLimits.Select(p => new ParameterLimitRow
            {
                Name = p.Name,
                Unit = p.Unit,
                Lsl = p.Lsl,
                Nominal = p.Nominal,
                Usl = p.Usl
            }));
    }

    /// <summary>
    /// 新建配方命令：创建一个带编号的默认配方并添加到列表，同时自动选中它进入编辑状态。
    /// 新配方包含5个预设参数限，操作员可在编辑区域修改后保存。
    /// </summary>
    [RelayCommand]
    private void NewRecipe()
    {
        // 新配方自动归属当前机台
        var recipe = MoldRecipe.CreateDefault($"{SelectedMachine} 配方 {Recipes.Count + 1}", SelectedMachine);
        _allRecipes.Add(recipe);
        Recipes.Add(recipe);
        SelectedRecipe = recipe;
        StatusMessage = "已创建新配方";
    }

    /// <summary>
    /// 保存配方命令：将编辑区域的当前值写回选中的配方对象，并持久化到磁盘。
    /// 同时刷新列表显示，确保列表中的名称等信息即时更新（通过移除再插入触发列表刷新）。
    /// </summary>
    [RelayCommand]
    private void SaveRecipe()
    {
        if (SelectedRecipe == null) return;

        SelectedRecipe.Name = EditName;
        SelectedRecipe.MoldId = EditMoldId;
        SelectedRecipe.Material = EditMaterial;
        SelectedRecipe.CavityCount = EditCavityCount;
        SelectedRecipe.ParameterLimits = EditLimits.Select(r => new ParameterLimit
        {
            Name = r.Name, Unit = r.Unit, Lsl = r.Lsl, Nominal = r.Nominal, Usl = r.Usl
        }).ToList();

        _service.Save(_allRecipes);
        StatusMessage = $"配方 '{EditName}' 已保存";

        var idx = Recipes.IndexOf(SelectedRecipe);
        var temp = SelectedRecipe;
        Recipes.RemoveAt(idx);
        Recipes.Insert(idx, temp);
        SelectedRecipe = temp;
    }

    /// <summary>
    /// 删除配方命令：从列表中移除当前选中的配方，持久化后自动选中列表中的第一个配方。
    /// 删除后如果列表为空，SelectedRecipe 将为 null，编辑区域会显示空白。
    /// </summary>
    [RelayCommand]
    private void DeleteRecipe()
    {
        if (SelectedRecipe == null) return;
        var name = SelectedRecipe.Name;
        _allRecipes.Remove(SelectedRecipe);
        Recipes.Remove(SelectedRecipe);
        _service.Save(_allRecipes);
        SelectedRecipe = Recipes.FirstOrDefault();
        StatusMessage = $"配方 '{name}' 已删除";
    }

    /// <summary>
    /// 激活配方命令：将当前选中的配方设为激活状态，同时取消所有其他配方的激活。
    /// 激活的配方会被质量评估管线读取，用于实时判定周期数据是否合格。
    /// </summary>
    [RelayCommand]
    private void ActivateRecipe()
    {
        if (SelectedRecipe == null) return;

        // 只将当前机台的配方设为非激活（其他机台的激活配方保持不变）
        foreach (var r in _allRecipes.Where(r => r.MachineId == SelectedMachine))
            r.IsActive = false;
        SelectedRecipe.IsActive = true;

        _service.Save(_allRecipes);
        StatusMessage = $"[{SelectedMachine}] 配方 '{SelectedRecipe.Name}' 已激活";

        RecipeActivated?.Invoke();
    }

    /// <summary>配置激活事件，触发时通知质量看板重新加载规格限。</summary>
    public event Action? RecipeActivated;
}
