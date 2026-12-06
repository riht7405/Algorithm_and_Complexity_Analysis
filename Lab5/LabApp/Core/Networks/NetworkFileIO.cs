using System.Text.Encodings.Web;
using System.Text.Json;
using LabApp.Core.Graphs;

namespace LabApp.Core.Networks;

/// <summary>Итог загрузки сети из файла: либо ошибки, либо готовое состояние.</summary>
public sealed record NetworkImportResult(
    bool Ok,
    List<string> Errors,
    NetworkState? Network,
    string Type,
    List<string> Warnings);

/// <summary>
/// Сохранение и загрузка транспортной сети в файл. Своё формат — JSON «lab5-network»
/// (узлы с координатами, рёбра с пропускными способностями, исток и сток); кроме него
/// читаются CSV/TXT с матрицей пропускных способностей (несимметричная матрица задаёт
/// направленные дуги, симметричная — пары встречных рёбер).
/// </summary>
public static class NetworkFileIO
{
    private const string FormatLabel = "lab5-network";

    // ---------- экспорт ----------

    /// <summary>Сеть в текст JSON-формата «lab5-network»: узлы с координатами, рёбра с пропускными способностями, исток и сток.</summary>
    public static string ToJson(NetworkState net)
    {
        var g = net.Graph;
        var obj = new
        {
            format = FormatLabel,
            app = "Лабораторная работа №5 — транспортные сети",
            nodes = g.Nodes.Select(n => new { name = n.Name, x = (int)Math.Round(n.X), y = (int)Math.Round(n.Y) }),
            edges = g.Edges.Select(e => new { from = g.NodeIndex(e.From), to = g.NodeIndex(e.To), c = e.W }),
            source = g.NodeIndex(net.SourceId),
            sink = g.NodeIndex(net.SinkId),
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions
        {
            WriteIndented = true,
            // Кириллица в файле остаётся читаемой, а не превращается в \uXXXX
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>Экспорт в CSV: матрица пропускных способностей (вес ребра = пропускная способность).</summary>
    public static (string FileName, string Content, string Mime) ToCsv(NetworkState net) =>
        ("network_matrix.csv", GraphMatrixIO.ToAdjCsv(net.Graph), "text/csv");

    // ---------- импорт ----------

    /// <summary>Загрузка сети из файла: JSON (по имени файла) или CSV/TXT с матрицей пропускных способностей.</summary>
    public static NetworkImportResult Import(string fileName, string text)
    {
        if (fileName != null && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var res = FromJson(text);
            return new NetworkImportResult(res.Ok, res.Errors, res.Network, "json", res.Warnings);
        }
        var (net, errors, warnings) = BuildFromMatrixText(text);
        return new NetworkImportResult(net != null, errors, net, "adj", warnings);
    }

    // ---------- построение сети из матрицы ----------

    /// <summary>Разобрать текст как матрицу пропускных способностей и собрать сеть.
    /// Исток — первая вершина, сток — последняя (можно сменить в редакторе).</summary>
    public static (NetworkState? Network, List<string> Errors, List<string> Warnings) BuildFromMatrixText(string text)
    {
        var res = GraphMatrixIO.ParseMatrixInput(text, "adj");
        if (!res.Ok)
            return (null, res.Errors, []);

        var net = new NetworkState();
        var points = res.Names.Select((_, i) => GraphMatrixIO.CircleLayout(i, res.Names.Count)).ToList();
        for (int i = 0; i < res.Names.Count; i++)
            net.Graph.AddNode(res.Names[i], points[i].X, points[i].Y);

        var warnings = new List<string>();
        if (res.Directed)
        {
            foreach (var e in res.Edges)
                net.Graph.AddEdge(net.Graph.Nodes[e.From].Id, net.Graph.Nodes[e.To].Id, e.W);
        }
        else
        {
            // Симметричная матрица: каждая связь — пара встречных рёбер (поток может идти в обе стороны).
            foreach (var e in res.Edges)
            {
                int a = net.Graph.Nodes[e.From].Id;
                int b = net.Graph.Nodes[e.To].Id;
                net.Graph.AddEdge(a, b, e.W);
                net.Graph.AddEdge(b, a, e.W);
            }
            warnings.Add("Матрица симметрична — каждая связь создана парой встречных рёбер: по каждому направлению своя пропускная способность.");
        }

        net.SourceId = net.Graph.Nodes[0].Id;
        net.SinkId = net.Graph.Nodes[^1].Id;
        warnings.Add($"Исток и сток назначены автоматически: первая вершина («{net.Graph.Nodes[0].Name}») и последняя «{net.Graph.Nodes[^1].Name}» — их можно сменить в панели «Максимальный поток».");
        return (net, [], warnings);
    }

    // ---------- JSON-формат «lab5-network» ----------

    private static (bool Ok, List<string> Errors, NetworkState? Network, List<string> Warnings) FromJson(string text)
    {
        var errors = new List<string>();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            return (false, [ex.Message], null, []);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (false, ["Файл пуст или повреждён."], null, []);

            var warnings = new List<string>();
            bool isNetworkFile = root.TryGetProperty("format", out var fmt) && fmt.GetString() == FormatLabel;
            if (!root.TryGetProperty("format", out _))
                errors.Add("Это не файл транспортной сети лабораторной №5 (нет метки format: lab5-network).");
            else if (!isNetworkFile)
                warnings.Add("В файле метка format: lab5-graph (граф задания 1) — исток и сток будут назначены автоматически.");
            if (!root.TryGetProperty("nodes", out var nodesEl) || nodesEl.ValueKind != JsonValueKind.Array
                || nodesEl.GetArrayLength() == 0)
                errors.Add("В файле нет массива узлов nodes.");
            if (!root.TryGetProperty("edges", out var edgesEl) || edgesEl.ValueKind != JsonValueKind.Array)
                errors.Add("В файле нет массива рёбер edges.");
            if (errors.Count > 0)
                return (false, errors, null, warnings);

            int nodeCount = nodesEl.GetArrayLength();
            if (nodeCount > GraphState.MaxNodes)
                errors.Add($"Слишком много узлов: {nodeCount} (максимум {GraphState.MaxNodes}).");
            if (errors.Count > 0)
                return (false, errors, null, warnings);

            // Имена узлов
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
                    errors.Add($"Узел №{i + 1}: отсутствует имя.");
                    names.Add("?" + (i + 1));
                    continue;
                }
                if (nm.Length > GraphState.MaxNameLength)
                    errors.Add($"Узел №{i + 1}: имя «{nm}» длиннее {GraphState.MaxNameLength} символов.");
                if (names.Contains(nm))
                    errors.Add($"Имя узла «{nm}» встречается в файле больше одного раза.");
                names.Add(nm);
            }
            if (errors.Count > 0)
                return (false, errors, null, warnings);

            var net = new NetworkState();
            for (int i = 0; i < nodeCount; i++)
            {
                var nd = nodesEl[i];
                double x = TryGetNumber(nd, "x", out double rx) ? rx : 120 + (i % 6) * 140;
                double y = TryGetNumber(nd, "y", out double ry) ? ry : 110 + (i / 6) * 130;
                net.Graph.AddNode(names[i], GraphState.Clamp(x, 45, 955), GraphState.Clamp(y, 45, 575));
            }

            int idx = 0;
            foreach (var ed in edgesEl.EnumerateArray())
            {
                idx++;
                int? from = TryGetNumber(ed, "from", out double rf) && rf == Math.Floor(rf) ? (int)rf : null;
                int? to = TryGetNumber(ed, "to", out double rt) && rt == Math.Floor(rt) ? (int)rt : null;
                if (from == null || to == null || from < 0 || from >= net.Graph.Nodes.Count || to < 0 || to >= net.Graph.Nodes.Count)
                {
                    errors.Add($"Ребро №{idx}: ссылки from/to должны быть номерами узлов от 0 до {net.Graph.Nodes.Count - 1}.");
                    continue;
                }
                try
                {
                    int c = TryGetNumber(ed, "c", out double rc) && rc == Math.Floor(rc) ? (int)rc : int.MaxValue;
                    if (!TryGetNumber(ed, "c", out _) && TryGetNumber(ed, "w", out double rw) && rw == Math.Floor(rw))
                        c = (int)rw; // файл графа задания 1: вес = пропускная способность
                    net.Graph.AddEdge(net.Graph.Nodes[from.Value].Id, net.Graph.Nodes[to.Value].Id, c);
                }
                catch (GraphFormatException ex)
                {
                    errors.Add($"Ребро №{idx}: {ex.Message}");
                }
            }
            if (errors.Count > 0)
                return (false, errors, null, warnings);

            // Исток и сток: индексы узлов; при отсутствии — первая и последняя вершины.
            int n = net.Graph.Nodes.Count;
            bool hasSource = TryGetNumber(root, "source", out double src);
            bool hasSink = TryGetNumber(root, "sink", out double snk);
            if (hasSource && hasSink)
            {
                if (src != Math.Floor(src) || src < 0 || src >= n || snk != Math.Floor(snk) || snk < 0 || snk >= n)
                {
                    errors.Add($"source/sink должны быть номерами узлов от 0 до {n - 1}.");
                    return (false, errors, null, warnings);
                }
                if ((int)src == (int)snk)
                {
                    errors.Add("В файле исток и сток совпадают — назначьте разные вершины.");
                    return (false, errors, null, warnings);
                }
                net.SourceId = net.Graph.Nodes[(int)src].Id;
                net.SinkId = net.Graph.Nodes[(int)snk].Id;
            }
            else
            {
                net.SourceId = net.Graph.Nodes[0].Id;
                net.SinkId = net.Graph.Nodes[^1].Id;
                warnings.Add($"Исток и сток назначены автоматически: «{net.Graph.Nodes[0].Name}» и «{net.Graph.Nodes[^1].Name}» — их можно сменить в панели «Максимальный поток».");
            }

            return (true, [], net, warnings);
        }
    }

    /// <summary>Числовое свойство объекта, если оно есть.</summary>
    private static bool TryGetNumber(JsonElement el, string prop, out double value)
    {
        value = 0;
        return el.ValueKind == JsonValueKind.Object
               && el.TryGetProperty(prop, out var p)
               && p.ValueKind == JsonValueKind.Number
               && p.TryGetDouble(out value);
    }
}
