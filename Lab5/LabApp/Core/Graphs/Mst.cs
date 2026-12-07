namespace LabApp.Core.Graphs;

/// <summary>
/// Один шаг построения минимального остовного дерева — полный снимок состояния:
/// вершины в дереве, рёбра дерева, рёбра-кандидаты (отсортированы по весу — первое
/// и есть «самое дешёвое»), отброшенные рёбра, суммарный вес. Полный снимок делает
/// равноправными «Шаг», «Назад» и переход по клику на любой шаг списка.
/// </summary>
public sealed record MstStep(
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    IReadOnlyList<int> InTree,
    IReadOnlyList<int> TreeEdges,
    IReadOnlyList<int> Candidates,
    IReadOnlyList<int> Rejected,
    int TotalWeight,
    int Phase);

/// <summary>
/// Пошаговая трассировка построения минимального остовного дерева двумя алгоритмами:
/// Прима (растим дерево от стартовой вершины, каждый раз берём самое дешёвое ребро,
/// ведущее из дерева наружу) и Краскала (сортируем все рёбра по весу и берём их по
/// возрастанию, если концы лежат в разных компонентах). Оба алгоритма жадные и дают
/// одинаковый суммарный вес; направление рёбер ориентированного графа игнорируется —
/// остовное дерево определено для неориентированного графа.
/// </summary>
public static class Mst
{
    /// <summary>Построить трассировку: algo = «prim» или «kruskal».</summary>
    public static List<MstStep> BuildSteps(GraphState g, string algo, int startId)
    {
        var steps = algo == "kruskal"
            ? BuildKruskalSteps(g)
            : BuildPrimSteps(g, startId);
        return steps;
    }

    /// <summary>Итоговое дерево без трассировки: рёбра и суммарный вес (для сохранения в файл).</summary>
    public static (List<int> EdgeIds, int Total) BuildFinal(GraphState g, string algo, int startId)
    {
        var steps = BuildSteps(g, algo, startId);
        return (steps[^1].TreeEdges.ToList(), steps[^1].TotalWeight);
    }

    /// <summary>Имя ребра для текстов шагов: A—B (направление не учитывается).</summary>
    private static string EdgeName(GraphState g, GraphEdge e) =>
        g.NodeById(e.From)!.Name + "—" + g.NodeById(e.To)!.Name;

    /// <summary>Соседи вершины без учёта направления рёбер — в порядке следования рёбер в графе.</summary>
    private static List<(GraphNode Node, GraphEdge Edge)> UndirectedNeighbors(GraphState g, int id)
    {
        var res = new List<(GraphNode, GraphEdge)>();
        foreach (var e in g.Edges)
        {
            int? other = e.From == id ? e.To : (e.To == id ? e.From : null);
            if (other.HasValue)
                res.Add((g.NodeById(other.Value)!, e));
        }
        return res;
    }

    /// <summary>Все рёбра, отсортированные по (вес, порядок в графе) — жадный порядок обоих алгоритмов.</summary>
    private static List<GraphEdge> SortedEdges(GraphState g)
    {
        var order = new Dictionary<int, int>();
        for (int i = 0; i < g.Edges.Count; i++)
            order[g.Edges[i].Id] = i;
        var sorted = g.Edges.ToList();
        sorted.Sort((a, b) =>
        {
            int byW = a.W.CompareTo(b.W);
            return byW != 0 ? byW : order[a.Id].CompareTo(order[b.Id]);
        });
        return sorted;
    }

    /// <summary>Кандидаты в снимок: отсортированный список Id рёбер.</summary>
    private static List<int> CandidateIds(GraphState g, IEnumerable<GraphEdge> frontier) =>
        SortedEdges(g).Where(e => frontier.Contains(e)).Select(e => e.Id).ToList();

    private static string DirectedNote(GraphState g) => g.Directed
        ? " Граф ориентированный, но остовное дерево определено для неориентированного графа — направления стрелок игнорируются."
        : string.Empty;

    /// <summary>«ребро / ребра / рёбер» по-русски: 1 ребро, 2–4 ребра, 5 и больше, 0 — рёбер.</summary>
    private static string EdgesWord(int n)
    {
        if (n == 1) return "ребро";
        int d10 = n % 10, d100 = n % 100;
        return d10 >= 2 && d10 <= 4 && (d100 < 12 || d100 > 14) ? "ребра" : "рёбер";
    }

    // ==================== Алгоритм Прима ====================

    /// <summary>Алгоритм Прима: дерево растёт от стартовой вершины; кандидаты лежат в «ленивой»
    /// очереди с приоритетом — на каждом шаге из неё извлекается самое дешёвое ребро (при равном
    /// весе — раньше добавленное в граф). Если оба конца извлечённого ребра уже в дереве, ребро
    /// отбрасывается отдельным шагом (дало бы цикл); иначе его конец пришивается к дереву, а его
    /// рёбра попадают в очередь. Вершины, до которых нельзя дойти, образуют отдельные компоненты —
    /// для каждой строится своё дерево (лес).</summary>
    public static List<MstStep> BuildPrimSteps(GraphState g, int startId)
    {
        if (g.Nodes.Count == 0)
            throw new GraphFormatException("Граф пуст — добавьте вершины.");
        if (g.NodeById(startId) == null)
            throw new GraphFormatException("Стартовая вершина не найдена.");

        string Name(int id) => g.NodeById(id)!.Name;
        var steps = new List<MstStep>();
        var inTree = new List<int>();
        var inTreeSet = new HashSet<int>();
        var tree = new List<int>();
        var rejected = new List<int>();
        var frontier = new List<GraphEdge>();   // рёбра-кандидаты: одно из концов в дереве
        int total = 0;
        int phase = 1;

        void Snap(string kind, string text, int? cur = null, int? edge = null, string? edgeKind = null) =>
            steps.Add(new MstStep(kind, text, cur, edge, edgeKind,
                inTree.ToList(), tree.ToList(), CandidateIds(g, frontier), rejected.ToList(), total, phase));

        void AddFrontierEdges(GraphNode node)
        {
            // «Ленивая» очередь кандидатов: в неё попадает каждое ребро вершины, которого
            // там ещё нет, и лежит оно там до своего хода. Если позже второй конец ребра
            // тоже окажется в дереве, ребро остаётся в очереди — его отбросит отдельный
            // шаг (kind = "skip") строго в порядке веса, когда очередь до него дойдёт.
            foreach (var (_, e) in UndirectedNeighbors(g, node.Id))
                if (frontier.All(f => f.Id != e.Id))
                    frontier.Add(e);
        }

        void AddNodeToTree(int id, GraphEdge? viaEdge)
        {
            inTreeSet.Add(id);
            inTree.Add(id);
            AddFrontierEdges(g.NodeById(id)!);
            if (viaEdge != null)
            {
                tree.Add(viaEdge.Id);
                // Ребро, которым вершина пришита к дереву, уже потрачено — даже если
                // AddFrontierEdges снова положил его в очередь, оно обратно не возвращается.
                frontier.RemoveAll(f => f.Id == viaEdge.Id);
                total += viaEdge.W;
            }
        }

        AddNodeToTree(startId, null);
        Snap("start",
            $"Старт — вершина {Name(startId)}. Дерево начинается с одной вершины; кандидатами становятся " +
            (frontier.Count > 0
                ? "все рёбра, выходящие из дерева: " + string.Join(", ", frontier.Select(e => $"{EdgeName(g, e)} ({e.W})")) + "."
                : "рёбра, выходящие из дерева, — у вершины их нет.") +
            " Дальше каждый шаг: берём самое дешёвое ребро среди кандидатов и добавляем его конец к дереву." +
            DirectedNote(g),
            startId);

        int guard = 0;
        // Цикл идёт, пока есть что разбирать: непокрытые вершины или нерассмотренные
        // кандидаты. Когда вершины все в дереве, остаток очереди доопустошается шагами
        // «skip» — каждое оставшееся ребро получает свой отказ «дало бы цикл».
        while (inTree.Count < g.Nodes.Count || frontier.Count > 0)
        {
            if (++guard > 5000) break;

            if (frontier.Count == 0)
            {
                if (inTree.Count >= g.Nodes.Count) break; // всё построено и разобрано
                // Компонента покрыта — продолжаем с новой компоненты связности.
                int z = g.Nodes.Select(n => n.Id).First(id => !inTreeSet.Contains(id));
                phase++;
                AddNodeToTree(z, null);
                Snap("restart",
                    $"Кандидатов больше нет — дерево покрывает всю свою компоненту. Остались вершины вне дерева — " +
                    "это новая компонента связности, для неё строится отдельное дерево. Начинаем его с вершины " + Name(z) + ".",
                    z);
                continue;
            }

            // Жадный выбор: извлекаем из очереди самое дешёвое ребро (при равном весе —
            // раньше добавленное в граф) и разбираем его отдельным шагом трассировки.
            var best = SortedEdges(g).First(e => frontier.Contains(e));
            frontier.RemoveAll(f => f.Id == best.Id);

            if (inTreeSet.Contains(best.From) && inTreeSet.Contains(best.To))
            {
                // Оба конца ребра уже в дереве — ребро «устарело»: оно дало бы цикл.
                // Состав дерева на этом шаге не меняется, ребро помечается отброшенным.
                rejected.Add(best.Id);
                Snap("skip",
                    $"Очередной кандидат — ребро {EdgeName(g, best)} (вес {best.W}): оба его конца уже стоят " +
                    "в дереве, такое ребро дало бы цикл, для остовного дерева оно не годится. " +
                    "Отбрасываем его (красный пунктир).",
                    null, best.Id, "skip");
                continue;
            }

            int v = inTreeSet.Contains(best.From) ? best.To : best.From;
            AddNodeToTree(v, best);
            Snap("accept",
                $"Самое дешёвое ребро среди кандидатов — {EdgeName(g, best)} (вес {best.W}). " +
                $"Вершина {Name(v)} ещё не в дереве, поэтому добавляем ребро и вершину в дерево. " +
                $"Вес дерева: {total}.",
                v, best.Id, "tree");
        }

        string finalText = phase == 1
            ? $"Готово! Минимальное остовное дерево построено: {tree.Count} {EdgesWord(tree.Count)}, " +
              $"суммарный вес {total}. " +
              (g.Nodes.Count == 1
                  ? "Дерево состоит из единственной вершины графа — рёбер ему не нужно."
                  : $"Дерево покрывает все {g.Nodes.Count} вершин графа: каждое ребро в нём — самое дешёвое " +
                    "из рёбер, соединяющих дерево с остальными вершинами (жадный выбор алгоритма Прима).")
            : $"Готово! Граф несвязный — вместо одного дерева получился минимальный остовный лес из {phase} деревьев: " +
              $"{tree.Count} {EdgesWord(tree.Count)}, суммарный вес {total}. Единое остовное дерево существует только для связного графа.";
        Snap("done", finalText);
        return steps;
    }

    // ==================== Алгоритм Краскала ====================

    /// <summary>Алгоритм Краскала: все рёбра сортируются по весу; ребро берётся в дерево,
    /// если его концы лежат в разных компонентах (система непересекающихся множеств),
    /// иначе — отбрасывается как образующее цикл.</summary>
    public static List<MstStep> BuildKruskalSteps(GraphState g)
    {
        if (g.Nodes.Count == 0)
            throw new GraphFormatException("Граф пуст — добавьте вершины.");

        string Name(int id) => g.NodeById(id)!.Name;
        var steps = new List<MstStep>();
        var inTree = new List<int>();
        var tree = new List<int>();
        var rejected = new List<int>();
        int total = 0;
        int phase = 1;

        var sorted = SortedEdges(g);
        var remaining = sorted.ToList();

        // Система непересекающихся множеств: каждая компонента — множество вершин.
        var comp = new Dictionary<int, HashSet<int>>();
        foreach (var n in g.Nodes)
            comp[n.Id] = [n.Id];

        void Snap(string kind, string text, int? cur = null, int? edge = null, string? edgeKind = null) =>
            steps.Add(new MstStep(kind, text, cur, edge, edgeKind,
                inTree.ToList(), tree.ToList(), remaining.Select(e => e.Id).ToList(), rejected.ToList(), total, phase));

        Snap("start",
            $"Алгоритм Краскала: сортируем все {g.Edges.Count} рёбер по весу и смотрим их по возрастанию — " +
            "от самых дешёвых к самым дорогим. Ребро попадает в дерево, если его концы лежат в разных " +
            "компонентах связности; если оба конца уже в одной — ребро отбрасывается (оно дало бы цикл)." +
            DirectedNote(g));

        int guard = 0;
        foreach (var e in sorted)
        {
            if (++guard > 5000) break;
            remaining.Remove(e);
            var setFrom = comp[e.From];
            var setTo = comp[e.To];

            if (ReferenceEquals(setFrom, setTo))
            {
                rejected.Add(e.Id);
                Snap("skip",
                    $"Ребро {EdgeName(g, e)} (вес {e.W}): вершины {Name(e.From)} и {Name(e.To)} уже лежат " +
                    "в одной компоненте — это ребро образовало бы цикл. Пропускаем его.",
                    null, e.Id, "skip");
                continue;
            }

            // Объединяем компоненты: меньшую вливаем в большую.
            if (setFrom.Count < setTo.Count)
                (setFrom, setTo) = (setTo, setFrom);
            setFrom.UnionWith(setTo);
            foreach (var id in setTo)
                comp[id] = setFrom;

            tree.Add(e.Id);
            total += e.W;
            if (!inTree.Contains(e.From)) inTree.Add(e.From);
            if (!inTree.Contains(e.To)) inTree.Add(e.To);

            string compText = setFrom.Count <= 8
                ? " Теперь одна компонента: " + string.Join(", ", setFrom.Select(Name)) + "."
                : $" Объединились {setFrom.Count} вершин.";
            Snap("accept",
                $"Ребро {EdgeName(g, e)} (вес {e.W}): концы лежат в разных компонентах — берём его в дерево " +
                $"и объединяем компоненты.{compText} Вес дерева: {total}.",
                null, e.Id, "tree");
        }

        int components = comp.Values.Distinct().Count();
        string doneText = components == 1
            ? $"Готово! Минимальное остовное дерево построено: {tree.Count} {EdgesWord(tree.Count)}, " +
              $"суммарный вес {total}. Дерево покрывает все {g.Nodes.Count} вершин графа: " +
              "рёбра рассматривались по возрастанию веса, и каждое дешёвое ребро без цикла попало в дерево — " +
              "жадный выбор алгоритма Краскала гарантирует минимальность."
            : $"Готово! Граф несвязный — вместо одного дерева получился минимальный остовный лес из {components} деревьев: " +
              $"{tree.Count} {EdgesWord(tree.Count)}, суммарный вес {total}. Единое остовное дерево существует только для связного графа.";
        Snap("done", doneText);
        return steps;
    }
}
