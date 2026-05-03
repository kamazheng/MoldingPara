using System.Text.Json;
using MoldingPara.EdgeAgent.Desktop.Models;

namespace MoldingPara.EdgeAgent.Desktop.Services;

/// <summary>
/// 配方文件读写服务，负责将 MoldRecipe 列表持久化到本地 JSON 文件，以及从文件恢复。
/// 配方文件存储在用户主目录下的 .moldingpara/recipes.json，
/// 即 Windows 上的 C:\Users\用户名\.moldingpara\recipes.json
/// 或 macOS/Linux 上的 ~/.moldingpara/recipes.json。
/// 该目录在首次保存时自动创建，无需手动建立。
/// </summary>
public class RecipeService
{
    /// <summary>配方文件所在目录，位于用户主目录下的隐藏文件夹 .moldingpara。</summary>
    private static readonly string RecipesDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".moldingpara");

    /// <summary>配方 JSON 文件的完整路径。</summary>
    private static readonly string RecipesFile = Path.Combine(RecipesDir, "recipes.json");

    /// <summary>
    /// JSON 序列化选项：
    ///   WriteIndented = true  → 输出格式化缩进的JSON，便于人工阅读和手动编辑
    ///   PropertyNamingPolicy = null → 属性名保持原始大小写，不做驼峰转换
    /// </summary>
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null
    };

    /// <summary>
    /// 从本地 JSON 文件加载配方列表。
    /// 如果文件不存在（首次运行），自动返回一个包含"默认配方"的列表作为初始数据。
    /// 如果文件存在但格式错误（损坏或版本不兼容），同样返回默认配方，防止程序崩溃。
    /// </summary>
    /// <returns>从文件恢复的配方列表；文件不存在或解析失败时返回含一个默认配方的列表。</returns>
    public List<MoldRecipe> Load()
    {
        try
        {
            // 文件不存在说明是首次运行，返回内置默认配方
            if (!File.Exists(RecipesFile))
                return new List<MoldRecipe> { MoldRecipe.CreateDefault("默认配方") };

            // 读取文件内容并反序列化为配方列表
            var json = File.ReadAllText(RecipesFile);
            return JsonSerializer.Deserialize<List<MoldRecipe>>(json, JsonOpts)
                   ?? new List<MoldRecipe>();
        }
        catch
        {
            // 任何读取或解析异常都静默处理，返回默认配方，确保程序正常启动
            return new List<MoldRecipe> { MoldRecipe.CreateDefault("默认配方") };
        }
    }

    /// <summary>
    /// 获取指定机台当前激活的配方。
    /// 查找顺序：先找该机台专属的激活配方，再找通用激活配方（MachineId为空），均无则返回 null。
    /// </summary>
    /// <param name="machineId">机台编号，如"IMM-001"。</param>
    public MoldRecipe? GetActiveRecipe(string machineId)
    {
        var recipes = Load();
        return recipes.FirstOrDefault(r => r.IsActive && r.MachineId == machineId)
            ?? recipes.FirstOrDefault(r => r.IsActive && string.IsNullOrEmpty(r.MachineId));
    }

    /// <summary>
    /// 获取指定机台的所有配方（包含该机台专属配方和通用配方）。
    /// </summary>
    public List<MoldRecipe> GetRecipesForMachine(string machineId, IEnumerable<MoldRecipe> allRecipes)
        => allRecipes.Where(r => r.MachineId == machineId || string.IsNullOrEmpty(r.MachineId)).ToList();

    /// <summary>
    /// 将配方列表序列化为 JSON 并保存到本地文件。
    /// 如果存储目录不存在会自动创建。每次调用都会覆盖整个文件（全量写入）。
    /// </summary>
    /// <param name="recipes">需要持久化的配方集合，通常来自 RecipeViewModel 中的 Recipes 列表。</param>
    public void Save(IEnumerable<MoldRecipe> recipes)
    {
        // 确保目录存在，若不存在则递归创建
        Directory.CreateDirectory(RecipesDir);
        // 序列化并覆盖写入文件
        var json = JsonSerializer.Serialize(recipes.ToList(), JsonOpts);
        File.WriteAllText(RecipesFile, json);
    }
}
