namespace LabApp.Core.Graphs;

/// <summary>Известное расстояние до вершины на текущем шаге: дистанция от начальной вершины.</summary>
public sealed record SpDist(int NodeId, int Dist);

/// <summary>Предыдущая вершина на текущем известном пути: путь к NodeId проходит через PrevId
/// (null — сама начальная вершина, ей «предыдущей» нет).</summary>
public sealed record SpPrev(int NodeId, int? PrevId);

/// <summary>
/// Один шаг поиска кратчайшего пути — полный снимок состояния: известные расстояния
/// (по возрастанию), зафиксированные вершины, предыдущие вершины путей, рёбра дерева
/// кратчайших путей, рёбра, не улучшившие расстояния (взвешенный маршрут через них
/// оказался не лучше), текущий лучший путь к цели с его весом. Полный снимок делает
/// равноправными «Шаг», «Назад» и переход по клику на любой шаг списка.
/// </summary>
public sealed record SpStep(
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    IReadOnlyList<SpDist> Dists,
    IReadOnlyList<int> Settled,
    IReadOnlyList<SpPrev> Prevs,
    IReadOnlyList<int> TreeEdges,
    IReadOnlyList<int> Skipped,
    IReadOnlyList<int> PathNodes,
    IReadOnlyList<int> PathEdges,
    int? TotalCost);

/// <summary>
/// Пошаговая трассировка поиска кратчайшего пути между двумя вершинами взвешенного
/// графа — алгоритм Дейкстры. Вершины (начальная и конечная) выбирает пользователь.
/// На каждом шаге фиксируется ближайшая из вершин с известным расстоянием (меньше оно
/// стать уже не может — веса рёбер положительны) и её соседи пробуют улучшить свои
/// расстояния. Как только цель зафиксирована, путь найден; если вершины с известными
/// расстояниями кончились, а цель не достигнута — пути нет. В ориентированном графе
/// путь идёт строго по направлению стрелок, в неориентированном — по рёбрам в обе стороны.
/// </summary>
public static class ShortestPath
{
    /// <summary>Построить трассировку поиска кратчайшего пути из fromId в toId.</summary>
    public static List<SpStep> BuildSteps(GraphState g, int fromId, int toId)
    {
        if (g.Nodes.Count == 0)
            throw new GraphFormatException("Граф пуст — добавьте вершины.");
        if (g.NodeById(fromId) == null || g.NodeById(toId) == null)
            throw new GraphFormatException("Начальная или конечная вершина не найдена.");
        if (fromId == toId)
            throw new GraphFormatException(
                "Начальная и конечная вершины совпадают — путь вырождается в одну вершину длины 0. Выбери две разные вершины.");

        string Name(int id) => g.NodeById(id)!.Name;
        string EdgeName(GraphEdge e) => g.NodeById(e.From)!.Name + "—" + g.NodeById(e.To)!.Name;

        var steps = new List<SpStep>();
        var dist = new Dictionary<int, int>();            // известные расстояния от начальной вершины
        var prevEdge = new Dictionary<int, GraphEdge>();  // ребро, через которое расстояние вершины улучшилось последний раз
        var settled = new List<int>();                    // зафиксированные вершины, в порядке фиксации
        var settledSet = new HashSet<int>();
        var skipped = new List<int>();                    // рёбра, чей маршрут оказался не лучше известного

        // Снимок расстояний: по возрастанию дистанции, при равенстве — по порядку вершин в графе.
        List<SpDist> DistSnapshot() => dist
            .OrderBy(kv => kv.Value)
            .ThenBy(kv => g.NodeIndex(kv.Key))
            .Select(kv => new SpDist(kv.Key, kv.Value))
            .ToList();

        // Дерево кратчайших путей: по одному ребру на каждую вершину, чей путь известен
        // (сама начальная вершина ребра не имеет).
        List<int> TreeSnapshot() => prevEdge.Values.Select(e => e.Id).ToList();

        // Снимок «предыдущих вершин»: путь к каждой известной вершине проходит через её
        // предыдущую; у начальной вершины предыдущей нет (null).
        List<SpPrev> PrevSnapshot() => prevEdge
            .Select(kv =>
            {
                var e = kv.Value;
                int prevId = e.From == kv.Key ? e.To : e.From;
                return new SpPrev(kv.Key, prevId);
            })
            .Append(new SpPrev(fromId, (int?)null))
            .ToList();

        // Текущий лучший путь к цели: восстановление по цепочке «предыдущих» рёбер.
        // Для неориентированного графа ребро может храниться в любом направлении,
        // поэтому идём просто к другому концу ребра.
        (List<int> Nodes, List<int> Edges) PathSnapshot()
        {
            if (!dist.ContainsKey(toId))
                return ([], []);
            var nodesR = new List<int>();
            var edgesR = new List<int>();
            int cur = toId;
            int hops = 0;
            while (cur != fromId)
            {
                if (++hops > g.Nodes.Count + 1)
                    return ([], []); // защита от порчи данных — пустой путь вместо зацикливания
                if (!prevEdge.TryGetValue(cur, out var pe))
                    return ([], []);
                nodesR.Add(cur);
                edgesR.Add(pe.Id);
                cur = pe.From == cur ? pe.To : pe.From;
            }
            nodesR.Add(fromId);
            nodesR.Reverse();
            edgesR.Reverse();
            return (nodesR, edgesR);
        }

        void Snap(string kind, string text, int? cur = null, int? edge = null, string? edgeKind = null)
        {
            var (pn, pe) = PathSnapshot();
            steps.Add(new SpStep(kind, text, cur, edge, edgeKind,
                DistSnapshot(), settled.ToList(), PrevSnapshot(), TreeSnapshot(), skipped.ToList(), pn, pe,
                dist.TryGetValue(toId, out int tc) ? tc : null));
        }

        string DirectedNote() => g.Directed
            ? " Граф ориентированный: путь идёт строго по направлению стрелок."
            : string.Empty;

        dist[fromId] = 0;
        Snap("start",
            $"Старт — вершина {Name(fromId)}, цель — вершина {Name(toId)}. " +
            $"Расстояние до старта 0, до остальных вершин оно пока неизвестно (∞). " +
            "Дальше каждый шаг: среди вершин с известным расстоянием берём ближайшую и фиксируем её " +
            "расстояние — оно уже не уменьшится, потому что все веса рёбер положительны, — а затем " +
            "пробуем улучшить расстояния её соседей." + DirectedNote());

        int guard = 0;
        while (true)
        {
            if (++guard > 5000) break;

            // Ближайшая необработанная вершина с известным расстоянием
            // (при равенстве расстояния — стоящая раньше в списке вершин графа).
            int u = g.Nodes
                .Where(n => dist.ContainsKey(n.Id) && !settledSet.Contains(n.Id))
                .OrderBy(n => dist[n.Id])
                .ThenBy(n => g.NodeIndex(n.Id))
                .Select(n => n.Id)
                .FirstOrDefault(-1);

            if (u == -1)
            {
                // Известных расстояний больше нет, цель так и не встретилась — пути нет.
                string reached = settled.Count > 1
                    ? "достижимые вершины (" + string.Join(", ", settled.Select(Name)) + ") обработаны"
                    : "из старта не выходит ни одно достижимое ребро";
                Snap("unreachable",
                    $"Пути из {Name(fromId)} в {Name(toId)} нет: {reached}, а цель среди них не встретилась. " +
                    "Так бывает, когда вершины лежат в разных компонентах связности" +
                    (g.Directed ? " или все стрелки ведут в обратную сторону." : "."));
                return steps;
            }

            int du = dist[u];
            bool isTarget = u == toId;
            settled.Add(u);
            settledSet.Add(u);
            Snap("settle",
                $"Ближайшая из необработанных вершин — {Name(u)} (расстояние {du}). " +
                $"Фиксируем: кратчайшее расстояние до неё равно {du}" +
                (isTarget
                    ? $", и это цель — путь найден, осталось показать его."
                    : ", меньше оно уже не станет: любой другой путь входит в неё через вершину с не меньшим расстоянием, а веса рёбер положительны."),
                u);
            if (isTarget)
                break; // цель зафиксирована — её соседей улучшать бессмысленно

            foreach (var (node, edge) in g.NeighborsOf(u))
            {
                int nd = du + edge.W;
                bool known = dist.TryGetValue(node.Id, out int old);
                if (!known || nd < old)
                {
                    dist[node.Id] = nd;
                    prevEdge[node.Id] = edge;
                    Snap("relax",
                        $"Сосед {Name(node.Id)} (ребро {EdgeName(edge)} весом {edge.W}): расстояние через {Name(u)} — " +
                        $"{du} + {edge.W} = {nd} — " +
                        (known
                            ? $"это лучше прежнего ({old}). Обновляем расстояние до {nd} и запоминаем путь через {Name(u)}."
                            : $"а раньше расстояния не было (∞). Записываем расстояние {nd} и запоминаем путь через {Name(u)}."),
                        u, edge.Id, "tree");
                }
                else
                {
                    skipped.Add(edge.Id);
                    Snap("skip",
                        settledSet.Contains(node.Id)
                            ? $"Сосед {Name(node.Id)} уже зафиксирована (расстояние {old}): маршрут через {Name(u)} " +
                              $"дал бы {nd} — не лучше, ребро пропускаем."
                            : $"Сосед {Name(node.Id)} (ребро {EdgeName(edge)} весом {edge.W}): расстояние через {Name(u)} — " +
                              $"{du} + {edge.W} = {nd} — не лучше уже известного ({old}); расстояние остаётся {old}.",
                        u, edge.Id, "skip");
                }
            }
        }

        var (pathNodes, pathEdges) = PathSnapshot();
        Snap("done",
            $"Готово! Кратчайший путь из {Name(fromId)} в {Name(toId)}: " +
            string.Join(" → ", pathNodes.Select(Name)) +
            $". Суммарный вес — {dist[toId]}: расстояние зафиксировано в момент, когда {Name(toId)} " +
            "оказалась ближайшей необработанной вершиной, — короче пути в неё не существует.");
        return steps;
    }
}
