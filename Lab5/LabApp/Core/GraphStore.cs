using System.Text.Json;
using LabApp.Core.Graphs;
using LabApp.Core.Networks;

namespace LabApp.Core;

/// <summary>Информация о заготовленной таблице графа из папки Data.</summary>
public sealed record GraphFileInfo(string FileName, string Title, long SizeBytes);

/// <summary>
/// Хранилище заготовленных таблиц (пресетов) графов: файлы csv/txt лежат в папке Data,
/// рядом с ними можно положить presets.json с красивыми заголовками:
/// { "имя-файла.csv": "Заголовок для списка" }. Новый пресет достаточно положить в Data —
/// приложение его подхватит.
/// </summary>
public interface IGraphStore
{
    /// <summary>Список файлов-пресетов в папке Data.</summary>
    IReadOnlyList<GraphFileInfo> ListGraphs();

    /// <summary>Читает текст файла-пресета из папки Data.</summary>
    string ReadGraphFile(string fileName);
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

    public FileSystemGraphStore(string root)
    {
        _root = root;
        Directory.CreateDirectory(root);
        _titles = LoadTitles();
    }

    public IReadOnlyList<GraphFileInfo> ListGraphs()
    {
        if (!Directory.Exists(_root))
            return [];
        // presets.json мог появиться после запуска — перечитываем сопоставление заголовков.
        _titles = LoadTitles();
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

    private Dictionary<string, string> LoadTitles()
    {
        string path = Path.Combine(_root, "presets.json");
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
        }
        catch (JsonException)
        {
            return []; // испорченный presets.json не должен ломать список пресетов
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
