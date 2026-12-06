using LabApp.Core.Graphs;

namespace LabApp.Core.Networks;

/// <summary>Текущий поток по одному ребру (для снимка состояния).</summary>
public sealed record EdgeFlow(int EdgeId, int Flow);

/// <summary>Шаг увеличивающего пути: ребро и направление прохода (true — прямо по ребру, false — по обратному остаточному).</summary>
public sealed record PathHop(int EdgeId, bool Forward);

/// <summary>
/// Один шаг поиска максимального потока — полный снимок состояния: поток по каждому ребру,
/// очередь и посещённые вершины текущего BFS, найденный путь, рёбра разреза и общая величина
/// потока. Полный снимок делает равноправными «Шаг», «Назад» и переход по клику на любой шаг.
/// </summary>
public sealed record FlowStep(
    string Kind,
    string Text,
    int? CurId,
    int? ActiveEdgeId,
    string? EdgeKind,
    IReadOnlyList<int> Agenda,
    IReadOnlyList<int> Visited,
    IReadOnlyList<EdgeFlow> Flows,
    IReadOnlyList<PathHop> Path,
    IReadOnlyList<int> CutEdges,
    int FlowValue,
    int Phase);

/// <summary>
/// Пошаговая трассировка алгоритма Эдмондса–Карпа (Форд–Фалкерсон со кратчайшими
/// увеличивающими путями). Каждая фаза — BFS по остаточной сети: прямые рёбра с
/// остаточной пропускной способностью и обратные рёбра с потоком, который можно
/// уменьшить. Найденный путь увеличивается на его «узкое место»; когда сток больше
/// не достижим, алгоритм останавливается и показывает минимальный разрез.
/// </summary>
public static class MaxFlow
{
    public static List<FlowStep> BuildSteps(NetworkState net)
    {
        var g = net.Graph;
        if (g.Nodes.Count < 2)
            throw new GraphFormatException("Для поиска максимального потока нужно минимум 2 вершины — добавьте узлы в редакторе.");
        if (net.SourceId == 0 || g.NodeById(net.SourceId) == null)
            throw new GraphFormatException("Исток не назначен — выберите его в панели «Максимальный поток».");
        if (net.SinkId == 0 || g.NodeById(net.SinkId) == null)
            throw new GraphFormatException("Сток не назначен — выберите его в панели «Максимальный поток».");
        if (net.SourceId == net.SinkId)
            throw new GraphFormatException("Исток и сток совпадают — выберите разные вершины.");

        int s = net.SourceId, t = net.SinkId;
        string Name(int id) => g.NodeById(id)!.Name;

        var flow = new Dictionary<int, int>();
        foreach (var e in g.Edges)
            flow[e.Id] = 0;

        var steps = new List<FlowStep>();
        var visited = new List<int>();   // порядок посещения BFS (достижимая часть остаточной сети)
        var agenda = new List<int>();    // текущая очередь BFS
        var path = new List<PathHop>();  // путь последней фазы
        int total = 0;
        int phase = 0;
        int augmentations = 0;

        List<EdgeFlow> FlowsSnapshot() => flow.Select(kv => new EdgeFlow(kv.Key, kv.Value)).ToList();

        void Snap(string kind, string text, int? cur = null, int? activeEdge = null, string? edgeKind = null,
                  List<PathHop>? pathSnap = null, List<int>? cutSnap = null) =>
            steps.Add(new FlowStep(kind, text, cur, activeEdge, edgeKind,
                agenda.ToList(), visited.ToList(), FlowsSnapshot(),
                (pathSnap ?? path).ToList(), cutSnap ?? [], total, phase));

        Snap("start",
            $"Транспортная сеть: {g.Nodes.Count} узлов, {g.Edges.Count} рёбер. Исток — {Name(s)}, сток — {Name(t)}. " +
            "Начинаем с нулевого потока. Алгоритм Эдмондса–Карпа: пока сток достижим в остаточной сети, " +
            "ищем кратчайший увеличивающий путь (BFS) и продавливаем по нему поток.",
            cur: s);

        int guard = 0;
        while (true)
        {
            if (++guard > 5000) break;
            phase++;
            visited.Clear();
            agenda.Clear();
            path.Clear();
            var visitedSet = new HashSet<int>();
            var parent = new Dictionary<int, (int Prev, int EdgeId, bool Forward)>();

            void Visit(int id)
            {
                visitedSet.Add(id);
                visited.Add(id);
                agenda.Add(id);
            }

            Visit(s);
            Snap("phase", phase == 1
                ? $"Фаза 1: ищем кратчайший увеличивающий путь от {Name(s)} к {Name(t)} — BFS по остаточной сети. " +
                  "Прямые рёбра пропускают поток, если остался запас пропускной способности; по обратным рёбрам можно «вернуть» уже пущенный поток."
                : $"Фаза {phase}: снова ищем кратчайший увеличивающий путь в остаточной сети. Текущий поток — {total}.");

            bool reached = false;
            while (agenda.Count > 0 && !reached)
            {
                int u = agenda[0];
                agenda.RemoveAt(0);
                Snap("bfs-dequeue", "BFS: достаём из очереди " + Name(u) +
                    (agenda.Count > 0 ? " (в очереди ещё: " + string.Join(", ", agenda.Select(Name)) + ")." : " — очередь пуста."), u);

                foreach (var e in g.Edges)
                {
                    if (e.From != u && e.To != u) continue;
                    bool forward = e.From == u;
                    int v = forward ? e.To : e.From;
                    int residual = forward ? e.W - flow[e.Id] : flow[e.Id];
                    if (residual > 0)
                    {
                        if (!visitedSet.Contains(v))
                        {
                            parent[v] = (u, e.Id, forward);
                            Visit(v);
                            string via = forward
                                ? $"по ребру {Name(u)}→{Name(v)} — остаточная пропускная способность {residual} из {e.W}"
                                : $"по обратному остаточному ребру к {Name(v)}: по ребру {Name(v)}→{Name(u)} уже идёт поток {flow[e.Id]}, его можно уменьшить";
                            Snap("bfs-visit",
                                $"BFS: из {Name(u)} {via}. Переходим в {Name(v)}" +
                                (v == t ? " — это сток, путь найден!" : " — вершина не посещена."),
                                u, e.Id, "fwd");
                            if (v == t)
                            {
                                reached = true;
                                break;
                            }
                        }
                        else
                        {
                            Snap("bfs-skip",
                                $"BFS: из {Name(u)} можно пройти в {Name(v)}" +
                                (forward
                                    ? $" (остаточная пропускная способность {residual})"
                                    : $" (по ребру {Name(v)}→{Name(u)} идёт поток {flow[e.Id]} — обратное остаточное ребро)") +
                                ", но вершина уже посещена — путь через неё не будет короче.",
                                u, e.Id, "skip");
                        }
                    }
                    else
                    {
                        Snap("bfs-skip", forward
                            ? $"BFS: ребро {Name(u)}→{Name(v)} перегружено — поток {flow[e.Id]} из {e.W}, остаточная пропускная способность 0; в остаточной сети этого ребра нет."
                            : $"BFS: по ребру {Name(v)}→{Name(u)} поток не идёт ({flow[e.Id]} из {e.W}) — обратного остаточного ребра к {Name(v)} нет.",
                            u, e.Id, "skip");
                    }
                }
            }

            if (!reached)
            {
                var reachable = new HashSet<int>(visited);
                var cut = g.Edges.Where(e => reachable.Contains(e.From) && !reachable.Contains(e.To)).ToList();
                int cutSum = cut.Sum(e => e.W);
                agenda.Clear();
                Snap("blocked",
                    $"Очередь опустела, сток {Name(t)} так и не достигнут — в остаточной сети не осталось ни одного увеличивающего пути. Поток увеличить больше нельзя.");

                string cutText = cut.Count == 0
                    ? $"Из достижимой части ({string.Join(", ", visited.Select(Name))}) нет рёбер в остальную часть — сток недостижим, поэтому максимальный поток равен {total}."
                    : $"Минимальный разрез: рёбра {string.Join(", ", cut.Select(e => $"{Name(e.From)}→{Name(e.To)} ({flow[e.Id]}/{e.W})"))} — " +
                      $"суммарная пропускная способность {cutSum} равна величине потока (теорема о максимальном потоке и минимальном разрезе).";
                Snap("cut", cutText, cutSnap: cut.Select(e => e.Id).ToList());

                Snap("done",
                    $"Максимальный поток из {Name(s)} в {Name(t)} равен {total}. " +
                    (augmentations > 0
                        ? $"Он составлен из {augmentations} увеличивающих путей, каждый из которых был кратчайшим в своей фазе — алгоритм Эдмондса–Карпа (сложность O(V·E²))."
                        : "Из истока в сток не идёт ни один путь — ни один увеличивающий путь не найден."));
                break;
            }

            // Восстанавливаем путь от стока к истоку и считаем «узкое место».
            path.Clear();
            int cur = t;
            int bottleneck = int.MaxValue;
            while (cur != s)
            {
                var (prev, edgeId, forward) = parent[cur];
                var e = g.EdgeById(edgeId)!;
                int residual = forward ? e.W - flow[e.Id] : flow[e.Id];
                bottleneck = Math.Min(bottleneck, residual);
                path.Add(new PathHop(edgeId, forward));
                cur = prev;
            }
            path.Reverse();

            var seq = new List<string> { Name(s) };
            foreach (var hop in path)
            {
                var e = g.EdgeById(hop.EdgeId)!;
                seq.Add(Name(hop.Forward ? e.To : e.From));
            }

            Snap("path-found",
                $"Сток {Name(t)} достигнут! Кратчайший увеличивающий путь: {string.Join(" → ", seq)}. " +
                $"Узкое место пути — пропускная способность {bottleneck}: именно на столько можно увеличить поток по всему пути.",
                pathSnap: path.ToList());

            var changes = new List<string>();
            foreach (var hop in path)
            {
                var e = g.EdgeById(hop.EdgeId)!;
                int old = flow[e.Id];
                if (hop.Forward)
                {
                    flow[e.Id] = old + bottleneck;
                    changes.Add($"{Name(e.From)}→{Name(e.To)}: {old} → {old + bottleneck}");
                }
                else
                {
                    flow[e.Id] = old - bottleneck;
                    changes.Add($"{Name(e.From)}→{Name(e.To)}: {old} → {old - bottleneck} (поток по ребру уменьшаем — идём по обратному остаточному ребру)");
                }
            }
            total += bottleneck;
            augmentations++;
            Snap("augment",
                $"Увеличиваем поток по пути на {bottleneck}: {string.Join("; ", changes)}. Общий поток теперь {total}.",
                pathSnap: path.ToList());
        }

        return steps;
    }

    /// <summary>Величина максимального потока (без пошаговой трассировки) — для тестов и контрольных примеров.</summary>
    public static int MaxFlowValue(NetworkState net)
    {
        var steps = BuildSteps(net);
        return steps[^1].FlowValue;
    }
}
