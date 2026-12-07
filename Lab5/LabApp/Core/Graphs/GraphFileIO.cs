using System.Text.Encodings.Web;
using System.Text.Json;

namespace LabApp.Core.Graphs;

/// <summary>Итог загрузки графа из файла: либо ошибки, либо готовое состояние.</summary>
public sealed record GraphImportResult(
    bool Ok,
    List<string> Errors,
    GraphState? Graph,
    string Type,
    List<string> Warnings);

/// <summary>
/// Сохранение и загрузка графа в файл. Свои формат — JSON «lab5-graph» (вершины с
/// координатами, рёбра с весами); кроме него читаются CSV/TXT с матрицей смежности
/// или инцидентности — тип определяется автоматически.
/// </summary>
public static class GraphFileIO
{
    private const string FormatLabel = "lab5-graph";

    // ---------- экспорт ----------

    /// <summary>Граф в текст JSON-формата «lab5-graph»: вершины с координатами, рёбра с весами.</summary>
    public static string ToJson(GraphState g)
    {
        var obj = new
        {
            format = FormatLabel,
            app = "Лабораторная работа №5 — графы",
            directed = g.Directed,
            nodes = g.Nodes.Select(n => new { name = n.Name, x = (int)Math.Round(n.X), y = (int)Math.Round(n.Y) }),
            edges = g.Edges.Select(e => new { from = g.NodeIndex(e.From), to = g.NodeIndex(e.To), w = e.W }),
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions
        {
            WriteIndented = true,
            // Кириллица в файле остаётся читаемой, а не превращается в \uXXXX
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>Экспорт в CSV: «adj» — матрица смежности, «inc» — матрица инцидентности.</summary>
    public static (string FileName, string Content, string Mime) ToCsv(GraphState g, string format) => format == "inc"
        ? ("incidence_matrix.csv", GraphMatrixIO.ToIncCsv(g), "text/csv")
        : ("adjacency_matrix.csv", GraphMatrixIO.ToAdjCsv(g), "text/csv");

    // ---------- импорт ----------

    /// <summary>Загрузка графа из файла: JSON (по имени файла) или матрица CSV/TXT с автоопределением типа.</summary>
    public static GraphImportResult Import(string fileName, string text)
    {
        if (fileName != null && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var res = FromJson(text);
            return new GraphImportResult(res.Ok, res.Errors, res.Graph, "json", []);
        }
        var (parsed, type) = GraphMatrixIO.DetectAndParse(text);
        if (!parsed.Ok)
            return new GraphImportResult(false, parsed.Errors, null, type, []);
        return new GraphImportResult(true, [], GraphMatrixIO.BuildGraph(parsed), type, parsed.Warnings);
    }

    // ---------- JSON-формат «lab5-graph» ----------

    private static (bool Ok, List<string> Errors, GraphState? Graph) FromJson(string text)
    {
        var errors = new List<string>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            return (false, [ex.Message], null);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (false, ["Файл пуст или повреждён."], null);

            // Метка «lab5-mst» — сохранённое остовное дерево задания 3: оно тоже читается как граф.
            bool labelOk = root.TryGetProperty("format", out var fmt)
                           && (fmt.GetString() == FormatLabel || fmt.GetString() == MstFileIO.FormatLabel);
            if (!labelOk)
                errors.Add("Это не файл графа или остовного дерева лабораторной №5 (нет метки format: lab5-graph / lab5-mst).");
            if (!root.TryGetProperty("nodes", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Array
                || nodesEl.GetArrayLength() == 0)
                errors.Add("В файле нет массива вершин nodes.");
            if (!root.TryGetProperty("edges", out var edgesEl) || edgesEl.ValueKind != JsonValueKind.Array)
                errors.Add("В файле нет массива рёбер edges.");
            if (errors.Count > 0)
                return (false, errors, null);

            int nodeCount = nodesEl.GetArrayLength();
            if (nodeCount > GraphState.MaxNodes)
                errors.Add($"Слишком много вершин: {nodeCount} (максимум {GraphState.MaxNodes}).");
            if (errors.Count > 0)
                return (false, errors, null);

            // Имена вершин
            var names = new List<string>();
            for (int i = 0; i < nodeCount; i++)
            {
                var nd = nodesEl[i];
                string nm = nd.ValueKind == JsonValueKind.Object
                            && nd.TryGetProperty("name", out var nameEl)
                            && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString()!.Trim()
                    : string.Empty;
                if (nm.Length == 0)
                {
                    errors.Add($"Вершина №{i + 1}: отсутствует имя.");
                    names.Add("?" + (i + 1));
                    continue;
                }
                if (nm.Length > GraphState.MaxNameLength)
                    errors.Add($"Вершина №{i + 1}: имя «{nm}» длиннее {GraphState.MaxNameLength} символов.");
                if (names.Contains(nm))
                    errors.Add($"Имя вершины «{nm}» встречается в файле больше одного раза.");
                names.Add(nm);
            }
            if (errors.Count > 0)
                return (false, errors, null);

            bool directed = root.TryGetProperty("directed", out var dirEl) && dirEl.ValueKind == JsonValueKind.True;
            var g = new GraphState { Directed = directed };
            for (int i = 0; i < nodeCount; i++)
            {
                var nd = nodesEl[i];
                double x = TryGetNumber(nd, "x", out double rx) ? rx : 120 + (i % 6) * 140;
                double y = TryGetNumber(nd, "y", out double ry) ? ry : 110 + (i / 6) * 130;
                g.AddNode(names[i], GraphState.Clamp(x, 45, 955), GraphState.Clamp(y, 45, 575));
            }

            int idx = 0;
            foreach (var ed in edgesEl.EnumerateArray())
            {
                idx++;
                int? from = TryGetNumber(ed, "from", out double rf) && rf == Math.Floor(rf) ? (int)rf : null;
                int? to = TryGetNumber(ed, "to", out double rt) && rt == Math.Floor(rt) ? (int)rt : null;
                if (from == null || to == null || from < 0 || from >= g.Nodes.Count || to < 0 || to >= g.Nodes.Count)
                {
                    errors.Add($"Ребро №{idx}: ссылки from/to должны быть номерами вершин от 0 до {g.Nodes.Count - 1}.");
                    continue;
                }
                try
                {
                    int w = TryGetNumber(ed, "w", out double rw) && rw == Math.Floor(rw) ? (int)rw : int.MaxValue;
                    g.AddEdge(g.Nodes[from.Value].Id, g.Nodes[to.Value].Id, w);
                }
                catch (GraphFormatException ex)
                {
                    errors.Add($"Ребро №{idx}: {ex.Message}");
                }
            }
            if (errors.Count > 0)
                return (false, errors, null);
            return (true, [], g);
        }
    }

    /// <summary>Числовое свойство объекта (или элемент массива), если оно есть.</summary>
    private static bool TryGetNumber(JsonElement el, string prop, out double value)
    {
        value = 0;
        return el.ValueKind == JsonValueKind.Object
               && el.TryGetProperty(prop, out var p)
               && p.ValueKind == JsonValueKind.Number
               && p.TryGetDouble(out value);
    }
}
