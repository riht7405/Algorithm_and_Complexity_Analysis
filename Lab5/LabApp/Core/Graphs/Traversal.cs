namespace LabApp.Core.Graphs;

/// <summary>Один шаг обхода: полный снимок состояния, поэтому «Назад» и переход по клику работают одинаково.
/// TreeWeight — суммарный вес пройденных рёбер (рёбер дерева обхода) на момент шага.</summary>
public sealed record TraversalStep(
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    IReadOnlyList<int> Agenda,
    IReadOnlyList<int> Visited,
    IReadOnlyList<int> Order,
    IReadOnlyList<int> TreeEdges,
    int TreeWeight = 0);

/// <summary>
/// Построение пошаговой трассировки обхода взвешенного графа в ширину (BFS)
/// и в глубину (DFS). Каждый шаг содержит полный снимок состояния: очередь/стек,
/// посещённые вершины, порядок обхода и рёбра дерева обхода. В итоговом шаге
/// («done») указывается суммарный вес пройденных рёбер — тех, по которым обход
/// перешёл в новую вершину; просмотренные-и-пропущенные рёбра в сумму не входят.
/// </summary>
public static class Traversal
{
    /// <summary>Суммарный вес рёбер дерева обхода: по каждому ид из списка берём вес ребра.</summary>
    private static int TreeWeight(GraphState g, List<int> tree) => tree.Sum(id => g.EdgeById(id)?.W ?? 0);
    /// <summary>Обход в ширину: очередь, соседи рассматриваются в порядке вершин в графе.
    /// Если после обхода остались непосещённые вершины — обход продолжается с них (новая компонента).</summary>
    public static List<TraversalStep> BuildBfsSteps(GraphState g, int startId)
    {
        if (g.Nodes.Count == 0)
            throw new GraphFormatException("Граф пуст — добавьте вершины.");
        if (g.NodeById(startId) == null)
            throw new GraphFormatException("Стартовая вершина не найдена.");

        var steps = new List<TraversalStep>();
        var visited = new List<int>();
        var visitedSet = new HashSet<int>();
        var queue = new Queue<int>();
        var order = new List<int>();
        var tree = new List<int>();
        string Name(int id) => g.NodeById(id)!.Name;

        void Snapshot(string kind, string text, int? curId = null, int? activeEdgeId = null, string? edgeKind = null) =>
            steps.Add(new TraversalStep(kind, text, curId, activeEdgeId, edgeKind,
                queue.ToList(), visited.ToList(), order.ToList(), tree.ToList(), TreeWeight(g, tree)));

        void MarkVisited(int id)
        {
            visitedSet.Add(id);
            visited.Add(id);
        }

        MarkVisited(startId);
        queue.Enqueue(startId);
        order.Add(startId);
        Snapshot("start", $"Старт — вершина {Name(startId)}. Помечаем её посещённой и ставим в очередь.", startId);

        int guard = 0;
        while (queue.Count > 0)
        {
            if (++guard > 5000) break;
            int u = queue.Dequeue();
            Snapshot("dequeue",
                "Достаём из очереди вершину " + Name(u) +
                (queue.Count > 0 ? " (в очереди ещё: " + string.Join(", ", queue.Select(Name)) + ")." : "."), u);
            foreach (var (node, edge) in g.NeighborsOf(u))
            {
                if (!visitedSet.Contains(node.Id))
                {
                    MarkVisited(node.Id);
                    queue.Enqueue(node.Id);
                    order.Add(node.Id);
                    tree.Add(edge.Id);
                    Snapshot("enqueue",
                        $"Сосед {node.Name} (ребро весом {edge.W}) ещё не посещён — идём по ребру и ставим в очередь.",
                        u, edge.Id, "tree");
                }
                else
                {
                    Snapshot("skip",
                        $"Сосед {node.Name} (ребро весом {edge.W}) уже посещён — пропускаем ребро.",
                        u, edge.Id, "skip");
                }
            }
            if (queue.Count == 0)
            {
                int z = g.Nodes.Select(n => n.Id).FirstOrDefault(id => !visitedSet.Contains(id), 0);
                if (z != 0)
                {
                    MarkVisited(z);
                    queue.Enqueue(z);
                    order.Add(z);
                    Snapshot("restart",
                        $"Очередь пуста, но остались непосещённые вершины — продолжаем обход с вершины {Name(z)} (новая компонента связности).",
                        z);
                }
            }
        }

        Snapshot("done",
            "Обход в ширину завершён. Порядок обхода: " + string.Join(" → ", order.Select(Name)) +
            $". Пройдено рёбер: {tree.Count}, суммарный вес пройденных рёбер — {TreeWeight(g, tree)} " +
            "(по ребру считаем каждый переход в новую вершину; просмотренные-и-пропущенные рёбра в сумму не входят).");
        return steps;
    }

    /// <summary>Обход в глубину: стек, углубляемся в первого непосещённого соседа,
    /// иначе снимаем вершину со стека. Отдельные компоненты обходятся по очереди.</summary>
    public static List<TraversalStep> BuildDfsSteps(GraphState g, int startId)
    {
        if (g.Nodes.Count == 0)
            throw new GraphFormatException("Граф пуст — добавьте вершины.");
        if (g.NodeById(startId) == null)
            throw new GraphFormatException("Стартовая вершина не найдена.");

        var steps = new List<TraversalStep>();
        var visited = new List<int>();
        var visitedSet = new HashSet<int>();
        var stack = new List<int>(); // вершина стека — последний элемент
        var order = new List<int>();
        var tree = new List<int>();
        string Name(int id) => g.NodeById(id)!.Name;

        void Snapshot(string kind, string text, int? curId = null, int? activeEdgeId = null, string? edgeKind = null) =>
            steps.Add(new TraversalStep(kind, text, curId, activeEdgeId, edgeKind,
                stack.ToList(), visited.ToList(), order.ToList(), tree.ToList(), TreeWeight(g, tree)));

        void Visit(int id, GraphEdge? viaEdge, string? fromName)
        {
            visitedSet.Add(id);
            visited.Add(id);
            stack.Add(id);
            order.Add(id);
            if (viaEdge != null)
                tree.Add(viaEdge.Id);
            Snapshot("push",
                viaEdge != null
                    ? $"Из {fromName} идём в соседнюю {Name(id)} (ребро весом {viaEdge.W}) — она не посещена, углубляемся."
                    : $"Старт — вершина {Name(id)}. Помечаем её посещённой.",
                id, viaEdge?.Id, viaEdge != null ? "tree" : null);
        }

        int guard = 0;
        int first = startId;
        while (true)
        {
            if (++guard > 5000) break;
            if (!visitedSet.Contains(first))
                Visit(first, null, null);

            // Обрабатываем текущую компоненту, пока стек не опустеет
            while (stack.Count > 0)
            {
                int top = stack[^1];
                bool acted = false;
                foreach (var (node, edge) in g.NeighborsOf(top))
                {
                    if (!visitedSet.Contains(node.Id))
                    {
                        Visit(node.Id, edge, Name(top));
                        acted = true;
                        break;
                    }
                    Snapshot("skip",
                        $"Из {Name(top)}: сосед {node.Name} (ребро весом {edge.W}) уже посещён — пропускаем ребро.",
                        top, edge.Id, "skip");
                }
                if (acted) continue;
                stack.RemoveAt(stack.Count - 1);
                Snapshot("pop",
                    $"Из {Name(top)} все соседи рассмотрены — снимаем её со стека и возвращаемся" +
                    (stack.Count > 0 ? " к вершине " + Name(stack[^1]) + "." : " (стек пуст)."),
                    stack.Count > 0 ? stack[^1] : null);
            }

            int restId = g.Nodes.Select(n => n.Id).FirstOrDefault(id => !visitedSet.Contains(id), 0);
            if (restId != 0)
            {
                first = restId;
                Snapshot("restart",
                    $"Компонента обойдена, но остались непосещённые вершины — продолжаем обход с вершины {Name(first)} (новая компонента связности).");
                continue;
            }
            break;
        }

        Snapshot("done",
            "Обход в глубину завершён. Порядок обхода: " + string.Join(" → ", order.Select(Name)) +
            $". Пройдено рёбер: {tree.Count}, суммарный вес пройденных рёбер — {TreeWeight(g, tree)} " +
            "(по ребру считаем каждый переход в новую вершину; просмотренные-и-пропущенные рёбра в сумму не входят).");
        return steps;
    }
}
