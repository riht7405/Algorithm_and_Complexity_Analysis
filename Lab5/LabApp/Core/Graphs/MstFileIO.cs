using System.Text.Encodings.Web;
using System.Text.Json;

namespace LabApp.Core.Graphs;

/// <summary>
/// Сохранение остовного дерева в файл. Формат JSON «lab5-mst»: все вершины графа
/// с координатами, рёбра дерева с весами, суммарный вес и алгоритм. Файл читается
/// обратно как граф (остовное дерево — тоже граф), поэтому загрузка дерева возвращает
/// его на полотно «как было». CSV — матрица смежности дерева.
/// </summary>
public static class MstFileIO
{
    public const string FormatLabel = "lab5-mst";

    /// <summary>Остовное дерево в JSON: вершины с координатами, рёбра дерева, вес, алгоритм.</summary>
    public static string ToTreeJson(GraphState g, IReadOnlyList<int> treeEdgeIds, int total, string algorithm)
    {
        var edgeById = g.Edges.ToDictionary(e => e.Id, e => e);
        var obj = new
        {
            format = FormatLabel,
            app = "Лабораторная работа №5 — минимальное остовное дерево",
            algorithm = algorithm == "kruskal" ? "kruskal" : "prim",
            total,
            directed = false,
            nodes = g.Nodes.Select(n => new { name = n.Name, x = (int)Math.Round(n.X), y = (int)Math.Round(n.Y) }),
            edges = treeEdgeIds.Where(edgeById.ContainsKey)
                .Select(id =>
                {
                    var e = edgeById[id];
                    return new { from = g.NodeIndex(e.From), to = g.NodeIndex(e.To), w = e.W };
                }),
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions
        {
            WriteIndented = true,
            // Кириллица в файле остаётся читаемой, а не превращается в \uXXXX
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>Матрица смежности остовного дерева в CSV (разделитель — точка с запятой).</summary>
    public static string ToTreeCsv(GraphState g, IReadOnlyList<int> treeEdgeIds)
    {
        var edgeById = g.Edges.ToDictionary(e => e.Id, e => e);
        var names = g.Nodes.Select(n => n.Name).ToList();
        var adj = new int[names.Count, names.Count];
        foreach (int id in treeEdgeIds)
        {
            if (!edgeById.TryGetValue(id, out var e))
                continue;
            int a = g.NodeIndex(e.From), b = g.NodeIndex(e.To);
            if (a >= 0 && b >= 0)
            {
                adj[a, b] = e.W;
                adj[b, a] = e.W;
            }
        }
        var lines = new List<string> { ";" + string.Join(";", names) };
        for (int i = 0; i < names.Count; i++)
        {
            var row = new List<string> { names[i] };
            for (int j = 0; j < names.Count; j++)
                row.Add(adj[i, j].ToString());
            lines.Add(string.Join(";", row));
        }
        return string.Join("\n", lines);
    }
}
