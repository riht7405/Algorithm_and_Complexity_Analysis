namespace LabApp.Core.Graphs;

/// <summary>Ошибка в данных графа: сообщение показывается пользователю как есть.</summary>
public class GraphFormatException(string message) : Exception(message);

/// <summary>Вершина графа. Id устанавливается один раз и не меняется при редактировании.</summary>
public sealed class GraphNode
{
    public GraphNode(int id, string name, double x, double y)
    {
        Id = id;
        Name = name;
        X = x;
        Y = y;
    }

    public int Id { get; }
    public string Name { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>Ребро графа. Веса — целые от 1 до 999; Id устанавливается один раз.</summary>
public sealed class GraphEdge
{
    public GraphEdge(int id, int from, int to, int w)
    {
        Id = id;
        From = from;
        To = to;
        W = w;
    }

    public int Id { get; }
    public int From { get; set; }
    public int To { get; set; }
    public int W { get; set; }
}

/// <summary>Результат удаления: какие вершины и рёбра исчезли (по их Id).</summary>
public sealed record DeleteOutcome(IReadOnlyList<int> NodeIds, IReadOnlyList<int> EdgeIds);

/// <summary>
/// Состояние графа, с которым работает редактор: вершины, рёбра, счётчики Id.
/// Все операции редактирования меняют состояние и проверяют корректность;
/// при ошибке выбрасывается GraphFormatException с понятным сообщением.
/// </summary>
public sealed class GraphState
{
    public const int MaxNodes = 30;
    public const int MaxEdges = 200;
    public const int MaxWeight = 999;
    public const int MaxNameLength = 12;

    public bool Directed { get; set; }
    public List<GraphNode> Nodes { get; } = [];
    public List<GraphEdge> Edges { get; } = [];
    public int SeqNode { get; set; } = 1;
    public int SeqEdge { get; set; } = 1;

    public GraphNode? NodeById(int id) => Nodes.FirstOrDefault(n => n.Id == id);
    public GraphEdge? EdgeById(int id) => Edges.FirstOrDefault(e => e.Id == id);
    public int NodeIndex(int id) => Nodes.FindIndex(n => n.Id == id);

    /// <summary>Полная глубокая копия состояния.</summary>
    public GraphState Copy()
    {
        var copy = new GraphState { Directed = Directed, SeqNode = SeqNode, SeqEdge = SeqEdge };
        copy.Nodes.AddRange(Nodes.Select(n => new GraphNode(n.Id, n.Name, n.X, n.Y)));
        copy.Edges.AddRange(Edges.Select(e => new GraphEdge(e.Id, e.From, e.To, e.W)));
        return copy;
    }

    /// <summary>Копия без вершины и её рёбер — для подсчёта «висящей» части.</summary>
    public GraphState CopyWithoutNode(int id)
    {
        var copy = new GraphState { Directed = Directed, SeqNode = SeqNode, SeqEdge = SeqEdge };
        copy.Nodes.AddRange(Nodes.Where(n => n.Id != id).Select(n => new GraphNode(n.Id, n.Name, n.X, n.Y)));
        copy.Edges.AddRange(Edges.Where(e => e.From != id && e.To != id)
            .Select(e => new GraphEdge(e.Id, e.From, e.To, e.W)));
        return copy;
    }

    /// <summary>Копия без одного ребра — для подсчёта «висящей» части ребра.</summary>
    public GraphState CopyWithoutEdge(int id)
    {
        var copy = new GraphState { Directed = Directed, SeqNode = SeqNode, SeqEdge = SeqEdge };
        copy.Nodes.AddRange(Nodes.Select(n => new GraphNode(n.Id, n.Name, n.X, n.Y)));
        copy.Edges.AddRange(Edges.Where(e => e.Id != id).Select(e => new GraphEdge(e.Id, e.From, e.To, e.W)));
        return copy;
    }

    // ---------- имена и вершины ----------

    /// <summary>Следующее «числовое» имя: максимальный числовой номер среди вершин + 1.</summary>
    public string NextNodeName()
    {
        int max = 0;
        foreach (var n in Nodes)
        {
            string trimmed = n.Name.Trim();
            if (int.TryParse(trimmed, out int v) && v.ToString() == trimmed && v > max)
                max = v;
        }
        return (max + 1).ToString();
    }

    /// <summary>Проверка имени вершины: непустое, до 12 символов, уникальное. Null — всё хорошо.</summary>
    public string? ValidateNodeName(string? name, int? exceptId)
    {
        string nm = (name ?? string.Empty).Trim();
        if (nm.Length == 0)
            return "Имя вершины не может быть пустым.";
        if (nm.Length > MaxNameLength)
            return $"Имя вершины слишком длинное — максимум {MaxNameLength} символов.";
        if (Nodes.Any(n => n.Name == nm && n.Id != exceptId))
            return $"Вершина с именем «{nm}» уже есть — имена должны различаться.";
        return null;
    }

    /// <summary>Добавить вершину (name = null — подобрать свободный номер). Координаты подрезаются к полю.</summary>
    public GraphNode AddNode(string? name, double x, double y)
    {
        if (Nodes.Count >= MaxNodes)
            throw new GraphFormatException($"Слишком много вершин — максимум {MaxNodes}.");
        string nm = name is null ? NextNodeName() : name;
        string? error = ValidateNodeName(nm, null);
        if (error != null)
            throw new GraphFormatException(error);
        var node = new GraphNode(SeqNode++, nm.Trim(), Clamp(x, 45, 955), Clamp(y, 45, 575));
        Nodes.Add(node);
        return node;
    }

    /// <summary>Переименовать вершину.</summary>
    public string RenameNode(int id, string? name)
    {
        var node = NodeById(id) ?? throw new GraphFormatException("Вершина не найдена.");
        string? error = ValidateNodeName(name, id);
        if (error != null)
            throw new GraphFormatException(error);
        string nm = name!.Trim();
        if (nm == node.Name)
            return "";
        node.Name = nm;
        return $"Вершина переименована в «{nm}»";
    }

    /// <summary>Координата внутри поля (с полем под курсор перетаскивания).</summary>
    public static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));

    // ---------- рёбра ----------

    /// <summary>Добавить ребро. Ошибки: петля, дубликат, вес.</summary>
    public GraphEdge AddEdge(int fromId, int toId, int w = 1)
    {
        if (fromId == toId)
            throw new GraphFormatException("Петля (ребро из вершины в неё же) не поддерживается.");
        var a = NodeById(fromId);
        var b = NodeById(toId);
        if (a == null || b == null)
            throw new GraphFormatException("Ребро ссылается на несуществующую вершину.");
        if (!Directed && fromId > toId)
            (fromId, toId) = (toId, fromId); // неориентированные пары храним одинаково
        if (Edges.Any(e =>
                (e.From == fromId && e.To == toId) || (!Directed && e.From == toId && e.To == fromId)))
            throw new GraphFormatException(
                $"Ребро {a.Name}{(Directed ? " → " : " — ")}{b.Name} уже есть: между двумя вершинами может быть только одно ребро.");
        if (w < 1 || w > MaxWeight)
            throw new GraphFormatException($"Вес ребра — целое число от 1 до {MaxWeight}.");
        var edge = new GraphEdge(SeqEdge++, fromId, toId, w);
        Edges.Add(edge);
        return edge;
    }

    /// <summary>Изменить вес ребра.</summary>
    public string SetWeight(int id, int w)
    {
        var edge = EdgeById(id) ?? throw new GraphFormatException("Ребро не найдено.");
        if (w < 1 || w > MaxWeight)
            throw new GraphFormatException($"Вес ребра — целое число от 1 до {MaxWeight} (0 в матрице смежности значит «ребра нет»).");
        if (w == edge.W)
            return "";
        edge.W = w;
        return $"Вес ребра изменён на {w}";
    }

    /// <summary>Развернуть направление ребра (только для ориентированного графа).</summary>
    public string FlipEdge(int id)
    {
        var edge = EdgeById(id) ?? throw new GraphFormatException("Ребро не найдено.");
        if (!Directed)
            throw new GraphFormatException("В неориентированном графе разворачивать нечего — направление не учитывается.");
        (edge.From, edge.To) = (edge.To, edge.From);
        return "Направление ребра развёрнуто";
    }

    /// <summary>Сменить тип графа. В неориентированный нельзя, если есть встречные рёбра.</summary>
    public string SetDirected(bool directed)
    {
        if (Directed == directed)
            return "";
        if (!directed)
        {
            var names = new List<string>();
            var seen = new HashSet<string>();
            foreach (var e in Edges)
            {
                if (Edges.Any(x => x.From == e.To && x.To == e.From))
                {
                    string a = NodeById(e.From)!.Name;
                    string b = NodeById(e.To)!.Name;
                    string key = string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
                    if (seen.Add(key))
                        names.Add(a + "→" + b + " и " + b + "→" + a);
                }
            }
            if (names.Count > 0)
                throw new GraphFormatException(
                    "Нельзя: между " + string.Join("; ", names) +
                    " есть встречные рёбра — в неориентированном графе останется одно. Удали лишние и попробуй снова.");
        }
        Directed = directed;
        return directed
            ? "Граф теперь ориентированный: стрелки показывают направление рёбер"
            : "Граф теперь неориентированный: направление рёбер не учитывается";
    }

    /// <summary>Очистить граф (тип графа сохраняется).</summary>
    public string Clear()
    {
        Nodes.Clear();
        Edges.Clear();
        SeqNode = 1;
        SeqEdge = 1;
        return "Граф очищен";
    }

    // ---------- достижимость ----------

    /// <summary>Достижимые вершины из start: в ориентированном графе — по стрелкам,
    /// в неориентированном — по рёбрам в обе стороны.</summary>
    public HashSet<int> Reachable(int startId)
    {
        var res = new HashSet<int>();
        if (NodeById(startId) == null)
            return res;
        res.Add(startId);
        var stack = new Stack<int>();
        stack.Push(startId);
        while (stack.Count > 0)
        {
            int u = stack.Pop();
            foreach (var e in Edges)
            {
                int? v = Directed ? (e.From == u ? e.To : null)
                                  : (e.From == u ? e.To : (e.To == u ? e.From : null));
                if (v.HasValue && res.Add(v.Value))
                    stack.Push(v.Value);
            }
        }
        return res;
    }

    /// <summary>«Слабая» достижимость (стрелки игнорируются) — для поиска отрезанных частей.</summary>
    public HashSet<int> WeakReach(int startId)
    {
        var res = new HashSet<int>();
        if (NodeById(startId) == null)
            return res;
        res.Add(startId);
        var stack = new Stack<int>();
        stack.Push(startId);
        while (stack.Count > 0)
        {
            int u = stack.Pop();
            foreach (var e in Edges)
            {
                int? v = e.From == u ? e.To : (e.To == u ? e.From : null);
                if (v.HasValue && res.Add(v.Value))
                    stack.Push(v.Value);
            }
        }
        return res;
    }

    // ---------- удаление: два режима ----------

    /// <summary>Удалить вершину (только её и её рёбра).</summary>
    public DeleteOutcome DeleteNodeOnly(int id)
    {
        if (NodeById(id) == null)
            throw new GraphFormatException("Вершина не найдена.");
        var removedEdges = Edges.Where(e => e.From == id || e.To == id).Select(e => e.Id).ToList();
        Edges.RemoveAll(e => e.From == id || e.To == id);
        Nodes.RemoveAll(n => n.Id == id);
        return new DeleteOutcome([id], removedEdges);
    }

    /// <summary>Часть, «висящая» на вершине: достижимая из неё, но недостижимая от корня без неё.
    /// Если удаляемая вершина — сам корень, «висящей» считается вся её компонента.</summary>
    public List<int> CascadePreviewNode(int id, int? rootId)
    {
        if (NodeById(id) == null)
            return [];
        var without = CopyWithoutNode(id);
        var baseSet = Directed ? Reachable(id) : WeakReach(id);
        HashSet<int> keep = rootId.HasValue && without.NodeById(rootId.Value) != null
            ? (Directed ? without.Reachable(rootId.Value) : without.WeakReach(rootId.Value))
            : [];
        return baseSet.Where(y => y != id && !keep.Contains(y)).ToList();
    }

    /// <summary>Удалить вершину вместе с «висящей» на ней частью графа.</summary>
    public DeleteOutcome DeleteNodeCascade(int id, int? rootId)
    {
        var doomed = CascadePreviewNode(id, rootId);
        var removedNodes = new List<int> { id }.Concat(doomed).ToList();
        var set = new HashSet<int>(removedNodes);
        var removedEdges = Edges.Where(e => set.Contains(e.From) || set.Contains(e.To))
            .Select(e => e.Id).ToList();
        Edges.RemoveAll(e => set.Contains(e.From) || set.Contains(e.To));
        Nodes.RemoveAll(n => set.Contains(n.Id));
        return new DeleteOutcome(removedNodes, removedEdges);
    }

    /// <summary>Удалить ребро (только само ребро).</summary>
    public DeleteOutcome DeleteEdgeOnly(int id)
    {
        if (EdgeById(id) == null)
            throw new GraphFormatException("Ребро не найдено.");
        Edges.RemoveAll(e => e.Id == id);
        return new DeleteOutcome([], [id]);
    }

    /// <summary>Часть, которая «висит» на ребре: достижимая из его конца (v), но
    /// теряющая связь с корнем после удаления ребра.</summary>
    public List<int> CascadePreviewEdge(int id, int? rootId)
    {
        var edge = EdgeById(id);
        if (edge == null)
            return [];
        var without = CopyWithoutEdge(id);
        var baseSet = Directed ? without.Reachable(edge.To) : without.WeakReach(edge.To);
        HashSet<int> keep = rootId.HasValue && without.NodeById(rootId.Value) != null
            ? (Directed ? without.Reachable(rootId.Value) : without.WeakReach(rootId.Value))
            : [];
        return baseSet.Where(y => !keep.Contains(y)).ToList();
    }

    /// <summary>Удалить ребро вместе с «висящей» на нём частью графа.</summary>
    public DeleteOutcome DeleteEdgeCascade(int id, int? rootId)
    {
        var doomed = CascadePreviewEdge(id, rootId);
        var set = new HashSet<int>(doomed);
        var removedEdges = Edges.Where(e => e.Id == id || set.Contains(e.From) || set.Contains(e.To))
            .Select(e => e.Id).ToList();
        Edges.RemoveAll(e => e.Id == id || set.Contains(e.From) || set.Contains(e.To));
        Nodes.RemoveAll(n => set.Contains(n.Id));
        return new DeleteOutcome(doomed, removedEdges);
    }

    // ---------- сообщения для интерфейса ----------

    /// <summary>Текст для тоста после удаления (как в редакторе): перечисляем вершины по именам.</summary>
    public static string DeleteMessage(DeleteOutcome outcome, Func<int, string?> nameOf)
    {
        var names = outcome.NodeIds.Select(nameOf).Where(nm => !string.IsNullOrEmpty(nm)).ToList();
        if (names.Count > 0)
            return "Удалены вершины: " + string.Join(", ", names) +
                   (outcome.EdgeIds.Count > 0 ? " · рёбер: " + outcome.EdgeIds.Count : "");
        return "Ребро удалено" + (outcome.EdgeIds.Count > 1 ? " (всего рёбер: " + outcome.EdgeIds.Count + ")" : "");
    }

    // ---------- соседи ----------

    /// <summary>Соседи вершины в порядке следования вершин в графе: (вершина, ребро).</summary>
    public List<(GraphNode Node, GraphEdge Edge)> NeighborsOf(int id)
    {
        var order = new Dictionary<int, int>();
        for (int i = 0; i < Nodes.Count; i++)
            order[Nodes[i].Id] = i;
        var res = new List<(GraphNode Node, GraphEdge Edge)>();
        foreach (var e in Edges)
        {
            int? nbr = Directed ? (e.From == id ? e.To : null)
                                : (e.From == id ? e.To : (e.To == id ? e.From : null));
            if (nbr.HasValue)
            {
                var node = NodeById(nbr.Value)!;
                res.Add((node, e));
            }
        }
        res.Sort((a, b) => order[a.Node.Id].CompareTo(order[b.Node.Id]));
        return res;
    }
}
