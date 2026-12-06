using System.Text.Json;
using LabApp.Core.Graphs;
using LabApp.Core.Networks;

namespace LabApp.Core;

/// <summary>Информация о заготовленной таблице графа из папки Data.</summary>
public sealed record GraphFileInfo(string FileName, string Title, long SizeBytes);

/// <summary>Явная координата вершины пресета из presets.json — для красивой раскладки,
/// когда круговая раскладка по умолчанию кладёт метки рёбер друг на друга.</summary>
public sealed record PresetPoint(double X, double Y);

/// <summary>
/// Хранилище заготовленных таблиц (пресетов) графов: файлы csv/txt лежат в папке Data,
/// рядом с ними можно положить presets.json с заголовками и раскладками:
/// { "имя-файла.csv": "Заголовок" } или
/// { "имя-файла.csv": { "title": "Заголовок", "points": [[x, y], ...] } } —
/// координаты вершин по порядку строк матрицы. Новый пресет достаточно положить в Data —
/// приложение его подхватит.
/// </summary>
public interface IGraphStore
{
    /// <summary>Список файлов-пресетов в папке Data.</summary>
    IReadOnlyList<GraphFileInfo> ListGraphs();

    /// <summary>Читает текст файла-пресета из папки Data.</summary>
    string ReadGraphFile(string fileName);

    /// <summary>Явные координаты вершин пресета из presets.json (null — раскладка по умолчанию).</summary>
    IReadOnlyList<PresetPoint>? LayoutOf(string fileName);
}

/// <summary>
/// Хранилище заготовленных таблиц на файловой системе. Обслуживает и пресеты графов
/// (IGraphStore, папка Data), и пресеты транспортных сетей (INetworkStore, папка
/// Data/Networks) — один и тот же код, два экземпляра с разными корнями.
/// </summary>
public sealed class FileSystemGraphStore : IGraphStore, INetworkStore
{
    private readonly string _root;
    private Dictionary<string, string> _titles;
    private Dictionary<string, List<PresetPoint>> _points;

    public FileSystemGraphStore(string root)
    {
        _root = root;
        Directory.CreateDirectory(root);
        (_titles, _points) = LoadMeta();
    }

    public IReadOnlyList<GraphFileInfo> ListGraphs()
    {
        if (!Directory.Exists(_root))
            return [];
        // presets.json мог появиться после запуска — перечитываем заголовки и раскладки.
        (_titles, _points) = LoadMeta();
        return Directory.EnumerateFiles(_root)
            .Where(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => new FileInfo(f))
            .Select(fi => new GraphFileInfo(
                fi.Name,
                _titles.TryGetValue(fi.Name, out string? title) ? title : Path.GetFileNameWithoutExtension(fi.Name),
                fi.Length))
            .ToList();
    }

    public string ReadGraphFile(string fileName)
    {
        string safe = ValidateFileName(fileName);
        string path = Path.Combine(_root, safe);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Файл «{safe}» не найден в папке Data.", safe);
        // Файл мог быть сохранён «Блокнотом» — убираем BOM в начале.
        return File.ReadAllText(path).TrimStart('\uFEFF');
    }

    public IReadOnlyList<PresetPoint>? LayoutOf(string fileName)
    {
        // Имя проверяем тем же валидатором, что и чтение файла: раскладка не должна
        // стать способом прочитать presets.json по произвольному пути.
        string safe = ValidateFileName(fileName);
        _points.TryGetValue(safe, out var points);
        return points;
    }

    /// <summary>Разобрать presets.json: значение — строка (заголовок) или объект с title и points.</summary>
    private (Dictionary<string, string> Titles, Dictionary<string, List<PresetPoint>> Points) LoadMeta()
    {
        string path = Path.Combine(_root, "presets.json");
        if (!File.Exists(path))
            return ([], []);
        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path));
            var titles = new Dictionary<string, string>();
            var points = new Dictionary<string, List<PresetPoint>>();
            if (raw != null)
            {
                foreach (var (name, value) in raw)
                {
                    if (value.ValueKind == JsonValueKind.String)
                    {
                        titles[name] = value.GetString() ?? Path.GetFileNameWithoutExtension(name);
                        continue;
                    }
                    if (value.ValueKind != JsonValueKind.Object)
                        continue;
                    if (value.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String)
                        titles[name] = t.GetString() ?? Path.GetFileNameWithoutExtension(name);
                    if (value.TryGetProperty("points", out var p) && p.ValueKind == JsonValueKind.Array)
                    {
                        var list = new List<PresetPoint>();
                        foreach (var item in p.EnumerateArray())
                        {
                            double? x = null, y = null;
                            if (item.ValueKind == JsonValueKind.Array)
                            {
                                var nums = item.EnumerateArray().Take(2).ToList();
                                if (nums.Count == 2 && nums[0].TryGetDouble(out double ax) && nums[1].TryGetDouble(out double ay))
                                    (x, y) = (ax, ay);
                            }
                            else if (item.ValueKind == JsonValueKind.Object
                                     && item.TryGetProperty("x", out var xe) && item.TryGetProperty("y", out var ye)
                                     && xe.TryGetDouble(out double ox) && ye.TryGetDouble(out double oy))
                            {
                                (x, y) = (ox, oy);
                            }
                            if (x != null && y != null)
                                list.Add(new PresetPoint(
                                    GraphState.Clamp(x.Value, 45, 955),
                                    GraphState.Clamp(y.Value, 45, 575)));
                            if (list.Count >= GraphState.MaxNodes)
                                break;
                        }
                        if (list.Count > 0)
                            points[name] = list;
                    }
                }
            }
            return (titles, points);
        }
        catch (JsonException)
        {
            return ([], []); // испорченный presets.json не должен ломать список пресетов
        }
    }

    private static string ValidateFileName(string fileName)
    {
        string name = Path.GetFileName(fileName.Trim());
        // Отсекаем обход каталогов: разделители и «..» запрещены ещё до обработки.
        if (name.Length == 0 || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(".."))
            throw new GraphFormatException("Некорректное имя файла.");
        return name;
    }
}

/// <summary>Применение явной раскладки пресета к построенному графу или сети.</summary>
public static class PresetLayout
{
    /// <summary>Расставить вершины по координатам presets.json (в порядке строк матрицы);
    /// лишние/недостающие точки просто игнорируются.</summary>
    public static void Apply(IReadOnlyList<PresetPoint>? points, GraphState g)
    {
        if (points == null)
            return;
        for (int i = 0; i < points.Count && i < g.Nodes.Count; i++)
        {
            g.Nodes[i].X = points[i].X;
            g.Nodes[i].Y = points[i].Y;
        }
    }
}
