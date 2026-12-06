using LabApp.Core;

namespace LabApp.Core.Networks;

/// <summary>
/// Хранилище заготовленных транспортных сетей: файлы csv/txt лежат в папке Data/Networks,
/// рядом можно положить presets.json с красивыми заголовками. Реализуется тем же
/// FileSystemGraphStore, что и пресеты задания 1, — интерфейс лишь разделяет два списка
/// пресетов (графов и сетей), чтобы они не попадали в списки друг друга.
/// </summary>
public interface INetworkStore
{
    /// <summary>Список файлов-пресетов транспортных сетей.</summary>
    IReadOnlyList<GraphFileInfo> ListGraphs();

    /// <summary>Читает текст файла-пресета сети из папки Data/Networks.</summary>
    string ReadGraphFile(string fileName);
}
